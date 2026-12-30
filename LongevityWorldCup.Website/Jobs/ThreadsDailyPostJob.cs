using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.Extensions.Logging;
using Quartz;

namespace LongevityWorldCup.Website.Jobs;

[DisallowConcurrentExecution]
public class ThreadsDailyPostJob : IJob
{
    private readonly ILogger<ThreadsDailyPostJob> _logger;
    private readonly EventDataService _events;
    private readonly ThreadsEventService _threadsEvents;
    private readonly AthleteDataService _athletes;
    private readonly ThreadsFillerPostLogService _fillerLog;
    private readonly AthleteCountMilestoneMemeService _milestoneMemes;

    public ThreadsDailyPostJob(
        ILogger<ThreadsDailyPostJob> logger,
        EventDataService events,
        ThreadsEventService threadsEvents,
        AthleteDataService athletes,
        ThreadsFillerPostLogService fillerLog,
        AthleteCountMilestoneMemeService milestoneMemes)
    {
        _logger = logger;
        _events = events;
        _threadsEvents = threadsEvents;
        _athletes = athletes;
        _fillerLog = fillerLog;
        _milestoneMemes = milestoneMemes;
    }

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        _logger.LogInformation("ThreadsDailyPostJob {ts}", DateTime.UtcNow);
        await _threadsEvents.EnsureAccessTokenFreshAsync(cancellationToken);

        _threadsEvents.SetDirectory(_athletes.GetSocialDirectory());
        var pending = _athletes.ReadPublishedEvents(() => _events.GetPendingThreadsEvents());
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
                _logger.LogInformation("ThreadsDailyPostJob skipped event {Id} because subject {SubjectSlug} is on cooldown ({CooldownDays}d)", id, subjectSlug, DailyFiller.SubjectCooldown.TotalDays);
                continue;
            }

            var claimedCustomEvent = false;
            if (type == EventType.CustomEvent)
            {
                claimedCustomEvent = _events.TryClaimPendingCustomEventForDispatch(id, SocialPlatform.Threads);
                if (!claimedCustomEvent)
                {
                    _logger.LogInformation("ThreadsDailyPostJob skipped custom event {Id} because another dispatcher claimed it", id);
                    continue;
                }
            }

            var msg = _threadsEvents.TryBuildMessage(type, text, id, visibleOnWebsite);
            if (string.IsNullOrWhiteSpace(msg))
            {
                if (claimedCustomEvent)
                    _events.MarkClaimedCustomEventSkippedForDispatch(id, SocialPlatform.Threads, SocialEventSkipReason.EmptyMessage);
                else
                    skippedEvents.Add((id, SocialEventSkipReason.EmptyMessage));
                continue;
            }

            FlushSkippedEvents(skippedEvents);

            _logger.LogInformation(
                "ThreadsDailyPostJob selected event {Id} type {Type} occurredAt {OccurredAtUtc} visibleOnWebsite {VisibleOnWebsite} messageLength {MessageLength}",
                id,
                type,
                occurredAtUtc,
                visibleOnWebsite,
                msg.Length);

            var sent = TryGetMilestoneMemeImageUrl(type, text, out var memeImageUrl)
                ? await _threadsEvents.TrySendImageAsync(msg, memeImageUrl)
                : await _threadsEvents.TrySendEventAsync(type, text, id, visibleOnWebsite);
            if (!sent)
            {
                if (claimedCustomEvent)
                    _events.FinalizeClaimedCustomEventForDispatch(id, SocialPlatform.Threads, succeeded: false);
                _logger.LogWarning("ThreadsDailyPostJob send failed for event {Id}; leaving unprocessed", id);
                return;
            }
            if (claimedCustomEvent)
                _events.FinalizeClaimedCustomEventForDispatch(id, SocialPlatform.Threads, succeeded: true);
            else
                _events.MarkEventsThreadsProcessed(new[] { id });
            _fillerLog.LogSubjectPost(nowUtc, $"event[{id}] type[{type}]", subjectSlug);
            _logger.LogInformation("ThreadsDailyPostJob posted event {Id}", id);
            return;
        }

        FlushSkippedEvents(skippedEvents);

        var filler = DailyFiller.Select(_fillerLog, _athletes, _threadsEvents.TryBuildFillerMessage, _logger);
        if (filler is null)
        {
            _logger.LogInformation("ThreadsDailyPostJob no postable event found");
            return;
        }

        _logger.LogInformation(
            "ThreadsDailyPostJob selected filler {FillerType} subject {SubjectSlug} messageLength {MessageLength} infoToken {InfoToken}",
            filler.Type, filler.Subject, filler.Message.Length, filler.InfoToken);

        if (!await _threadsEvents.TrySendAsync(filler.Message))
        {
            _logger.LogWarning("ThreadsDailyPostJob send failed for filler {FillerType}; leaving unlogged", filler.Type);
            return;
        }

        _fillerLog.LogPost(filler.SelectedAtUtc, filler.Type, filler.InfoToken, filler.Subject);
        _logger.LogInformation("ThreadsDailyPostJob posted filler {FillerType}", filler.Type);
    }

    private void FlushSkippedEvents(List<(string Id, SocialEventSkipReason Reason)> skippedEvents)
    {
        if (skippedEvents.Count == 0)
            return;

        _events.MarkEventsThreadsSkipped(skippedEvents);
        _logger.LogInformation(
            "ThreadsDailyPostJob marked {Count} event(s) processed with skip reasons: {SkipReasonSummary}",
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

    private bool TryGetMilestoneMemeImageUrl(EventType type, string rawText, out string imageUrl)
    {
        imageUrl = "";
        if (type != EventType.AthleteCountMilestone)
            return false;
        if (!EventHelpers.TryExtractAthleteCount(rawText, out var count))
            return false;
        if (!_milestoneMemes.TryGetMeme(count, out var meme))
            return false;

        imageUrl = meme.PublicUrl;
        return true;
    }
}
