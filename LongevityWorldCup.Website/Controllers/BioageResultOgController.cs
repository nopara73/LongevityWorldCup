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

        var artwork = cards.ArtworkVersion();
        var path = await cards.EnsureRenderedImageAsync(card, artwork, ct);
        return ShareCardResponse.Png(HttpContext, path, artworkVersion: artwork);
    }
}
