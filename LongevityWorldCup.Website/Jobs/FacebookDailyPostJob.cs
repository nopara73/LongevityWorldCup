using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.Extensions.Logging;
using Quartz;

namespace LongevityWorldCup.Website.Jobs;

[DisallowConcurrentExecution]
public class FacebookDailyPostJob(ILogger<FacebookDailyPostJob> logger, EventDataService events, FacebookEventService facebook,
    AthleteDataService athletes, FacebookFillerPostLogService history, DailyPostMedia media, SocialLinkCard cards) : IJob
{
    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var (standings, pending) = athletes.ReadPublishedEvents(() => (DailyStandings.Read(athletes), events.GetPendingFacebookEvents()));
        facebook.SetDirectory(standings.Field.Standings.SocialDirectory);
        var now = DateTime.UtcNow;
        var selector = new DailyPostSelector(standings, history, logger, now);
        var post = selector.Select(pending, since => events.PublishedCustomPostsSince(SocialPlatform.Facebook, since),
            since => events.CoveredLeadersSince(SocialPlatform.Facebook, since),
            id => events.TryClaimPendingCustomEventForDispatch(id, SocialPlatform.Facebook));
        if (selector.Skipped.Count > 0) events.MarkEventsFacebookSkipped(selector.Skipped);
        if (post is null) return;

        if (post.Event is { Type: EventType.CustomEvent } custom)
        {
            if (string.IsNullOrWhiteSpace(facebook.TryBuildMessage(custom.Type, custom.Text, custom.Id, custom.VisibleOnWebsite)))
            {
                events.MarkClaimedCustomEventSkippedForDispatch(custom.Id, SocialPlatform.Facebook, SocialEventSkipReason.EmptyMessage);
                return;
            }
            var sent = await facebook.TrySendEventAsync(custom.Type, custom.Text, custom.Id, custom.VisibleOnWebsite);
            events.FinalizeClaimedCustomEventForDispatch(custom.Id, SocialPlatform.Facebook, sent);
            return;
        }

        var image = await media.RenderAsync(post, standings.Field, cancellationToken, cards);
        var posted = image is null
            ? await facebook.TrySendAsync(post.Message)
            : await facebook.TrySendImageAsync(post.Message, await media.PublishAsync(image, cancellationToken));
        if (!posted) return;
        if (post.Coverage.EventIds.Length > 0) events.MarkEventsFacebookProcessed(post.Coverage.EventIds);
        post.Coverage.Record(history, now);
        logger.LogInformation("Facebook posted {Kind} covering {Events} events", post.Kind, post.Coverage.EventIds.Length);
    }
}
