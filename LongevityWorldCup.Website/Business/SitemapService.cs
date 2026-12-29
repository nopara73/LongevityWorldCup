using System.Globalization;
using System.Text;
using System.Xml;
using LongevityWorldCup.Website.ChatGpt;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

public sealed class SitemapService(LeaderboardFactsService leaderboardFacts, PublicContentFreshness freshness, EventDataService? events = null)
{
    public const string SiteBaseUrl = "https://longevityworldcup.com";
    private const string SitemapNamespace = "http://www.sitemaps.org/schemas/sitemap/0.9";

    public static readonly IReadOnlyList<SitemapRoute> StaticRoutes =
    [
        new("/", "index.html", "daily", 1.0m),
        new("/contribute", "index.html", "monthly", 0.6m),
        new("/leaderboard", "leaderboard/leaderboard.html", "daily", 0.9m),
        new("/longevitymaxxing", "longevitymaxxing/longevitymaxxing.html", "daily", 0.7m),
        new("/events", "event-board/event-board.html", "daily", 0.8m),
        new("/stories", "misc-pages/stories.html", "weekly", 0.7m),
        new("/media", "misc-pages/media.html", "monthly", 0.6m),
        new("/about", "misc-pages/about.html", "monthly", 0.6m),
        new("/history", "misc-pages/history.html", "monthly", 0.6m),
        new("/rejuvenation-olympics", "misc-pages/rejuvenation-olympics.html", "monthly", 0.7m),
        new("/ruleset", "misc-pages/ruleset.html", "weekly", 0.7m),
        new("/pheno-age", "onboarding/pheno-age.html", "monthly", 0.7m),
        new("/bortz-age", "onboarding/bortz-age.html", "monthly", 0.7m),
        new("/privacy", "privacy-policy.html", "yearly", 0.3m),
        new("/plugin/support", "misc-pages/plugin-support.html", "monthly", 0.3m),
        new("/plugin/terms", "misc-pages/plugin-terms.html", "monthly", 0.3m),
        new("/llms.txt", null, "weekly", 0.2m),
        new("/llms-full.txt", null, "weekly", 0.2m),
        new("/.well-known/agent-card.json", null, "weekly", 0.2m),
        new(McpDiscovery.CatalogPath, null, "weekly", 0.2m),
        new(McpDiscovery.CardPath, null, "weekly", 0.2m),
        new(McpDiscovery.ManifestPath, null, "weekly", 0.2m),
        new("/ai/leaderboard.md", null, "daily", 0.5m),
        new("/ai/athlete-names.md", null, "daily", 0.4m),
        new("/swagger/index.html", null, "weekly", 0.3m),
        .. LeaderboardViewCatalog.Views.Where(view => view.Slug != "ultimate")
            .Select(view => new SitemapRoute(view.MarkdownPath, null, "daily", 0.3m))
    ];

    public static readonly IReadOnlyList<string> PublicLeaguePaths =
    [
        "/league/amateur",
        "/league/mens",
        "/league/womens",
        "/league/open",
        "/league/16th-century",
        "/league/silent-generation",
        "/league/baby-boomers",
        "/league/gen-x",
        "/league/millennials",
        "/league/gen-z",
        "/league/gen-alpha",
        "/league/prosperan",
        "/league/bortz",
        "/league/pheno",
        "/league/improvement",
        "/league/bortz-improvement",
        "/league/crowd"
    ];

    internal sealed record Document(string Xml, ReadOnlyMemory<byte> Content, string ETag);
    private sealed record PublishedSitemap(LeaderboardFactsService.FactsSnapshot Facts,
        IReadOnlyDictionary<string, DateTimeOffset?> Dates, EventDataService.PublicFeedSnapshot? Feed, Document Document);
    private PublishedSitemap? _published;

    public string BuildXml() => GetDocument().Xml;

