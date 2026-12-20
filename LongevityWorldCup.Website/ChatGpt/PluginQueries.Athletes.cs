using System.Globalization;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using static LongevityWorldCup.Website.ChatGpt.PluginHost;

namespace LongevityWorldCup.Website.ChatGpt;

internal sealed partial class PluginQueries
{
    private SearchResult Find(string search, int offset)
    {
        var query = new PluginAthleteQuery(search);
        var snapshot = Snapshot();
        var results = query.Find(snapshot);
        ISearchHit Hit(string slug) => snapshot.Athletes.FirstOrDefault(a => a.Row.Slug == slug) is { } athlete
            ? Row(athlete.Row) : Archive(snapshot.Archives.Single(a => a.Slug == slug));
        return new(Board, offset, results.Length, results.Skip(offset).Take(Size).Select(Hit));
    }

    private static ArchiveEntry Archive(ArchivedProfile a) => new(PluginPrivacy.ForDisplay(a.DisplayName),
        a.Slug.Replace('_', '-'), PluginPrivacy.ForDisplay(a.Ruling), Site + "/athlete/" + a.Slug.Replace('_', '-'));

    private ComparisonResult Compare(string first, string? second)
    {
        var snapshot = Snapshot();
        var slugs = new List<string> { new PluginAthleteQuery(first).Resolve(snapshot) };
        if (second != null)
        {
            var opponent = new PluginAthleteQuery(second).Resolve(snapshot);
            if (slugs.Contains(opponent))
                throw new PluginInputException("Choose two different athletes or omit opponent for one profile.");
            slugs.Add(opponent);
        }
        var active = snapshot.Athletes.Where(a => slugs.Contains(a.Row.Slug)).ToDictionary(a => a.Row.Slug);
        var ranks = active.Keys.ToDictionary(slug => slug, _ => new List<LeagueRank>());
        var gaps = new List<LeagueGap>();
        // Rank a league once for both athletes. The website's ordering includes all tiebreakers.
        if (active.Count > 0)
        {
            foreach (var view in LeaderboardViewCatalog.Views)
            {
                var selection = snapshot.Select(view.HtmlPath, QueryCollection.Empty);
                var rows = selection.Snapshot.Rows;
                var pair = rows.Where(row => active.ContainsKey(row.Slug)).ToArray();
                foreach (var row in pair)
                    ranks[row.Slug].Add(new(view.Slug, view.Name, row.Rank, rows.Count, Site + view.HtmlPath));
                if (pair is not [var ahead, var behind]) continue;
                var byTrack = selection.View == "ultimate" && ahead.Track != behind.Track;
                // An absent pheno result can have a fallback ranking score of zero.
                // It cannot establish a measurable difference between two results.
                var usesPheno = selection.View == "pheno" || (selection.View == "ultimate" && ahead.Track == "Amateur");
                var unavailable = usesPheno && active.Values.Any(a => a.Stats.PhenoRankResult == null);
                gaps.Add(new(view.Slug, ahead.RouteSlug, behind.Rank - ahead.Rank, byTrack,
                    byTrack || unavailable ? null : behind.EffectiveAgeReductionYears - ahead.EffectiveAgeReductionYears));
            }
        }
        IComparisonEntry Detail(string slug) => active.TryGetValue(slug, out var athlete)
            ? Describe(athlete, ranks[slug]) : Archive(snapshot.Archives.Single(a => a.Slug == slug));
        return new("comparison", Board, slugs.Select(Detail).ToArray(), gaps);
    }

    private AthleteDetail Describe(PublicAthlete athlete, IReadOnlyList<LeagueRank> ranks)
    {
        var row = athlete.Row;
        var stats = athlete.Stats;
        var tests = (athlete.Source["Biomarkers"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(panel => (Panel: panel, Date: LeaderboardFactsService.ResultDate(panel)))
            .Where(t => t.Date != null).OrderBy(t => t.Date).ToList();
        var announcements = events.GetPublicResultAnnouncements(row.Slug, tests.Select(t => t.Date!), clock.GetUtcNow().UtcDateTime);
        static double? DisplayAge(double? value) => value is double n ? Math.Round(n, 1) : null;
        var history = tests.Select(t =>
        {
            var result = PhenoStatsCalculator.Compute(new JsonObject
            {
                ["DateOfBirth"] = athlete.Source["DateOfBirth"]?.DeepClone(),
                ["Biomarkers"] = new JsonArray(t.Panel.DeepClone())
            }, Today);
            return new TestResult(t.Date!, announcements.TryGetValue(t.Date!, out var when) ? when : null,
                DisplayAge(result.PhenoRankResult?.BiologicalAge), DisplayAge(result.BortzRankResult?.BiologicalAge));
        });
        string? RankedDate(PhenoStatsCalculator.RankedResult? result)
        {
            var date = result?.DateUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return tests.Any(t => t.Date == date) ? date : null;
        }
        return new(Row(row), row.Division, row.Generation, row.ExclusiveLeague, PluginDirectory.IsNew(athlete), history,
            new(stats.PhenoRankResult?.AgeReduction, stats.BortzRankResult?.AgeReduction),
            new(RankedDate(stats.PhenoRankResult), RankedDate(stats.BortzRankResult)),
            new(athlete.Metric("improvement"), athlete.Metric("bortz-improvement")),
            new(stats.PhenoRankResult == null ? null : stats.PhenoPaceOfAging, stats.BortzPaceOfAging),
            stats.CrowdAge, stats.CrowdCount, ranks, PluginDirectory.Badges(athlete));
    }
}
