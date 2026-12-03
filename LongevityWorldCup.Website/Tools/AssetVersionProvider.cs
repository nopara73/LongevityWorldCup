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
    private readonly FileContentHashCache _cache = new(PathComparer);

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

        var hash = _cache.GetHash(fullPath);
        return hash is null ? assetPath
            : string.Concat(resource, queryIndex < 0 ? "?v=" : "&v=", hash.AsSpan(0, 16), assetPath.AsSpan(resource.Length));
    }
}
