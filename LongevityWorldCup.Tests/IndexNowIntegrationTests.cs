using System.Net;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Business.IndexNow;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(HttpTestCollections.ReadOnly)]
public sealed class IndexNowIntegrationTests(TestWebApplicationFactory factory)
{
    [Fact]
    public async Task RealPipelineServesExactKeyAndHeadWithoutHtmlOrRedirect()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var store = factory.Services.GetRequiredService<IndexNowStateStore>();
        var path = $"/{store.Key}.txt";
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/plain", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(store.Key, await response.Content.ReadAsStringAsync());
        using var head = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, path));
        Assert.Equal(HttpStatusCode.OK, head.StatusCode);
        Assert.Empty(await head.Content.ReadAsByteArrayAsync());
        Assert.Equal(store.Key.Length, head.Content.Headers.ContentLength);
    }

    [Fact]
    public void CurrentPublicCatalogMatchesSitemapAndUnchangedRescanIsStable()
    {
        var source = factory.Services.GetRequiredService<IndexNowContentSnapshot>();
        var first = source.Build(default);
        var second = source.Build(default);
        Assert.Equal(first, second);
        var sitemap = XDocument.Parse(factory.Services.GetRequiredService<SitemapService>().BuildXml());
        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        var expected = sitemap.Descendants(ns + "loc").Select(node => node.Value).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(expected, first.Keys.Order(StringComparer.Ordinal).ToArray());
        Assert.True(first.Count > 100);
        Assert.DoesNotContain(first.Keys, url => url.Contains("/athletes/", StringComparison.Ordinal) || url.Contains('?'));
    }

    [Fact]
    public void CatalogDocumentsAndProfileRoutesUseTheSameRosterDuringAnUpdate()
    {
        var events = factory.Services.GetRequiredService<EventDataService>();
        var clock = new SummaryClock();
        var roster = new UpdatingRoster();
        var revisions = new ContentRevisionStore();
        var facts = new LeaderboardFactsService(roster, revisions, events, clock);
        var content = new IndexNowContentSnapshot(facts, events,
            factory.Services.GetRequiredService<LongevitymaxxingChallengeService>(),
            factory.Services.GetRequiredService<IndexNowPageContent>(), clock);

        var urls = content.Build(default);
        var initial = new LeaderboardFactsService(new MutableAthleteSnapshot(AiSummaryTests.Athletes()),
            new ContentRevisionStore(), events, clock);
        Assert.Contains(SitemapService.SiteBaseUrl + "/athlete/alpha", urls.Keys);
        Assert.Contains(SitemapService.SiteBaseUrl + "/athlete/retired", urls.Keys);
        Assert.Equal(IndexNowPageContent.Hash(initial.GetAthleteNamesMarkdown().Markdown),
            urls[SitemapService.SiteBaseUrl + "/ai/athlete-names.md"]);
        Assert.Equal(1, roster.Reads);

        using var freshness = new PublicContentFreshness(content, revisions, facts, clock);
        var sitemap = new SitemapService(facts, freshness).BuildXml();
        Assert.Contains("/athlete/beta", sitemap);
        Assert.DoesNotContain("/athlete/alpha", sitemap);
        Assert.DoesNotContain("/athlete/retired", sitemap);
        Assert.Equal(2, roster.Reads);
    }

    private sealed class UpdatingRoster : IAthleteSnapshotProvider
    {
        public int Reads { get; private set; }

        // The archived profile is present in the first publication only.
        // Reading the archive separately would already return the next edition.
        PublicLeaderboardSnapshot IAthleteSnapshotProvider.GetPublicLeaderboard(DateTime? asOfUtc)
        {
            var athletes = GetAthletesSnapshot();
            var archived = new JsonArray();
            if (Reads == 1)
            {
                var profile = athletes[0]!.DeepClone().AsObject();
                profile["AthleteSlug"] = "retired";
                profile["Disqualification"] = new JsonObject();
                archived.Add(profile);
            }
            return new(athletes, asOfUtc!.Value, archived);
        }

        public JsonArray GetAthletesSnapshot()
        {
            var data = AiSummaryTests.Athletes();
            if (++Reads > 1) data.RemoveAt(0);
            return data;
        }
    }
}
