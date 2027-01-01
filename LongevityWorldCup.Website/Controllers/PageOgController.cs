using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Http.Timeouts;
using LongevityWorldCup.Website.Middleware;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LongevityWorldCup.Website.Controllers;

[ApiController]
[EnableRateLimiting(PublicWorkLimits.Images)]
[Route("og/page")]
[RequestTimeout(PublicRequestTimeoutPolicies.PublicWork)]
public sealed class PageOgController(PageOgImageService pageOgImages) : ControllerBase
{
    private readonly PageOgImageService _pageOgImages = pageOgImages;

    [HttpGet("{slug}.png")]
    [HttpHead("{slug}.png")]
    public async Task<IActionResult> GetPageOgImage(string slug, CancellationToken ct)
    {
        if (!_pageOgImages.IsConfigured)
            return NotFound();

        if (!_pageOgImages.TryGetCurrentPayload(slug, out var payload))
            return NotFound();
        var path = await _pageOgImages.EnsureRenderedImageAsync(payload, ct);
        return ShareCardResponse.Png(HttpContext, path, payload.Signature);
    }
}
