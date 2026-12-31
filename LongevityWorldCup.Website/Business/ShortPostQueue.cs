using LongevityWorldCup.Website.Jobs;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

internal sealed record ShortPostDraft(EventItem Item, DailyPost? Post, DailyImage? Image,
    PublicLeaderboardSnapshot Field, DateTimeOffset Now);

internal sealed record PreparedShortPost(string Json, string? Key = null);

// These networks all persist a provider-specific payload before making the first
// publish request. Their minute jobs may retry that payload but never pick a new daily post.
internal sealed class ShortPostQueue(SocialPlatform network, EventDataService events, SocialDeliveryStore deliveries,
    AthleteDataService athletes, DailyPostMedia media, TimeProvider time, ILogger log)
{
    private readonly string _platform = network.ToString().ToLowerInvariant();
    private readonly FillerPostLogStore _history = deliveries.DailyHistory(network);
    private readonly SemaphoreSlim _dispatchGate = new(1, 1);

    internal async Task DispatchAsync(bool customOnly,
        Func<ShortPostDraft, CancellationToken, Task<PreparedShortPost?>> prepare,
        Func<string, string, CancellationToken, Task<SocialPostReceipt>> send,
        CancellationToken ct, Func<CancellationToken, Task>? verify = null)
    {
        if (!await _dispatchGate.WaitAsync(0, ct)) return;
        try
        {
            var now = time.GetUtcNow();
            var candidates = athletes.ReadPublishedEvents(() => deliveries.GetPending(_platform, customOnly, now));
            if (customOnly && candidates.Count == 0) return;
            var fresh = new List<PendingSocialDelivery>();
            foreach (var pending in candidates)
            {
                ct.ThrowIfCancellationRequested();
                var item = pending.Event;
                if (network == SocialPlatform.Mastodon && pending.FirstAttemptAtUtc is { } first &&
                    now - first >= TimeSpan.FromMinutes(45))
                {
                    // Stop before Mastodon can forget the idempotency key.
                    deliveries.RequireReview(_platform, item.Id, now);
                    log.LogWarning("Mastodon event {EventId} needs review because its outcome is unconfirmed", item.Id);
                    continue;
                }
                if (pending.HiddenForMissingAthlete)
                {
                    deliveries.Skip(_platform, item.Id, "MissingAthlete", now);
                    continue;
                }
                if (pending.RecordJson is not null)
                {
                    if (await Deliver(pending, null)) return;
                    continue;
                }
                fresh.Add(pending);
            }

            if (customOnly || deliveries.DailySlotTaken(_platform, now))
            {
                foreach (var custom in fresh.Where(x => x.Event.Type == EventType.CustomEvent))
                    if (await Deliver(custom, null)) return;
                return;
            }

            var standings = DailyStandings.Read(athletes);
            var selector = new DailyPostSelector(standings, _history, log, now.UtcDateTime);
            var items = fresh.Select(p => new RankedSocialEvent(p.Event.Id, p.Event.Type, p.Event.Text,
                p.Event.OccurredAtUtc, p.Event.Relevance, p.Event.VisibleOnWebsite, p.Headline));
            var post = selector.Select(items, since => events.PublishedCustomPostsSince(network, since),
                since => events.CoveredLeadersSince(network, since));
            foreach (var (id, reason) in selector.Skipped)
                deliveries.Skip(_platform, id, reason.ToString(), now);
            if (post is null) return;

            var selected = post.Coverage.EventIds.Length > 0
                ? fresh.First(p => p.Event.Id == post.Coverage.EventIds[0])
                : new PendingSocialDelivery(new($"daily:{now:yyyy-MM-dd}", EventType.General, "", now.UtcDateTime, 0, false),
                    default, 0, null, null, null, false);
            await Deliver(selected, post.Event?.Type == EventType.CustomEvent ? null : post, standings.Field);
        }
        finally { _dispatchGate.Release(); }

        async Task<bool> Deliver(PendingSocialDelivery pending, DailyPost? post, PublicLeaderboardSnapshot? field = null)
        {
            var item = pending.Event;
            var firstAttempt = pending.FirstAttemptAtUtc is null;
            var postStarted = false;
            try
            {
                if (verify is not null) await verify(ct);
                var key = pending.RecordKey;
                var json = pending.RecordJson;
                if (json is null)
                {
                    field ??= athletes.GetPublicLeaderboard();
                    var image = post is null ? null : await media.RenderAsync(post, field, ct);
                    var payload = await prepare(new(item, post, image, field, time.GetUtcNow()), ct);
                    if (payload is null)
                    {
                        deliveries.Skip(_platform, item.Id, SocialEventSkipReason.EmptyMessage.ToString(), time.GetUtcNow());
                        return false;
                    }
                    (key, json) = deliveries.Prepare(_platform, item.Id, payload.Json, post?.Subject ?? pending.Headline.Subject,
                        time.GetUtcNow(), payload.Key, post?.Coverage);
                }

                if (deliveries.SuppressIfSuperseded(_platform, item.Id,
                    athletes.SupersededAnnouncementReason(item.Type, item.Text), time.GetUtcNow())) return false;
                if (!deliveries.BeginAttempt(_platform, item.Id, time.GetUtcNow(), onlyIfUnattempted: firstAttempt)) return false;
                postStarted = true;
                var receipt = await send(key!, json, ct);
                deliveries.Complete(_platform, item.Id, receipt, time.GetUtcNow(), _history);
                log.LogInformation("{Platform} delivered {EventId} at {Url}", network, item.Id, receipt.Url);
                return true;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                var error = ex as MastodonApiException;
                var code = error?.Code ?? (ex as NostrRelayException)?.Code ?? (ex as BlueskyApiException)?.Code ?? ex.GetType().Name;
                var delay = network == SocialPlatform.Bluesky
                    ? TimeSpan.FromMinutes(Math.Min(1440, Math.Pow(2, Math.Min(pending.Attempts + 1, 11))))
                    : TimeSpan.FromMinutes(Math.Min(10, Math.Pow(2, Math.Min(pending.Attempts + 1, 4))));
                if (error?.RetryAfter is { } retry && retry > delay) delay = retry;
                // A late preparation failure must not erase another worker's unconfirmed publish.
                var clear = network == SocialPlatform.Mastodon && firstAttempt && postStarted && error is { OutcomeUnknown: false };
                deliveries.Fail(_platform, item.Id, code, delay, clear, time.GetUtcNow(),
                    onlyIfUnattempted: firstAttempt && !postStarted);
                log.LogWarning("{Platform} event {EventId} remains pending after {Code}, retry {Attempt}",
                    network, item.Id, code, pending.Attempts + 1);
                return true;
            }
        }
    }
}
