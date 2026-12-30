using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.Extensions.Logging;
using Quartz;

namespace LongevityWorldCup.Website.Jobs;

[DisallowConcurrentExecution]
public class XDailyPostJob : IJob
{
    private static readonly TimeOnly[] DailyPostSlotsUtc =
    [
        new(8, 0),
        new(12, 0),
        new(16, 0),
        new(20, 0)
    ];
    private readonly ILogger<XDailyPostJob> _logger;
    private readonly EventDataService _events;
    private readonly XEventService _xEvents;
    private readonly AthleteDataService _athletes;
    private readonly XFillerPostLogService _fillerLog;
    private readonly XImageService _images;
    private readonly LeagueOgImageService _leagueImages;
    private readonly XApiClient _xApiClient;
    private readonly AthleteCountMilestoneMemeService _milestoneMemes;

    public XDailyPostJob(
        ILogger<XDailyPostJob> logger,
        EventDataService events,
        XEventService xEvents,
        AthleteDataService athletes,
        XFillerPostLogService fillerLog,
        XImageService images,
        LeagueOgImageService leagueImages,
        XApiClient xApiClient,
        AthleteCountMilestoneMemeService milestoneMemes)
    {
        _logger = logger;
        _events = events;
        _xEvents = xEvents;
        _athletes = athletes;
        _fillerLog = fillerLog;
        _images = images;
        _leagueImages = leagueImages;
        _xApiClient = xApiClient;
        _milestoneMemes = milestoneMemes;
    }

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        _logger.LogInformation("XDailyPostJob {ts}", DateTime.UtcNow);

