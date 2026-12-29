using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using LongevityWorldCup.Website.Middleware;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(HttpTestCollections.ReadOnly)]
public sealed class PageWeightTests(TestWebApplicationFactory factory)
{
    [Theory]
    [InlineData("/", 110_000)]
    [InlineData("/athlete/michael-lustgarten", 110_000)]
    [InlineData("/leaderboard", 430_000)]
    [InlineData("/events", 80_000)]
    [InlineData("/about", 100_000)]
    [InlineData("/pheno-age", 230_000)]
    [InlineData("/bortz-age", 285_000)]
    public async Task PublicDocuments_DoNotInlineSharedApplicationCode(string path, int budget)
    {
        using var client = factory.CreateClient();
        var html = await client.GetStringAsync(path);

        var bytes = Encoding.UTF8.GetByteCount(html);
        Assert.True(bytes < budget, $"{path} sent {bytes:N0} bytes, exceeding its {budget:N0}-byte HTML budget.");
        Assert.Contains("/js/leaderboard-page.js?v=", html);
        Assert.Contains("/js/guess-my-age.js?v=", html);
        Assert.DoesNotContain("window.openAthleteModalBySlug = function", html);
        Assert.DoesNotContain("{{ASSET_", html);
        if (path == "/about")
        {
            Assert.Contains("/js/documentation.js?v=", html);
            Assert.DoesNotContain("const updateCurrentSection =", html);
        }
        if (path == "/events")
        {
            var stylesheet = Regex.Match(html, @"/css/highlights-page\.css\?v=[^""']+");
            Assert.True(stylesheet.Success, "Highlights styles must be versioned independently of the HTML.");
            using var response = await client.GetAsync(stylesheet.Value);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("immutable", response.Headers.CacheControl!.ToString());
        }

        // Dynamic font URLs still use the same version as the head's preload.
        Assert.Matches(@"src: url\('/assets/fonts/Roboto-Regular\.woff2\?v=[^']+'\)", html);
    }

    [Fact]
    public async Task PrivacyDocument_UsesTheSharedRuntimeWithinItsHtmlBudget()
    {
        using var client = factory.CreateClient();
        var html = await client.GetStringAsync("/privacy");
        Assert.True(Encoding.UTF8.GetByteCount(html) < 100_000, "Privacy exceeded its 100,000-byte HTML budget.");
        Assert.Contains("/js/documentation.js?v=", html);
        Assert.DoesNotContain("const updateCurrentSection =", html);
        Assert.DoesNotContain("{{ASSET_", html);
        Assert.Matches(@"src: url\('/assets/fonts/Roboto-Regular\.woff2\?v=[^']+'\)", html);
    }

    [Fact]
    public async Task SharedScriptsAndStyles_AreVersionedCacheableAndReusableAcrossPages()
    {
        using var client = factory.CreateClient();
        var home = await client.GetStringAsync("/");
        var leaderboard = await client.GetStringAsync("/leaderboard");
        var paths = new[]
        {
            "/js/site-header.js", "/js/site-footer.js", "/js/leaderboard-page.js",
            "/js/leaderboard-row-preview.js",
            "/js/athlete-highlights.js", "/js/guess-my-age.js",
            "/css/site-header.css", "/css/site-footer.css", "/css/leaderboard-content.css",
            "/css/guess-my-age.css", "/css/age-visualization.css", "/css/dark-system.css"
        };
        foreach (var path in paths)
        {
            var match = Regex.Match(home, Regex.Escape(path) + @"\?v=[^""']+");
            Assert.True(match.Success, $"Missing versioned asset: {path}");
            Assert.Contains(match.Value, leaderboard);
            using var response = await client.GetAsync(match.Value);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("immutable", response.Headers.CacheControl!.ToString());
            Assert.Equal(TimeSpan.FromDays(365), response.Headers.CacheControl.MaxAge);
            var content = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("{{ASSET_", content);
            Assert.NotNull(response.Headers.ETag);

            using var request = new HttpRequestMessage(HttpMethod.Get, match.Value);
            request.Headers.IfNoneMatch.Add(response.Headers.ETag);
            using var cached = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.NotModified, cached.StatusCode);
        }
    }

    [Fact]
    public async Task PublishedScripts_RespectEncodingExclusionsAndKeepValidatorsSeparate()
    {
        var root = Directory.CreateTempSubdirectory("lwc-published-");
        try
        {
            var script = Path.Combine(root.CreateSubdirectory("js").FullName, "test.js");
            var source = Encoding.UTF8.GetBytes(new string(' ', 1024) + "run();");
            await File.WriteAllBytesAsync(script, source);
            await using (var br = new BrotliStream(File.Create(script + ".br"), CompressionLevel.SmallestSize))
                await br.WriteAsync(source);

            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
            {
                WebRootPath = root.FullName,
                EnvironmentName = "Production"
            });
            builder.WebHost.UseTestServer();
            builder.Services.AddResponseCompression();
            await using var app = builder.Build();
            app.UseWebsiteCompression();
            app.UseWebsiteFiles();
            await app.StartAsync();
            using var browser = app.GetTestClient();

            const string path = "/js/test.js?v=1";
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.AcceptEncoding.ParseAdd("gzip, br");
            using var encoded = await browser.SendAsync(request);
            Assert.Equal("br", Assert.Single(encoded.Content.Headers.ContentEncoding));
            Assert.Equal(await File.ReadAllBytesAsync(script + ".br"), await encoded.Content.ReadAsByteArrayAsync());
            Assert.Contains("Accept-Encoding", encoded.Headers.Vary);

            using var recheck = new HttpRequestMessage(HttpMethod.Get, path);
            recheck.Headers.AcceptEncoding.ParseAdd("*, br;q=0, gzip;q=0");
            recheck.Headers.IfNoneMatch.Add(encoded.Headers.ETag!);
            using var plain = await browser.SendAsync(recheck);
            Assert.Empty(plain.Content.Headers.ContentEncoding);
            Assert.NotEqual(encoded.Headers.ETag, plain.Headers.ETag);
            Assert.Equal(source, await plain.Content.ReadAsByteArrayAsync());

            using var mismatch = new HttpRequestMessage(HttpMethod.Get, path);
            mismatch.Headers.AcceptEncoding.ParseAdd("br");
            mismatch.Headers.IfMatch.Add(plain.Headers.ETag!);
            using var failed = await browser.SendAsync(mismatch);
            Assert.Equal(HttpStatusCode.PreconditionFailed, failed.StatusCode);
            Assert.Empty(failed.Content.Headers.ContentEncoding);
            Assert.True(failed.Headers.CacheControl?.NoStore);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("leaderboard-content")]
    [InlineData("guess-my-age")]
    [InlineData("age-visualization")]
    public async Task EmbeddedDialogStyles_UseTheSameRulesInsideTheirOwnScope(string name)
    {
        using var client = factory.CreateClient();
        var shared = await client.GetStringAsync($"/css/{name}.css");
        if (name == "leaderboard-content")
            shared = await client.GetStringAsync("/css/leaderboard-podium.css") + "\n" + shared;
        var scoped = await client.GetStringAsync($"/css/athlete-dialog/{name}.css");
        Assert.Equal("@scope (#athleteDialogRuntime) {\n" + Regex.Replace(shared, @":root\b", ":scope", RegexOptions.IgnoreCase) + "}\n", scoped);
    }
}
