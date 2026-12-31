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

    internal static bool IsBlocked(string? normalized, string? name = null, string? displayName = null)
    {
        if (normalized is null || !normalized.TrimEnd('.').EndsWith("@maildrop.cc", StringComparison.OrdinalIgnoreCase))
            return false;

        // The same submissions also use a rotating mailbox with the marker in the name.
        return normalized.TrimStart('"').StartsWith("leop", StringComparison.OrdinalIgnoreCase) ||
            IsProbeName(name) || IsProbeName(displayName);
    }

    private static bool IsProbeName(string? name)
    {
        const string prefix = "leop";
        const string suffix = "probe";
        var text = name.AsSpan().Trim();
        return text.Length > prefix.Length + suffix.Length &&
            text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && char.IsWhiteSpace(text[prefix.Length]) &&
            text.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) && char.IsWhiteSpace(text[^(suffix.Length + 1)]);
    }
}
