using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace LongevityWorldCup.Website.Tools;

public static class PublicGetCacheHeaders
{
    public const int StaticReferenceMaxAgeSeconds = 86_400;
    public const string StaticReferenceCacheControl = "public,max-age=86400,stale-while-revalidate=604800";

    public const int AthleteSnapshotMaxAgeSeconds = 60;
    public const string AthleteSnapshotCacheControl = "public,max-age=60,must-revalidate";

    public const int BitcoinUsdMaxAgeSeconds = 60;
    public const string BitcoinUsdCacheControl = "public,max-age=60,must-revalidate";

    public const int BitcoinTotalReceivedMaxAgeSeconds = 180;
    public const string BitcoinTotalReceivedCacheControl = "public,max-age=180,must-revalidate";

    public const int AiFactsMaxAgeSeconds = 300;
    public const string AiFactsCacheControl = "public,max-age=300,must-revalidate";

    public static string BuildWeakContentETag(string content)
        => WeakTag(ContentHash.Sha256Hex(content));

    internal static string BuildWeakJsonETag<T>(T value)
        => BuildWeakContentETag(JsonSerializer.SerializeToUtf8Bytes(value));

    internal static string BuildWeakJsonETag(JsonArray? athletes)
    {
        // Direct serialization is cheaper for small collections. Stream a full roster into SHA-256.
        if (athletes is not { Count: >= 32 }) return BuildWeakJsonETag<JsonArray?>(athletes);
        using var hash = SHA256.Create();
        using (var stream = new CryptoStream(Stream.Null, hash, CryptoStreamMode.Write))
            JsonSerializer.Serialize(stream, athletes);
        return WeakTag(Convert.ToHexStringLower(hash.Hash!));
    }

    internal static string BuildWeakContentETag(ReadOnlySpan<byte> content)
        => WeakTag(ContentHash.Sha256Hex(content));

    private static string WeakTag(string digest) => $"W/\"sha256-{digest}\"";

    public static void Apply(HttpResponse response, string cacheControl, int maxAgeSeconds, string? eTag = null, DateTimeOffset? lastModified = null)
    {
        response.Headers[HeaderNames.CacheControl] = cacheControl;
        response.Headers[HeaderNames.Expires] = DateTimeOffset.UtcNow.AddSeconds(maxAgeSeconds).ToString("R");

        if (!string.IsNullOrWhiteSpace(eTag))
            response.Headers[HeaderNames.ETag] = eTag;

        if (lastModified.HasValue)
            response.Headers[HeaderNames.LastModified] = lastModified.Value.UtcDateTime.ToString("R");
    }

    public static bool RequestHasMatchingETag(IHeaderDictionary headers, string eTag)
    {
        if (!headers.TryGetValue(HeaderNames.IfNoneMatch, out var ifNoneMatchValues))
            return false;

        // Most clients send back the exact validator from the previous response.
        if (ifNoneMatchValues.Count == 1 && string.Equals(ifNoneMatchValues[0], eTag, StringComparison.Ordinal))
            return true;

        if (!EntityTagHeaderValue.TryParse(eTag, out var current) ||
            !EntityTagHeaderValue.TryParseList(ifNoneMatchValues, out var candidates))
            return false;

        foreach (var candidate in candidates)
            if (candidate.Equals(EntityTagHeaderValue.Any) || candidate.Compare(current, useStrongComparison: false))
                return true;
        return false;
    }
}
