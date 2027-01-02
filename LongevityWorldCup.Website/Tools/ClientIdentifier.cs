using System.Net;

namespace LongevityWorldCup.Website.Tools;

public static class ClientIdentifier
{
    public const string Unknown = "unknown";

    public static string From(HttpContext context) => Address(context)?.ToString() ?? Unknown;

    // Onion listeners pin Host to the service name. Cloudflare marks Tor exits on the public site.
    internal static bool IsTorRequest(HttpContext context) =>
        context.Request.Host.Host.TrimEnd('.').EndsWith(".onion", StringComparison.OrdinalIgnoreCase) ||
        context.Request.Headers["CF-IPCountry"].Any(value => string.Equals(value?.Trim(), "T1", StringComparison.OrdinalIgnoreCase));

    internal static IPAddress? Address(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // ForwardedHeaders has already applied the single trusted nginx hop.
        // On shared listeners the result can still be loopback. Any remaining
        // forwarding headers belong to the request, not another trusted proxy.
        var ip = context.Connection.RemoteIpAddress;
        if (ip?.IsIPv4MappedToIPv6 == true) ip = ip.MapToIPv4();
        return ip is not null && IPAddress.IsLoopback(ip) ? IPAddress.Loopback : ip;
    }
}
