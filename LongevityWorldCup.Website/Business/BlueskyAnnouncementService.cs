using LongevityWorldCup.Website.Jobs;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Tools;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;

namespace LongevityWorldCup.Website.Business;

public sealed class BlueskyAnnouncementService(
    EventDataService events,
    SocialDeliveryStore deliveries,
    BlueskyApiClient api,
    DailyPostMedia dailyMedia,
    AthleteDataService athletes,
    CustomEventImageService images,
    CustomEventLinkPreviewService links,
    BlueskyLinkCard cards,
    TimeProvider time,
    ILogger<BlueskyAnnouncementService> log)
{
    private readonly ShortPostQueue _queue = new(SocialPlatform.Bluesky, events, deliveries, athletes, dailyMedia, time, log);

    public Task DispatchAsync(bool customOnly, CancellationToken ct = default) =>
        api.IsConfigured ? _queue.DispatchAsync(customOnly, PrepareAsync, SendAsync, ct) : Task.CompletedTask;

    private async Task<SocialPostReceipt> SendAsync(string key, string json, CancellationToken ct)
    {
        var receipt = await api.SendRecordAsync(key, JsonNode.Parse(json)!.AsObject(), ct);
        return new(receipt.Cid, receipt.Uri);
    }

    private async Task<PreparedShortPost?> PrepareAsync(ShortPostDraft draft, CancellationToken ct)
    {
        var e = draft.Item;
        var directory = draft.Field.Standings.SocialDirectory;
        var now = draft.Now;
        JsonObject record;
        byte[]? media = null;
        var contentType = "image/png";
        string? alt = null;
        if (e.Type == EventType.CustomEvent)
        {
            var plan = CustomEventSocialComposer.BuildBlueskyPlan(e.Id, e.Text, directory.DisplayName, e.VisibleOnWebsite);
            if (string.IsNullOrWhiteSpace(plan.PostText)) return null;
            record = BlueskyPost.CreateRecord(plan.PostText, now);
            if (plan.Mode != CustomEventPostMode.Text)
            {
                using var stream = await images.RenderToStreamAsync(e.Text, directory.DisplayName, ct, useLinkedArtwork: plan.Mode == CustomEventPostMode.Artwork)
                    ?? throw new InvalidOperationException("Custom event image rendering is unavailable.");
                media = stream.ToArray();
                alt = plan.Mode == CustomEventPostMode.Artwork ? CustomEventArtwork.ForLinkedPage(e.Text)!.AltText : plan.TitleText + "\n\n" + plan.BodyText;
            }
        }
        else
        {
            var text = draft.Post!.Message;
            if (draft.Image is { } image)
            {
                media = image.Bytes;
                contentType = image.ContentType;
                alt = image.Alt;
            }
            record = BlueskyPost.CreateDailyRecord(text, now);
        }

        if (media is not null)
        {
            if (media.Length > 2_000_000)
            {
                using var image = ImageInput.Load(media);
                using var jpeg = new MemoryStream();
                await image.SaveAsJpegAsync(jpeg, new JpegEncoder { Quality = 80 }, ct);
                media = jpeg.ToArray();
                contentType = "image/jpeg";
            }
            var blob = await api.UploadImageAsync(media, contentType, ct);
            var dimensions = Image.Identify(media);
            record["embed"] = new JsonObject
            {
                ["$type"] = "app.bsky.embed.images",
                ["images"] = new JsonArray(new JsonObject
                {
                    ["image"] = blob, ["alt"] = alt ?? "Longevity World Cup announcement",
                    ["aspectRatio"] = new JsonObject { ["width"] = dimensions.Width, ["height"] = dimensions.Height }
                })
            };
        }
        else if (record["facets"] is JsonArray facets && facets.LastOrDefault()?["features"]?[0]?["uri"]?.GetValue<string>() is { } link)
        {
            var local = draft.Post is null ? null : await cards.RenderAsync(link, draft.Field, ct);
            var preview = local is null ? await links.FetchAsync(link, ct) : null;
            var external = new JsonObject
            {
                ["uri"] = link,
                ["title"] = local?.Title ?? preview?.Title ?? new Uri(link).Host,
                ["description"] = local?.Description ?? preview?.Description ?? ""
            };
            if (local?.File is { } file && File.Exists(file))
            {
                using var image = ImageInput.Load(await File.ReadAllBytesAsync(file, ct));
                using var jpeg = new MemoryStream();
                await image.SaveAsJpegAsync(jpeg, new JpegEncoder { Quality = 85 }, ct);
                external["thumb"] = await api.UploadImageAsync(jpeg.ToArray(), "image/jpeg", ct);
            }
            record["embed"] = new JsonObject { ["$type"] = "app.bsky.embed.external", ["external"] = external };
        }
        return new(record.ToJsonString(), BlueskyPost.NewRecordKey(now));
    }
}
