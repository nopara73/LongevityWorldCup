using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;

namespace LongevityWorldCup.Website.Controllers;

[ApiController]
[Route("og/badges")]
[RequestTimeout(PublicRequestTimeoutPolicies.PublicWork)]
public sealed class BadgeBurstOgController(BadgeBurstOgImageService images) : ControllerBase
{
    [HttpGet("{id}.png")]
    [HttpHead("{id}.png")]
    public async Task<IActionResult> Preview(string id, CancellationToken ct)
    {
        if (images.Find(id) is not { } burst || images.Plan(burst) is not { } card) return NotFound();
        var path = await images.EnsureRenderedImageAsync(card, ct);
        if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return NotFound();
        Response.Headers.CacheControl = Request.Query["v"] == card.Version
            ? "public, max-age=31536000, immutable"
            : "public, max-age=0, must-revalidate";
        return PhysicalFile(path, "image/png");
    }
}
