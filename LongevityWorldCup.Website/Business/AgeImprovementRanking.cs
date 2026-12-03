using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

public sealed record AgeImprovementLeaderboardEntry(
    string Slug,
    string Name,
    string Clock,
    int Rank,
    double Improvement,
    double AgeReduction);

/// <summary>
/// Shared eligibility, scores and ordering for improvement leaderboards and Redemption Arc.
/// Scores come from the clock calculator's latest-by-test-date minus worst eligible result.
/// </summary>
public static class AgeImprovementRanking
{
    public static double? Metric(PhenoStatsCalculator.Result stats, string clock) =>
        Improvement(stats, UsesBortz(clock));

    private static bool UsesBortz(string clock) => clock.ToLowerInvariant() switch
    {
        "pheno" => false,
        "bortz" => true,
        _ => throw new ArgumentOutOfRangeException(nameof(clock), clock, "Unknown improvement clock.")
    };

    private static double? Improvement(PhenoStatsCalculator.Result stats, bool useBortz) =>
        useBortz ? stats.BortzAgeImprovementFromWorst : stats.PhenoAgeImprovementFromWorst;

    public static IReadOnlyList<AgeImprovementLeaderboardEntry> Rank(
        IEnumerable<PhenoStatsCalculator.Result> stats, string clock) => Rank(stats, clock, holdersOnly: false);

    public static IReadOnlyList<AgeImprovementLeaderboardEntry> RedemptionArcHolders(
        IEnumerable<PhenoStatsCalculator.Result> stats, string clock) => Rank(stats, clock, holdersOnly: true);

    private static IReadOnlyList<AgeImprovementLeaderboardEntry> Rank(
        IEnumerable<PhenoStatsCalculator.Result> stats, string clock, bool holdersOnly)
    {
        clock = clock.ToLowerInvariant();
        var useBortz = UsesBortz(clock);
        ArgumentNullException.ThrowIfNull(stats);
        var candidates = new List<(PhenoStatsCalculator.Result Stats, double Improvement, double AgeReduction)>();
        var best = 0d;
        foreach (var athlete in stats)
        {
            var count = useBortz ? athlete.BortzSubmissionCount : athlete.SubmissionCount;
            var reduction = useBortz ? athlete.BortzAgeReduction : athlete.AgeReduction;
            if (!athlete.DobUtc.HasValue || count < 2 || reduction is not { } ageReduction || !double.IsFinite(ageReduction) ||
                Improvement(athlete, useBortz) is not { } improvement || !double.IsFinite(improvement)) continue;

            if (holdersOnly)
            {
                // Only negative scores earn the badge. All ties share it.
                if (improvement >= 0 || improvement > best) continue;
                if (improvement < best)
                {
                    best = improvement;
                    candidates.Clear();
                }
            }
            candidates.Add((athlete, improvement, ageReduction));
        }
        if (holdersOnly && candidates.Count == 0) return [];
        return candidates.OrderBy(row => row.Improvement)
            .ThenBy(row => row.AgeReduction)
            .ThenBy(row => row.Stats.DobUtc!.Value)
            .ThenBy(row => row.Stats.Name, StringComparer.Ordinal)
            .Select((row, index) => new AgeImprovementLeaderboardEntry(
                row.Stats.Slug, row.Stats.Name, clock, index + 1,
                row.Improvement, row.AgeReduction))
            .ToList();
    }
}
