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

    internal static void Remember(HttpContext context, string kind, AthleteDataService athletes, HighlightCatalog highlights)
    {
        IEnumerable<Item>? items = kind switch
        {
            "athlete" => athletes.GetPublicProfileLinks().Select(profile => new Item(
                profile.Name, "/athlete/" + profile.Slug.Replace('_', '-'),
                profile.DisplayName == profile.Name ? null : profile.DisplayName, profile.Portrait)),
            "flag" => FlagRouteCatalog.BuildRoutes(athletes.GetPublicProfileFlags()).Select(flag => new Item(flag.Name, flag.Path)),
            "league" => LeaderboardViewCatalog.Views.Select(view => new Item(view.Name, view.HtmlPath, K: view.Slug)),
            "highlights" => highlights.PublicTitles(athletes.GetEventFeedAthleteNames())
                .Select(article => new Item(article.Title, HighlightArticle.PathFor(article.Slug),
                    article.Slug.Replace('-', ' '), $"/og/highlight/{article.Slug}.png")),
            _ => null
        };
        if (items?.ToArray() is not { Length: > 0 } links) return;
        // The default encoder escapes <, > and &, so the list cannot close its script element.
        context.Items[typeof(NearMissCatalog)] = JsonSerializer.Serialize(new { Kind = kind, Items = links }, Options);
    }

    internal static string Script(HttpContext context) =>
        context.Items[typeof(NearMissCatalog)] is string json
            ? $"<script type=\"application/json\" id=\"notFoundNearMisses\">{json}</script>"
            : string.Empty;
}
