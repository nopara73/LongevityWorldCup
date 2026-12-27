using System.Net;
using System.Text.RegularExpressions;
using SixLabors.ImageSharp;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(HttpTestCollections.ReadOnly)]
public sealed class BioageResultCardTests(TestWebApplicationFactory factory)
{
    [Theory]
    [InlineData("/pheno-age?age=31.8&gap=-9.2", "Pheno Age 31.8 · - 9.2 years 🚀", "/pheno-age?age=31.8&gap=-9.2")]
    [InlineData("/pheno-age?age=0.0&gap=-41.0", "Pheno Age 0.0 · - 41.0 years 🚀", "/pheno-age?age=0.0&gap=-41.0")]
    [InlineData("/bortz-age?age=0.0&gap=-41.0", "Bortz Age 0.0 · - 41.0 years 🚀", "/bortz-age?age=0.0&gap=-41.0")]
    [InlineData("/bortz-age?age=33.8&gap=-7.2&pheno=0.0&phenoGap=-41.0", "Bortz Age 33.8 · - 7.2 years 🚀", "/bortz-age?age=33.8&gap=-7.2&pheno=0.0&phenoGap=-41.0")]
    [InlineData("/bortz-age?age=33.8&gap=-7.2&pheno=31.8&phenoGap=-9.2", "Bortz Age 33.8 · - 7.2 years 🚀", "/bortz-age?age=33.8&gap=-7.2&pheno=31.8&phenoGap=-9.2")]
    [InlineData("/pheno-age?Year=1980&AlbGL=42&age=52.4&gap=4.1", "Pheno Age 52.4 · + 4.1 years", "/pheno-age?age=52.4&gap=4.1")]
    public async Task SharedResult_PreviewsItsOwnCardAndCarriesOnlyTheResult(string link, string title, string sharedPath)
    {
        using var client = factory.CreateClient();
        var html = await client.GetStringAsync(link);
        var path = link.Split('?')[0];

        Assert.Contains($"<link rel=\"canonical\" href=\"https://longevityworldcup.com{path}\"", html);
        Assert.Contains("<meta name=\"robots\" content=\"noindex, nofollow\"", html);
        Assert.Equal(title + " | Longevity World Cup", Meta(html, "og:title"));
        Assert.Equal("https://longevityworldcup.com" + sharedPath, Meta(html, "og:url"));

        var image = new Uri(Meta(html, "og:image"));
        Assert.Equal($"/og/result{path}.png", image.AbsolutePath);
        Assert.DoesNotContain("Year", image.Query);
        Assert.Contains($"src=\"{WebUtility.HtmlEncode(image.PathAndQuery)}\"", html);
        using var response = await client.GetAsync(image.PathAndQuery);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("immutable", response.Headers.CacheControl?.ToString());
        var info = Image.Identify(await response.Content.ReadAsByteArrayAsync());
        Assert.Equal((1200, 630), (info.Width, info.Height));
    }

    [Fact]
    public async Task SharedArtworkRevisionKeepsDifferentResultsSeparate()
    {
        using var client = factory.CreateClient();
        var first = new Uri(Meta(await client.GetStringAsync("/pheno-age?age=31.8&gap=-9.2"), "og:image"));
        var second = new Uri(Meta(await client.GetStringAsync("/pheno-age?age=32.8&gap=-8.2"), "og:image"));
        var revision = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(first.Query)["v"].ToString();
        Assert.NotEmpty(revision);
        var calculator = await client.GetStringAsync("/pheno-age");
        Assert.Contains($"data-result-version=\"{revision}\"", calculator);
        Assert.EndsWith("&v=" + revision, second.Query);
        using var initial = await client.GetAsync(first.PathAndQuery);
        var firstImage = await initial.Content.ReadAsByteArrayAsync();
        var tag = initial.Headers.ETag;
        Assert.NotNull(tag);
        client.DefaultRequestHeaders.IfNoneMatch.Add(tag);
        using var other = await client.GetAsync(second.PathAndQuery);
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
        Assert.NotEqual(tag, other.Headers.ETag);
        Assert.NotEqual(firstImage, await other.Content.ReadAsByteArrayAsync());
        using var head = new HttpRequestMessage(HttpMethod.Head, first.PathAndQuery);
        using var unchanged = await client.SendAsync(head);
        Assert.Equal(HttpStatusCode.NotModified, unchanged.StatusCode);
        Assert.Equal(tag, unchanged.Headers.ETag);
        client.DefaultRequestHeaders.IfNoneMatch.Clear();
        Assert.Equal(firstImage, await client.GetByteArrayAsync(first.PathAndQuery));
        using var stale = await client.GetAsync(first.PathAndQuery.Replace(revision, "stale"));
        Assert.True(stale.Headers.CacheControl?.MustRevalidate);
    }

    [Theory]
    [InlineData("/pheno-age?age=31.8")]
    [InlineData("/pheno-age?age=abc&gap=1")]
    [InlineData("/pheno-age?age=31.8&gap=-9.2&age=40")]
    [InlineData("/pheno-age?age=500&gap=1")]
    [InlineData("/pheno-age?age=-0.1&gap=-30")]
    [InlineData("/pheno-age?age=0&gap=0")]
    [InlineData("/bortz-age?age=33.8&gap=-7.2&phenoGap=-9.2")]
    [InlineData("/bortz-age?age=33.8&gap=-7.2&pheno=20&phenoGap=-9.2")]
    [InlineData("/bortz-age?age=33.8&gap=-7.2&pheno=31.8")]
    public async Task UnreadableResult_KeepsTheCalculatorCard(string link)
    {
        using var client = factory.CreateClient();
        var html = await client.GetStringAsync(link);
        var path = link.Split('?')[0];

        Assert.StartsWith($"https://longevityworldcup.com/og/page{path}.png", Meta(html, "og:image"));
        Assert.EndsWith("Calculator | Longevity World Cup", Meta(html, "og:title"));
        Assert.DoesNotContain("class=\"bioage-shared-result\"", html);
        using var card = await client.GetAsync($"/og/result{path}.png?{link.Split('?')[1]}");
        Assert.Equal(HttpStatusCode.NotFound, card.StatusCode);
    }

    private static string Meta(string html, string property)
    {
        var match = Regex.Match(html, $"<meta property=\"{Regex.Escape(property)}\" content=\"([^\"]*)\"");
        Assert.True(match.Success, property);
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }
}
