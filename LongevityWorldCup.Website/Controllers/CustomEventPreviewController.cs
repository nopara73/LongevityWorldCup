using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace LongevityWorldCup.Website.Controllers;

[ApiController]
[Route("api/custom-event-preview")]
[RequestTimeout(PublicRequestTimeoutPolicies.PublicWork)]
public sealed class CustomEventPreviewController(
    CustomEventImageService images,
    AthleteDataService athletes,
    CustomEventLinkPreviewService links,
    InstagramAnnouncementImageService instagramImages) : ControllerBase
{
    private readonly CustomEventImageService _images = images;
    private readonly AthleteDataService _athletes = athletes;
    private readonly CustomEventLinkPreviewService _links = links;

    public sealed record ImagePreviewRequest(string? Title, string? Content, string? Platform,
        string? InstagramResultSlug = null, int? InstagramPodiumRank = null);

    [HttpPost("image")]
    public async Task<IActionResult> RenderImagePreview([FromBody] ImagePreviewRequest request, CancellationToken ct)
    {
        var title = request.Title?.Trim() ?? "";
        var content = request.Content?.Trim() ?? "";
        var platform = ParsePlatform(request.Platform);
        if (request.InstagramResultSlug is not null || request.InstagramPodiumRank is not null)
        {
            var target = (request.InstagramResultSlug?.Trim(), request.InstagramPodiumRank);
            if (platform != SocialPlatform.Instagram || title.Length > 0 || content.Length > 0 ||
                target is not ((null, >= 1 and <= 3) or ({ Length: > 0 }, null)))
                return BadRequest("Choose one Instagram result or podium position.");

            var preview = await instagramImages.PreviewAthleteAsync(request.InstagramResultSlug, request.InstagramPodiumRank, ct);
            if (preview is null) return NotFound();
            Response.Headers[HeaderNames.CacheControl] = "no-store,max-age=0";
            return File(preview, "image/png");
        }
        if (string.IsNullOrWhiteSpace(title) && string.IsNullOrWhiteSpace(content))
            return BadRequest("Title or content is required.");

        if (platform == SocialPlatform.Instagram ? !instagramImages.IsConfigured : !_images.IsConfigured)
            return StatusCode(StatusCodes.Status503ServiceUnavailable, "Custom event image rendering is not configured.");

        var rawText = string.IsNullOrWhiteSpace(content)
            ? title
            : $"{title}\n\n{content}";
        var plan = platform switch
        {
            SocialPlatform.Telegram => TelegramAnnouncementService.BuildCustomPlan(
                new EventItem("preview", EventType.CustomEvent, rawText, DateTime.UtcNow, 15, true), slug => ResolveMention(slug, platform)),
            SocialPlatform.X => XCustomEventPost.BuildPlan("preview", rawText, slug => ResolveMention(slug, platform)),
            SocialPlatform.Threads => CustomEventSocialComposer.BuildThreadsPlan("preview", rawText, slug => ResolveMention(slug, platform), includeEventUrl: true),
            _ => CustomEventSocialComposer.BuildPlan("preview", rawText, platform switch
            {
                SocialPlatform.Bluesky => 300,
                SocialPlatform.Facebook => 63206,
                _ => 500
            })
        };
        var stream = platform == SocialPlatform.Instagram
            ? await instagramImages.RenderAsync(InstagramVisual.ForCustom(rawText, slug => ResolveMention(slug, platform)), ct)
            : await _images.RenderToStreamAsync(rawText, slug => ResolveMention(slug, platform), ct, useLinkedArtwork: plan.Mode == CustomEventPostMode.Artwork);
        if (stream is null)
            return StatusCode(StatusCodes.Status500InternalServerError, "Custom event image preview could not be rendered.");

        Response.Headers[HeaderNames.CacheControl] = "no-store,max-age=0";
        return File(stream, "image/png");
    }

    [HttpGet("link")]
    public async Task<IActionResult> GetLinkPreview([FromQuery] string? url, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(url))
            return BadRequest("URL is required.");

        var preview = await _links.FetchAsync(url, ct);
        if (preview is null)
            return StatusCode(StatusCodes.Status502BadGateway, "Link preview metadata could not be loaded.");

        Response.Headers[HeaderNames.CacheControl] = "private,max-age=3600";
        return Ok(preview);
    }

    private static SocialPlatform ParsePlatform(string? value)
    {
        return value?.Trim().ToLowerInvariant() switch
        {
            "threads" => SocialPlatform.Threads,
            "facebook" => SocialPlatform.Facebook,
            "mastodon" => SocialPlatform.Mastodon,
            "nostr" => SocialPlatform.Nostr,
            "bluesky" => SocialPlatform.Bluesky,
            "instagram" => SocialPlatform.Instagram,
            "telegram" => SocialPlatform.Telegram,
            _ => SocialPlatform.X
        };
    }

    private string ResolveMention(string slug, SocialPlatform platform)
    {
        var normalized = slug?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(normalized))
            return "";

        var athlete = _athletes.GetAthleteSnapshot(normalized);
        if (athlete is not null)
        {
            var name = FirstNonEmpty(GetString(athlete, "DisplayName"), GetString(athlete, "Name"));
            if (platform is SocialPlatform.X or SocialPlatform.Threads)
            {
                var mention = SocialContactParser.TryBuildMention(GetString(athlete, "MediaContact"), platform);
                if (!string.IsNullOrWhiteSpace(mention))
                    return mention;
            }

            if (!string.IsNullOrWhiteSpace(name))
                return name;
        }

        return HumanizeSlug(normalized);
    }

    private static string? GetString(JsonObject obj, string key)
    {
        return obj.TryGetPropertyValue(key, out var node) && node is JsonValue value && value.TryGetValue<string>(out var text)
            ? text
            : null;
    }

    private static string? FirstNonEmpty(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
                return value;
        }

        return null;
    }

    private static string HumanizeSlug(string value)
    {
        var spaced = value.Replace('_', ' ').Replace('-', ' ').Trim();
        return string.IsNullOrWhiteSpace(spaced)
            ? value
            : System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(spaced);
    }
}
