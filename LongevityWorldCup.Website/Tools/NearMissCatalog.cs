using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using LongevityWorldCup.Website.Business;

namespace LongevityWorldCup.Website.Tools;

/// <summary>
/// When an athlete, flag, league or highlight address names nothing, the 404 lists the real
/// ones of that kind. The browser matches the address against them with the site's
/// typo-forgiving name search; nothing from the address is echoed into the response.
/// </summary>
internal static class NearMissCatalog
{
    private sealed record Item(string N, string P, string? D = null, string? I = null, string? K = null);

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    // A typo is never a cache key. Both lists live only as long as the
    // directory that supplied their public names, portraits and routes.
    private static readonly ConditionalWeakTable<PublicProfileDirectory, string> AthleteLists = new();
    private static readonly ConditionalWeakTable<PublicProfileDirectory, string> FlagLists = new();

    internal static void Remember(HttpContext context, string kind, AthleteDataService athletes, HighlightCatalog highlights)
    {
        var script = kind switch
        {
            "athlete" => AthleteLists.GetValue(athletes.GetPublicProfileDirectory(), static directory =>
                BuildScript("athlete", directory.Links.Select(profile => new Item(
                    profile.Name, "/athlete/" + profile.Slug.Replace('_', '-'),
                    profile.DisplayName == profile.Name ? null : profile.DisplayName, profile.Portrait)))),
            "flag" => FlagLists.GetValue(athletes.GetPublicProfileDirectory(), static directory =>
                BuildScript("flag", directory.Flags.Values.Select(flag => new Item(flag.Name, flag.Path)))),
            "league" => BuildScript(kind, LeaderboardViewCatalog.Views.Select(view => new Item(view.Name, view.HtmlPath, K: view.Slug))),
            "highlights" => BuildScript(kind, highlights.PublicTitles(athletes.GetEventFeedAthleteNames())
                .Select(article => new Item(article.Title, HighlightArticle.PathFor(article.Slug),
                    article.Slug.Replace('-', ' '), $"/og/highlight/{article.Slug}.png"))),
            _ => string.Empty
        };
        if (script.Length > 0) context.Items[typeof(NearMissCatalog)] = script;
    }

    private static string BuildScript(string kind, IEnumerable<Item> items)
    {
        var links = items.ToArray();
        if (links.Length == 0) return string.Empty;
        // The default encoder escapes <, > and &, so the list cannot close its script element.
        var json = JsonSerializer.Serialize(new { Kind = kind, Items = links }, Options);
        return $"<script type=\"application/json\" id=\"notFoundNearMisses\">{json}</script>";
    }

    internal static string Script(HttpContext context) =>
        context.Items[typeof(NearMissCatalog)] as string ?? string.Empty;
}
