using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(HttpTestCollections.ReadOnly)]
public sealed class LeaderboardCanonicalTests(TestWebApplicationFactory factory)
{
    [Theory]
    [InlineData("/?filters=ultimate", "/leaderboard")]
    [InlineData("/?filters=Ultimate%20League", "/leaderboard")]
    [InlineData("/?view=ultimate", "/leaderboard")]
    [InlineData("/?filters=professional", "/leaderboard")]
    [InlineData("/?filters=Gen%20X,Men%27s", "/leaderboard")]
    [InlineData("/leaderboard?filters=Men%27s,Gen%20X", "/leaderboard")]
    [InlineData("/leaderboard?filters=Gen%20X,Men%27s", "/leaderboard")]
    [InlineData("/leaderboard?filters=amateur,professional", "/leaderboard")]
    [InlineData("/leaderboard?filters=Hungary", "/flag/hungary")]
    [InlineData("/?filters=Magyarorsz%C3%A1g", "/flag/hungary")]
    [InlineData("/leaderboard?filters=Hungary&filters=Amateur", "/flag/hungary")]
    [InlineData("/leaderboard?filters=Hungary&group=flags", "/leaderboard")]
    [InlineData("/leaderboard?filters=pheno", "/leaderboard")]
    [InlineData("/leaderboard?filters=women%2527s", "/league/womens")]
    [InlineData("/leaderboard?view=pheno&view=crowd", "/league/pheno")]
    [InlineData("/?view=pheno-improvement&filters=amateur", "/league/improvement")]
    [InlineData("/flag/hungary?view=bortz", "/flag/hungary")]
    [InlineData("/league/amateur?filters=professional&view=bortz", "/league/amateur")]
    [InlineData("/?filters=unknown-cohort", "/")]
    public async Task QueryVariants_IdentifyOneCanonicalPublicPage(string path, string canonicalPath)
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();

        var canonical = Assert.Single(Regex.Matches(html, """<link\b[^>]*\brel="canonical"[^>]*>"""));
        Assert.Contains($"href=\"https://longevityworldcup.com{canonicalPath}\"", canonical.Value);
        SeoAssertions.PublicPageMetadata(response, html, canonicalPath);
    }
}
