using Microsoft.AspNetCore.WebUtilities;

namespace LongevityWorldCup.Website.Business;

// Bluesky expects an uploaded thumbnail in the external embed. Only use images
// rendered by the site, never fetch an arbitrary URL from third-party metadata.
public sealed class BlueskyLinkCard(IWebHostEnvironment env, AthleteOgImageService athletes,
    LeagueOgImageService leagues, PageOgImageService pages)
{
    internal sealed record Card(string Title, string Description, string? File);

    internal async Task<Card?> RenderAsync(string link, PublicLeaderboardSnapshot field, CancellationToken ct)
    {
        var uri = new Uri(link);
        if (uri.Host is not ("longevityworldcup.com" or "www.longevityworldcup.com")) return null;
        var path = uri.AbsolutePath;
        var query = QueryHelpers.ParseQuery(uri.Query);
        if (path.StartsWith("/athlete/", StringComparison.Ordinal) &&
            athletes.TryGetCurrentPayload(field, path.Split('/')[^1], query.GetValueOrDefault("ctx").ToString(), out var athlete))
            return new($"{athlete.Name} · {athlete.LeagueName}", athlete.Description, await athletes.EnsureRenderedImageAsync(athlete, ct));
        if ((path.StartsWith("/league/", StringComparison.Ordinal) || path == "/leaderboard") &&
            leagues.TryGetLeaderboardPayload(field, path, new QueryCollection(query), out var league))
            return new(league.PreviewTitle, league.Subtitle, await leagues.EnsureRenderedImageAsync(league, ct));
        if (path == "/contribute")
            return new("Contribute | Longevity World Cup", "", Path.Combine(env.WebRootPath, "assets", "contribute-preview.png"));
        if (pages.TryGetCurrentPayload(path.TrimStart('/'), out var page))
            return new(page.Title, page.Description, await pages.EnsureRenderedImageAsync(page, ct));
        return null;
    }
}
