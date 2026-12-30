using System.ComponentModel.DataAnnotations;

namespace LongevityWorldCup.Website.Business;

internal static class SubmissionEmail
{
    private static readonly EmailAddressAttribute Validator = new();

    internal static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var email = input.Trim();
        var start = email.IndexOf('<');
        var end = start < 0 ? -1 : email.IndexOf('>', start + 1);
        if (end > start)
            email = email[(start + 1)..end].Trim();

        if (email.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
            email = email["mailto:".Length..].Split('?', 2)[0].Trim();

        return Validator.IsValid(email) ? email : null;
    }

    // Limit the block to the recurring submission pattern, including tagged aliases.
    internal static bool IsBlocked(string? normalized) =>
        normalized is not null &&
        normalized.TrimStart('"').StartsWith("leop", StringComparison.OrdinalIgnoreCase) &&
        normalized.TrimEnd('.').EndsWith("@maildrop.cc", StringComparison.OrdinalIgnoreCase);
}
