using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

public partial class AthleteDataService
{
    // One detached roster and one UTC scoring date per operation. Never reuse
    // these results across file changes, database refreshes or placement jobs.
    private sealed class ScoredRoster
    {
        public JsonArray Athletes { get; }
        public IReadOnlyDictionary<string, PhenoStatsCalculator.Result> Scores { get; }
        public CompetitionRankCandidate[] Order { get; }
        public Dictionary<string, int> Ranks { get; }

        public ScoredRoster(JsonArray athletes, DateTime asOfUtc)
        {
            Athletes = athletes;
            Scores = PhenoStatsCalculator.BuildAll(athletes, asOfUtc.Date);
            Order = CompetitionRanking.RankUltimate(Scores.Values);
            Ranks = new Dictionary<string, int>(Order.Length, StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < Order.Length; i++)
                Ranks.Add(Order[i].Slug, i + 1);
        }

        // LastAgeDiff stores the two-decimal score. Only round after ranking.
        public Dictionary<string, double> AgeDifferences() => Order
            .Where(candidate => double.IsFinite(candidate.EffectiveReduction))
            .ToDictionary(candidate => candidate.Slug, candidate => Math.Round(candidate.EffectiveReduction, 2),
                StringComparer.OrdinalIgnoreCase);

        public IReadOnlyList<AthleteForX> BuildAthletesForX()
        {
            var directory = new AthleteForX[Order.Length];
            foreach (var athlete in Athletes.OfType<JsonObject>())
            {
                var slug = athlete["AthleteSlug"]?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(slug) || !Ranks.TryGetValue(slug, out var rank)) continue;

                var stats = Scores[slug];
                var name = athlete["DisplayName"]?.GetValue<string>();
                var storyId = athlete["ProUpgradeStoryId"]?.GetValue<string>();
                directory[rank - 1] = new AthleteForX(slug,
                    Trimmed(name) ?? stats.Name, rank,
                    Rounded(stats.LowestPhenoAge ?? stats.ChronoAge), Rounded(stats.LowestBortzAge), Rounded(stats.ChronoAge),
                    Rounded(stats.PhenoAgeDiffFromBaseline), Rounded(stats.BortzAgeDiffFromBaseline),
                    string.IsNullOrWhiteSpace(storyId) ? null : "https://longevityworldcup.com/stories#story/" + Uri.EscapeDataString(storyId),
                    AthleteSocialProfiles.ResolveMention(athlete, SocialPlatform.X),
                    Trimmed(athlete["MediaContact"]?.GetValue<string>()),
                    AthleteSocialProfiles.ResolveMention(athlete, SocialPlatform.Threads),
                    AthleteSocialProfiles.ResolveMention(athlete, SocialPlatform.Instagram));
            }
            return directory;

            static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }
    }

    private static double? Rounded(double? value) => value.HasValue ? Math.Round(value.Value, 2) : null;

    public JsonArray GetRankingsOrder(DateTime? asOfUtc = null)
        => BuildRankingsOrder(GetAthletesSnapshot(), asOfUtc ?? DateTime.UtcNow);

    internal static JsonArray BuildRankingsOrder(JsonArray athletesSnapshot, DateTime asOfUtc)
        => BuildRankingsOrder(PhenoStatsCalculator.BuildAll(athletesSnapshot, asOfUtc.Date));

    internal static JsonArray BuildRankingsOrder(IReadOnlyDictionary<string, PhenoStatsCalculator.Result> scores)
    {
        var rows = new JsonArray();
        foreach (var candidate in CompetitionRanking.RankUltimate(scores.Values))
        {
            var stats = scores[candidate.Slug];
            var row = new JsonObject
            {
                ["AthleteSlug"] = candidate.Slug,
                ["Name"] = candidate.Name,
                ["ChronologicalAge"] = Rounded(stats.ChronoAge) ?? 0,
                ["LowestPhenoAge"] = Rounded(stats.LowestPhenoAge ?? stats.ChronoAge) ?? 0,
                ["AgeDifference"] = Math.Round(candidate.EffectiveReduction, 2)
            };
            if (stats.LowestBortzAge.HasValue)
                row["LowestBortzAge"] = Rounded(stats.LowestBortzAge);
            if (stats.PhenoAgeDiffFromBaseline.HasValue)
                row["PhenoAgeDiffFromBaseline"] = Rounded(stats.PhenoAgeDiffFromBaseline);
            if (stats.PhenoAgeImprovementFromWorst.HasValue)
                row["PhenoAgeImprovementFromWorst"] = Rounded(stats.PhenoAgeImprovementFromWorst);
            if (stats.BortzAgeDiffFromBaseline.HasValue)
                row["BortzAgeDiffFromBaseline"] = Rounded(stats.BortzAgeDiffFromBaseline);
            if (stats.BortzAgeImprovementFromWorst.HasValue)
                row["BortzAgeImprovementFromWorst"] = Rounded(stats.BortzAgeImprovementFromWorst);

            rows.Add(row);
        }
        return rows;
    }

    public HypotheticalRankResult CalculateHypotheticalRank(double chronologicalAge, double biologicalAge, DateTime dobUtc, bool hasBortz)
    {
        var scores = PhenoStatsCalculator.BuildAll(GetAthletesSnapshot(), DateTime.UtcNow.Date);
        return CompetitionRanking.CalculateHypothetical(CompetitionRanking.UltimateCandidates(scores.Values),
            chronologicalAge, biologicalAge, dobUtc, hasBortz);
    }

    public IReadOnlyList<AthleteForX> GetAthletesForX() =>
        new ScoredRoster(GetAthletesSnapshot(), DateTime.UtcNow).BuildAthletesForX();

    private void PushAthleteDirectoryToEvents(ScoredRoster standings)
    {
        _eventDataService.SetAthletesForX(standings.BuildAthletesForX());
        var bioList = new List<(string Slug, double? ChronologicalAge, double? LowestPhenoAge, double? LowestBortzAge)>();
        foreach (var o in standings.Athletes.OfType<JsonObject>())
        {
            var slug = o["AthleteSlug"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(slug)) continue;

            double? chrono = null;
            double? pheno = null;
            double? bortz = null;

            if (o["ChronoAge"] is JsonValue chronoVal && chronoVal.TryGetValue<double>(out var chronoOut))
                chrono = chronoOut;
            else if (o["ChronologicalAge"] is JsonValue chronologicalAgeVal && chronologicalAgeVal.TryGetValue<double>(out var chronologicalAgeOut))
                chrono = chronologicalAgeOut;

            if (o["LowestPhenoAge"] is JsonValue phenoVal && phenoVal.TryGetValue<double>(out var phenoOut))
                pheno = phenoOut;

            if (o["LowestBortzAge"] is JsonValue bortzVal && bortzVal.TryGetValue<double>(out var bortzOut))
                bortz = bortzOut;

            bioList.Add((slug, chrono, pheno, bortz));
        }

        _eventDataService.SetAthleteBio(bioList);
    }
}
