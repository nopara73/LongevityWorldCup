using System.Globalization;

namespace LongevityWorldCup.Website.Business;

// Shared by submission and the standalone application reviewer.
internal static class BloodDrawRules
{
    internal static bool HasDate(string? date) =>
        DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    // Counts are stored as percentages. Allow the rounding error from converting
    // three counts, including 2.1 + 2.2 + 0.7 out of 5, just as on the form.
    internal static bool HasExcessDifferentials(double? lymphocytes, double? neutrophils, double? monocytes) =>
        Math.Max(0, lymphocytes ?? 0) + Math.Max(0, neutrophils ?? 0) + Math.Max(0, monocytes ?? 0)
            > 100 + 2 * (double.BitIncrement(1d) - 1d) * 100;

    internal static IReadOnlyList<T> ForSubmission<T>(IReadOnlyList<T> submitted, IEnumerable<T>? approved,
        Func<T, string?> dateOf, Func<T, T, T> overlay) where T : class
    {
        if (submitted.Count == 0 || (submitted.Count == 1 && approved is null)) return submitted;
        var draws = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var entry in (approved ?? []).Concat(submitted))
        {
            if (entry is null || dateOf(entry) is not { } date || !HasDate(date)) continue;
            draws[date] = draws.TryGetValue(date, out var prior) ? overlay(prior, entry) : entry;
        }

        // Only report dates touched by this request. The last submitted date
        // still determines the age difference shown on the review.
        return submitted.Select(entry => dateOf(entry) is { } date && draws.TryGetValue(date, out var draw)
            ? draw : entry).ToArray();
    }
}
