using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Http.Timeouts;
using LongevityWorldCup.Website.Middleware;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LongevityWorldCup.Website.Controllers;

[ApiController]
[EnableRateLimiting(PublicWorkLimits.Images)]
[Route("og/badges")]
[RequestTimeout(PublicRequestTimeoutPolicies.PublicWork)]
public sealed class BadgeBurstOgController(HighlightCatalog highlights, BadgeBurstOgImageService images) : ControllerBase
{
    // Timeline rows need the same current image URL as the public group page.
    [HttpGet("{id}/preview")]
    public IActionResult GetSharePreview(string id)
    {
        Response.Headers.CacheControl = "no-store";
        if (highlights.FindGroup(id) is not { } group || images.BuildVersionedImageUrl("", group) is not { } imageUrl)
            return NotFound();

        return Ok(new { imageUrl });
    }

    [HttpGet("{id}.png")]
    [HttpHead("{id}.png")]
    public async Task<IActionResult> Preview(string id, CancellationToken ct)
    {
        if (highlights.FindGroup(id) is not { } group || images.Plan(group) is not { } card) return NotFound();
        var path = await images.EnsureRenderedImageAsync(card, ct);
        return ShareCardResponse.Png(HttpContext, path, card.Version);
    }
}
