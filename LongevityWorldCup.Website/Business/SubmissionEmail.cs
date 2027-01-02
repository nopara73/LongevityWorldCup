using System.Collections.Frozen;
using System.ComponentModel.DataAnnotations;
using System.Globalization;

namespace LongevityWorldCup.Website.Business;

internal static class SubmissionEmail
{
    private static readonly EmailAddressAttribute Validator = new();
    private static readonly IdnMapping Idn = new();

    // Match exact domains. Private relays, customer domains and random-looking local parts are legitimate.
    private static readonly FrozenSet<string> BlockedInboxDomains =
        File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Business", "DisposableEmailDomains.txt"))
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith('#'))
            .ToFrozenSet(StringComparer.OrdinalIgnoreCase);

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

    internal static bool IsBlocked(string? normalized)
    {
        if (normalized is null) return false;
        var at = normalized.LastIndexOf('@');
        if (at <= 0) return false;

        var domain = normalized[(at + 1)..].Trim();
        if (!System.Text.Ascii.IsValid(domain))
        {
            // Match equivalent internationalized spellings without changing the address we store.
            try { domain = Idn.GetAscii(domain); }
            catch (ArgumentException) { return false; }
        }
        return BlockedInboxDomains.Contains(domain.TrimEnd('.'));
    }
}
