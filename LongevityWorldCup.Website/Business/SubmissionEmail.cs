using System.ComponentModel.DataAnnotations;
using System.Globalization;

namespace LongevityWorldCup.Website.Business;

internal static class SubmissionEmail
{
    private static readonly EmailAddressAttribute Validator = new();
    private static readonly IdnMapping Idn = new();

    // Match exact domains. Private relays, customer domains and random-looking local parts are legitimate.
    private static readonly HashSet<string> BlockedInboxDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "harakirimail.com", "inboxkitten.com", "mailcatch.com", "maildrop.cc",
        "mailforspam.com", "mailinator.com", "mailnesia.com", "yopmail.com",
        // Tempr.email offers both public and password-protected inboxes. Only public ones here.
        "tempr.email", "trashmailr.com", "discard.email", "discardmail.com",
        "spambog.com", "spambog.ru", "0815.ru", "freundin.ru",
        // Public address selector at guerrillamail.com
        "grr.la", "guerrillamail.biz", "guerrillamail.com", "guerrillamail.de",
        "guerrillamail.info", "guerrillamail.net", "guerrillamail.org",
        "guerrillamailblock.com", "pokemail.net", "sharklasers.com", "spam4.me",
        // Expiring inboxes at fex.plus
        "mailto.plus", "fexpost.com", "fexbox.org", "mailbox.in.ua",
        // Expiring inboxes at temp-mail.io
        "bwmyga.com", "ooynib.com", "ripelane.com", "tanpony.com",
        // Disposable inbox used for Challenge signups
        "replyloop.com",
        // Confirmed campaign submissions
        "leop-probe.io"
    };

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
