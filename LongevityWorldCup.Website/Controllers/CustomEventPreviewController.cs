using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Http.Timeouts;
using LongevityWorldCup.Website.Middleware;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Net.Http.Headers;

namespace LongevityWorldCup.Website.Controllers;

[ApiController]
[Authorize(Roles = InternalToolsController.Role)]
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
    [RequestSizeLimit(64 * 1024)]
    [EnableRateLimiting(PublicWorkLimits.Images)]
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
        var directory = _athletes.GetSocialDirectory();
        Func<string, string> resolveName = platform switch
        {
            SocialPlatform.X => directory.NameForX,
            SocialPlatform.Threads => directory.NameForThreads,
            _ => directory.DisplayName
        };
        var stream = platform == SocialPlatform.Instagram
            ? await instagramImages.RenderAsync(InstagramVisual.ForCustom(rawText, resolveName), ct)
            : await _images.RenderToStreamAsync(rawText, resolveName, ct, useLinkedArtwork:
                PreviewPlan(platform, rawText, resolveName).Mode == CustomEventPostMode.Artwork);
        if (stream is null)
            return StatusCode(StatusCodes.Status500InternalServerError, "Custom event image preview could not be rendered.");

        Response.Headers[HeaderNames.CacheControl] = "no-store,max-age=0";
        return File(stream, "image/png");
    }

    [HttpGet("link")]
    [EnableRateLimiting(PublicWorkLimits.Links)]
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

    private static CustomEventSocialPlan PreviewPlan(SocialPlatform platform, string rawText, Func<string, string> resolveName) =>
        platform switch
        {
            SocialPlatform.Telegram => TelegramAnnouncementService.BuildCustomPlan(
                new EventItem("preview", EventType.CustomEvent, rawText, DateTime.UtcNow, 15, true), resolveName),
            SocialPlatform.X => XCustomEventPost.BuildPlan("preview", rawText, resolveName),
            SocialPlatform.Threads => CustomEventSocialComposer.BuildThreadsPlan("preview", rawText, resolveName, includeEventUrl: true),
            SocialPlatform.Bluesky => CustomEventSocialComposer.BuildBlueskyPlan("preview", rawText, resolveName, includeEventUrl: true),
            SocialPlatform.Mastodon => CustomEventSocialComposer.BuildMastodonPlan("preview", rawText, resolveName, includeEventUrl: true),
            SocialPlatform.Nostr => CustomEventSocialComposer.BuildPlan("preview", rawText, NostrProtocol.MaxCharacters, resolveName),
            SocialPlatform.Facebook => CustomEventSocialComposer.BuildPlan("preview", rawText, FacebookApiClient.MaxTextLength, resolveName),
            _ => throw new ArgumentOutOfRangeException(nameof(platform))
        };
}
