using LongevityWorldCup.Website.Jobs;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

public sealed class NostrAnnouncementService(
    EventDataService events,
    SocialDeliveryStore deliveries,
    NostrRelayClient relays,
    DailyPostMedia media,
    AthleteDataService athletes,
    CustomEventImageService images,
    TimeProvider time,
    ILogger<NostrAnnouncementService> log)
{
    private readonly ShortPostQueue _queue = new(SocialPlatform.Nostr, events, deliveries, athletes, media, time, log);

    public Task DispatchAsync(bool customOnly, CancellationToken ct = default) =>
        relays.IsConfigured ? _queue.DispatchAsync(customOnly, PrepareAsync, SendAsync, ct) : Task.CompletedTask;

    private Task<SocialPostReceipt> SendAsync(string key, string json, CancellationToken ct)
    {
        // Reuse the exact signed event on retry, including its timestamp.
        var saved = JsonSerializer.Deserialize<NostrEvent>(json) ?? throw new NostrRelayException("NostrInvalidPreparedEvent");
        return relays.PublishAsync(saved, ct);
    }

    private async Task<PreparedShortPost?> PrepareAsync(ShortPostDraft draft, CancellationToken ct)
    {
        var item = draft.Item;
        var directory = draft.Field.Standings.SocialDirectory;
        relays.VerifyAccount();
        string text;
        string? imageUrl = null;
        string? alt = null;
        var tags = new List<string[]> { new[] { "t", "longevity" }, new[] { "t", "geroscience" } };
        if (item.Type == EventType.CustomEvent)
        {
            var plan = CustomEventSocialComposer.BuildPlan(item.Id, item.Text, NostrProtocol.MaxCharacters, directory.DisplayName,
                includeEventUrl: item.VisibleOnWebsite);
            var artwork = CustomEventArtwork.ForLinkedPage(item.Text);
            text = artwork?.Credit?.ApplyNostrMention(plan.PostText, tags) ?? plan.PostText;
            if (string.IsNullOrWhiteSpace(text)) return null;
            if (plan.Mode != CustomEventPostMode.Text)
            {
                alt = artwork?.AltText ?? plan.TitleText + "\n\n" + plan.BodyText;
                // A public image already referenced by a signed note must not change when
                // another platform renders the same Event using different mention handles.
                var imageKey = "nostr-" + item.Id + "-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(alt)))[..16];
                var image = await images.RenderAsync(imageKey, item.Text, directory.DisplayName, ct, useLinkedArtwork: plan.Mode == CustomEventPostMode.Artwork)
                    ?? throw new InvalidOperationException("NostrImageUnavailable");
                imageUrl = image.PublicUrl;
            }
        }
        else
        {
            text = draft.Post!.Message;
            if (draft.Image is { } image)
            {
                imageUrl = await media.PublishAsync(image, ct);
                alt = image.Alt;
            }
        }
        if (text.Length > NostrProtocol.MaxCharacters) throw new NostrRelayException("NostrContentTooLong");
        if (imageUrl is not null)
        {
            text += "\n\n" + imageUrl;
            tags.Add(["imeta", "url " + imageUrl, "alt " + alt]);
        }
        return new(JsonSerializer.Serialize(relays.Prepare(text, time.GetUtcNow(), tags: tags.ToArray())));
    }
}
