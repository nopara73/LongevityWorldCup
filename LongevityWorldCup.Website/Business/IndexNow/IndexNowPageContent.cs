using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Middleware;
using System.Collections.Concurrent;

namespace LongevityWorldCup.Website.Business.IndexNow;

// Hash published content bytes, never file/build timestamps or assembly versions.
// Backend source hashes are emitted at build time so Node-free production can detect
// changes to rendering/calculation code without shipping source or reading a Git checkout.
public sealed class IndexNowPageContent(IWebHostEnvironment environment, string? manifestPath = null)
{
    private static readonly Regex Partial = new(@"<!--([A-Z][A-Z-]+)-->", RegexOptions.Compiled);
    private readonly string _webRoot = environment.WebRootPath;
    private readonly string _manifestPath = manifestPath ?? Path.Combine(AppContext.BaseDirectory, "indexnow-content.txt");
    private readonly ConcurrentDictionary<string, (long Length, DateTime ModifiedUtc, string Hash)> _proofHashes = new(StringComparer.Ordinal);

    internal string HashProofs(JsonArray proofs)
    {
        var hashes = new List<string>();
        foreach (var proof in proofs)
        {
            var path = Uri.UnescapeDataString(proof?.GetValue<string>().Split('?')[0] ?? "");
            if (!path.StartsWith("/athletes/", StringComparison.Ordinal) || path.Contains("..", StringComparison.Ordinal) || path.Contains('\\'))
                continue;
            var filePath = Path.GetFullPath(Path.Combine(_webRoot, path.TrimStart('/')));
            var root = Path.GetFullPath(Path.Combine(_webRoot, "athletes")) + Path.DirectorySeparatorChar;
            if (!filePath.StartsWith(root, StringComparison.Ordinal)) continue;
            var file = new FileInfo(filePath);
            if (!file.Exists) continue;
            if (!_proofHashes.TryGetValue(filePath, out var cached) || cached.Length != file.Length || cached.ModifiedUtc != file.LastWriteTimeUtc)
            {
                using var stream = file.OpenRead();
                cached = (file.Length, file.LastWriteTimeUtc, Convert.ToHexStringLower(SHA256.HashData(stream)));
                _proofHashes[filePath] = cached;
            }
            hashes.Add(path + ":" + cached.Hash);
        }
        return Hash(string.Join('\n', hashes.Order(StringComparer.Ordinal)));
    }

    public IReadOnlyDictionary<string, string> Build(IEnumerable<string> paths, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(_webRoot)) throw new DirectoryNotFoundException(_webRoot);
        // A missing manifest is an incomplete deployment, not a change/removal of every page.
        var backend = File.ReadAllLines(_manifestPath).Order(StringComparer.Ordinal)
            .Select(line => (Group: line.Split('|', 2)[0], Line: line)).ToArray();
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var templates = new Dictionary<string, (string HashEntry, string[] Partials)?>(StringComparer.Ordinal);
        var pageHashes = new Dictionary<(string? Template, PageDependencies Dependencies), string?>();
        foreach (var path in paths.Distinct(StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var route = SitemapService.StaticRoutes.FirstOrDefault(route => route.Path == path);
            var template = route?.RelativeFilePath;
            if (RouteCanonicalization.TryGetPage(path, out var page)) template = page.TemplatePath.TrimStart('/');
            else if (path.StartsWith("/athlete/", StringComparison.Ordinal)) template = "index.html";
            else if (path.StartsWith("/league/", StringComparison.Ordinal) || path.StartsWith("/flag/", StringComparison.Ordinal))
                template = "leaderboard/leaderboard.html";

            var dependencies = PageDependencies.For(path);
            if (!pageHashes.TryGetValue((template, dependencies), out var hash))
            {
                hash = HashPage(template, dependencies);
                pageHashes.Add((template, dependencies), hash);
            }
            if (hash is not null) result[path] = hash;
        }
        return result;

        string? HashPage(string? template, PageDependencies dependencies)
        {
            var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
            if (template is not null && !AddTemplate(template, files)) return null;
            if (template?.EndsWith(".html", StringComparison.Ordinal) == true)
            {
                AddTemplate("partials/head.html", files);
                // Dynamically injected profile dialogs and leaderboard modules are shared dependencies.
                if (dependencies.Ranking) AddTemplate("partials/leaderboard-content.html", files);
            }

            var parts = files.Values.Concat(backend.Where(entry => dependencies.Includes(entry.Group)).Select(entry => entry.Line));
            return Hash(string.Join('\n', parts));
        }

        bool AddTemplate(string relativePath, SortedDictionary<string, string> files)
        {
            if (!templates.TryGetValue(relativePath, out var template))
            {
                template = ReadTemplate(relativePath);
                templates.Add(relativePath, template);
            }
            if (template is not { } entry) return false;
            if (files.TryAdd(relativePath, entry.HashEntry))
            {
                foreach (var partial in entry.Partials) AddTemplate(partial, files);
            }
            return true;
        }
    }

    private (string HashEntry, string[] Partials)? ReadTemplate(string relativePath)
    {
        var path = Path.Combine(_webRoot, relativePath);
        if (!File.Exists(path)) return null;
        var content = File.ReadAllText(path);
        var partials = Partial.Matches(content)
            .Select(match => "partials/" + match.Groups[1].Value.ToLowerInvariant() + ".html").ToArray();
        return (relativePath + ":" + Hash(content.Replace("\r\n", "\n", StringComparison.Ordinal)), partials);
    }

    private readonly record struct PageDependencies(bool Html, bool Ranking, bool Events, bool Challenge, bool Pheno, bool Bortz, bool Api)
    {
        public static PageDependencies For(string path)
        {
            var profile = path.StartsWith("/athlete/", StringComparison.Ordinal);
            var ranking = path is "/" or "/leaderboard" || profile || path.StartsWith("/league/", StringComparison.Ordinal)
                || path.StartsWith("/flag/", StringComparison.Ordinal) || path.StartsWith("/ai/", StringComparison.Ordinal);
            return new(Html: !path.Contains('.') || path == "/swagger/index.html", Ranking: ranking,
                Events: path is "/" or "/events" || profile, Challenge: path == "/longevitymaxxing",
                Pheno: ranking || path == "/pheno-age", Bortz: ranking || path == "/bortz-age",
                Api: path.StartsWith("/swagger", StringComparison.Ordinal));
        }

        public bool Includes(string group) => group switch
        {
            "html" => Html, "ranking" => Ranking, "events" => Events, "challenge" => Challenge,
            "pheno" => Pheno, "bortz" => Bortz, "api" => Api,
            _ => false
        };
    }

    internal static string Hash(string content) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
}
