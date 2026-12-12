using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

internal sealed record InstagramCardAthlete(
    int Rank, string Name, string Flag, string? Portrait,
    PhenoStatsCalculator.RankedResult? Result, string Clock, int Decimals)
{
    // Standings express years saved as a positive number. Keep a negative sign
    // for a biological age above the age at test, and never show negative zero.
    internal string Score(int decimals)
    {
        if (Result is null) return "";
        var value = PublicHtmlFormat.Fixed(-Result.AgeReduction, decimals).TrimEnd('0').TrimEnd('.');
        return value == "-0" ? "0" : value;
    }
}

internal sealed record InstagramAthleteCard(
    InstagramCardAthlete Featured, string League, int Season, IReadOnlyList<InstagramCardAthlete> Podium)
{
    // Use one public snapshot for names, photos, tie precision and complete ranked
    // panels. Today's age and the lowest age ever may come from different dates.
    internal static InstagramAthleteCard? Create(JsonArray snapshot, DateTime asOf, string? slug,
        InstagramPlacement? placement, string? eventName = null)
    {
        var board = new PublicLeaderboardSnapshot(snapshot, asOf.Date);
        var rows = board.Select("/leaderboard", QueryCollection.Empty).Snapshot.Rows;
        var overall = placement is null || placement.Leaderboard == InstagramPlacement.Overall;
        var league = overall ? "Ultimate League" : placement!.Leaderboard;
        var normalized = AthleteSlug.Normalize(slug);
        var row = slug is null
            ? rows.FirstOrDefault(r => r.Rank == placement?.Place)
            : rows.FirstOrDefault(r => AthleteSlug.Normalize(r.Slug) == normalized);

        if (row is null)
        {
            if (eventName is null || placement is null) return null;
            var source = snapshot.OfType<JsonObject>().FirstOrDefault(a =>
                AthleteSlug.Normalize(a["AthleteSlug"]?.GetValue<string>()) == normalized);
            return new(new(placement.Place, eventName, source?["Flag"]?.GetValue<string>() ?? "",
                source?["ProfilePic"]?.GetValue<string>(), null, "", 1), league, asOf.Year, []);
        }

        InstagramCardAthlete Athlete(LeaderboardSnapshotRow entry)
        {
            var athlete = board.Athletes.First(a => a.Row.Slug == entry.Slug);
            var bortz = overall ? athlete.IsPro : league == "Bortz Improvement";
            var result = league == "Crowd Age" ? null :
                bortz ? athlete.Stats.BortzRankResult : athlete.Stats.PhenoRankResult;
            return new(entry.Rank, entry.DisplayName, entry.Flag,
                athlete.Source["ProfilePic"]?.GetValue<string>(), result, bortz ? "Bortz" : "Pheno", entry.MetricDecimals);
        }

        var featured = Athlete(row);
        if (placement is null)
            return featured.Result is null ? null : new(featured, league, asOf.Year, []);

        // Never put a recorded rank beside a different day's conflicting standings.
        if (overall && placement.Place is >= 1 and <= 3 && row.Rank == placement.Place && rows.Count >= 3)
        {
            var podium = rows.Take(3).Select(Athlete).ToArray();
            if (podium.All(a => a.Result is not null))
                return new(featured, league, asOf.Year, podium);
        }
        return slug is null ? null : new(featured with { Rank = placement.Place }, league, asOf.Year, []);
    }
}
