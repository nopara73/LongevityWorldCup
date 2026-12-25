using System.Text.Json;
using System.Text.Json.Nodes;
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
            "athlete" => Athletes(athletes),
            "flag" => FlagRouteCatalog.BuildRoutes(athletes.GetPublicProfileFlags()).Select(flag => new Item(flag.Name, flag.Path)),
            "league" => LeaderboardViewCatalog.Views.Select(view => new Item(view.Name, view.HtmlPath, K: view.Slug)),
            "highlights" => highlights.All()
                .OrderByDescending(article => article.OccurredAtUtc)
                .Select(article => new Item(article.Title, article.Path, article.Slug.Replace('-', ' '), $"/og/highlight/{article.Slug}.png")),
            _ => null
        };
        if (items is null) return;
        // The default encoder escapes <, > and &, so the list cannot close its script element.
        context.Items[typeof(NearMissCatalog)] = JsonSerializer.Serialize(new { Kind = kind, Items = items.ToArray() }, Options);
    }

    /// <summary>Only a 404 with something to offer loads the matcher and the marks.</summary>
    internal const string HeadAssetKey = "/error/404.html#near-misses";

    internal static string? HeadAssetPath(HttpContext context) =>
        context.Items.ContainsKey(typeof(NearMissCatalog)) ? HeadAssetKey : null;

    internal static string Script(HttpContext context) =>
        context.Items[typeof(NearMissCatalog)] is string json
            ? $"<script type=\"application/json\" id=\"notFoundNearMisses\">{json}</script>"
            : string.Empty;

    private static IEnumerable<Item> Athletes(AthleteDataService athletes)
    {
        static string? Text(JsonNode? node) =>
            node is JsonValue value && value.TryGetValue(out string? text) && !string.IsNullOrWhiteSpace(text) ? text : null;

        foreach (var athlete in athletes.GetAthletesSnapshot().Concat(athletes.GetArchivedProfiles()).OfType<JsonObject>())
        {
            if (Text(athlete["AthleteSlug"]) is not { } slug || Text(athlete["Name"]) is not { } name) continue;
            var display = Text(athlete["DisplayName"]);
            yield return new Item(name, "/athlete/" + slug.Replace('_', '-'), display == name ? null : display,
                Text(athlete["ProfilePicLeaderboardThumb"]) ?? Text(athlete["ProfilePicThumb"]) ?? Text(athlete["ProfilePic"]));
        }
    }
}
