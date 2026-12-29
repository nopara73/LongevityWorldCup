using System.Globalization;

namespace LongevityWorldCup.Website.Business;

// Shared by submission and the standalone application reviewer.
internal static class BloodDrawRules
{
    internal static bool HasDate(string? date) =>
        DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    // Submissions require yyyy-MM-dd. Approved reports may omit a leading
    // zero or include a time. Keep the day on the report even with an offset.
    internal static DateOnly? ReportDay(string? value)
    {
        var text = value.AsSpan().Trim();
        if (DateOnly.TryParseExact(text, "yyyy-M-d", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            return day;

        // Accept complete local dates in their original culture. Parsing a
        // time alone as today's date would give it a new score every day.
        DateTimeOffset parsed;
        var valid = text.Length > 10 && text[10] == 'T'
            ? DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed)
            : DateTimeOffset.TryParseExact(text, ["d", "D", "g", "G", "f", "F"],
                CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out parsed);
        return valid ? DateOnly.FromDateTime(parsed.Date) : null;
    }

    internal static string? DateKey(string? text) =>
        HasDate(text) ? text : ReportDay(text)?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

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
            if (entry is null || DateKey(dateOf(entry)) is not { } date) continue;
            draws[date] = draws.TryGetValue(date, out var prior) ? overlay(prior, entry) : entry;
        }

        // Only report dates touched by this request. The last submitted date
        // still determines the age difference shown on the review.
        return submitted.Select(entry => DateKey(dateOf(entry)) is { } date && draws.TryGetValue(date, out var draw)
            ? draw : entry).ToArray();
    }
}
