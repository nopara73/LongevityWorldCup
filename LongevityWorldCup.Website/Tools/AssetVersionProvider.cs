using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace LongevityWorldCup.Website.Tools;

public sealed class AssetVersionProvider
{
    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;
    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase
        : StringComparer.Ordinal;

    private readonly string _webRootPath;
    private readonly ConcurrentDictionary<string, CacheEntry> _cache = new(PathComparer);

    public AssetVersionProvider(IWebHostEnvironment environment)
    {
        var webRootPath = !string.IsNullOrWhiteSpace(environment.WebRootPath) && Directory.Exists(environment.WebRootPath)
            ? environment.WebRootPath
            : Path.Combine(environment.ContentRootPath, "wwwroot");
        _webRootPath = Path.GetFullPath(webRootPath);
        if (!_webRootPath.EndsWith(Path.DirectorySeparatorChar))
            _webRootPath += Path.DirectorySeparatorChar;
    }

    public string AppendVersion(string assetPath)
    {
        if (string.IsNullOrWhiteSpace(assetPath) || !assetPath.StartsWith('/'))
        {
            return assetPath;
        }

        var fragmentIndex = assetPath.IndexOf('#');
        var resource = fragmentIndex < 0 ? assetPath.AsSpan() : assetPath.AsSpan(0, fragmentIndex);
        var queryIndex = resource.IndexOf('?');
        var cleanPath = queryIndex < 0 ? resource : resource[..queryIndex];
        var relativePath = cleanPath.TrimStart('/').ToString().Replace('/', Path.DirectorySeparatorChar);
        var fullPath = Path.GetFullPath(Path.Combine(_webRootPath, relativePath));

        if (!fullPath.StartsWith(_webRootPath, PathComparison))
        {
            return assetPath;
        }

        var file = new FileInfo(fullPath);
        if (!file.Exists)
            return assetPath;

        var lastWriteUtc = file.LastWriteTimeUtc;
        var length = file.Length;
        if (!_cache.TryGetValue(fullPath, out var entry) || entry.LastWriteUtc != lastWriteUtc || entry.Length != length)
        {
            var replacement = new CacheEntry(lastWriteUtc, length, ComputeHash(fullPath));
            if (entry is null)
                _cache.TryAdd(fullPath, replacement);
            else
                _cache.TryUpdate(fullPath, replacement, entry);
            entry = replacement;
        }

        return string.Concat(resource, queryIndex < 0 ? "?v=" : "&v=", entry.Version, assetPath.AsSpan(resource.Length));
    }

    private static string ComputeHash(string fullPath)
    {
        using var stream = File.OpenRead(fullPath);
        var hash = SHA256.HashData(stream);
        return Convert.ToHexStringLower(hash.AsSpan(0, 8));
    }

    private sealed record CacheEntry(DateTime LastWriteUtc, long Length, string Version);
}
