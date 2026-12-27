using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

// A single roster and scoring date. Placement writes use their own copy while
// readers share the published standings until the roster or UTC date changes.
internal sealed class ScoredRoster
{
    public JsonArray Athletes { get; }
    public IReadOnlyDictionary<string, PhenoStatsCalculator.Result> Scores { get; }
    public IReadOnlyList<CompetitionRankCandidate> Order { get; }
    public IReadOnlyDictionary<string, int> Ranks { get; }

    private readonly Lazy<IReadOnlyList<AthleteForX>> _socialDirectory;
    public IReadOnlyList<AthleteForX> SocialDirectory => _socialDirectory.Value;
    public int ProCount { get; }

    public ScoredRoster(JsonArray athletes, DateTime asOfUtc)
    {
        Athletes = athletes;
        Scores = PhenoStatsCalculator.BuildAll(athletes, asOfUtc.Date);
        Order = Array.AsReadOnly(CompetitionRanking.RankUltimate(Scores.Values));
        ProCount = Order.Count(candidate => candidate.HasBortz);
        _socialDirectory = new(BuildAthletesForX);
        var ranks = new Dictionary<string, int>(Order.Count, StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < Order.Count; i++)
            ranks.Add(Order[i].Slug, i + 1);
        Ranks = ranks;
    }

    // LastAgeDiff stores the two-decimal score. Only round after ranking.
    public Dictionary<string, double> AgeDifferences() => Order
        .Where(candidate => double.IsFinite(candidate.EffectiveReduction))
        .ToDictionary(candidate => candidate.Slug, candidate => Math.Round(candidate.EffectiveReduction, 2),
            StringComparer.OrdinalIgnoreCase);

    private IReadOnlyList<AthleteForX> BuildAthletesForX()
    {
        var directory = new AthleteForX[Order.Count];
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
        return Array.AsReadOnly(directory);

        static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static double? Rounded(double? value) => value.HasValue ? Math.Round(value.Value, 2) : null;

    internal static (double ChronologicalAge, double LowestPhenoAge, double? LowestBortzAge, double AgeDifference)
        RoundedScores(PhenoStatsCalculator.Result stats, double reduction) =>
        (Rounded(stats.ChronoAge) ?? 0, Rounded(stats.LowestPhenoAge ?? stats.ChronoAge) ?? 0,
            Rounded(stats.LowestBortzAge), Math.Round(reduction, 2));

    public JsonArray BuildRankingsOrder()
    {
        var rows = new JsonArray();
        foreach (var candidate in Order)
        {
            var stats = Scores[candidate.Slug];
            var scores = RoundedScores(stats, candidate.EffectiveReduction);
            var row = new JsonObject
            {
                ["AthleteSlug"] = candidate.Slug,
                ["Name"] = candidate.Name,
                ["ChronologicalAge"] = scores.ChronologicalAge,
                ["LowestPhenoAge"] = scores.LowestPhenoAge,
                ["AgeDifference"] = scores.AgeDifference
            };
            if (scores.LowestBortzAge.HasValue)
                row["LowestBortzAge"] = scores.LowestBortzAge;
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
}
