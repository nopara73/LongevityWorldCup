using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class BadgeBurstTests
{
    private static readonly DateTime At = new(2026, 10, 15, 12, 0, 0, DateTimeKind.Utc);

    private static EventItem Award(string id, string text, int minutes = 0) =>
        new(id, EventType.BadgeAward, text, At.AddMinutes(minutes), 8, true);

    // The public feed is newest first, so a row's later members follow its first award.
    private static readonly EventItem[] Feed =
    [
        Award("other-athlete", "slug[bela] badge[Host]"),
        Award("first", "slug[ada] badge[PhenoAge – Lowest] place[1]"),
        Award("podcast", "slug[ada] badge[Podcast]"),
        Award("solo", "slug[ada] badge[Host] solo[true]"),
        Award("second", "slug[ada] badge[Best Domain – Liver] cat[Global] place[1]"),
        Award("third", "slug[ada] badge[Age Reduction] cat[Division] val[Men's] place[2]"),
        Award("earlier", "slug[ada] badge[Host]", minutes: -5)
    ];

    [Fact]
    public void GroupLinkOpensTheRowTheTimelineShows()
    {
        var burst = BadgeBurst.Find(Feed, "first");

        Assert.NotNull(burst);
        Assert.Equal("/events?badges=first", burst.Path);
        Assert.Equal("Ada bagged 3 new badges", burst.Headline("Ada"));
        Assert.Equal(["Pheno Age – lowest", "Best domain – liver", "Age reduction"], burst.Awards.Select(award => BadgeMedal.Display(award.Label)));
        Assert.Equal("mars", BadgeMedal.For(burst.Awards[2]).Icon);
        Assert.Equal(MedalRarity.Rare, BadgeMedal.For(burst.Awards[2]).Rarity);
        Assert.Equal(MedalShape.Hexagon, BadgeMedal.For(burst.Awards[1]).Shape);
    }

    [Theory]
    [InlineData("second")]
    [InlineData("other-athlete")]
    [InlineData("solo")]
    [InlineData("missing")]
    public void OnlyARowsFirstAwardOfSeveralNamesAGroup(string id) => Assert.Null(BadgeBurst.Find(Feed, id));

    [Fact]
    public void CacheKeyIncludesRimAndBothGradientColours()
    {
        var medal = BadgeMedal.For(new("Age reduction", "Division", "Men's", 1));
        Assert.NotEqual(medal.CacheKey, (medal with { Rarity = MedalRarity.Rare }).CacheKey);
        Assert.NotEqual(medal.CacheKey, (medal with { To = medal.From }).CacheKey);
    }

    [Fact]
    public void GroupIdentityRequiresDistinctPublicAwards()
    {
        var first = Feed[1];
        var second = Feed[4];
        Assert.Null(BadgeBurst.Find([first, first], first.Id));
        Assert.Null(BadgeBurst.Find([first, second with { Id = "" }], first.Id));
        Assert.Null(BadgeBurst.Find([first, second with { VisibleOnWebsite = false }], first.Id));
        Assert.Null(BadgeBurst.Find([first, second with { OccurredAtUtc = At.AddMinutes(1) }], first.Id));
        Assert.Null(BadgeBurst.Find([first, second with { OccurredAtUtc = At.AddSeconds(-1) }], first.Id));
    }

    [Fact]
    public async Task GroupWithNoPortraitEscapesTheNameAndStillRenders()
    {
        await using var factory = new TestWebApplicationFactory();
        const string name = "Ada & <Test> \"A\"";
        var shared = SharedHighlight.Create(BadgeBurst.Find(Feed, "first")!, new JsonObject { ["Name"] = name });
        var html = SharedHighlightHtml.Render(shared);
        Assert.Contains(WebUtility.HtmlEncode(name) + " bagged 3 new badges", html);
        Assert.DoesNotContain("<Test>", html);
        Assert.Contains("shared-highlight-emblem", html);
        var images = factory.Services.GetRequiredService<BadgeBurstOgImageService>();
        var card = images.Plan(shared);
        Assert.NotNull(card);
        Assert.Null(card.Portrait);
        Assert.NotNull(await images.EnsureRenderedImageAsync(card));
    }

    [Fact]
    public async Task GroupPageAndPreviewUseTheSamePublicAwards()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateClient();
        var events = factory.Services.GetRequiredService<EventDataService>();
        events.CreateBadgeAwardEvents([
            ("siim_land", At, "Age reduction", "Division", "Men's", 1, false, null, null),
            ("siim_land", At, "Age reduction", "Generation", "Millennials", 2, false, null, null),
            ("siim_land", At, "Bortz pace of aging", "Global", null, 3, false, null, null),
            ("siim_land", At.AddSeconds(-1), "Age reduction", "Global", null, 1, false, null, null)
        ], skipIfExists: false);
        var group = events.PublicFeed.Items.Where(e => e.Type == EventType.BadgeAward && e.OccurredAtUtc == At).ToArray();
        Assert.Equal(3, group.Length);
        var id = group[0].Id;
        var url = "/events?badges=" + id;
        var html = await client.GetStringAsync(url + "&utm_source=sharing");
        const string title = "Siim Land bagged 3 new badges";
        Assert.Contains($"property=\"og:title\" content=\"{title} | Longevity World Cup\"", html);
        Assert.Contains($"property=\"og:url\" content=\"https://longevityworldcup.com{url}\"", html);
        Assert.Contains("<link rel=\"canonical\" href=\"https://longevityworldcup.com/events\"", html);
        var body = WebUtility.HtmlDecode(html.Split("<body")[1]);
        Assert.Contains(title, body);
        Assert.Contains("Men's Division", body);
        Assert.Contains("Millennials", body);
        Assert.Contains("Bortz pace of aging", body);
        Assert.Contains("15 October 2026", body);
        var png = WebUtility.HtmlDecode(html.Split("property=\"og:image\" content=\"")[1].Split('"')[0]);
        Assert.StartsWith($"https://longevityworldcup.com/og/badges/{id}.png?v=", png);
        var preview = $"/og/badges/{id}/preview";
        using var lookup = await client.GetAsync(preview);
        lookup.EnsureSuccessStatusCode();
        Assert.True(lookup.Headers.CacheControl?.NoStore);
        var image = await lookup.Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(new Uri(png).PathAndQuery, image!["imageUrl"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/og/badges/{group[1].Id}/preview")).StatusCode);
        using var response = await client.GetAsync(png);
        response.EnsureSuccessStatusCode();
        Assert.Contains("immutable", response.Headers.CacheControl!.ToString());
        Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);
        using var stale = await client.GetAsync($"/og/badges/{id}.png?v=old");
        Assert.True(stale.Headers.CacheControl!.MustRevalidate);
        Assert.Equal(await response.Content.ReadAsByteArrayAsync(), await stale.Content.ReadAsByteArrayAsync());
        Assert.DoesNotContain("/og/badges/", await client.GetStringAsync(url + "&BADGES=" + id));
        Assert.DoesNotContain("/og/badges/", await client.GetStringAsync("/events?badges=" + group[1].Id));
        Assert.Contains("/og/event.png?event=" + id, await client.GetStringAsync(url + "&event=" + id));

        void Hide(string awardId) => factory.Services.GetRequiredService<DatabaseManager>().Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = "UPDATE Events SET VisibleOnWebsite = 0 WHERE Id = @id";
            cmd.Parameters.AddWithValue("@id", awardId);
            Assert.Equal(1, cmd.ExecuteNonQuery());
        });

        Hide(group[2].Id);
        events.ReloadIntoCache();
        var revised = (await client.GetFromJsonAsync<JsonObject>(preview))!["imageUrl"]!.GetValue<string>();
        Assert.StartsWith($"/og/badges/{id}.png?v=", revised);
        Assert.NotEqual(new Uri(png).PathAndQuery, revised);
        Assert.NotNull(response.Headers.ETag);
        using var check = new HttpRequestMessage(HttpMethod.Get, png);
        check.Headers.IfNoneMatch.Add(response.Headers.ETag);
        using var refreshed = await client.SendAsync(check);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        Assert.NotEqual(response.Headers.ETag, refreshed.Headers.ETag);
        Assert.True(refreshed.Headers.CacheControl?.MustRevalidate);
        Assert.Contains($"property=\"og:image\" content=\"https://longevityworldcup.com{revised}\"", await client.GetStringAsync(url));

        Hide(id);
        events.ReloadIntoCache();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(preview)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(png)).StatusCode);
        Assert.DoesNotContain("/og/badges/", await client.GetStringAsync(url));
    }
}
