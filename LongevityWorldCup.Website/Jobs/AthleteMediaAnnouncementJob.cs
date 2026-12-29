using LongevityWorldCup.Website.Business;
using Quartz;

namespace LongevityWorldCup.Website.Jobs;

[DisallowConcurrentExecution]
public sealed class AthleteMediaAnnouncementJob(
    AthleteDataService athletes, EventDataService events, Config config,
    XEventService x, ThreadsEventService threads, FacebookEventService facebook,
    MastodonApiClient mastodon, NostrRelayClient nostr, RedditDeliveryStore reddit,
    BlueskyApiClient bluesky, InstagramApiClient instagram) : IJob
{
    public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (stories, placements) = athletes.GetMediaForAnnouncements();
        // Enabling a channel later must not release a backlog. Website push and
        // Telegram broadcasts remain explicit choices in the Social Post Manager.
        events.PublishNextAthleteStory(stories, placements, new CustomEventDeliveryTargets(
            SendToWebpage: true, SendToSlack: !string.IsNullOrWhiteSpace(config.SlackWebhookUrl),
            SendToX: x.IsConfigured, SendToThreads: threads.IsConfigured, SendToFacebook: facebook.IsConfigured,
            SendToMastodon: mastodon.IsConfigured, SendToNostr: nostr.IsConfigured,
            SendToReddit: config.RedditDispatchEnabled && reddit.IsActive,
            SendToBluesky: bluesky.IsConfigured, SendToInstagram: instagram.IsConfigured),
            athletes.GetSocialDirectory().DisplayName);
        return ValueTask.CompletedTask;
    }
}
