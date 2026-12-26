using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LongevityWorldCup.Website.Controllers;

[ApiController]
[Route("og/result")]
[RequestTimeout(PublicRequestTimeoutPolicies.PublicWork)]
[EnableRateLimiting(BioageResultOgImageService.RateLimitPolicy)]
public sealed class BioageResultOgController(BioageResultOgImageService cards) : ControllerBase
{
    [HttpGet("{slug}.png")]
    [HttpHead("{slug}.png")]
    public async Task<IActionResult> Get(string slug, CancellationToken ct)
    {
        if (!cards.IsConfigured || !BioageResultCard.TryRead("/" + slug.ToLowerInvariant(), Request.Query, out var card))
            return NotFound();

        var path = await cards.EnsureRenderedImageAsync(card, ct);
        if (string.IsNullOrWhiteSpace(path) || !System.IO.File.Exists(path))
            return NotFound();

        Response.Headers.CacheControl = Request.Query["v"] == cards.ArtworkVersion()
            ? "public, max-age=31536000, immutable"
            : "public, max-age=0, must-revalidate";
        return PhysicalFile(path, "image/png");
    }
}
