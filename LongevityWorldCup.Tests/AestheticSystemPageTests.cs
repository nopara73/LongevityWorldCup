using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(HttpTestCollections.ReadOnly)]
public sealed class AestheticSystemPageTests(TestWebApplicationFactory sharedFactory)
{
    [Theory]
    [InlineData("/", true)]
    [InlineData("/league/pheno", false)]
    [InlineData("/flag/hungary", false)]
    [InlineData("/athlete/ron-lugbill", false)]
    [InlineData("/?search=pascoe", false)]
    [InlineData("/?view=pheno", false)]
    public async Task HomepageHeroClass_IsLimitedToTheActualHomepage(string path, bool expectsHomepageHero)
    {
        var factory = sharedFactory;
        using var client = factory.CreateClient();

        var html = await client.GetStringAsync(path);

        Assert.DoesNotContain("{{BODY_CLASS_ATTRIBUTE}}", html, StringComparison.Ordinal);
        if (expectsHomepageHero)
        {
            Assert.Contains("<body class=\"home-page\">", html, StringComparison.Ordinal);
        }
        else
        {
            Assert.DoesNotContain("class=\"home-page\"", html, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task SearchDeepLink_UsesLeaderboardChrome()
    {
        var factory = sharedFactory;
        using var client = factory.CreateClient();

        var html = await client.GetStringAsync("/?search=pascoe");

        Assert.DoesNotContain("class=\"home-page\"", html, StringComparison.Ordinal);
        Assert.Contains("<span class=\"tagline\">", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/leaderboard")]
    [InlineData("/events")]
    [InlineData("/longevitymaxxing")]
    [InlineData("/play")]
    [InlineData("/apply")]
    [InlineData("/pheno-age")]
    [InlineData("/ruleset")]
    [InlineData("/privacy")]
    public async Task SharedPages_LoadVersionedSurfaceSystemsInOrder(string path)
    {
        var factory = sharedFactory;
        using var client = factory.CreateClient();

        var html = await client.GetStringAsync(path);
        var stylesheetIndex = html.IndexOf("<link rel=\"stylesheet\" href=\"/css/aesthetic-system.css?v=", StringComparison.Ordinal);
        var closingHeadIndex = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);

        var motionIndex = html.IndexOf("/css/motion.css?v=", StringComparison.Ordinal);
        var controlsScriptIndex = html.IndexOf("/js/form-controls.js?v=", StringComparison.Ordinal);
        var controlsStyleIndex = html.IndexOf("/css/form-controls.css?v=", StringComparison.Ordinal);
        var pointerScriptIndex = html.IndexOf("/js/pointer.js?v=", StringComparison.Ordinal);
        var pointerStyleIndex = html.IndexOf("/css/pointer.css?v=", StringComparison.Ordinal);
        Assert.True(pointerScriptIndex >= 0 && pointerStyleIndex > pointerScriptIndex && pointerStyleIndex < stylesheetIndex);
        Assert.Equal(1, html.Split("/js/pointer.js?v=", StringSplitOptions.None).Length - 1);
        Assert.Equal(1, html.Split("/css/pointer.css?v=", StringSplitOptions.None).Length - 1);
        Assert.True(motionIndex >= 0 && controlsScriptIndex > motionIndex);
        Assert.True(controlsStyleIndex > controlsScriptIndex && controlsStyleIndex < stylesheetIndex);
        Assert.Equal(1, html.Split("/js/form-controls.js?v=", StringSplitOptions.None).Length - 1);
        Assert.Equal(1, html.Split("/css/form-controls.css?v=", StringSplitOptions.None).Length - 1);

        Assert.True(stylesheetIndex >= 0);
        Assert.True(closingHeadIndex > stylesheetIndex);
        var depthIndex = html.IndexOf("<link rel=\"stylesheet\" href=\"/css/depth-system.css?v=", StringComparison.Ordinal);
        var depthScriptIndex = html.IndexOf("/js/depth-system.js?v=", StringComparison.Ordinal);
        Assert.True(depthIndex > stylesheetIndex && depthScriptIndex > depthIndex && depthScriptIndex < closingHeadIndex);
        Assert.Equal(1, html.Split("<link rel=\"stylesheet\" href=\"/css/depth-system.css?v=", StringSplitOptions.None).Length - 1);
        Assert.Equal(1, html.Split("/js/depth-system.js?v=", StringSplitOptions.None).Length - 1);
        var scrollIndex = html.IndexOf("/css/scroll-choreography.css?v=", StringComparison.Ordinal);
        var scrollScriptIndex = html.IndexOf("/js/scroll-choreography.js?v=", StringComparison.Ordinal);
        Assert.True(scrollIndex > depthScriptIndex && scrollScriptIndex > scrollIndex && scrollScriptIndex < closingHeadIndex);
        Assert.Equal(1, html.Split("/css/scroll-choreography.css?v=", StringSplitOptions.None).Length - 1);
        Assert.Equal(1, html.Split("/js/scroll-choreography.js?v=", StringSplitOptions.None).Length - 1);
        var disclosureIndex = html.IndexOf("/css/disclosure.css?v=", StringComparison.Ordinal);
        var viewerIndex = html.IndexOf("/css/image-viewer.css?v=", StringComparison.Ordinal);
        var viewerScriptIndex = html.IndexOf("/js/image-viewer.js?v=", StringComparison.Ordinal);
        Assert.Equal(1, html.Split("/css/image-viewer.css?v=", StringSplitOptions.None).Length - 1);
        Assert.Equal(1, html.Split("/js/image-viewer.js?v=", StringSplitOptions.None).Length - 1);
        var disclosureScriptIndex = html.IndexOf("/js/disclosure.js?v=", StringComparison.Ordinal);
        if (path == "/play")
        {
            // PLAY uses native disclosures and installs the viewer on the first image click.
            Assert.Equal(-1, disclosureIndex);
            Assert.Equal(-1, disclosureScriptIndex);
            var panel = html.IndexOf("<template id=\"playViewer\">", StringComparison.Ordinal);
            Assert.True(panel > closingHeadIndex);
            var viewer = html[panel..html.IndexOf("</template>", panel, StringComparison.Ordinal)];
            Assert.Contains("data-href=\"/css/image-viewer.css?v=", viewer);
            Assert.Contains("data-src=\"/js/image-viewer.js?v=", viewer);
            Assert.True(viewerScriptIndex > viewerIndex);
        }
        else
        {
            Assert.True(viewerIndex > depthScriptIndex && viewerScriptIndex > viewerIndex && viewerScriptIndex < disclosureIndex);
            Assert.True(disclosureIndex > scrollScriptIndex && disclosureScriptIndex > disclosureIndex && disclosureScriptIndex < closingHeadIndex);
            Assert.Equal(1, html.Split("/css/disclosure.css?v=", StringSplitOptions.None).Length - 1);
            Assert.Equal(1, html.Split("/js/disclosure.js?v=", StringSplitOptions.None).Length - 1);
        }
        var stylesheetTagEnd = html.IndexOf('>', path == "/play" ? scrollIndex : disclosureIndex);
        Assert.True(stylesheetTagEnd > stylesheetIndex);
        var trailingHead = html[(stylesheetTagEnd + 1)..closingHeadIndex];
        Assert.DoesNotContain("<style", trailingHead, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("rel=\"stylesheet\"", trailingHead, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("rel='stylesheet'", trailingHead, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("{{ASSET_AESTHETIC_SYSTEM_CSS}}", html);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/leaderboard")]
    [InlineData("/events")]
    [InlineData("/longevitymaxxing")]
    [InlineData("/play")]
    [InlineData("/apply")]
    [InlineData("/pheno-age")]
    [InlineData("/ruleset")]
    public async Task SharedPages_LoadVersionedSelfHostedFontAwesome(string path)
    {
        var factory = sharedFactory;
        using var client = factory.CreateClient();

        var html = await client.GetStringAsync(path);

        Assert.Equal(
            path == "/" ? 1 : 2,
            html.Split("/vendor/font-awesome/6.7.2/css/all.min.css?v=", StringSplitOptions.None).Length - 1);
        Assert.DoesNotContain("cdnjs.cloudflare.com/ajax/libs/font-awesome", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("{{ASSET_FONT_AWESOME_CSS}}", html);
    }

    [Fact]
    public async Task SelfHostedFontAwesome_DistributionIsCompleteAndServedLocally()
    {
        var factory = sharedFactory;
        using var client = factory.CreateClient();

        var css = await client.GetStringAsync("/vendor/font-awesome/6.7.2/css/all.min.css");
        var license = await client.GetStringAsync("/vendor/font-awesome/6.7.2/LICENSE.txt");

        Assert.Contains("Font Awesome Free 6.7.2", css);
        Assert.Contains("../webfonts/fa-solid-900.woff2", css);
        Assert.Contains("../webfonts/fa-brands-400.woff2", css);
        Assert.Contains("Font Awesome Free License", license);

        foreach (var fileName in new[]
                 {
                     "fa-brands-400.ttf",
                     "fa-brands-400.woff2",
                     "fa-regular-400.ttf",
                     "fa-regular-400.woff2",
                     "fa-solid-900.ttf",
                     "fa-solid-900.woff2",
                     "fa-v4compatibility.ttf",
                     "fa-v4compatibility.woff2"
                 })
        {
            using var response = await client.GetAsync($"/vendor/font-awesome/6.7.2/webfonts/{fileName}");
            response.EnsureSuccessStatusCode();
            Assert.True((await response.Content.ReadAsByteArrayAsync()).Length > 1_000, $"{fileName} was empty.");
        }
    }

    [Theory]
    [InlineData("/error/502.html")]
    [InlineData("/error/503.html")]
    [InlineData("/error/504.html")]
    public async Task FallbackErrors_KeepRecoveryContentCompactHumorousAndCacheSafe(string path)
    {
        var factory = sharedFactory;
        using var client = factory.CreateClient();

        var html = await client.GetStringAsync(path);

        var css = await client.GetByteArrayAsync("/css/error-system.css");
        var version = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(css))[..16];
        Assert.Contains($"/css/error-system.css?v={version}\"", html);
        Assert.Contains("<figure class=\"visual\">", html);
        Assert.Contains("src=\"/error/herold.png\"", html);
        Assert.Contains("alt=\"Herold waiting through a temporary outage\" width=\"480\" height=\"480\"", html);
        Assert.Contains("<a href=\"\" data-retry>Try again</a>", html);
    }

    [Fact]
    public async Task StandaloneInternalTools_KeepTheirIndependentVisualSystem()
    {
        var factory = sharedFactory;
        using var client = factory.CreateClient();

        var html = await client.GetStringAsync("/internal/custom-event-designer.html");

        Assert.DoesNotContain("/css/aesthetic-system.css", html);
    }

    [Theory]
    [InlineData("/error/404.html")]
    [InlineData("/unsubscribe")]
    [InlineData("/media")]
    [InlineData("/review")]
    public async Task StandaloneMotion_UsesTheCanonicalVersionedStylesheet(string path)
    {
        using var client = sharedFactory.CreateClient();
        var response = await client.GetAsync(path);
        Assert.Equal(path == "/error/404.html" ? System.Net.HttpStatusCode.NotFound : System.Net.HttpStatusCode.OK,
            response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("{{ASSET_STANDALONE_FEEL_CSS}}", html);
        var asset = System.Text.RegularExpressions.Regex.Match(html,
            "href=\"(/css/standalone-feel\\.css\\?v=[A-Za-z0-9_-]+)\"");
        Assert.True(asset.Success, "The rendered page must use the canonical asset fingerprint.");
        Assert.DoesNotContain("20261024-1", asset.Value);
        using var stylesheet = await client.GetAsync(asset.Groups[1].Value);
        stylesheet.EnsureSuccessStatusCode();
        Assert.Contains(".nf-score", await stylesheet.Content.ReadAsStringAsync());
    }
}
