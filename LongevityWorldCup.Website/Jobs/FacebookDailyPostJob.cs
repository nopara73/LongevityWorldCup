using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Quartz;

namespace LongevityWorldCup.Website.Jobs;

[DisallowConcurrentExecution]
public class FacebookDailyPostJob : IJob
{
    private readonly ILogger<FacebookDailyPostJob> _logger;
    private readonly EventDataService _events;
    private readonly AthleteDataService _athletes;
    private readonly FacebookEventService _facebookEvents;
    private readonly FacebookFillerPostLogService _fillerLog;

    public FacebookDailyPostJob(ILogger<FacebookDailyPostJob> logger, EventDataService events, AthleteDataService athletes, FacebookEventService facebookEvents, FacebookFillerPostLogService fillerLog)
    {
        _logger = logger;
        _events = events;
        _athletes = athletes;
        _facebookEvents = facebookEvents;
        _fillerLog = fillerLog;
    }

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        _logger.LogInformation("FacebookDailyPostJob {ts}", DateTime.UtcNow);
        _facebookEvents.SetDirectory(_athletes.GetSocialDirectory());
        var pending = _athletes.ReadPublishedEvents(() => _events.GetPendingFacebookEvents());
        var skippedEvents = new List<(string Id, SocialEventSkipReason Reason)>();

        foreach (var (id, type, text, occurredAtUtc, _, visibleOnWebsite, headline) in pending)
        {
            if (SocialEventSkipPolicy.TryGetBroadcastSkipReason(type, text, occurredAtUtc, headline,
                    DateTime.UtcNow.AddDays(-7), _athletes.HasSingleGlobalPlaceOneBadgeHolder, out var skipReason, _athletes.SupersededAnnouncementReason))
            {
                skippedEvents.Add((id, skipReason));
                continue;
            }

            var subject = headline.Subject;
            if (subject is not null && _fillerLog.IsSubjectOnCooldown(subject, DailyFiller.SubjectCooldown, DateTime.UtcNow))
                continue;

            var claimedCustomEvent = false;
            if (type == EventType.CustomEvent)
            {
                claimedCustomEvent = _events.TryClaimPendingCustomEventForDispatch(id, SocialPlatform.Facebook);
                if (!claimedCustomEvent)
                {
                    _logger.LogInformation("FacebookDailyPostJob skipped custom event {Id} because another dispatcher claimed it", id);
                    continue;
                }
            }

            var msg = _facebookEvents.TryBuildMessage(type, text, id, visibleOnWebsite);
            if (string.IsNullOrWhiteSpace(msg))
            {
                if (claimedCustomEvent)
                    _events.MarkClaimedCustomEventSkippedForDispatch(id, SocialPlatform.Facebook, SocialEventSkipReason.EmptyMessage);
                else
                    skippedEvents.Add((id, SocialEventSkipReason.EmptyMessage));
                continue;
            }

            FlushSkippedEvents(skippedEvents);

            _logger.LogInformation(
                "FacebookDailyPostJob selected event {Id} type {Type} occurredAt {OccurredAtUtc} visibleOnWebsite {VisibleOnWebsite} messageLength {MessageLength}",
                id,
                type,
                occurredAtUtc,
                visibleOnWebsite,
                msg.Length);

            var sent = await _facebookEvents.TrySendEventAsync(type, text, id, visibleOnWebsite);
            if (!sent)
            {
                if (claimedCustomEvent)
                    _events.FinalizeClaimedCustomEventForDispatch(id, SocialPlatform.Facebook, succeeded: false);
                _logger.LogWarning("FacebookDailyPostJob send failed for event {Id}; leaving unprocessed", id);
                return;
            }

            if (claimedCustomEvent)
                _events.FinalizeClaimedCustomEventForDispatch(id, SocialPlatform.Facebook, succeeded: true);
            else
                _events.MarkEventsFacebookProcessed(new[] { id });
            if (subject is not null) _fillerLog.LogSubjectPost(DateTime.UtcNow, $"event[{id}] type[{type}]", subject);
            _logger.LogInformation("FacebookDailyPostJob posted event {Id}", id);
            return;
        }

        FlushSkippedEvents(skippedEvents);

        var filler = DailyFiller.Select(_fillerLog, _facebookEvents.TryBuildFillerMessage, _logger, DateTime.UtcNow);
        if (filler is null)
        {
            _logger.LogInformation("FacebookDailyPostJob no postable event found");
            return;
        }

        _logger.LogInformation(
            "FacebookDailyPostJob selected filler {FillerType} subject {SubjectSlug} messageLength {MessageLength} infoToken {InfoToken}",
            filler.Type, filler.Subject, filler.Message.Length, filler.InfoToken);

        if (!await _facebookEvents.TrySendAsync(filler.Message))
        {
            _logger.LogWarning("FacebookDailyPostJob send failed for filler {FillerType}; leaving unlogged", filler.Type);
            return;
        }

        _fillerLog.LogPost(filler.SelectedAtUtc, filler.Type, filler.InfoToken, filler.Subject);
        _logger.LogInformation("FacebookDailyPostJob posted filler {FillerType}", filler.Type);
    }

    private void FlushSkippedEvents(List<(string Id, SocialEventSkipReason Reason)> skippedEvents)
    {
        if (skippedEvents.Count == 0)
            return;

        _events.MarkEventsFacebookSkipped(skippedEvents);
        _logger.LogInformation(
            "FacebookDailyPostJob marked {Count} event(s) processed with skip reasons: {SkipReasonSummary}",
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
}
