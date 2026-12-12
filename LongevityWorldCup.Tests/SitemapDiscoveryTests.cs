using System.Net;
using System.Xml.Linq;
using System.Runtime.CompilerServices;
using LongevityWorldCup.Website.Business;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace LongevityWorldCup.Tests;


[Collection(HttpTestCollections.ReadOnly)]
public sealed class SitemapDiscoveryTests(TestWebApplicationFactory sharedFactory)
{
    private static readonly string[] ExpectedPublicPaths =
    [
        "/",
        "/leaderboard",
        "/swagger/index.html",
        "/privacy",
        "/flag/hungary",
        "/athlete/michael-lustgarten",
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

    [Fact]
    public void BuildXml_NormalizesAndDeduplicatesRoutesUsingNewestLastModified()
    {
        var xml = SitemapService.BuildXml(
        [
            new SitemapUrlEntry("/Leaderboard/", new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc), "weekly", 0.1m),
            new SitemapUrlEntry("leaderboard", new DateTime(2026, 5, 30, 0, 0, 0, DateTimeKind.Utc), "daily", 0.9m),
            new SitemapUrlEntry("/league/Amateur/", new DateTime(2026, 5, 20, 0, 0, 0, DateTimeKind.Utc), "daily", 0.8m),
            new SitemapUrlEntry("/league/amateur", new DateTime(2026, 5, 21, 0, 0, 0, DateTimeKind.Utc), "daily", 0.8m),
            new SitemapUrlEntry("///", null, "daily", 1m)
        ]);

        var doc = XDocument.Parse(xml);
        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        var urls = doc.Descendants(ns + "url")
            .Select(url => new
            {
                Loc = url.Element(ns + "loc")?.Value,
                LastModified = url.Element(ns + "lastmod")?.Value
            })
            .ToList();

        var leaderboard = Assert.Single(urls, url => url.Loc == "https://longevityworldcup.com/leaderboard");
        Assert.Equal("2026-05-30T00:00:00Z", leaderboard.LastModified);
        var amateur = Assert.Single(urls, url => url.Loc == "https://longevityworldcup.com/league/amateur");
        Assert.Equal("2026-05-21T00:00:00Z", amateur.LastModified);
        Assert.Equal(["https://longevityworldcup.com/", leaderboard.Loc, amateur.Loc], urls.Select(url => url.Loc));
    }

    [Fact]
    public async Task SitemapEndpoint_ReturnsXmlWithShortPublicCacheHeaders()
    {
        using var client = sharedFactory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using var response = await client.GetAsync("/sitemap.xml");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/xml", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("utf-8", response.Content.Headers.ContentType?.CharSet);
        Assert.True(response.Headers.CacheControl?.Public);
        Assert.Equal(TimeSpan.FromMinutes(5), response.Headers.CacheControl?.MaxAge);
        Assert.True(response.Headers.CacheControl?.MustRevalidate);

        var xml = await response.Content.ReadAsStringAsync();
        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        var locations = XDocument.Parse(xml).Elements(ns + "urlset").Elements(ns + "url")
            .Elements(ns + "loc").Select(location => location.Value).ToArray();
        foreach (var path in ExpectedPublicPaths)
            Assert.Single(locations, location => location == "https://longevityworldcup.com" + path);
    }

    [Fact]
    public void Robots_AllowsPublicLeagueFlagAndAthleteRoutes()
    {
        var robotsPath = FindRepoFile(Path.Combine("LongevityWorldCup.Website", "wwwroot", "robots.txt"));
        var robots = File.ReadAllLines(robotsPath);

        Assert.Contains("Allow: /league/", robots);
        Assert.Contains("Allow: /flag/", robots);
        Assert.Contains("Allow: /athlete/", robots);
        Assert.Contains("Allow: /swagger", robots);
        Assert.DoesNotContain("Disallow: /league/", robots);
        Assert.DoesNotContain("Disallow: /flag/", robots);
        Assert.DoesNotContain("Disallow: /athlete/", robots);
    }

    [Fact]
    public void Robots_AllowsGptBotAndMachineDiscoveryResources()
    {
        var robotsPath = FindRepoFile(Path.Combine("LongevityWorldCup.Website", "wwwroot", "robots.txt"));
        var robots = File.ReadAllText(robotsPath);

        Assert.Contains("User-agent: GPTBot", robots);
        Assert.Contains("Allow: /llms.txt", robots);
        Assert.Contains("Allow: /llms-full.txt", robots);
        Assert.Contains("Allow: /.well-known/agent-card.json", robots);
        Assert.Contains("Allow: /ai/index.md", robots);
        Assert.Contains("Allow: /swagger", robots);
    }

    [Fact]
    public void HeadPartial_ExposesMachineDiscoveryLinks()
    {
        var headPath = FindRepoFile(Path.Combine("LongevityWorldCup.Website", "wwwroot", "partials", "head.html"));
        var head = File.ReadAllText(headPath);

        Assert.Contains("rel=\"llms-full\"", head);
        Assert.Contains("rel=\"agent-manifest\"", head);
        Assert.Contains("rel=\"api\"", head);
        Assert.Contains("rel=\"service-desc\"", head);
    }

    [Fact]
    public async Task LlmsDocuments_DescribeDefinitionAndPrivacy()
    {
        using var client = sharedFactory.CreateClient();
        var llms = await client.GetStringAsync("/llms.txt");
        var llmsFull = await client.GetStringAsync("/llms-full.txt");

        Assert.Contains("## Definition", llms);
        Assert.Contains("https://longevityworldcup.com/privacy", llms);
        Assert.Contains("## Definition", llmsFull);
        Assert.Contains("## Positioning Notes", llmsFull);
        Assert.Contains("https://longevityworldcup.com/privacy", llmsFull);
    }

    private static string FindRepoFile(string relativePath, [CallerFilePath] string sourceFilePath = "")
    {
        var startDirectory = Path.GetDirectoryName(sourceFilePath) ?? AppContext.BaseDirectory;
        var current = new DirectoryInfo(startDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine(current.FullName, relativePath);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            current = current.Parent;
        }

        throw new FileNotFoundException($"Could not find {relativePath} from {startDirectory}.");
    }
}