    internal Document GetDocument()
    {
        var (facts, documents) = leaderboardFacts.CaptureCatalog();
        var dates = freshness.RequestPageDates();
        var feed = events?.PublicFeed;
        var current = Volatile.Read(ref _published);
        if (current is not null && ReferenceEquals(current.Facts, facts) &&
            ReferenceEquals(current.Dates, dates) && ReferenceEquals(current.Feed, feed))
            return current.Document;

        DateTime? Modified(string path) => dates.GetValueOrDefault(
            "page:" + SiteBaseUrl + new PathString(NormalizePath(path)).ToUriComponent())?.UtcDateTime;

        var entries = StaticRoutes.Select(route => new SitemapUrlEntry(route.Path,
            documents.TryGetValue(route.Path, out var document) ? document.LastModifiedUtc?.UtcDateTime : Modified(route.Path),
            route.ChangeFrequency, route.Priority)).ToList();
        var snapshot = facts.Leaderboard;
        foreach (var path in PublicLeaguePaths)
            entries.Add(new SitemapUrlEntry(path, Modified(path), "daily", 0.8m));
        var archives = facts.ArchivesByPath;
        var flags = snapshot.Rows.Select(row => row.Flag).Concat(archives.Values.Select(profile => profile["Flag"]?.GetValue<string>()));
        foreach (var flag in FlagRouteCatalog.BuildRoutes(flags))
            entries.Add(new SitemapUrlEntry(flag.Path, Modified(flag.Path), "daily", 0.7m));
        foreach (var row in snapshot.Rows)
            entries.Add(new SitemapUrlEntry(row.AthletePath, Modified(row.AthletePath), "weekly", 0.6m));
        foreach (var path in archives.Keys)
            entries.Add(new SitemapUrlEntry(path, Modified(path), "yearly", 0.4m));
        if (feed is not null)
            foreach (var slug in feed.Highlights.Keys)
            {
                var path = HighlightArticle.PathFor(slug);
                entries.Add(new SitemapUrlEntry(path, Modified(path), "monthly", 0.6m));
            }
        var xml = BuildXml(entries);
        var bytes = Encoding.UTF8.GetBytes(xml);
        var publication = new Document(xml, bytes, PublicGetCacheHeaders.BuildWeakContentETag(bytes));
        Volatile.Write(ref _published, new PublishedSitemap(facts, dates, feed, publication));
        return publication;
    }

    public DateTime? GetLastModifiedUtcForPath(string path) => freshness.GetLastModifiedUtc(NormalizePath(path));

    public static string BuildXml(IEnumerable<SitemapUrlEntry> entries)
    {
        var newestByPath = new Dictionary<string, SitemapUrlEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry.Path)) continue;
            var path = NormalizePath(entry.Path);
            if (newestByPath.TryGetValue(path, out var previous) &&
                Nullable.Compare(entry.LastModifiedUtc, previous.LastModifiedUtc) <= 0) continue;
            newestByPath[path] = entry.Path == path ? entry : entry with { Path = path };
        }

        var xml = new StringBuilder();
        xml.AppendLine("""<?xml version="1.0" encoding="UTF-8"?>""");
        using (var writer = XmlWriter.Create(xml, new XmlWriterSettings { Indent = true, OmitXmlDeclaration = true }))
        {
            writer.WriteStartElement("urlset", SitemapNamespace);
            foreach (var entry in newestByPath.Values.OrderBy(e => RouteOrder(e.Path)).ThenBy(e => e.Path, StringComparer.OrdinalIgnoreCase))
            {
                writer.WriteStartElement("url", SitemapNamespace);
                writer.WriteElementString("loc", SitemapNamespace, SiteBaseUrl + entry.Path);
                if (entry.LastModifiedUtc is { } modified)
                    writer.WriteElementString("lastmod", SitemapNamespace, modified.ToString("yyyy-MM-ddTHH:mm:ss'Z'", CultureInfo.InvariantCulture));
                writer.WriteStartElement("changefreq", SitemapNamespace);
                if (entry.ChangeFrequency is not null) writer.WriteString(entry.ChangeFrequency);
                writer.WriteEndElement();
                writer.WriteElementString("priority", SitemapNamespace, entry.Priority.ToString("0.0", CultureInfo.InvariantCulture));
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
        }
        return xml.ToString();
    }

    private static string NormalizePath(string path)
    {
        var normalized = path.Trim().TrimEnd('/');
        if (normalized.Length == 0) return "/";
        return (normalized.StartsWith('/') ? normalized : "/" + normalized).ToLowerInvariant();
    }

    private static int RouteOrder(string path)
    {
        if (string.Equals(path, "/", StringComparison.Ordinal)) return 0;
        if (string.Equals(path, "/leaderboard", StringComparison.OrdinalIgnoreCase)) return 1;
        if (path.StartsWith("/league/", StringComparison.OrdinalIgnoreCase)) return 2;
        if (path.StartsWith("/flag/", StringComparison.OrdinalIgnoreCase)) return 3;
        if (path.StartsWith("/athlete/", StringComparison.OrdinalIgnoreCase)) return 4;
        if (path.StartsWith("/ai/", StringComparison.OrdinalIgnoreCase)) return 6;
        return 5;
    }
}

public sealed record SitemapRoute(
    string Path,
    string? RelativeFilePath,
    string ChangeFrequency,
    decimal Priority);

public sealed record SitemapUrlEntry(
    string Path,
    DateTime? LastModifiedUtc,
    string ChangeFrequency,
    decimal Priority);
