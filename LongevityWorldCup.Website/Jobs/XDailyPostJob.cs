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
    private readonly XApiClient _xApiClient;
    private readonly DailyPostMedia _media;

    public XDailyPostJob(
        ILogger<XDailyPostJob> logger,
        EventDataService events,
        XEventService xEvents,
        AthleteDataService athletes,
        XFillerPostLogService fillerLog,
        XApiClient xApiClient,
        DailyPostMedia media)
    {
        _logger = logger;
        _events = events;
        _xEvents = xEvents;
        _athletes = athletes;
        _fillerLog = fillerLog;
        _xApiClient = xApiClient;
        _media = media;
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

        var (standings, pending) = _athletes.ReadPublishedEvents(() => (DailyStandings.Read(_athletes), _events.GetPendingXEvents()));
        _xEvents.SetDirectory(standings.Field.Standings.SocialDirectory);
        var now = DateTime.UtcNow;
        var selector = new DailyPostSelector(standings, _fillerLog, _logger, now);
        var post = selector.Select(pending, since => _xEvents.History?.PublishedCustomPostsSince(since) ?? [],
            since => _events.CoveredLeadersSince(SocialPlatform.X, since),
            id => _events.TryClaimPendingCustomEventForDispatch(id, SocialPlatform.X));
        if (selector.Skipped.Count > 0) _events.MarkEventsXSkipped(selector.Skipped);
        if (post is null) return;

        if (post.Event is { Type: EventType.CustomEvent } custom)
        {
            if (string.IsNullOrWhiteSpace(_xEvents.TryBuildMessage(custom.Type, custom.Text, custom.Id, custom.VisibleOnWebsite)))
            {
                _events.MarkClaimedCustomEventSkippedForDispatch(custom.Id, SocialPlatform.X, SocialEventSkipReason.EmptyMessage);
                return;
            }
            try
            {
                var sent = await _xEvents.TrySendEventAsync(custom.Type, custom.Text, custom.Id, custom.VisibleOnWebsite);
                _events.FinalizeClaimedCustomEventForDispatch(custom.Id, SocialPlatform.X, sent);
            }
            catch (NonRetryableCustomEventDispatchException ex)
            {
                _logger.LogWarning(ex, "X media upload failed permanently for custom event {Id}", custom.Id);
                _events.HoldClaimedCustomEventForRepair(custom.Id, SocialPlatform.X);
            }
            return;
        }

        IReadOnlyList<string>? mediaIds = null;
        if (await _media.RenderAsync(post, standings.Field, cancellationToken) is { } image)
        {
            using var stream = new MemoryStream(image.Bytes);
            var mediaId = await _xApiClient.UploadMediaAsync(stream, image.ContentType);
            if (string.IsNullOrWhiteSpace(mediaId))
            {
                _logger.LogWarning("X media upload failed for {Kind}, leaving it pending", post.Kind);
                return;
            }
            mediaIds = [mediaId];
        }

        if (!await _xEvents.TrySendPostAsync(post.Message, mediaIds, post.Kind, post.Event?.Id, post.Variant)) return;
        if (post.Coverage.EventIds.Length > 0) _events.MarkEventsXProcessed(post.Coverage.EventIds);
        post.Coverage.Record(_fillerLog, now);
        _logger.LogInformation("X posted {Kind} covering {Events} events", post.Kind, post.Coverage.EventIds.Length);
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
