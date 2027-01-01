using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Http.Timeouts;
using LongevityWorldCup.Website.Middleware;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LongevityWorldCup.Website.Controllers;

[ApiController]
[EnableRateLimiting(PublicWorkLimits.Images)]
[Route("og/highlight")]
[RequestTimeout(PublicRequestTimeoutPolicies.PublicWork)]
public sealed class HighlightOgController(HighlightCatalog catalog, HighlightOgImageService images) : ControllerBase
{
    [HttpGet("{slug}.png")]
    [HttpHead("{slug}.png")]
    public async Task<IActionResult> Preview(string slug, CancellationToken ct)
    {
        if (catalog.Find(slug) is not { } article) return NotFound();
        return ShareCardResponse.Png(HttpContext, await images.EnsureRenderedImageAsync(article, ct));
    }

    [HttpGet("/og/event.png")]
    [HttpHead("/og/event.png")]
    public async Task<IActionResult> SharedEvent(CancellationToken ct)
    {
        // Check the current public feed even when the requested version is already cached.
        if (Request.Query["event"] is not { Count: 1 } ids || catalog.FindShared(ids.ToString()) is not { } shared)
            return NotFound();
        return ShareCardResponse.Png(HttpContext, await images.EnsureRenderedImageAsync(shared, ct));
    }
}
