using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;

namespace LongevityWorldCup.Website.Controllers;

[ApiController]
[Route("og/league")]
[RequestTimeout(PublicRequestTimeoutPolicies.PublicWork)]
public sealed class LeagueOgController(LeagueOgImageService leagueOgImages, AssetVersionProvider assets) : ControllerBase
{
    private readonly LeagueOgImageService _leagueOgImages = leagueOgImages;

    [HttpGet("{slug}.png")]
    public async Task<IActionResult> GetLeagueOgImage(string slug, CancellationToken ct)
    {
        if (!_leagueOgImages.IsConfigured)
            return NotFound();

        if (!_leagueOgImages.TryGetCurrentPayload(slug, out var payload))
            return NotFound();

        return await RenderAsync(payload, ct);
    }

    private bool TryResolve(out LeagueOgImageService.LeagueOgPayload? payload)
    {
        payload = null;
        var path = Request.Query["path"].FirstOrDefault() ?? "/leaderboard";
        return _leagueOgImages.IsConfigured && _leagueOgImages.TryResolveLeaderboard(path, Request.Query, out payload);
    }

    private string DefaultImage => assets.AppendVersion("/assets/og-image.png");

    [HttpGet("/og/leaderboard/preview")]
    public IActionResult GetSharePreview()
    {
        Response.Headers.CacheControl = "no-store";
        if (!TryResolve(out var payload)) return NotFound();
        return Ok(new { imageUrl = payload is null ? DefaultImage : _leagueOgImages.BuildVersionedImageUrl("", payload) });
    }

    [HttpGet("/og/leaderboard.png")]
    public async Task<IActionResult> GetLeaderboardOgImage(CancellationToken ct)
    {
        if (!TryResolve(out var payload)) return NotFound();
        return payload is null ? Redirect(DefaultImage) : await RenderAsync(payload, ct);
    }

    private async Task<IActionResult> RenderAsync(LeagueOgImageService.LeagueOgPayload payload, CancellationToken ct)
    {

        var path = await _leagueOgImages.EnsureRenderedImageAsync(payload, ct);
        if (string.IsNullOrWhiteSpace(path) || !System.IO.File.Exists(path))
            return NotFound();

        Response.Headers.CacheControl = Request.Query["v"] == payload.Signature
            ? "public, max-age=31536000, immutable"
            : "public, max-age=0, must-revalidate";
        return PhysicalFile(path, "image/png");
    }
}
