using System.Text.Json;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Business;
using static LongevityWorldCup.Website.ChatGpt.PluginHost;
using static LongevityWorldCup.Website.ChatGpt.PluginQueries;

namespace LongevityWorldCup.Website.ChatGpt;

internal sealed record RosterEntry(string? Name, string Slug, string Url, string Division, string Generation, string Flag,
    bool Archived, string? Ruling, int? Rank, string? Track, bool? IsNew, int? Tests, int? Badges, int? CrowdCount,
    double? Number, string? Text);
internal sealed record Roster(string Kind, string Title, string Source, string Status, int Offset, int Total,
    string Sort, string Label, string Unit, int Decimals, string Direction, IEnumerable<RosterEntry> Rows);
internal sealed record RankMove(string? Name, string Slug, string Url, string Track, int Rank, int? PreviousRank, int? PlacesGained);
internal sealed record MovementResult(string Kind, string Title, string Source, int Offset, int Total,
    string Period, int WithoutPreviousRank, IEnumerable<RankMove> Rows);
internal sealed record BadgeInfo(string Label, string Category, string? League, int? Place);
internal sealed record BadgeCount(string Label, int Holders, int Awards);
internal sealed record BadgeList(string Source, int Offset, int Total, IEnumerable<BadgeCount> Rows);
internal sealed record Holder(string? Name, string Slug, string Url, IEnumerable<BadgeInfo> Awards);
internal sealed record HolderList(string Kind, string Title, string Source, int Offset, int Total, IEnumerable<Holder> Rows);

internal sealed partial class PluginDirectory
{
    // An explicit allowlist keeps individual lab values and exact chronological ages
    // out of queries, even when new columns become sortable on the website.
    internal static readonly string[] Sorts = ["name", "flag", "division", "track", "tests", "lastTest", "firstTest",
        "badges", "crowdCount", "crowd", "bortz", "pheno", "bortzReduction", "phenoReduction", "crowdReduction",
        "phenoPercent", "bortzPercent", "pace", "phenoPace", "phenoImprovement", "bortzImprovement"];

    internal Roster ListAthletes(JsonElement args, int offset)
    {
        var status = args.Optional("status") ?? "active";
        var sort = LeaderboardOrdering.Find(args.Optional("sort") ?? "name")!;
        var direction = args.Optional("direction") ?? sort.Direction;
        if (status == "archived")
        {
            if (args.Optional("filters") != null || args.Optional("region") != null || sort.Key != "name")
                throw new PluginInputException("Browse the archive by name only. For an individual, use find_athletes.");
            var archives = direction == "desc" ? snapshot.Archives.Reverse() : snapshot.Archives;
            return new("roster", "Archived athletes", Board, status, offset, snapshot.Archives.Count,
                sort.Key, sort.Label, sort.Unit, sort.Decimals, direction, archives.Skip(offset).Take(Size).Select(a =>
                    new RosterEntry(PluginPrivacy.ForDisplay(a.DisplayName), a.Slug.Replace('_', '-'), ProfileUrl(a.Slug),
                        a.Division, a.Generation, a.Flag, true, PluginPrivacy.ForDisplay(a.Ruling),
                        null, null, null, null, null, null, null, null)));
        }

        var (members, url) = Cohort(args);
        var field = members.Where(a => status != "new" || IsNew(a)).ToDictionary(a => a.Row.Slug);
        var order = new LeaderboardOrderState(sort.Key, direction);
        var sorted = LeaderboardOrdering.Apply(field.Values.Select(a => a.Row), order);
        var rows = sorted.Skip(offset).Take(Size).Select(row =>
        {
            var a = field[row.Slug];
            var value = LeaderboardOrdering.Value(row, sort.Key);
            return new RosterEntry(PluginPrivacy.ForDisplay(row.DisplayName), row.RouteSlug, Site + row.AthletePath, row.Division,
                row.Generation, row.Flag, false, null, row.Rank, row.Track, IsNew(a), (int?)row.OrderValues["tests"].Number,
                (int?)row.OrderValues["badges"].Number, a.Stats.CrowdCount, value.Number, PluginPrivacy.ForDisplay(value.Text));
        });
        var source = Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(url, LeaderboardOrdering.Query(order));
        return new("roster", status == "new" ? "New athletes" : "Athletes", source, status, offset, field.Count,
            sort.Key, sort.Label, sort.Unit, sort.Decimals, direction, rows);
    }

