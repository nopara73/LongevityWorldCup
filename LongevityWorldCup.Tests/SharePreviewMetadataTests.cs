using LongevityWorldCup.Website;
using System.Net;
using System.Net.Http.Json;
using LongevityWorldCup.Website.Business;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(HttpTestCollections.ReadOnly)]
public sealed class SharePreviewMetadataTests(TestWebApplicationFactory sharedFactory)
{
    [Theory]
    [InlineData("/")]
    [InlineData("/leaderboard")]
    [InlineData("/join")]
    [InlineData("/pheno-age?update=1")]
    [InlineData("/bortz-age?update=1")]
    public async Task ResultPreviews_StayOnPublicCalculators(string path)
    {
        using var client = sharedFactory.CreateClient();
        var html = await client.GetStringAsync(path + (path.Contains('?') ? "&" : "?") + "age=31.8&gap=-9.2");
        Assert.DoesNotContain("/og/result/", html);
        Assert.DoesNotContain("class=\"bioage-shared-result\"", html);
    }

    [Fact]
    public async Task ShareSheetMetadata_UsesTheCanonicalProfilesCurrentCardWithoutCaching()
    {
        var images = sharedFactory.Services.GetRequiredService<AthleteOgImageService>();
        Assert.True(images.TryGetCurrentPayload("ron-lugbill", out var payload));
        using var client = sharedFactory.CreateClient();
        using var response = await client.GetAsync("/og/athlete/ron-lugbill/preview?ctx=pheno");
        response.EnsureSuccessStatusCode();
        Assert.True(response.Headers.CacheControl?.NoStore);
        var json = await response.Content.ReadFromJsonAsync<System.Text.Json.Nodes.JsonObject>();
        Assert.Equal(images.BuildVersionedImageUrl("", payload), json!["imageUrl"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("athlete", "ron-lugbill")]
    [InlineData("league", "ultimate")]
    [InlineData("page", "home")]
    [InlineData("page", "pheno-age")]
    [InlineData("page", "bortz-age")]
    [InlineData("page", "view-pheno")]
    public async Task Cards_OnlyCacheAnExactCurrentSignatureAsImmutable(string kind, string slug)
    {
        string signature;
        if (kind == "athlete")
        {
            Assert.True(sharedFactory.Services.GetRequiredService<AthleteOgImageService>().TryGetCurrentPayload(slug, out var payload));
            signature = payload.Signature;
        }
        else if (kind == "league")
        {
            Assert.True(sharedFactory.Services.GetRequiredService<LeagueOgImageService>().TryGetCurrentPayload(slug, out var payload));
            signature = payload.Signature;
        }
        else
        {
            Assert.True(sharedFactory.Services.GetRequiredService<PageOgImageService>().TryGetCurrentPayload(slug, out var payload));
            signature = payload.Signature;
        }
        using var client = sharedFactory.CreateClient();
        foreach (var suffix in new[] { "", "?v=old-or-invented", "?v=" + signature })
        {
            using var response = await client.GetAsync($"/og/{kind}/{slug}.png{suffix}");
            response.EnsureSuccessStatusCode();
            Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);
            using var image = SixLabors.ImageSharp.Image.Load(await response.Content.ReadAsByteArrayAsync());
            Assert.Equal(1200, image.Width);
            Assert.Equal(630, image.Height);
            if (suffix == "?v=" + signature)
            {
                Assert.Equal(TimeSpan.FromDays(365), response.Headers.CacheControl?.MaxAge);
                Assert.Contains("immutable", response.Headers.CacheControl!.ToString());
            }
            else
            {
                Assert.Equal(TimeSpan.Zero, response.Headers.CacheControl?.MaxAge);
                Assert.True(response.Headers.CacheControl?.MustRevalidate);
                Assert.DoesNotContain("immutable", response.Headers.CacheControl!.ToString());
            }
        }
    }

    [Theory]
    [InlineData("/contribute")]
    [InlineData("/contribute?utm_content=donation-3d8a116d3fb8464ebf2e0173acc59acb")]
    [InlineData("/?utm_content=donation-3d8a116d3fb8464ebf2e0173acc59acb")]
    public async Task ContributeShares_UseTheCroppedSectionWithAccurateImageDimensions(string path)
    {
        using var client = sharedFactory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var response = await client.GetAsync(path);
        var html = await response.Content.ReadAsStringAsync();

        response.EnsureSuccessStatusCode();
        Assert.Null(response.Headers.Location);
        Assert.Contains("property=\"og:title\" content=\"Contribute | Longevity World Cup\"", html);
        Assert.Contains("property=\"og:url\" content=\"https://longevityworldcup.com/contribute\"", html);
        Assert.Contains("property=\"og:image\" content=\"https://longevityworldcup.com/assets/contribute-preview.png?v=", html);
        Assert.Contains("name=\"twitter:image\" content=\"https://longevityworldcup.com/assets/contribute-preview.png?v=", html);
        Assert.Contains("property=\"og:image:width\" content=\"985\"", html);
        Assert.Contains("property=\"og:image:height\" content=\"538\"", html);
        Assert.Contains("class=\"home-page\"", html);

        using var asset = await client.GetAsync("/assets/contribute-preview.png");
        asset.EnsureSuccessStatusCode();
        Assert.Equal("image/png", asset.Content.Headers.ContentType?.MediaType);
        using var image = SixLabors.ImageSharp.Image.Load(await asset.Content.ReadAsByteArrayAsync());
        Assert.Equal(985, image.Width);
        Assert.Equal(538, image.Height);

        using var head = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, path));
        head.EnsureSuccessStatusCode();
        Assert.Null(head.Headers.Location);
        Assert.Empty(await head.Content.ReadAsByteArrayAsync());
    }

    [Theory]
    [InlineData("/", "/og/page/home.png?v=")]
    [InlineData("/events", "/og/page/events.png?v=")]
    [InlineData("/media", "/og/page/media.png?v=")]
    [InlineData("/about", "/og/page/about.png?v=")]
    [InlineData("/history", "/og/page/history.png?v=")]
    [InlineData("/rejuvenation-olympics", "/og/page/rejuvenation-olympics.png?v=")]
    [InlineData("/ruleset", "/og/page/ruleset.png?v=")]
    [InlineData("/longevitymaxxing", "/og/page/longevitymaxxing.png?v=")]
    [InlineData("/league/bortz", "/og/league/bortz.png?v=")]
    [InlineData("/league/pheno", "/og/league/pheno.png?v=")]
    [InlineData("/league/improvement", "/og/league/improvement.png?v=")]
    [InlineData("/league/bortz-improvement", "/og/league/bortz-improvement.png?v=")]
    [InlineData("/league/crowd", "/og/league/crowd.png?v=")]
    public async Task PublicPages_UseGeneratedPageSharePreviewImages(string path, string expectedImagePath)
    {
        var factory = sharedFactory;
        using var client = factory.CreateClient();

        var html = await client.GetStringAsync(path);

        Assert.Contains($"property=\"og:image\" content=\"https://longevityworldcup.com{expectedImagePath}", html);
        Assert.Contains($"name=\"twitter:image\" content=\"https://longevityworldcup.com{expectedImagePath}", html);
    }

    [Fact]
    public async Task Leaderboard_StillUsesLeagueSharePreviewImage()
    {
        var factory = sharedFactory;
        using var client = factory.CreateClient();

        var html = await client.GetStringAsync("/leaderboard");

        Assert.Contains("property=\"og:image\" content=\"https://longevityworldcup.com/og/league/ultimate.png?v=", html);
        Assert.Contains("name=\"twitter:image\" content=\"https://longevityworldcup.com/og/league/ultimate.png?v=", html);
    }

    [Fact]
    public async Task AthleteProfile_StillUsesAthleteSharePreviewImage()
    {
        var factory = sharedFactory;
        using var client = factory.CreateClient();

        var html = await client.GetStringAsync("/athlete/ron-lugbill");

        Assert.Contains("property=\"og:image\" content=\"https://longevityworldcup.com/og/athlete/ron-lugbill.png?v=", html);
        Assert.Contains("name=\"twitter:image\" content=\"https://longevityworldcup.com/og/athlete/ron-lugbill.png?v=", html);
    }

    [Theory]
    [InlineData("/?athlete=ron-lugbill&ctx=crowd", "index, follow")]
    [InlineData("/athlete/ron-lugbill?ctx=crowd", "noindex, nofollow")]
    public async Task UnavailableRanking_KeepsThePublicProfileAndExistingRobotsPolicy(string path, string robots)
    {
        using var client = sharedFactory.CreateClient();
        var direct = await client.GetStringAsync("/athlete/ron-lugbill");
        using var response = await client.GetAsync(path);
        response.EnsureSuccessStatusCode();
        var html = await response.Content.ReadAsStringAsync();
        const string url = "https://longevityworldcup.com/athlete/ron-lugbill";
        Assert.Contains($"<link rel=\"canonical\" href=\"{url}\"", html);
        Assert.Equal(url, LeaderboardSharePreviewTests.Meta(html, "og:url"));
        Assert.Equal(LeaderboardSharePreviewTests.Meta(direct, "og:image"), LeaderboardSharePreviewTests.Meta(html, "og:image"));
        var profile = PageStructuredDataTests.Single(PageStructuredDataTests.ReadGraph(html), "ProfilePage");
        Assert.Equal(url, profile.GetProperty("url").GetString());
        Assert.Equal(robots, Assert.Single(response.Headers.GetValues("X-Robots-Tag")));
        Assert.Contains($"name=\"robots\" content=\"{robots}\"", html);
    }

    [Theory]
    [InlineData("/?athlete=ron-lugbill&athlete=aaron", "/athlete/ron-lugbill")]
    [InlineData("/?athlete=&athlete=ron-lugbill", "/")]
    public async Task RepeatedAthleteParameters_UseTheFirstValueLikeTheProfileOpener(string path, string canonical)
    {
        using var client = sharedFactory.CreateClient();
        var html = await client.GetStringAsync(path);
        Assert.Contains($"<link rel=\"canonical\" href=\"https://longevityworldcup.com{canonical}\"", html);
        Assert.Equal("https://longevityworldcup.com" + canonical, LeaderboardSharePreviewTests.Meta(html, "og:url"));
    }

    [Fact]
    public async Task AthleteProfile_CrowdContextUsesCrowdAgeSharePreviewMetadata()
    {
        using var factory = new TestWebApplicationFactory();
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        var database = factory.Services.GetRequiredService<DatabaseManager>();
        Assert.True(athletes.TryGetProfileImageId("ron_lugbill", out var profileImageId));
        CrowdAgeTestData.SeedAcceptedGuesses(
            database,
            athletes,
            "ron_lugbill",
            profileImageId,
            age: 68,
            count: 100);

        using var client = factory.CreateClient();
        var html = await client.GetStringAsync("/athlete/ron-lugbill?ctx=crowd");

        Assert.Contains("Crowd Age 68 years from 100 guesses.", html);
        Assert.Contains("property=\"og:image\" content=\"https://longevityworldcup.com/og/athlete/ron-lugbill.png?v=", html);
        Assert.Contains("&amp;ctx=crowd", html);
    }

    [Theory]
    [InlineData("pheno", "Pheno Age leaderboard")]
    [InlineData("bortz", "Bortz Age leaderboard")]
    public async Task AthleteProfile_BiologicalAgeContextUsesClockSpecificSharePreviewMetadata(
        string context,
        string expectedLeagueName)
    {
        var factory = sharedFactory;
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        var athleteImages = factory.Services.GetRequiredService<AthleteOgImageService>();
        AthleteOgImageService.AthleteOgPayload? payload = null;

        foreach (var athlete in athletes.GetAthletesSnapshot().OfType<System.Text.Json.Nodes.JsonObject>())
        {
            var slug = athlete["AthleteSlug"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(slug) &&
                athleteImages.TryGetCurrentPayload(slug, context, out var candidate) &&
                string.Equals(candidate.LeagueSlug, context, StringComparison.Ordinal))
            {
                payload = candidate;
                break;
            }
        }

        Assert.NotNull(payload);
        using var client = factory.CreateClient();
        var html = await client.GetStringAsync($"/athlete/{payload!.RouteSlug}?ctx={context}");

        Assert.Contains(expectedLeagueName, html);
        Assert.Contains($"{expectedLeagueName} rank #", html);
        Assert.Contains($"&amp;ctx={context}", html);
    }

    [Theory]
    [InlineData("pheno-baseline-improvement", "improvement", "Pheno Age best improvement")]
    [InlineData("bortz-baseline-improvement", "bortz-improvement", "Bortz Age best improvement")]
    public async Task AthleteProfile_BaselineImprovementContextUsesBadgeSpecificSharePreviewMetadata(
        string context,
        string leaderboardContext,
        string expectedTitle)
    {
        var factory = sharedFactory;
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        var athleteImages = factory.Services.GetRequiredService<AthleteOgImageService>();
        AthleteOgImageService.AthleteOgPayload? payload = null;

        foreach (var athlete in athletes.GetAthletesSnapshot().OfType<System.Text.Json.Nodes.JsonObject>())
        {
            var slug = athlete["AthleteSlug"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(slug) &&
                athleteImages.TryGetCurrentPayload(slug, context, out var candidate))
            {
                payload = candidate;
                break;
            }
        }

        Assert.NotNull(payload);
        Assert.True(athleteImages.TryGetCurrentPayload(payload.InternalSlug, leaderboardContext, out var leaderboardPayload));
        Assert.Equal(leaderboardPayload!.Rank, payload.Rank);
        Assert.Equal(leaderboardPayload.MetricValue, payload.MetricValue);
        using var client = factory.CreateClient();
        var html = await client.GetStringAsync($"/athlete/{payload.RouteSlug}?ctx={context}");

        Assert.Contains(expectedTitle, html);
        Assert.Contains($"Improvement {payload.MetricValue} years from worst to latest eligible result", html);
        Assert.DoesNotContain("from first to latest eligible result", html);
        Assert.Contains($"&amp;ctx={context}", html);
    }

    [Fact]
    public async Task GeneratedPageSharePreviewEndpoint_ReturnsPng()
    {
        var factory = sharedFactory;
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/og/page/home.png");

        response.EnsureSuccessStatusCode();
        Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task RetiredChallengePreview_ReturnsNotFound()
    {
        using var client = sharedFactory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var response = await client.GetAsync("/og/page/helstab-kihivas.png");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Theory]
    [InlineData("/athlete/ron-lugbill", "Ron Lugbill | Longevity World Cup")]
    [InlineData("/league/gen-alpha", "Gen Alpha League | Longevity World Cup")]
    [InlineData("/league/prosperan", "Prosperan League | Longevity World Cup")]
    [InlineData("/league/improvement", "Pheno Improvement Leaderboard | Longevity World Cup")]
    [InlineData("/flag/hungary", "Leaderboard: Hungary | Longevity World Cup")]
    [InlineData("/about", "About | Longevity World Cup")]
    public async Task SharePreviewTitles_AddBrandSuffixWhenMissing(string path, string expectedTitle)
    {
        var factory = sharedFactory;
        using var client = factory.CreateClient();

        var html = await client.GetStringAsync(path);

        Assert.Contains($"property=\"og:title\" content=\"{expectedTitle}\"", html);
        Assert.Contains($"name=\"twitter:title\" content=\"{expectedTitle}\"", html);
    }

    [Fact]
    public async Task FlagRoute_UsesCanonicalFlagMetadata()
    {
        var factory = sharedFactory;
        using var client = factory.CreateClient();

        var html = await client.GetStringAsync("/flag/hungary");

        Assert.Contains("rel=\"canonical\" href=\"https://longevityworldcup.com/flag/hungary\"", html);
        Assert.Contains("Current Longevity World Cup athletes representing Hungary.", html);
        Assert.Contains("property=\"og:title\" content=\"Leaderboard: Hungary | Longevity World Cup\"", html);
    }

    [Fact]
    public async Task FlagRouteAlias_UsesCanonicalFlagMetadata()
    {
        var factory = sharedFactory;
        using var client = factory.CreateClient();

        var html = await client.GetStringAsync("/flag/magyarorszag");

        Assert.Contains("rel=\"canonical\" href=\"https://longevityworldcup.com/flag/hungary\"", html);
        Assert.Contains("Current Longevity World Cup athletes representing Hungary.", html);
        Assert.Contains("property=\"og:title\" content=\"Leaderboard: Hungary | Longevity World Cup\"", html);
    }

    [Fact]
    public async Task CustomFlagRoute_UsesNeutralRepresentationMetadata()
    {
        var factory = sharedFactory;
        using var client = factory.CreateClient();

        var html = await client.GetStringAsync("/flag/live-long-enough-to-live-forever");

        Assert.Contains("Current Longevity World Cup athletes representing Live long enough to live forever.", html);
        Assert.Contains("property=\"og:title\" content=\"Leaderboard: Live long enough to live forever | Longevity World Cup\"", html);
        Assert.DoesNotContain("athletes from Live long enough", html);
    }

    [Fact]
    public async Task SharePreviewTitles_DoNotDuplicateBrandSuffix()
    {
        var factory = sharedFactory;
        using var client = factory.CreateClient();

        var html = await client.GetStringAsync("/");

        Assert.Contains("property=\"og:title\" content=\"Longevity World Cup\"", html);
        Assert.DoesNotContain("Longevity World Cup | Longevity World Cup", html);
    }

}
