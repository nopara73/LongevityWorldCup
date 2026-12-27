using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Business;
using static LongevityWorldCup.Website.ChatGpt.PluginHost;

namespace LongevityWorldCup.Website.ChatGpt;

internal sealed partial class PluginQueries
{
    private sealed record Ranking(PublicLeaderboardSnapshot Field, PublicLeaderboardSelection Selection,
        LeaderboardViewDefinition View, string Source, int? Year, string AsOf)
    {
        public IReadOnlyList<LeaderboardSnapshotRow> Rows => Selection.Snapshot.Rows;
        public string Rules => View.Slug == Selection.View ? View.Rules
            : View.Rules + " " + LeaderboardViewCatalog.Find(Selection.View)!.Rules;

        public LeaderboardSnapshotRow Find(string athlete)
        {
            var slug = new PluginAthleteQuery(athlete).Resolve(Field);
            return Rows.FirstOrDefault(row => row.Slug == slug)
                ?? throw new PluginInputException("No current placement in this selection. Check the athlete, eligibility and filters.");
        }
    }

    private (PublicLeaderboardSnapshot Field, int? Year, string AsOf) RankingField(JsonElement args)
    {
        var today = Today;
        int? year = args.TryGetProperty("year", out var y) ? y.GetInt32() : null;
        if (year != null && (args.Optional("view") is not ("improvement" or "bortz-improvement") || year > today.Year))
            throw new PluginInputException("Year is available only for improvement views through the current year.");

        var asOf = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (!year.HasValue) return (athletes.GetPublicLeaderboard(today), null, asOf);

        // A year filter removes panels. Apply it only to a private copy.
        var source = athletes.GetAthletesSnapshot();
        var prefix = year.Value.ToString(CultureInfo.InvariantCulture) + "-";
        foreach (var athlete in source.OfType<JsonObject>())
            if (athlete["Biomarkers"] is JsonArray tests)
                for (var i = tests.Count - 1; i >= 0; i--)
                    if (tests[i] is not JsonObject panel || LeaderboardFactsService.ResultDate(panel)?.StartsWith(prefix, StringComparison.Ordinal) != true)
                        tests.RemoveAt(i);
        var field = new PublicLeaderboardSnapshot(source, today, athletes.GetArchivedProfiles());
        return (field, year, asOf);
    }

    private Ranking SelectRanking(JsonElement args)
    {
        var view = LeaderboardViewCatalog.Find(args.Optional("view") ?? "ultimate")!;
        var (field, year, asOf) = RankingField(args);
        var (selection, url) = new PluginDirectory(field).Select(args, view, args.Flag("byFlag"));
        return new(field, selection, view, url, year, asOf);
    }

    private StandingsResult Standings(JsonElement args, int offset)
    {
        var around = args.Optional("around");
        var status = args.Optional("teamStatus");
        if (status != null && !args.Flag("byFlag"))
            throw new PluginInputException("Set byFlag to true to filter teams by qualification.");
        if (around != null && (args.Flag("byFlag") || args.TryGetProperty("offset", out _)))
            throw new PluginInputException("Look up an athlete without byFlag or offset.");
        var ranking = SelectRanking(args);
        var selection = ranking.Selection;
        var teams = selection.ByFlag;
        var qualification = teams ? TeamQualification.Count(selection.FlagTeams) : null;
        var flags = status == null ? selection.FlagTeams : selection.FlagTeams.Where(t => status switch
        {
            "ranked" => t.Rank.HasValue,
            "incomplete" => !t.Rank.HasValue,
            "oneShort" => t.ScorersNeeded == 1,
            "twoShort" => t.ScorersNeeded == 2,
            _ => false
        }).ToArray();
        var rows = ranking.Rows;
        if (around != null)
        {
            var focus = ranking.Find(around);
            offset = Math.Clamp(focus.Rank - 1 - Size / 2, 0, Math.Max(0, rows.Count - Size));
            around = focus.RouteSlug;
        }
        return new("standings", selection.RailTitle, ranking.Source,
            around, ranking.AsOf, ranking.Year, args.Optional("region"),
            ranking.Year.HasValue ? "Calendar-year comparison, latest versus worst eligible result" : "Current standings",
            teams ? FlagLeaderboard.Explanation(selection.View) + " Unranked scores are partial totals." : ranking.Rules,
            offset, teams ? flags.Count : rows.Count,
            teams ? flags.Skip(offset).Take(Size).Select(t => new FlagPlacement(
                t.Rank, t.Flag.Name, t.TotalAthletes, t.View, t.Score, Site + t.Flag.Path, t.Athletes.Select(Row),
                t.EligibleAthletes, t.ScorersNeeded))
                : rows.Skip(offset).Take(Size).Select(Row),
            ranking.View.Slug, teams ? $"Team total ({ranking.View.Metric})" : ranking.View.Metric, teams, status, qualification);
    }

    // Missing pheno results sort with a zero fallback. That zero is not a measured score.
    private static Placement ScoredRow(LeaderboardSnapshotRow row, string view)
    {
        var pheno = view == "pheno" || (view == "ultimate" && row.Track == "Amateur");
        return pheno && !row.OrderValues["phenoReduction"].Number.HasValue ? Row(row) with { Score = null } : Row(row);
    }

