using System.Text.Json;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

public sealed class InstagramAnnouncementService(
    EventDataService events,
    SocialDeliveryStore deliveries,
    InstagramApiClient api,
    InstagramPublisher publisher,
    AthleteDataService athletes,
    InstagramImageService images,
    AthleteCountMilestoneMemeService milestoneMemes,
    TimeProvider time,
    ILogger<InstagramAnnouncementService> log)
{
    private readonly SemaphoreSlim _dispatchGate = new(1, 1);

    public async Task DispatchAsync(bool customOnly, CancellationToken ct = default)
    {
        if (!api.IsConfigured || !await _dispatchGate.WaitAsync(0, ct)) return;
        try
        {
            await api.EnsureAccessTokenFreshAsync(ct);
            var now = time.GetUtcNow();
            var (candidates, spotlights) = athletes.ReadPublishedEvents(() => Candidates(customOnly, now));
            if (candidates.Count == 0) return;

            var directory = athletes.GetSocialDirectory();

            // Preserve the queue's existing order for retries and announcements.
            // New result cards follow those, with a taggable athlete preferred.
            var ordered = candidates.OrderBy(p => spotlights.ContainsKey(p.Event.Id))
                .ThenByDescending(p => spotlights.TryGetValue(p.Event.Id, out var result) &&
                    directory.CanMentionOnInstagram(result.Slug));
            foreach (var pending in ordered)
            {
                ct.ThrowIfCancellationRequested();
                var item = pending.Event;
                spotlights.TryGetValue(item.Id, out var spotlight);
                // Recheck even prepared containers until media_publish starts. Once attempted,
                // keep the original request available for receipt recovery.
                if (pending.FirstAttemptAtUtc is null)
                {
                    var skip = pending.HiddenForMissingAthlete ? "MissingAthlete" :
                        SocialEventSkipPolicy.InstagramSkipReason(item, pending.Headline, now, spotlight)?.ToString();
                    if (skip is not null)
                    {
                        deliveries.SkipUnattempted(SocialDeliveryStore.Instagram, item.Id, skip, now);
                        continue;
                    }
                }
                if (spotlight is not null && deliveries.InstagramSpotlightOnCooldown(item.Id, spotlight.Slug, now)) continue;
                var subject = spotlight?.Slug ?? pending.Headline.Subject;
                if (pending.RecordJson is null && subject is not null &&
                    deliveries.IsSubjectOnCooldown(SocialDeliveryStore.Instagram, subject, now)) continue;

                var claimed = false;
                try
                {
                    var json = pending.RecordJson;
                    if (json is null)
                    {
                        var request = await BuildRequestAsync(item, directory.DisplayName, directory.NameForInstagram, ct, spotlight);
                        if (request is null)
                        {
                            deliveries.Skip(SocialDeliveryStore.Instagram, item.Id, SocialEventSkipReason.EmptyMessage.ToString(), now);
                            continue;
                        }
                        var key = spotlight is null ? null : SocialDeliveryStore.InstagramResultKeyPrefix + item.Id;
                        (_, json) = deliveries.Prepare(SocialDeliveryStore.Instagram, item.Id, JsonSerializer.Serialize(request),
                            subject, time.GetUtcNow(), key);
                    }
                    var prepared = JsonSerializer.Deserialize<InstagramPostRequest>(json)
                        ?? throw new InvalidOperationException("The saved Instagram request is invalid.");
                    // An attempted publish can only recover its receipt or enter review.
                    // Keep that recovery path available even after ownership changes.
                    if (pending.FirstAttemptAtUtc is null && deliveries.SuppressIfSuperseded(
                            SocialDeliveryStore.Instagram, item.Id, athletes.SupersededAnnouncementReason(item.Type, item.Text), time.GetUtcNow())) continue;
                    var receipt = await publisher.PublishAsync(pending, prepared, ct, () => claimed = true);
                    deliveries.Complete(SocialDeliveryStore.Instagram, item.Id, receipt, time.GetUtcNow());
                    log.LogInformation("Instagram delivered event {EventId}: {PostUrl}", item.Id, receipt.Url);
                    return;
                }
                catch (InstagramApiException ex) when (ex.Code == "DeliverySuppressed")
                {
                    continue;
                }
                catch (InstagramApiException ex) when (ex.Code == "UnconfirmedPublish" &&
                    now - pending.FirstAttemptAtUtc < TimeSpan.FromMinutes(1))
                {
                    // Give the worker holding the claim a poll interval to record its response.
                    continue;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    var error = ex as InstagramApiException;
                    var code = error?.Code ?? ex.GetType().Name;
                    // A stale preparation result cannot release another worker's claim or replace its backoff.
                    var preparing = !claimed && pending.FirstAttemptAtUtc is null;
                    if (error?.OutcomeUnknown == true)
                    {
                        deliveries.RequireReview(SocialDeliveryStore.Instagram, item.Id, time.GetUtcNow(), onlyIfUnattempted: preparing);
                        log.LogWarning("Instagram event {EventId} needs review after {ErrorCode}", item.Id, code);
                    }
                    else
                    {
                        var delay = code == "ContainerProcessing" ? TimeSpan.FromMinutes(1)
                            : TimeSpan.FromMinutes(Math.Min(10, Math.Pow(2, Math.Min(pending.Attempts + 1, 4))));
                        deliveries.Fail(SocialDeliveryStore.Instagram, item.Id, code, delay,
                            clearFirstAttempt: claimed && error is not null && !publisher.HasMediaId(item.Id), time.GetUtcNow(),
                            onlyIfUnattempted: preparing);
                        log.LogWarning("Instagram event {EventId} remains pending after {ErrorCode}; retry {Attempt}", item.Id, code, pending.Attempts + 1);
                    }
                    return;
                }
            }
        }
        finally { _dispatchGate.Release(); }
    }

    private (IReadOnlyList<PendingSocialDelivery>, Dictionary<string, InstagramSpotlight>) Candidates(
        bool customOnly, DateTimeOffset now)
    {
        var pending = deliveries.GetPending(SocialDeliveryStore.Instagram, customOnly, now);
        var possible = pending.Where(p => p.FirstAttemptAtUtc is null &&
                InstagramSpotlight.IsCandidate(p.Event.Type, p.Event.Text) &&
                p.Event.OccurredAtUtc >= now.UtcDateTime.AddDays(-7))
            .Select(p => p.Event).ToArray();
        if (possible.Length == 0) return (pending, []);

        // Previous ranks matter even when the original event was never posted.
        var history = events.GetEvents(EventType.NewRank)
            .Concat(events.GetEvents(EventType.SeasonFinalResult))
            .Concat(events.GetEvents(EventType.TestResultAccepted, fromUtc: now.UtcDateTime.AddDays(-7))).ToArray();
        var board = athletes.GetPublicLeaderboard(now.UtcDateTime);
        return (pending, InstagramSpotlight.Select(possible, history, board, now));
    }

    internal async Task<InstagramPostRequest?> BuildRequestAsync(EventItem item, Func<string, string> resolveName,
        Func<string, string> resolveMention, CancellationToken ct, InstagramSpotlight? spotlight = null)
    {
        string caption;
        InstagramVisual visual;
        string alt;
        string? artworkPath = null;
        if (spotlight is not null)
        {
            caption = InstagramPost.Truncate(spotlight.Caption(resolveMention(spotlight.Slug)), InstagramPost.MaxCaptionLength);
            alt = spotlight.AltText();
            visual = new(spotlight.Card.Featured.Name, "", null, null, null, [spotlight.Slug], IndividualResult: spotlight.Card);
        }
        else if (item.Type == EventType.CustomEvent)
        {
            var plan = InstagramPost.BuildPlan(item.Id, item.Text, resolveMention, item.VisibleOnWebsite);
            caption = plan.PostText;
            visual = InstagramVisual.ForCustom(item.Text, resolveName);
            var readable = InstagramPost.BuildPlan(item.Id, item.Text, resolveName, item.VisibleOnWebsite);
            alt = readable.TitleText + "\n\n" + readable.BodyText;
        }
        else
        {
            var text = InstagramPost.HighlightText(item, resolveMention);
            if (string.IsNullOrWhiteSpace(text)) return null;
            caption = InstagramPost.Truncate(text, InstagramPost.MaxCaptionLength);
            alt = InstagramPost.HighlightText(item, resolveName);
            visual = InstagramVisual.ForEvent(item.Type, item.Text, alt, resolveName);
            if (item.Type == EventType.AthleteCountMilestone && EventHelpers.TryExtractAthleteCount(item.Text, out var count)
                && milestoneMemes.TryGetMeme(count, out var meme))
                artworkPath = meme.FullPath;
        }
        if (string.IsNullOrWhiteSpace(caption)) return null;
        var imageUrl = await images.RenderAsync(visual, artworkPath, ct);
        return new(caption, imageUrl, InstagramPost.Truncate(alt, InstagramPost.MaxAltTextLength));
    }
}