        if (_xApiClient.IsConfigured && !_xApiClient.IsPreview && _xEvents.History is { } history)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(15));
                await history.MeasureDueAsync(_xApiClient, _logger, timeout.Token);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "X measurement failed, continuing daily selection");
            }
        }

        if (!ShouldPostInCurrentSlot(context, out var slotTimeUtc, out var selectedSlotTimeUtc))
        {
            _logger.LogInformation(
                "XDailyPostJob skipped at slot {CurrentSlotUtc}; today's assigned slot is {SelectedSlotUtc}",
                slotTimeUtc.ToString("HH:mm"),
                selectedSlotTimeUtc.ToString("HH:mm"));
            return;
        }

        var (field, pending) = _athletes.ReadPublishedEvents(() => (_athletes.GetPublicLeaderboard(), _events.GetPendingXEvents()));
        _xEvents.SetDirectory(field.Standings.SocialDirectory);
        var race = new XRacePosts(field, _fillerLog);
        var eligible = new List<RankedSocialEvent>();
        var moves = new List<XRacePosts.Move>();
        var freshCutoff = DateTime.UtcNow.AddDays(-7);
        var skippedEvents = new List<(string Id, SocialEventSkipReason Reason)>();

        foreach (var item in pending)
        {
            var (id, type, text, occurredAtUtc, _, _, headline) = item;
            if (SocialEventSkipPolicy.TryGetBroadcastSkipReason(
                    type,
                    text,
                    occurredAtUtc,
                    headline,
                    freshCutoff,
                    _athletes.HasSingleGlobalPlaceOneBadgeHolder,
                    out var skipReason,
                    _athletes.SupersededAnnouncementReason))
            {
                skippedEvents.Add((id, skipReason));
                continue;
            }

            eligible.Add(item);
        }

        var nowUtc = DateTime.UtcNow;
        foreach (var item in eligible)
        {
            var (id, type, text, occurredAtUtc, _, visibleOnWebsite, headline) = item;
            var subjectSlug = headline.Subject;
            var leader = type == EventType.NewRank && headline.Place == 1 &&
                field.Standing(subjectSlug!, "ultimate") is { Rank: 1 };
            var combined = new List<RankedSocialEvent>();
            if (type == EventType.NewRank || headline.Tier == SocialHeadlineTier.LeagueTitle)
            {
                combined = eligible.Where(t => t.Id != id && t.Headline.Subject == subjectSlug &&
                    XRacePosts.LeagueTitle(t) is not null).ToList();
                if (type == EventType.NewRank && _xEvents.History is { } receipts &&
                    race.AlreadyCovered(item, receipts.PublishedCustomPostsSince(occurredAtUtc)))
                {
                    skippedEvents.Add((id, SocialEventSkipReason.AlreadyCoveredOnX));
                    foreach (var title in combined)
                        skippedEvents.Add((title.Id, SocialEventSkipReason.AlreadyCoveredOnX));
                    continue;
                }
            }
            if (skippedEvents.Any(e => e.Id == id)) continue;
            if (!leader && !string.IsNullOrWhiteSpace(subjectSlug) &&
                _fillerLog.IsSubjectOnCooldown(subjectSlug, DailyFiller.SubjectCooldown, nowUtc))
            {
                _logger.LogInformation("XDailyPostJob skipped event {Id} because subject {SubjectSlug} is on cooldown ({CooldownDays}d)", id, subjectSlug, DailyFiller.SubjectCooldown.TotalDays);
                continue;
            }

            var claimedCustomEvent = false;
            if (type == EventType.CustomEvent)
            {
                claimedCustomEvent = _events.TryClaimPendingCustomEventForDispatch(id, SocialPlatform.X);
                if (!claimedCustomEvent)
                {
                    _logger.LogInformation("XDailyPostJob skipped custom event {Id} because another dispatcher claimed it", id);
                    continue;
                }
            }

            var (msg, emptyReason) = race.Caption(item, combined, moves, _xEvents);
            if (msg is null && emptyReason == SocialEventSkipReason.None) continue;

            if (string.IsNullOrWhiteSpace(msg))
            {
                if (claimedCustomEvent)
                    _events.MarkClaimedCustomEventSkippedForDispatch(id, SocialPlatform.X, SocialEventSkipReason.EmptyMessage);
                else
                    skippedEvents.Add((id, emptyReason));
                continue;
            }

            if (type == EventType.AgeImprovementTop10Change)
            {
                foreach (var other in eligible.Where(e => e.Type == type && e.Id != id && e.Headline.Subject == subjectSlug))
                {
                    if (skippedEvents.Any(e => e.Id == other.Id) || race.BothClocks(item, other) is not { } pair) continue;
                    msg = pair;
                    combined.Add(other);
                    break;
                }
            }

            FlushSkippedEvents(skippedEvents);

            _logger.LogInformation(
                "XDailyPostJob selected event {Id} type {Type} occurredAt {OccurredAtUtc} visibleOnWebsite {VisibleOnWebsite} messageLength {MessageLength}",
                id,
                type,
                occurredAtUtc,
                visibleOnWebsite,
                msg.Length);

            var requiresMemeMedia = TryRequiresMilestoneMemeMedia(type, text);
            var mediaIds = type == EventType.AthleteCountMilestone
                ? await XDailyPostMediaHelper.TryBuildMediaIdsAsync(type, text, _images, _xApiClient, _milestoneMemes)
                : null;
            if (leader)
            {
                await using var card = await _images.BuildLeaderImageAsync(field);
                mediaIds = await XDailyPostMediaHelper.UploadSingleAsync(card, "image/png", _xApiClient);
            }
            if ((leader || requiresMemeMedia) && mediaIds is not { Count: > 0 })
            {
                _logger.LogWarning("XDailyPostJob media upload failed for event {Id}; leaving unprocessed", id);
                return;
            }

            bool sent;
            try
            {
                sent = claimedCustomEvent
                    ? await _xEvents.TrySendEventAsync(type, text, id, visibleOnWebsite)
                    : await _xEvents.TrySendPostAsync(msg, mediaIds, type.ToString(), id);
            }
            catch (NonRetryableCustomEventDispatchException ex) when (claimedCustomEvent)
            {
                _logger.LogWarning(ex, "XDailyPostJob media upload failed permanently for custom event {Id}", id);
                _events.HoldClaimedCustomEventForRepair(id, SocialPlatform.X);
                return;
            }

            if (!sent)
            {
                if (claimedCustomEvent)
                    _events.FinalizeClaimedCustomEventForDispatch(id, SocialPlatform.X, succeeded: false);
                _logger.LogWarning("XDailyPostJob send failed for event {Id}; leaving unprocessed", id);
                return;
            }
            if (claimedCustomEvent)
                _events.FinalizeClaimedCustomEventForDispatch(id, SocialPlatform.X, succeeded: true);
            else
                _events.MarkEventsXProcessed(combined.Select(t => t.Id).Prepend(id));
            _fillerLog.LogSubjectPost(nowUtc, race.EventToken(item, combined), subjectSlug);
            _logger.LogInformation("XDailyPostJob posted event {Id}", id);
            return;
        }

        FlushSkippedEvents(skippedEvents);

        await PostFallbackAsync(field, race, moves, nowUtc, cancellationToken);
    }

    private async Task PostFallbackAsync(PublicLeaderboardSnapshot field, XRacePosts race,
        List<XRacePosts.Move> moves, DateTime nowUtc, CancellationToken cancellationToken)
    {
        if (!_fillerLog.IsOnCooldownForType(FillerType.ImprovementRoundup, TimeSpan.FromDays(7), nowUtc) &&
            XRacePosts.Roundup(moves) is { } roundup)
        {
            if (await _xEvents.TrySendPostAsync(roundup.Message, null, nameof(FillerType.ImprovementRoundup)))
            {
                _events.MarkEventsXProcessed(roundup.Moves.Select(m => m.Event.Id));
                _fillerLog.LogPost(nowUtc, FillerType.ImprovementRoundup, roundup.Moves[0].Clock);
                foreach (var move in roundup.Moves)
                    _fillerLog.LogSubjectPost(nowUtc, $"event[{move.Event.Id}] roundup", move.Event.Headline.Subject);
            }
            return;
        }

        var posts = new XFallbackPosts(field, _fillerLog);
        var covered = _events.CoveredXLeadersSince(nowUtc.AddDays(-7));
        string? coverage = null;
        string? BuildFiller(FillerType type, string payload)
        {
            coverage = null;
            if (FillerPostOptions.ReminderFor(type) is { } reminder)
            {
                var detail = posts.Reminder(reminder, nowUtc);
                coverage = detail?.Token;
                return detail?.Message;
            }
            var message = _xEvents.TryBuildFillerMessage(type, payload);
            if (message is null) return null;
            if (type == FillerType.Top3Leaderboard) return race.League(payload, covered);
            if (type == FillerType.DomainTop && EventHelpers.TryExtractDomain(payload, out var domain) &&
                _athletes.GetBestDomainWinnerSlug(domain) is { } winner && covered.Contains(winner)) return null;
            return message;
        }

        var filler = DailyFiller.Select(_fillerLog, _athletes, BuildFiller, _logger);
        if ((filler is null || FillerPostOptions.ReminderFor(filler.Type) is null) &&
            XInsight.Select(field, _fillerLog, nowUtc) is { } fact)
        {
            await using var card = await _images.BuildInsightImageAsync(fact);
            var media = await XDailyPostMediaHelper.UploadSingleAsync(card, "image/png", _xApiClient);
            if (media is not null && await _xEvents.TrySendPostAsync(fact.Message, media, nameof(FillerType.StatisticalInsight), variant: fact.Topic))
                _fillerLog.LogPost(nowUtc, FillerType.StatisticalInsight, fact.Token);
            return;
        }
        if (filler is null)
        {
            _logger.LogInformation("XDailyPostJob no postable event found");
            return;
        }

        if (filler.Type == FillerType.DomainTop && filler.Subject is { } winner)
        {
            var result = posts.Domain(filler.Payload, winner, _athletes.GetBestDomainWinnerSlug,
                other => _xEvents.TryBuildFillerMessage(FillerType.DomainTop, other) is not null);
            if (result is null) return;
            filler = filler with { Message = result.Value.Message, InfoToken = result.Value.Token };
        }
        else if (coverage is not null)
            filler = filler with { InfoToken = coverage };

        _logger.LogInformation(
            "XDailyPostJob selected filler {FillerType} subject {SubjectSlug} messageLength {MessageLength} infoToken {InfoToken}",
            filler.Type, filler.Subject, filler.Message.Length, filler.InfoToken);

        var fillerMediaIds = await XDailyPostMediaHelper.TryBuildFillerMediaIdsAsync(
            filler.Type, filler.Payload, _leagueImages, _xApiClient, cancellationToken);
        if (filler.Type == FillerType.Top3Leaderboard && fillerMediaIds is not { Count: > 0 })
        {
            _logger.LogWarning(
                "XDailyPostJob league image render or upload failed for filler {FillerType} {PayloadText}; leaving unlogged",
                filler.Type, filler.Payload);
            return;
        }

        var variant = filler.Type == FillerType.Top3Leaderboard ? "race" : null;
        if (!await _xEvents.TrySendPostAsync(filler.Message, fillerMediaIds, filler.Type.ToString(), variant: variant))
        {
            _logger.LogWarning("XDailyPostJob send failed for filler {FillerType}; leaving unlogged", filler.Type);
            return;
        }

        _fillerLog.LogPost(filler.SelectedAtUtc, filler.Type, filler.InfoToken, filler.Subject);
        _logger.LogInformation("XDailyPostJob posted filler {FillerType}", filler.Type);
    }

    private void FlushSkippedEvents(List<(string Id, SocialEventSkipReason Reason)> skippedEvents)
    {
        if (skippedEvents.Count == 0)
            return;

        _events.MarkEventsXSkipped(skippedEvents);
        _logger.LogInformation(
            "XDailyPostJob marked {Count} event(s) processed with skip reasons: {SkipReasonSummary}",
            skippedEvents.Count,
            FormatSkipReasonSummary(skippedEvents));
        skippedEvents.Clear();
    }

    private static string FormatSkipReasonSummary(IEnumerable<(string Id, SocialEventSkipReason Reason)> skippedEvents)
    {
        return string.Join(", ", skippedEvents
            .GroupBy(x => x.Reason)
            .OrderBy(x => x.Key.ToString(), StringComparer.Ordinal)
            .Select(x => $"{x.Key}={x.Count()}"));
    }

    private bool TryRequiresMilestoneMemeMedia(EventType type, string rawText)
    {
        if (type != EventType.AthleteCountMilestone)
            return false;
        if (!EventHelpers.TryExtractAthleteCount(rawText, out var count))
            return false;

        return _milestoneMemes.TryGetMeme(count, out _);
    }

    private static bool ShouldPostInCurrentSlot(IJobExecutionContext context, out TimeOnly currentSlotUtc, out TimeOnly selectedSlotUtc)
    {
        var scheduledUtc = context.ScheduledFireTimeUtc?.UtcDateTime ?? context.FireTimeUtc.UtcDateTime;
        var currentSlot = TimeOnly.FromDateTime(scheduledUtc);
        currentSlotUtc = currentSlot;

        var matchedSlotIndex = Array.FindIndex(
            DailyPostSlotsUtc,
            slot => slot.Hour == currentSlot.Hour && slot.Minute == currentSlot.Minute);

        var dayIndex = int.Abs(DateOnly.FromDateTime(scheduledUtc).DayNumber);
        var selectedSlotIndex = dayIndex % DailyPostSlotsUtc.Length;
        selectedSlotUtc = DailyPostSlotsUtc[selectedSlotIndex];

        return matchedSlotIndex == selectedSlotIndex;
    }
}
