using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace LongevityWorldCup.Website.Controllers;

internal static class ShareCardResponse
{
    // Call only after resolving the current public card. An old validator must
    // never bypass a withdrawn event or an updated roster.
    internal static IActionResult Png(HttpContext context, string? path, string? version = null, string? artworkVersion = null)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return new NotFoundResult();

        version ??= Path.GetFileNameWithoutExtension(path);
        // Calculator links share an artwork revision. Their validators must
        // still distinguish the values rendered in each individual card.
        context.Response.Headers.CacheControl = context.Request.Query["v"] == (artworkVersion ?? version)
            ? "public, max-age=31536000, immutable"
            : "public, max-age=0, must-revalidate";
        return new PhysicalFileResult(path, "image/png")
        {
            EntityTag = new EntityTagHeaderValue($"\"card-{version}\"", isWeak: true)
        };
    }
}
