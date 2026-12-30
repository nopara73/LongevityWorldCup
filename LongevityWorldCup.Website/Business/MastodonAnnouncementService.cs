using LongevityWorldCup.Website.Jobs;
using System.Text.Json;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

public sealed class MastodonAnnouncementService(
    EventDataService events,
    SocialDeliveryStore deliveries,
    MastodonApiClient api,
    DailyPostMedia dailyMedia,
    AthleteDataService athletes,
    CustomEventImageService images,
    TimeProvider time,
    ILogger<MastodonAnnouncementService> log)
{
    private readonly ShortPostQueue _queue = new(SocialPlatform.Mastodon, events, deliveries, athletes, dailyMedia, time, log);

    public Task DispatchAsync(bool customOnly, CancellationToken ct = default) =>
        api.IsConfigured ? _queue.DispatchAsync(customOnly, PrepareAsync, SendAsync, ct, api.VerifyAccountAsync) : Task.CompletedTask;

    private Task<SocialPostReceipt> SendAsync(string key, string json, CancellationToken ct)
    {
        var request = JsonSerializer.Deserialize<MastodonPostRequest>(json)
            ?? throw new InvalidOperationException("The saved Mastodon request is invalid.");
        return api.PublishAsync(key, request, ct);
    }

    private async Task<PreparedShortPost?> PrepareAsync(ShortPostDraft draft, CancellationToken ct)
    {
        var item = draft.Item;
        var directory = draft.Field.Standings.SocialDirectory;
        string text;
        byte[]? media = null;
        var contentType = "image/png";
        string? alt = null;
        if (item.Type == EventType.CustomEvent)
        {
            var plan = CustomEventSocialComposer.BuildMastodonPlan(item.Id, item.Text, directory.DisplayName, item.VisibleOnWebsite);
            text = plan.PostText;
            if (string.IsNullOrWhiteSpace(text)) return null;
            if (plan.Mode != CustomEventPostMode.Text)
            {
                using var stream = await images.RenderToStreamAsync(item.Text, directory.DisplayName, ct, useLinkedArtwork: plan.Mode == CustomEventPostMode.Artwork)
                    ?? throw new InvalidOperationException("Custom event image rendering is unavailable.");
                media = stream.ToArray();
                alt = plan.Mode == CustomEventPostMode.Artwork ? CustomEventArtwork.ForLinkedPage(item.Text)!.AltText : plan.TitleText + "\n\n" + plan.BodyText;
            }
        }
        else
        {
            text = draft.Post!.Message;
            if (draft.Image is { } image)
            {
                media = image.Bytes;
                contentType = image.ContentType;
                alt = image.Alt;
            }
        }

        var mediaId = media is null ? null : await api.UploadImageAsync(media, contentType, alt ?? "Longevity World Cup announcement", ct);
        return new(JsonSerializer.Serialize(new MastodonPostRequest(text, mediaId)));
    }
}
