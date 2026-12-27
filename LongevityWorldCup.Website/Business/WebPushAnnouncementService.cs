using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Encodings.Web;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

public sealed class WebPushAnnouncementService(EventDataService events, WebPushStore store, WebPushTransport transport,
    SocialDeliveryStore deliveries, AssetVersionProvider assets, ILogger<WebPushAnnouncementService> log, TimeProvider time,
    AthleteDataService athletes, ThreadsEventService messageComposer)
{
    private static readonly JsonSerializerOptions PayloadJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private readonly SemaphoreSlim _dispatchGate = new(1, 1);

    public async Task DispatchAsync(CancellationToken ct = default)
    {
        _ = events; // Resolve the Event schema and channel baseline before querying delivery storage.
        if (!transport.IsConfigured) return;
        if (!await _dispatchGate.WaitAsync(0, ct)) return;
        try
        {
            var now = time.GetUtcNow();
            store.Prune(now);
            store.EnableAutomaticAnnouncements(now);
            Dictionary<string, string>? names = null;
            string? BuildMessage(EventType type, string text, string id, bool visible)
            {
                if (names is null)
                {
                    var directory = athletes.GetAthletesForX();
                    messageComposer.SetAthletesForThreads(directory);
                    names = directory.ToDictionary(a => a.Slug, a => a.Name, StringComparer.OrdinalIgnoreCase);
                }
                return messageComposer.TryBuildMessage(type, text, id, visible,
                    slug => names.TryGetValue(slug, out var name) ? name : slug.Replace('_', ' '));
            }

            string? PreparePayload(PushAnnouncement announcement)
            {
                if (announcement.Payload is not { } saved)
                {
                    var payload = announcement.Type == EventType.CustomEvent
                        ? BuildPayload(announcement, assets, mentionResolver: athletes.GetEventFeedAthleteNames())
                        : BuildPayload(announcement, assets, BuildMessage(
                            announcement.Type, announcement.Text, announcement.Id, announcement.VisibleOnWebsite));
                    return store.Prepare(announcement, payload, now); // May have been withdrawn after selection.
                }

                // Older releases may have frozen a payload that expanded past the byte limit.
                // Keep the original audience and isolate a damaged record from the rest of the batch.
                try { return FitPayload(saved, announcement.Id); }
                catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
                {
                    deliveries.Reject(SocialDeliveryStore.WebPush, announcement.Id, "InvalidPayload", now);
                    log.LogWarning("Invalid stored website push payload for Event {EventId}.", announcement.Id);
                    return null;
                }
            }

            foreach (var candidate in athletes.ReadPublishedEvents(() => deliveries.GetPending(SocialDeliveryStore.WebPush, false, now)))
            {
                var item = candidate.Event;
                if (item.Type == EventType.CustomEvent || candidate.RecordJson is not null) continue;
                if (candidate.HiddenForMissingAthlete)
                {
                    deliveries.Skip(SocialDeliveryStore.WebPush, item.Id, "MissingAthlete", now);
                    continue;
                }
                if (SocialEventSkipPolicy.TryGetBroadcastSkipReason(item.Type, item.Text, item.OccurredAtUtc,
                        candidate.Headline, now.UtcDateTime.AddDays(-7), athletes.HasSingleGlobalPlaceOneBadgeHolder, out var reason,
                        athletes.SupersededAnnouncementReason))
                {
                    deliveries.Skip(SocialDeliveryStore.WebPush, item.Id, reason.ToString(), now);
                    continue;
                }
                var subject = candidate.Headline.Subject;
                if (subject is not null && (store.HasPendingSubject(subject)
                        || deliveries.IsSubjectOnCooldown(SocialDeliveryStore.WebPush, subject, now))) continue;
                if (string.IsNullOrWhiteSpace(BuildMessage(item.Type, item.Text, item.Id, item.VisibleOnWebsite)))
                {
                    deliveries.Skip(SocialDeliveryStore.WebPush, item.Id, "EmptyMessage", now);
                    continue;
                }
                store.QueueAutomatic(item, subject, now);
                break; // One automatic announcement per tick; retain per-athlete cooldowns.
            }
            foreach (var announcement in store.Pending(now))
            {
                ct.ThrowIfCancellationRequested();
                if (deliveries.SuppressIfSuperseded(SocialDeliveryStore.WebPush, announcement.Id,
                        athletes.SupersededAnnouncementReason(announcement.Type, announcement.Text), now)) continue;
                var payload = PreparePayload(announcement);
                if (payload is null) continue;
                var topic = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(announcement.Id)))[..32];
                for (var count = 0; count < 200; count++)
                {
                    ct.ThrowIfCancellationRequested();
                    var recipient = store.TryClaim(announcement.Id, time.GetUtcNow(), dueBy: now);
                    if (recipient is null) break;
                    await DeliverAsync(announcement.Id, recipient, payload, topic, ct);
                }
                var progress = store.Progress(announcement.Id);
                if (progress.Pending > 0) continue;
                var completedAt = time.GetUtcNow();
                if (progress.Accepted == 0) deliveries.Skip(SocialDeliveryStore.WebPush, announcement.Id,
                    progress.Total == 0 ? "NoSubscribers" : "NoAcceptedDeliveries", completedAt);
                else deliveries.Complete(SocialDeliveryStore.WebPush, announcement.Id,
                    new($"accepted:{progress.Accepted}", $"https://longevityworldcup.com/events?event={announcement.Id}"), completedAt);
                log.LogInformation("Website push Event {EventId}: {Accepted} provider acceptances out of {Total} remaining subscription records.",
                    announcement.Id, progress.Accepted, progress.Total);
            }
        }
        finally { _dispatchGate.Release(); }
    }

    private async Task DeliverAsync(string id, PushRecipient recipient, string payload, string topic, CancellationToken ct)
    {
        WebPushResult result;
        try
        {
            result = await transport.SendAsync(recipient.Subscription, payload, topic, time.GetUtcNow(), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or CryptographicException or ArgumentException)
        {
            // Endpoint URLs and encryption keys are capabilities: do not include exception messages in logs.
            Retry(id, recipient, ex.GetType().Name, null, time.GetUtcNow());
            return;
        }

        var receivedAt = time.GetUtcNow();
        if ((int)result.Status is >= 200 and < 300)
            store.Record(id, recipient, "sent", null, null, receivedAt);
        else if (result.Status is HttpStatusCode.NotFound or HttpStatusCode.Gone)
        {
            if (store.Record(id, recipient, "failed", "HTTP" + (int)result.Status, null, receivedAt))
                store.Unsubscribe(recipient.Subscription);
        }
        else if (result.Status == HttpStatusCode.TooManyRequests || (int)result.Status >= 500)
        {
            var delay = result.RetryAfter?.Delta ?? (result.RetryAfter?.Date - receivedAt);
            Retry(id, recipient, "HTTP" + (int)result.Status, delay, receivedAt);
        }
        else
            store.Record(id, recipient, "failed", "HTTP" + (int)result.Status, null, receivedAt);
    }

    private void Retry(string id, PushRecipient recipient, string code, TimeSpan? retryAfter, DateTimeOffset now)
    {
        var exhausted = recipient.Attempts >= 7;
        var minutes = Math.Clamp(retryAfter?.TotalMinutes ?? Math.Pow(2, recipient.Attempts + 1), 1, 1440);
        store.Record(id, recipient, exhausted ? "failed" : "pending", code, exhausted ? null : now.AddMinutes(minutes), now);
    }

    internal static string BuildPayload(PushAnnouncement announcement, AssetVersionProvider assets, string? message = null,
        Func<string, string>? mentionResolver = null)
    {
        var (titleRaw, contentRaw) = CustomEventMarkup.SplitTitleAndContent(message ?? announcement.Text);
        var title = Clamp(CustomEventMarkup.ToPlainText(titleRaw, mentionResolver: mentionResolver).Trim(), 100, 512);
        var body = Clamp(CustomEventMarkup.ToPlainText(contentRaw, mentionResolver: mentionResolver).Trim(), 200, 1400);
        var artwork = announcement.Type == EventType.CustomEvent ? CustomEventArtwork.ForLinkedPage(announcement.Text) : null;
        // A tap opens what the notification announced: a page of this site that the
        // announcement links to, or else the highlight itself above its board.
        var url = artwork is not null && Uri.TryCreate(CustomEventMarkup.GetSingleHyperlink(announcement.Text), UriKind.Absolute, out var linkedPage)
                && linkedPage.Host is "longevityworldcup.com" or "www.longevityworldcup.com" ? PushDestination(linkedPage.PathAndQuery)
            : announcement.VisibleOnWebsite ? "/events?event=" + Uri.EscapeDataString(announcement.Id)
            : announcement.Type == EventType.DonationReceived ? "/contribute"
            : announcement.Type != EventType.CustomEvent && EventHelpers.TryExtractSlug(announcement.Text, out var slug)
                ? "/athlete/" + Uri.EscapeDataString(slug.Replace('_', '-'))
                : "/events";
        return FitPayload(JsonSerializer.Serialize(new
        {
            id = announcement.Id, title, body,
            url,
            image = artwork is null ? null : assets.AppendVersion("/" + artwork.AssetPath),
            icon = assets.AppendVersion("/assets/favicon-192x192.png")
        }, PayloadJson));
    }

    private static string PushDestination(string path)
    {
        // The worker accepts the Rejuvenation Olympics page without a query string.
        // Preserve meaningful queries such as the flag standings and event ID.
        var query = path.IndexOf('?');
        return query > 0 && path.AsSpan(0, query).TrimEnd('/').SequenceEqual("/rejuvenation-olympics")
            ? "/rejuvenation-olympics"
            : path;
    }

    // Non-BMP characters can expand to two six-byte escapes each, even with the
    // relaxed encoder. Include the link, assets and JSON overhead in the final limit.
    internal static string FitPayload(string payload, string? expectedId = null)
    {
        static bool Fits(string json) => Encoding.UTF8.GetByteCount(json) <= WebPushTransport.MaxPayloadBytes;
        if (expectedId is null && Fits(payload)) return payload;

        if (JsonNode.Parse(payload, documentOptions: new() { AllowDuplicateProperties = false }) is not JsonObject fields
            || fields["id"]?.GetValueKind() != JsonValueKind.String
            || (expectedId is not null && fields["id"]!.GetValue<string>() != expectedId)
            || fields["title"]?.GetValueKind() != JsonValueKind.String
            || fields["body"]?.GetValueKind() != JsonValueKind.String
            || fields["url"]?.GetValueKind() != JsonValueKind.String)
            throw new JsonException("Invalid website push payload for this event.");

        var url = fields["url"]!.GetValue<string>();
        var destination = PushDestination(url);
        if (destination != url)
        {
            fields["url"] = destination;
            payload = fields.ToJsonString(PayloadJson);
        }
        if (Fits(payload)) return payload;

        var body = fields["body"]!.GetValue<string>();
        string Render(string text)
        {
            fields["body"] = text;
            return fields.ToJsonString(PayloadJson);
        }

        var best = Render("…");
        if (!Fits(best)) throw new JsonException("Website push metadata exceeds its byte budget.");

        var starts = StringInfo.ParseCombiningCharacters(body);
        var low = 1;
        var high = starts.Length - 1;
        while (low <= high)
        {
            var count = (low + high) / 2;
            var candidate = Render(body[..starts[count]] + "…");
            if (Fits(candidate))
            {
                best = candidate;
                low = count + 1;
            }
            else high = count - 1;
        }
        return best;
    }

    private static string Clamp(string text, int limit, int bytes)
    {
        var positions = StringInfo.ParseCombiningCharacters(text);
        if (positions.Length <= limit && Encoding.UTF8.GetByteCount(text) <= bytes) return text;
        var count = Math.Min(limit - 1, positions.Length);
        while (count > 0)
        {
            var end = count < positions.Length ? positions[count] : text.Length;
            if (Encoding.UTF8.GetByteCount(text.AsSpan(0, end)) + 3 <= bytes) return text[..end] + "…";
            count--;
        }
        return "…";
    }
}
