using System.Net;
using System.Xml.Linq;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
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
        "/llms.txt",
        "/server.json",
        "/privacy",
        "/plugin/support",
        "/plugin/terms",
        "/pheno-age",
        "/bortz-age",
        "/longevitymaxxing",
        "/athlete/martin-helstab",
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
    public async Task SitemapValidatorDescribesTheXmlForGetAndHead()
    {
        using var client = sharedFactory.CreateClient();
        using var response = await client.GetAsync("/sitemap.xml");
        var xml = await response.Content.ReadAsStringAsync();
        var tag = response.Headers.ETag;
        Assert.NotNull(tag);
        Assert.Equal(PublicGetCacheHeaders.BuildWeakContentETag(xml), tag.ToString());

        using var headRequest = new HttpRequestMessage(HttpMethod.Head, "/sitemap.xml");
        using var head = await client.SendAsync(headRequest);
        Assert.Equal(HttpStatusCode.OK, head.StatusCode);
        Assert.Equal(response.Content.Headers.ContentLength, head.Content.Headers.ContentLength);
        Assert.Equal(tag, head.Headers.ETag);
        Assert.Empty(await head.Content.ReadAsByteArrayAsync());

        foreach (var method in new[] { HttpMethod.Get, HttpMethod.Head })
        {
            using var request = new HttpRequestMessage(method, "/sitemap.xml");
            request.Headers.IfNoneMatch.Add(tag);
            using var conditional = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.NotModified, conditional.StatusCode);
            Assert.Equal(tag, conditional.Headers.ETag);
            Assert.Equal(response.Headers.CacheControl, conditional.Headers.CacheControl);
            Assert.Empty(await conditional.Content.ReadAsByteArrayAsync());
        }

        using var unsupported = await client.PostAsync("/sitemap.xml", null);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, unsupported.StatusCode);
        Assert.Equal(["GET", "HEAD"], unsupported.Content.Headers.Allow);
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
        Assert.DoesNotContain("helstab-kihivas", xml);
        foreach (var calculator in new[] { "/pheno-age", "/bortz-age" })
            Assert.DoesNotContain(locations, url => url.StartsWith("https://longevityworldcup.com" + calculator + "?", StringComparison.Ordinal));
        Assert.DoesNotContain("https://longevityworldcup.com/ai/index.md", locations);
        Assert.DoesNotContain("https://longevityworldcup.com/.well-known/mcp.json", locations);
    }

    [Theory]
    [InlineData("/ai/index.md", "/llms.txt")]
    [InlineData("/.well-known/mcp.json", "/server.json")]
    [InlineData("/llms-full.txt", "/llms-full.txt")]
    [InlineData("/ai/league/pheno.md", "/ai/league/pheno.md")]
    [InlineData("/ai/athlete/ron-lugbill.md", "/ai/athlete/ron-lugbill.md")]
    public async Task MachineDocuments_IdentifyOneCanonicalUrlWithoutRedirecting(string path, string canonical)
    {
        using var client = sharedFactory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var expectedLink = $"<https://longevityworldcup.com{canonical}>; rel=\"canonical\"";
        using var target = await client.GetAsync(canonical);
        Assert.Equal(HttpStatusCode.OK, target.StatusCode);
        Assert.Equal(expectedLink, Assert.Single(target.Headers.GetValues("Link")));

        var variant = path + "?ref=test";
        using var get = await client.GetAsync(variant);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        Assert.Equal(await target.Content.ReadAsByteArrayAsync(), await get.Content.ReadAsByteArrayAsync());
        Assert.Equal(expectedLink, Assert.Single(get.Headers.GetValues("Link")));
        using var head = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, variant));
        Assert.Equal(HttpStatusCode.OK, head.StatusCode);
        Assert.Equal(expectedLink, Assert.Single(head.Headers.GetValues("Link")));
        using var request = new HttpRequestMessage(HttpMethod.Get, variant);
        request.Headers.IfNoneMatch.Add(get.Headers.ETag!);
        using var unchanged = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotModified, unchanged.StatusCode);
        Assert.Equal(expectedLink, Assert.Single(unchanged.Headers.GetValues("Link")));
    }
}
