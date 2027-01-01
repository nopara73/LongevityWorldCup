using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.Extensions.Logging;
using Quartz;

namespace LongevityWorldCup.Website.Jobs;

[DisallowConcurrentExecution]
public class ThreadsDailyPostJob(ILogger<ThreadsDailyPostJob> logger, EventDataService events, ThreadsEventService threads,
    AthleteDataService athletes, ThreadsFillerPostLogService history, DailyPostMedia media) : IJob
{
    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await threads.EnsureAccessTokenFreshAsync(cancellationToken);

        var (standings, pending) = athletes.ReadPublishedEvents(() => (DailyStandings.Read(athletes), events.GetPendingThreadsEvents()));
        threads.SetDirectory(standings.Field.Standings.SocialDirectory);
        var now = DateTime.UtcNow;
        var selector = new DailyPostSelector(standings, history, logger, now);
        var post = selector.Select(pending, since => events.PublishedCustomPostsSince(SocialPlatform.Threads, since),
            since => events.CoveredLeadersSince(SocialPlatform.Threads, since),
            id => events.TryClaimPendingCustomEventForDispatch(id, SocialPlatform.Threads));
        if (selector.Skipped.Count > 0) events.MarkEventsThreadsSkipped(selector.Skipped);
        if (post is null) return;

        if (post.Event is { Type: EventType.CustomEvent } custom)
        {
            if (string.IsNullOrWhiteSpace(threads.TryBuildMessage(custom.Type, custom.Text, custom.Id, custom.VisibleOnWebsite)))
            {
                events.MarkClaimedCustomEventSkippedForDispatch(custom.Id, SocialPlatform.Threads, SocialEventSkipReason.EmptyMessage);
                return;
            }
            var sent = await threads.TrySendEventAsync(custom.Type, custom.Text, custom.Id, custom.VisibleOnWebsite);
            events.FinalizeClaimedCustomEventForDispatch(custom.Id, SocialPlatform.Threads, sent);
            return;
        }

        var image = await media.RenderAsync(post, standings.Field, cancellationToken);
        var posted = image is null
            ? await threads.TrySendAsync(post.Message)
            : await threads.TrySendImageAsync(post.Message, await media.PublishAsync(image, cancellationToken));
        if (!posted) return;
        if (post.Coverage.EventIds.Length > 0) events.MarkEventsThreadsProcessed(post.Coverage.EventIds);
        post.Coverage.Record(history, now);
        logger.LogInformation("Threads posted {Kind} covering {Events} events", post.Kind, post.Coverage.EventIds.Length);
    }
}
