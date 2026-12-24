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
        return PreviewFile(await images.EnsureRenderedImageAsync(article, ct));
    }

    [HttpGet("/og/event.png")]
    [HttpHead("/og/event.png")]
    public async Task<IActionResult> SharedEvent(CancellationToken ct)
    {
        // Check the current public feed even when the requested version is already cached.
        if (Request.Query["event"] is not { Count: 1 } ids || catalog.FindShared(ids.ToString()) is not { } shared)
            return NotFound();
        return PreviewFile(await images.EnsureRenderedImageAsync(shared, ct));
    }

    private IActionResult PreviewFile(string? path)
    {
        if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)) return NotFound();
        Response.Headers.CacheControl = Request.Query["v"] == Path.GetFileNameWithoutExtension(path)
            ? "public, max-age=31536000, immutable"
            : "public, max-age=0, must-revalidate";
        return PhysicalFile(path, "image/png");
    }
}
