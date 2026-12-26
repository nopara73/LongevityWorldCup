using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using LongevityWorldCup.Website.ChatGpt;

namespace LongevityWorldCup.Website.Middleware;

/// <summary>Resolves public documents before rendering, independently of preview-image availability.</summary>
public sealed class PublicRouteMiddleware(RequestDelegate next)
{
    private static readonly HashSet<string> DiscoveryPaths = new(StringComparer.OrdinalIgnoreCase)
    {
        "/robots.txt", "/sitemap.xml", "/llms.txt", "/llms-full.txt",
        "/.well-known/agent-card.json", "/ai/index.md", "/ai/leaderboard.md", "/ai/athlete-names.md",
        McpDiscovery.CatalogPath, McpDiscovery.CardPath, McpDiscovery.ManifestPath, McpDiscovery.WellKnownPath, "/plugin/support"
    };

    public async Task Invoke(HttpContext context, AthleteDataService athletes, HighlightCatalog highlights)
    {
        var path = context.Request.Path.Value ?? "/";
        var trimmedPath = path.TrimEnd('/');
        string? canonicalPath = null;
        var query = context.Request.QueryString;

        if (trimmedPath.Equals("/highlights", StringComparison.OrdinalIgnoreCase))
            canonicalPath = "/events";
        else if (path == "/event-board/event-board.html" && context.Request.Query["event"] is { Count: 1 } ids)
        {
            var id = ids.ToString().Trim();
            if (highlights.SlugFor(id) is { } articleSlug)
            {
                canonicalPath = HighlightArticle.PathFor(articleSlug);
                query = QueryString.Create(context.Request.Query.Where(pair =>
                    !pair.Key.Equals("event", StringComparison.OrdinalIgnoreCase)));
            }
            else if (highlights.FindShared(id) is { } shared)
                context.Items[typeof(SharedHighlight)] = shared;
        }
        else if (path == "/event-board/event-board.html" && !context.Request.Query.ContainsKey("event")
            && context.Request.Query["badges"] is { Count: 1 } groups
            && highlights.FindGroup(groups.ToString().Trim()) is { } group)
            context.Items[typeof(SharedHighlight)] = group;
        else if (context.Request.Path.StartsWithSegments("/athlete", StringComparison.OrdinalIgnoreCase)
            || context.Request.Path.StartsWithSegments("/highlights", StringComparison.OrdinalIgnoreCase)
            || context.Request.Path.StartsWithSegments("/league", StringComparison.OrdinalIgnoreCase)
            || context.Request.Path.StartsWithSegments("/flag", StringComparison.OrdinalIgnoreCase))
        {
            var parts = trimmedPath.Split('/');
            var slug = parts.Length == 3 ? Uri.UnescapeDataString(parts[2]) : string.Empty;
            // An encoded delimiter is part of the path, never a query or a second route segment.
            if (string.IsNullOrWhiteSpace(slug) || slug.IndexOfAny(['/', '\\', '?', '#', '%']) >= 0)
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            var kind = parts[1].ToLowerInvariant();
            switch (kind)
            {
                case "highlights":
                    if (highlights.Find(slug) is { } article)
                    {
                        canonicalPath = article.Path;
                        context.Items[typeof(HighlightArticle)] = article;
                    }
                    break;
                case "athlete":
                    var athleteSlug = AthleteSlug.Normalize(slug);
                    if (athletes.HasPublicProfile(athleteSlug))
                        canonicalPath = "/athlete/" + athleteSlug.Replace('_', '-');
                    break;
                case "flag":
                    if (FlagRouteCatalog.TryResolve(slug, athletes.GetPublicProfileFlags(), out var flag))
                        canonicalPath = flag.Path;
                    break;
                case "league":
                    var leagueSlug = slug.Trim().ToLowerInvariant();
                    if (leagueSlug == "professional")
                    {
                        canonicalPath = "/leaderboard";
                        if (!context.Request.Query.ContainsKey("filters"))
                            query = query.Add("filters", "professional");
                    }
                    else if (leagueSlug == "pheno-improvement")
                        canonicalPath = "/league/improvement";
                    else if (SitemapService.PublicLeaguePaths.Contains("/league/" + leagueSlug))
                        canonicalPath = "/league/" + leagueSlug;
                    else if (LeagueOgImageService.TryNormalizeLeagueSlug(slug, out var normalizedLeague))
                        canonicalPath = normalizedLeague == "ultimate" ? "/leaderboard" : "/league/" + normalizedLeague;
                    break;
            }

            if (canonicalPath is null)
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                if (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
                    NearMissCatalog.Remember(context, kind, athletes, highlights);
                return;
            }
        }
        else if (trimmedPath.Equals("/swagger", StringComparison.OrdinalIgnoreCase)
            || trimmedPath.Equals("/swagger/index.html", StringComparison.OrdinalIgnoreCase))
            canonicalPath = "/swagger/index.html";
        else if (trimmedPath.Equals("/ai/athletes.md", StringComparison.OrdinalIgnoreCase))
            canonicalPath = "/ai/leaderboard.md";
        else if (DiscoveryPaths.Contains(trimmedPath))
            canonicalPath = trimmedPath.ToLowerInvariant();

        if (canonicalPath is not null && RouteCanonicalization.RedirectToCanonical(context, canonicalPath, query))
            return;

        await next(context);
    }
}
