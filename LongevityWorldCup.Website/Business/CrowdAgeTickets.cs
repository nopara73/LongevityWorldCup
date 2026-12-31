using System.Net;
using System.Security.Cryptography;
using System.Text;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.DataProtection;

namespace LongevityWorldCup.Website.Business;

public sealed class CrowdAgeTickets(IDataProtectionProvider protection, DatabaseManager database)
{
    private const string CookieName = "LwcGuessBrowser";
    private readonly ITimeLimitedDataProtector _tickets = protection.CreateProtector("CrowdAge.Ticket.v1")
        .ToTimeLimitedDataProtector();
    private readonly Lazy<byte[]> _secret = new(() => LoadSecret(database.DbPath + ".crowd-key"));

    internal string Issue(HttpContext context, string slug, string imageId)
    {
        if (!ReadBrowser(context, out var browser))
        {
            browser = Guid.NewGuid();
            context.Response.Cookies.Append(CookieName, browser.ToString("N"), new CookieOptions
            {
                HttpOnly = true, Secure = context.Request.IsHttps, SameSite = SameSiteMode.Strict,
                Path = "/api/Guess", MaxAge = TimeSpan.FromDays(365)
            });
        }

        // Preview tickets give the same game experience, but cannot be moved
        // to a different connection and redeemed for a counted vote.
        var binding = Binding(browser, slug, imageId);
        if (VotingAddress(context) is null) binding = "preview:" + binding;
        return _tickets.Protect(binding, TimeSpan.FromMinutes(5));
    }

    internal readonly record struct Voter(string Source, Guid Browser);

    internal Voter? Verify(HttpContext context, string slug, string imageId)
    {
        if (VotingAddress(context) is not { } ip) return null;
        var ticket = context.Request.Headers["X-Guess-Ticket"].ToString();
        if (ticket.Length is 0 or > 1024 || !ReadBrowser(context, out var browser)) return null;
        try
        {
            if (_tickets.Unprotect(ticket) != Binding(browser, slug, imageId)) return null;
        }
        catch (CryptographicException) { return null; }

        var digest = HMACSHA256.HashData(_secret.Value, Encoding.UTF8.GetBytes($"ip:{ip}"));
        return new Voter(Convert.ToHexString(digest), browser);
    }

    private static IPAddress? VotingAddress(HttpContext context)
    {
        // The onion listeners always forward a loopback address. Cloudflare
        // reports Tor exits visiting the public site with country code T1.
        var ip = ClientIdentifier.Address(context);
        if (ip is null || IPAddress.IsLoopback(ip) ||
            context.Request.Host.Host.TrimEnd('.').EndsWith(".onion", StringComparison.OrdinalIgnoreCase) ||
            context.Request.Headers["CF-IPCountry"].Any(value => string.Equals(value?.Trim(), "T1", StringComparison.OrdinalIgnoreCase)))
            return null;
        return ip;
    }

    private static bool ReadBrowser(HttpContext context, out Guid browser)
        => Guid.TryParseExact(context.Request.Cookies[CookieName], "N", out browser) && browser != Guid.Empty;

    private static string Binding(Guid browser, string slug, string imageId)
        => $"{browser:N}:{slug.ToLowerInvariant()}:{imageId}";

    // Keep the IP pseudonymization key separate from the vote database, across releases.
    private static byte[] LoadSecret(string path)
    {
        if (!File.Exists(path))
        {
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = PrivateFiles.CreateNew(temp))
                    stream.Write(RandomNumberGenerator.GetBytes(32));
                try { File.Move(temp, path); }
                catch (IOException) when (File.Exists(path)) { }
            }
            finally { File.Delete(temp); }
        }
        var key = File.ReadAllBytes(path);
        return key.Length == 32 ? key : throw new InvalidDataException("Invalid Crowd Age key.");
    }
}
