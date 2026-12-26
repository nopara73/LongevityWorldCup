using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

/// <summary>Public page subjects only. Ranking and profile facts come from the published athlete data.</summary>
public sealed class PageStructuredData(AthleteDataService athletes)
{
    public const string SiteUrl = "https://longevityworldcup.com";

    public void AddSubject(List<object> graph, Dictionary<string, object> page,
        string canonicalPath, string canonicalUrl, string requestPath, IQueryCollection query, PublicLeaderboardSelection? selection)
    {
        Dictionary<string, object>? subject = null;
        if (canonicalPath.StartsWith("/athlete/", StringComparison.Ordinal))
        {
            var slug = canonicalPath["/athlete/".Length..];
            var normalized = AthleteSlug.Normalize(slug);
            var athlete = athletes.GetAthleteSnapshot(normalized) ?? athletes.GetArchivedProfile(normalized);
            if (athlete is null) return;

            page["@type"] = "ProfilePage";
            subject = Person(Text(athlete, "AthleteSlug"), DisplayName(athlete));
            subject["mainEntityOfPage"] = Reference(canonicalUrl + "#webpage");
            // Use the public versioned portrait, never the social share-card composition.
            var portrait = Text(athlete, "ProfilePic");
            if (portrait.StartsWith('/') && !portrait.StartsWith("//", StringComparison.Ordinal))
            {
                subject["image"] = SiteUrl + portrait;
                page["primaryImageOfPage"] = new Dictionary<string, object>
                {
                    ["@type"] = "ImageObject", ["url"] = SiteUrl + portrait
                };
            }
            else page.Remove("primaryImageOfPage");
        }
        else if (selection is not null && (requestPath == "/leaderboard" || requestPath.StartsWith("/league/", StringComparison.Ordinal)
                 || requestPath.StartsWith("/flag/", StringComparison.Ordinal)))
        {
            page["@type"] = "CollectionPage";

            // Search includes rendered badge text and display precision. The browser adds its
            // exact matching entries after hydration rather than publishing an unfiltered list.
            if (!string.IsNullOrWhiteSpace(query["search"])) return;
            var selectionUrl = SelectionUrl(selection.View, selection.Filters);
            if (selection.ByFlag) selectionUrl += (selectionUrl.Contains('?') ? "&" : "?") + "group=flags";
            selectionUrl = Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(selectionUrl, LeaderboardOrdering.Query(selection.Ordering));
            var items = selection.ByFlag
                ? selection.FlagTeams.Select((team, index) => new Dictionary<string, object>
                    {
                        ["@type"] = "ListItem", ["position"] = index + 1,
                        ["item"] = new Dictionary<string, object>
                        {
                            ["@type"] = "Thing", ["name"] = team.Flag.Name,
                            ["url"] = selectionUrl + "#flag-team-" + team.Flag.Slug
                        }
                    }).ToArray()
                : selection.Snapshot.Rows.Select((row, index) => new Dictionary<string, object>
                    {
                        ["@type"] = "ListItem", ["position"] = index + 1,
                        ["item"] = Person(row.Slug, row.DisplayName)
                    }).ToArray();
            subject = new Dictionary<string, object>
            {
                ["@type"] = "ItemList", ["@id"] = selectionUrl + "#ranking", ["url"] = selectionUrl,
                ["name"] = query.ContainsKey("filters") || query.ContainsKey("view")
                    ? "Longevity World Cup rankings" : page["name"],
                ["itemListOrder"] = "https://schema.org/ItemListOrderAscending",
                ["numberOfItems"] = items.Length, ["itemListElement"] = items
            };
        }
        else if (canonicalPath == "/history")
        {
            subject = new Dictionary<string, object>
            {
                ["@type"] = "Article", ["@id"] = canonicalUrl + "#article", ["url"] = canonicalUrl,
                ["headline"] = "History of longevity as a sport",
                ["inLanguage"] = "en", ["publisher"] = Reference(SiteUrl + "/#organization"),
                ["mainEntityOfPage"] = Reference(canonicalUrl + "#webpage")
            };
        }
        else if (canonicalPath == "/about") page["@type"] = "AboutPage";
        else if (canonicalPath is "/media" or "/stories") page["@type"] = "CollectionPage";

        if (subject is null) return;
        page["mainEntity"] = Reference((string)subject["@id"]);
        page["about"] = Reference((string)subject["@id"]);
        graph.Add(subject);
    }

    public static Dictionary<string, object> Person(string slug, string name)
    {
        var url = SiteUrl + "/athlete/" + Uri.EscapeDataString(RouteSlug(slug));
        return new Dictionary<string, object>
        {
            ["@type"] = "Person", ["@id"] = url + "#person", ["url"] = url, ["name"] = name
        };
    }

    private static string SelectionUrl(string view, IReadOnlyList<string> filters)
    {
        // Distinguish combinations even when the document canonical consolidates query variants.
        if (filters.Count == 0) return SiteUrl + (view == "ultimate" ? "/leaderboard" : "/league/" + view);
        if (view == "ultimate" && filters.Count == 1)
        {
            var league = PublicLeaderboardSnapshot.LeagueFilters.FirstOrDefault(pair => pair.Key != "professional" && pair.Value.Equals(filters[0], StringComparison.OrdinalIgnoreCase));
            if (league.Key is not null) return SiteUrl + "/league/" + league.Key;
            if (!filters[0].Equals("Professional", StringComparison.OrdinalIgnoreCase) && FlagRouteCatalog.TryCreate(filters[0], out var flag))
                return SiteUrl + flag.Path;
        }
        return SiteUrl + "/leaderboard?filters=" +
               Uri.EscapeDataString(LeaderboardShareView.JoinFilters(filters.Select(f => f.ToLowerInvariant()).Order(StringComparer.Ordinal))) +
               (view == "ultimate" ? "" : "&view=" + view);
    }

    private static string RouteSlug(string slug) => slug.Replace('_', '-').ToLowerInvariant();
    private static string Text(JsonObject obj, string key) => obj[key]?.GetValue<string>() ?? "";
    private static string DisplayName(JsonObject obj) => string.IsNullOrWhiteSpace(Text(obj, "DisplayName")) ? Text(obj, "Name") : Text(obj, "DisplayName");
    private static Dictionary<string, object> Reference(string id) => new() { ["@id"] = id };
}
