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
        {
            _cache.TryRemove(fullPath, out _);
            return assetPath;
        }

        var lastWriteUtc = file.LastWriteTimeUtc;
        var length = file.Length;
        if (!_cache.TryGetValue(fullPath, out var entry) || entry.LastWriteUtc != lastWriteUtc || entry.Length != length)
        {
            CacheEntry replacement;
            try
            {
                using var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                replacement = new CacheEntry(File.GetLastWriteTimeUtc(stream.SafeFileHandle), stream.Length,
                    Convert.ToHexStringLower(SHA256.HashData(stream).AsSpan(0, 8)));
            }
            catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                _cache.TryRemove(fullPath, out _);
                return assetPath;
            }
            if (entry is null)
                _cache.TryAdd(fullPath, replacement);
            else
                _cache.TryUpdate(fullPath, replacement, entry);
            entry = replacement;
        }

        return string.Concat(resource, queryIndex < 0 ? "?v=" : "&v=", entry.Version, assetPath.AsSpan(resource.Length));
    }

    private sealed record CacheEntry(DateTime LastWriteUtc, long Length, string Version);
}