    private static LeagueGap Gap(string league, string view, Placement ahead, Placement behind)
    {
        var byTrack = view == "ultimate" && ahead.Track != behind.Track;
        return new(league, ahead.Slug, behind.Rank - ahead.Rank, byTrack, byTrack ? null : behind.Score - ahead.Score);
    }

    private RankTarget Target(JsonElement args)
    {
        var ranking = SelectRanking(args);
        var place = args.Number("place");
        var view = ranking.Selection.View;
        var cutoff = place <= ranking.Rows.Count ? ScoredRow(ranking.Rows[place - 1], view) : null;
        var current = args.Optional("athlete") is { } athlete ? ScoredRow(ranking.Find(athlete), view) : null;
        var gap = cutoff != null && current != null && current.Rank > place
            ? Gap(ranking.View.Slug, view, cutoff, current) : null;
        var status = (cutoff, current, gap) switch
        {
            (null, _, _) => "unfilled",
            ({ Score: null }, null, _) => "scoreUnavailable",
            (_, null, _) => "cutoffOnly",
            (_, _, null) => "alreadyInside",
            (_, _, { DecidedByTrack: true }) => "trackChangeRequired",
            (_, _, { YearsToTie: null }) => "scoreUnavailable",
            (_, _, { YearsToTie: 0 }) => "tiedOnScore",
            _ => "outside"
        };
        return new(ranking.Selection.RailTitle, ranking.Source, ranking.View.Slug, ranking.View.Metric,
            ranking.Rules, ranking.AsOf, ranking.Year, args.Optional("region"), place, ranking.Rows.Count,
            cutoff, current, status, current == null ? null : gap?.PlacesApart ?? 0, gap?.YearsToTie);
    }

    private static ClockLeaguePreview PreviewClockLeague(PublicLeaderboardSnapshot field, string clock, double difference)
    {
        var view = LeaderboardViewCatalog.Find(clock)!;
        var rows = field.Select(view.HtmlPath, QueryCollection.Empty).Snapshot.Rows;
        // A clock league has no Pro-first partition. Bracket the complete equal-score run
        // in its official order without asking for a birth date.
        var better = rows.TakeWhile(row => row.EffectiveAgeReductionYears < difference).Count();
        var equal = rows.Skip(better).TakeWhile(row => row.EffectiveAgeReductionYears == difference).Count();
        var ahead = better == 0 ? null : ScoredRow(rows[better - 1], clock);
        return new(view.Name, Site + view.HtmlPath + PluginHost.Campaign, better + 1, better + equal + 1, rows.Count + 1,
            ahead, difference - ahead?.Score);
    }

    internal static Placement Row(LeaderboardSnapshotRow row) =>
        new(row.Rank, PluginPrivacy.ForDisplay(row.DisplayName), row.RouteSlug, row.Flag, row.Track,
            row.EffectiveAgeReductionYears, row.MetricDecimals, Site + row.AthletePath);

    internal static RankPreview PreviewRank(PublicLeaderboardSnapshot field, string clock, double difference)
    {
        var pro = clock == "bortz";
        var candidates = field.Athletes.Select(a => CompetitionRanking.UltimateCandidate(a.Row.Slug, a.Stats)).ToArray();
        // Bracket every possible birthday using the website's own ordering.
        var preview = CompetitionRanking.CalculateHypotheticalDifference(candidates, difference, DateTime.MinValue, pro);
        var first = preview.Rank;
        var last = CompetitionRanking.CalculateHypotheticalDifference(candidates, difference, DateTime.MaxValue, pro).Rank;
        // Only a unique place has a single projected field. Prefer the website's
        // display names over the underlying names used to break ties.
        var projection = first != last ? null : preview with
        {
            Nearby = preview.Nearby.Select(r => r.IsHypothetical ? r : r with
            {
                Name = PluginPrivacy.ForDisplay(field.Athletes[r.Rank < first ? r.Rank - 1 : r.Rank - 2].Row.DisplayName) ?? ""
            }).ToArray()
        };
        var proCount = candidates.Count(c => c.HasBortz);
        var preceding = pro ? 0 : proCount;
        var ahead = first > preceding + 1 ? ScoredRow(field.Athletes[first - 2].Row, "ultimate") : null;
        return new("rank", "Hypothetical Ultimate rank", Board, clock, difference,
            first, last, field.Athletes.Count + 1, pro ? "Pro" : "Amateur",
            first - preceding, last - preceding, (pro ? proCount : candidates.Length - proCount) + 1,
            ahead, difference - ahead?.Score,
            "Pro precedes Amateur. Equal differences are ordered by age, then name.",
            pro ? PluginEntry.Pro : PluginEntry.Amateur,
            field.Athletes.Skip(Math.Clamp(first - 3, 0, Math.Max(0, field.Athletes.Count - 5))).Take(5).Select(a => Row(a.Row)),
            "Current places before insertion", projection, PreviewClockLeague(field, clock, difference));
    }
}
