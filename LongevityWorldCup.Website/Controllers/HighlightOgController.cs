using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;

namespace LongevityWorldCup.Website.Controllers;

[ApiController]
[Route("og/highlight")]
[RequestTimeout(PublicRequestTimeoutPolicies.PublicWork)]
public sealed class HighlightOgController(HighlightCatalog catalog, HighlightOgImageService images) : ControllerBase
{
    [HttpGet("{slug}.png")]
    [HttpHead("{slug}.png")]
    public async Task<IActionResult> Preview(string slug, CancellationToken ct)
    {
        if (catalog.Find(slug) is not { } article) return NotFound();
        var path = await images.EnsureRenderedImageAsync(article, ct);
        if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return NotFound();
        Response.Headers.CacheControl = Request.Query["v"] == Path.GetFileNameWithoutExtension(path)
            ? "public, max-age=31536000, immutable"
            : "public, max-age=0, must-revalidate";
        return PhysicalFile(path, "image/png");
    }
}
