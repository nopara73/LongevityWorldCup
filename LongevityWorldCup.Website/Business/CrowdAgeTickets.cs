using System.Net;
using System.Security.Cryptography;
using System.Text;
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

        return _tickets.Protect(Binding(browser, slug, imageId), TimeSpan.FromMinutes(5));
    }

    internal readonly record struct Voter(string Source, Guid Browser);

    internal Voter? Verify(HttpContext context, string slug, string imageId)
    {
        var ticket = context.Request.Headers["X-Guess-Ticket"].ToString();
        if (ticket.Length is 0 or > 1024 || !ReadBrowser(context, out var browser)) return null;
        try
        {
            if (_tickets.Unprotect(ticket) != Binding(browser, slug, imageId)) return null;
        }
        catch (CryptographicException) { return null; }

        // ForwardedHeaders already consumed the one trusted nginx hop. Never trust
        // extra client headers. The onion listener has one shared loopback address.
        var ip = context.Connection.RemoteIpAddress;
        if (ip?.IsIPv4MappedToIPv6 == true) ip = ip.MapToIPv4();
        var source = ip is null || IPAddress.IsLoopback(ip) ? $"browser:{browser:N}" : $"ip:{ip}";
        var digest = HMACSHA256.HashData(_secret.Value, Encoding.UTF8.GetBytes(source));
        return new Voter(Convert.ToHexString(digest), browser);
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