    private static string ProfileUrl(string slug) => Site + "/athlete/" + slug.Replace('_', '-');

    internal MovementResult Changes(JsonElement args, int offset)
    {
        var period = args.Optional("period") ?? "month";
        var saved = period switch
        {
            "day" => PlacementPeriod.Daily, "week" => PlacementPeriod.Weekly,
            "year" => PlacementPeriod.Yearly, _ => PlacementPeriod.Monthly
        };
        var athlete = args.Optional("athlete");
        var direction = args.Optional("direction");
        if (athlete != null && (direction != null || args.TryGetProperty("offset", out _)))
            throw new PluginInputException("Choose an athlete or a direction and page.");
        var moves = snapshot.Athletes.Where(a => athlete == null || a.Row.Slug == AthleteSlug.Normalize(athlete))
            .Select(a =>
            {
                var previous = PublicStandingsService.PreviousPlacement(a.Source, saved);
                return new RankMove(PluginPrivacy.ForDisplay(a.Row.DisplayName), a.Row.RouteSlug, Site + a.Row.AthletePath,
                    a.Row.Track, a.Row.Rank, previous, previous - a.Row.Rank);
            }).ToArray();
        if (athlete != null && moves.Length == 0)
            throw new PluginInputException("No current Ultimate rank. Check the slug or archived status with find_athletes.");
        var rows = moves.Where(r => athlete != null || direction switch
            {
                "up" => r.PlacesGained > 0, "down" => r.PlacesGained < 0, _ => r.PlacesGained.HasValue
            }).OrderBy(r => direction == "down" ? r.PlacesGained : -r.PlacesGained).ThenBy(r => r.Rank).ToArray();
        return new("movement", "Ultimate rank changes", Board, offset, rows.Length,
            period, moves.Count(r => !r.PreviousRank.HasValue), rows.Skip(offset).Take(Size));
    }

    internal static IEnumerable<BadgeInfo> Badges(PublicAthlete athlete) =>
        (athlete.Source["Badges"] as JsonArray ?? []).OfType<JsonObject>().Select(b => new BadgeInfo(
            PluginPrivacy.ForDisplay(b["Label"]?.ToString()) ?? "", PluginPrivacy.ForDisplay(b["LeagueCategory"]?.ToString()) ?? "",
            PluginPrivacy.ForDisplay(b["LeagueValue"]?.ToString()), b["Place"]?.GetValue<int>()));

    internal BadgeList ListBadges(string? search, int offset)
    {
        var all = snapshot.Athletes.SelectMany(a => Badges(a).Select(b => (b.Label, a.Row.Slug)))
            .Where(b => search == null || b.Label.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase))
            .GroupBy(b => b.Label, StringComparer.OrdinalIgnoreCase)
            .Select(g => new BadgeCount(g.Key, g.Select(b => b.Slug).Distinct().Count(), g.Count()))
            .OrderBy(b => b.Label, StringComparer.OrdinalIgnoreCase).ToArray();
        return new(Board, offset, all.Length, all.Skip(offset).Take(Size));
    }

    internal HolderList Holders(JsonElement args, int offset)
    {
        var label = args.Text("label").Trim();
        var league = args.Optional("league")?.Trim();
        int? place = args.TryGetProperty("place", out var value) ? value.GetInt32() : null;
        if (place <= 0) throw new PluginInputException("Badge places start at one.");
        bool Matches(BadgeInfo b) => label.Equals(b.Label, StringComparison.OrdinalIgnoreCase)
            && (league == null || league.Equals(b.Category, StringComparison.OrdinalIgnoreCase) || league.Equals(b.League, StringComparison.OrdinalIgnoreCase))
            && (place == null || b.Place == place);
        var holders = snapshot.Athletes.Select(a => new Holder(PluginPrivacy.ForDisplay(a.Row.DisplayName),
            a.Row.RouteSlug, Site + a.Row.AthletePath, Badges(a).Where(Matches).ToArray()))
            .Where(a => a.Awards.Any()).OrderBy(a => a.Awards.Min(b => b.Place) ?? int.MaxValue).ToArray();
        return new("holders", holders.FirstOrDefault()?.Awards.First().Label ?? "Badge holders", Board, offset, holders.Length, holders.Skip(offset).Take(Size));
    }
}
