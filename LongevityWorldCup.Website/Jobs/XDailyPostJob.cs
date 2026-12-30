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

        if (!ShouldPostInCurrentSlot(context, out var slotTimeUtc, out var selectedSlotTimeUtc))
        {
            _logger.LogInformation(
                "XDailyPostJob skipped at slot {CurrentSlotUtc}; today's assigned slot is {SelectedSlotUtc}",
                slotTimeUtc.ToString("HH:mm"),
                selectedSlotTimeUtc.ToString("HH:mm"));
            return;
        }

        _xEvents.SetDirectory(_athletes.GetSocialDirectory());
        var pending = _athletes.ReadPublishedEvents(() => _events.GetPendingXEvents());
        var freshCutoff = DateTime.UtcNow.AddDays(-7);
        var skippedEvents = new List<(string Id, SocialEventSkipReason Reason)>();

        foreach (var (id, type, text, occurredAtUtc, _, visibleOnWebsite, headline) in pending)
        {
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

            var nowUtc = DateTime.UtcNow;
            var subjectSlug = headline.Subject;
            if (!string.IsNullOrWhiteSpace(subjectSlug) && _fillerLog.IsSubjectOnCooldown(subjectSlug, DailyFiller.SubjectCooldown, nowUtc))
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

            var msg = _xEvents.TryBuildMessage(type, text, id, visibleOnWebsite);
            if (string.IsNullOrWhiteSpace(msg))
            {
                if (claimedCustomEvent)
                    _events.MarkClaimedCustomEventSkippedForDispatch(id, SocialPlatform.X, SocialEventSkipReason.EmptyMessage);
                else
                    skippedEvents.Add((id, SocialEventSkipReason.EmptyMessage));
                continue;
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
            if (requiresMemeMedia && mediaIds is not { Count: > 0 })
            {
                _logger.LogWarning("XDailyPostJob meme media upload failed for event {Id}; leaving unprocessed", id);
                return;
            }

            bool sent;
            try
            {
                sent = mediaIds is { Count: > 0 }
                    ? await _xEvents.TrySendAsync(msg, mediaIds)
                    : await _xEvents.TrySendEventAsync(type, text, id, visibleOnWebsite);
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
                _events.MarkEventsXProcessed(new[] { id });
            _fillerLog.LogSubjectPost(nowUtc, $"event[{id}] type[{type}]", subjectSlug);
            _logger.LogInformation("XDailyPostJob posted event {Id}", id);
            return;
        }

        FlushSkippedEvents(skippedEvents);

        var filler = DailyFiller.Select(_fillerLog, _athletes, _xEvents.TryBuildFillerMessage, _logger);
        if (filler is null)
        {
            _logger.LogInformation("XDailyPostJob no postable event found");
            return;
        }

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

        if (!await _xEvents.TrySendAsync(filler.Message, fillerMediaIds))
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
