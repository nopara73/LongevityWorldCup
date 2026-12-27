using System.Net;
using System.Text.Json;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Business.IndexNow;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class HighlightArticleTests
{
    [Fact]
    public async Task UpcomingAnnouncementsAppearAtTheirPublicationTimeEvenWithoutAnotherWrite()
    {
        var clock = new SummaryClock();
        await using var factory = new TestWebApplicationFactory(builder => builder.ConfigureServices(
            services => services.AddSingleton<TimeProvider>(clock)));
        using var client = factory.CreateClient();
        var events = factory.Services.GetRequiredService<EventDataService>();
        var id = events.CreateCustomEvent("Scheduled news", "An update", clock.GetUtcNow().UtcDateTime.AddMinutes(5));
        const string path = "/highlights/scheduled-news";
        var before = events.PublicFeed;
        Assert.DoesNotContain(id, await client.GetStringAsync("/api/events"));
        Assert.DoesNotContain(path, await client.GetStringAsync("/sitemap.xml"));
        using var miss = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.NotFound, miss.StatusCode);
        Assert.DoesNotContain("Scheduled news", await miss.Content.ReadAsStringAsync());
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(path)).StatusCode);
        Assert.NotEqual(before.ETag, events.PublicFeed.ETag);
        Assert.Contains(path, await client.GetStringAsync("/sitemap.xml"));
        Assert.Contains(id, await client.GetStringAsync("/api/events"));
    }

    [Fact]
    public async Task RecoveryCatalog_EscapesScriptClosersAndOmitsArticleBodies()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateClient();
        const string title = "Results </script><script>example</script>";
        factory.Services.GetRequiredService<EventDataService>().CreateCustomEvent(title, "Article body only");
        using var response = await client.GetAsync("/highlights/results");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(title, html);
        Assert.DoesNotContain("Article body only", html);
        var json = html.Split("id=\"notFoundNearMisses\">")[1].Split("</script>")[0];
        using var data = JsonDocument.Parse(json);
        Assert.Contains(data.RootElement.GetProperty("items").EnumerateArray(), item => item.GetProperty("n").GetString() == title);
    }

    [Fact]
    public async Task ExistingRulingIsReadableAndShareableWithoutScripts()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var ruling = CompetitionRuling.MacLeod;
        ruling.RecordOnWebsite(factory.Services.GetRequiredService<EventDataService>());
        const string slug = "connor-and-duncan-macleod-disqualified";
        const string path = "/highlights/" + slug;
        using var old = await client.GetAsync($"/events?event={ruling.Id:N}&utm_source=archive");
        Assert.Equal(HttpStatusCode.MovedPermanently, old.StatusCode);
        Assert.Equal(path + "?utm_source=archive", old.Headers.Location?.OriginalString);
        var html = await client.GetStringAsync(path + "?utm_source=archive");
        Assert.Contains($"<link rel=\"canonical\" href=\"https://longevityworldcup.com{path}\"", html);
        Assert.Contains("property=\"og:type\" content=\"article\"", html);
        Assert.Contains("property=\"article:published_time\"", html);
        Assert.Contains("https://longevityworldcup.com/og/highlight/" + slug + ".png?v=", html);
        Assert.Contains("<h1 id=\"highlight-title\">" + ruling.Title + "</h1>", html);
        Assert.Contains("data-lwc-view-group", html);
        var obituary = html.IndexOf("data-lwc-view src=\"/assets/content-images/macleod-obituary.jpg?v=", StringComparison.Ordinal);
        var decision = html.IndexOf("data-lwc-view src=\"/assets/content-images/macleod-ruling.jpg?v=", StringComparison.Ordinal);
        Assert.True(obituary >= 0 && decision > obituary);
        Assert.Contains("href=\"/athlete/connor-macleod\"", html);
        Assert.Contains("href=\"/athlete/duncan-macleod\"", html);
        Assert.Contains($"href=\"{ruling.Evidence}\">security footage</a>", html);
        Assert.Contains($"href=\"{ruling.Permalink}\">Official ruling</a>", html);
        Assert.Contains($"href=\"{CompetitionRuling.Amendment}\"", html);
        Assert.Contains("src=\"/assets/content-images/macleod-amendment.png", html);
        Assert.Contains("data-lwc-share", html);
        Assert.Contains("href=\"/events\"", html);
        using var head = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, path));
        Assert.Equal(HttpStatusCode.OK, head.StatusCode);
        Assert.Empty(await head.Content.ReadAsByteArrayAsync());
        using var png = await client.GetAsync("/og/highlight/" + slug + ".png");
        Assert.Equal("image/png", png.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task SharedAthleteEventOpensAndPreviewsAsWhatHappened()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateClient();
        var events = factory.Services.GetRequiredService<EventDataService>();
        events.CreateNewRankEvents([("siim_land", new DateTime(2026, 11, 18, 12, 0, 0, DateTimeKind.Utc), 6, "michael_lustgarten")]);
        var id = events.PublicFeed.Items.Single(item => item.Type == EventType.NewRank && item.OccurredAtUtc.Day == 18 && item.OccurredAtUtc.Month == 11).Id;

        var html = await client.GetStringAsync("/events?event=" + id);
        const string sentence = "Siim Land took 6th place in Ultimate League from Michael Lustgarten, PhD";
        Assert.Contains($"<title>{sentence} | Longevity World Cup</title>", html);
        Assert.Contains($"property=\"og:title\" content=\"{sentence} | Longevity World Cup\"", html);
        Assert.Contains($"property=\"og:url\" content=\"https://longevityworldcup.com/events?event={id}\"", html);
        Assert.Contains($"https://longevityworldcup.com/og/event.png?event={id}&amp;v=", html);
        Assert.DoesNotContain("/og/athlete/", html);
        Assert.Contains("property=\"og:description\" content=\"18 November 2026 UTC\"", html);
        Assert.Contains("<link rel=\"canonical\" href=\"https://longevityworldcup.com/events\"", html);
        Assert.Contains("data-athlete-slug=\"siim-land\">Siim Land</a> took 6th place", html);
        Assert.Contains("href=\"/athlete/michael-lustgarten\"", html);
        Assert.Contains("18 November 2026", html);

        foreach (var path in new[] { "/events", "/events?event=unknown" })
            Assert.DoesNotContain("shared-highlight-title", await client.GetStringAsync(path));
    }

    [Fact]
    public async Task ConcurrentPreviewRequestsRepairAnEmptyImageAndOnlyEvictOldRenders()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateClient();
        var ruling = CompetitionRuling.MacLeod;
        ruling.RecordOnWebsite(factory.Services.GetRequiredService<EventDataService>());
        const string url = "/og/highlight/connor-and-duncan-macleod-disqualified.png";
        var original = await client.GetByteArrayAsync(url);
        Assert.NotEmpty(original);
        var cache = Path.Combine(factory.WorkingDirectory, "highlight-previews");
        var image = Assert.Single(Directory.GetFiles(cache, "*.png"));
        await File.WriteAllBytesAsync(image, []);
        var unrelated = Path.Combine(cache, "example.png");
        await File.WriteAllTextAsync(unrelated, "other");
        for (var i = 0; i < 256; i++)
        {
            var older = Path.Combine(cache, $"{i:x24}.png");
            await File.WriteAllTextAsync(older, "old");
            File.SetLastWriteTimeUtc(older, DateTime.UnixEpoch.AddDays(i));
        }

        var images = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => client.GetByteArrayAsync(url)));
        Assert.All(images, bytes => Assert.Equal(original, bytes));
        Assert.Equal(original, await File.ReadAllBytesAsync(image));
        Assert.Equal("other", await File.ReadAllTextAsync(unrelated));
        Assert.False(File.Exists(Path.Combine(cache, $"{0:x24}.png")));
        Assert.True(File.Exists(Path.Combine(cache, $"{1:x24}.png")));
        Assert.Empty(Directory.GetFiles(cache, "*.tmp"));
    }

    [Fact]
    public async Task SharedImagesFollowThePublicEventEvenWhenAnAthleteHasSeveral()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateClient();
        var events = factory.Services.GetRequiredService<EventDataService>();
        var day = new DateTime(2026, 10, 5, 12, 0, 0, DateTimeKind.Utc);
        events.CreateNewRankEvents([("siim_land", day, 6, "michael_lustgarten"), ("siim_land", day.AddMinutes(1), 4, null)]);
        var items = events.PublicFeed.Items.Where(item => item.Type == EventType.NewRank && item.OccurredAtUtc.Date == day.Date && item.Text.StartsWith("slug[siim_land]", StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, items.Length);
        var id = items[0].Id;
        async Task<string> ImageUrl(string eventId)
        {
            var html = await client.GetStringAsync("/events?event=" + eventId);
            return WebUtility.HtmlDecode(html.Split("property=\"og:image\" content=\"")[1].Split('"')[0]);
        }

        var url = await ImageUrl(id);
        var other = await ImageUrl(items[1].Id);
        Assert.NotEqual(other, url);
        using var image = await client.GetAsync(url);
        image.EnsureSuccessStatusCode();
        Assert.Equal("image/png", image.Content.Headers.ContentType?.MediaType);
        Assert.Contains("immutable", image.Headers.CacheControl!.ToString());
        Assert.NotEqual(await client.GetByteArrayAsync(other), await image.Content.ReadAsByteArrayAsync());
        using var stale = await client.GetAsync("/og/event.png?event=" + id + "&v=stale");
        Assert.True(stale.Headers.CacheControl!.MustRevalidate);
        Assert.Equal(await image.Content.ReadAsByteArrayAsync(), await stale.Content.ReadAsByteArrayAsync());

        factory.Services.GetRequiredService<DatabaseManager>().Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = "UPDATE Events SET VisibleOnWebsite = 0 WHERE Id = @id";
            cmd.Parameters.AddWithValue("@id", id);
            Assert.Equal(1, cmd.ExecuteNonQuery());
        });
        events.ReloadIntoCache();
        Assert.NotNull(image.Headers.ETag);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.IfNoneMatch.Add(image.Headers.ETag);
        using var hidden = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        Assert.DoesNotContain("shared-highlight-title", await client.GetStringAsync("/events?event=" + id));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(other)).StatusCode);
    }

    [Fact]
    public void NamesCannotEndTheHeadlineOrAddADestination()
    {
        var item = new EventItem("id", EventType.Joined, "slug[odd_name]", DateTime.UtcNow, 5, true);
        const string name = "O’Neil\uE002 & Q\nhttps://example.org";
        var shared = SharedHighlight.Create(item, _ => new System.Text.Json.Nodes.JsonObject { ["Name"] = name })!;
        Assert.Null(shared.Link);
        Assert.Equal(name + " joined Longevity World Cup", shared.Headline);
    }

    [Fact]
    public void SharedHighlight_ShowsAnyAthleteNameAsPlainText()
    {
        var item = new EventItem("a&b", EventType.Joined, "slug[odd_name]", new DateTime(2026, 11, 18, 0, 0, 0, DateTimeKind.Utc), 5, true);
        var highlight = SharedHighlight.Create(item, _ => new System.Text.Json.Nodes.JsonObject { ["Name"] = "<b>O'Neil</b> \"Q\" & Co" })!;
        Assert.Equal("<b>O'Neil</b> \"Q\" & Co joined Longevity World Cup", highlight.Headline);
        var html = LongevityWorldCup.Website.Tools.SharedHighlightHtml.Render(highlight);
        Assert.Contains("&lt;b&gt;O&#39;Neil&lt;/b&gt; &quot;Q&quot; &amp; Co</a> joined", html);
        Assert.DoesNotContain("<b>", html);
        Assert.Contains("data-share-url=\"/events?event=a%26b\"", html);
    }

    [Fact]
    public async Task PublicationReservesSlugsWithoutRepublishingAndWithdrawalRevokesDiscoveryAndImages()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var events = factory.Services.GetRequiredService<EventDataService>();
        var database = factory.Services.GetRequiredService<DatabaseManager>();
        var first = events.CreateCustomEvent("[bold](Café) results!", "Visit [someone](javascript:evil) <script>alert(1)</script>");
        var second = events.CreateCustomEvent("Cafe results", "Second");
        var hidden = events.CreateCustomEvent("Private announcement", "Do not expose", visibleOnWebsite: false);
        const string path = "/highlights/cafe-results";
        var html = await client.GetStringAsync(path);
        Assert.Contains("<b>Caf&#233;</b>", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.DoesNotContain("href=\"javascript:", html);
        Assert.Contains("Second", await client.GetStringAsync(path + "-2"));
        Assert.Contains(path + "</loc>", await client.GetStringAsync("/sitemap.xml"));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/highlights/private-announcement")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/og/highlight/private-announcement.png")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/events?event=" + hidden)).StatusCode);

        var catalog = factory.Services.GetRequiredService<IndexNowContentSnapshot>();
        const string url = SitemapService.SiteBaseUrl + path;
        var initial = catalog.Build(default);
        ChangeFirst("Text = 'Updated headline'");
        var edited = catalog.Build(default);
        Assert.NotEqual(initial[url], edited[url]);
        Assert.Equal(initial[url + "-2"], edited[url + "-2"]);
        var editedHtml = await client.GetStringAsync(path);
        Assert.Contains("Updated headline", editedHtml);
        Assert.DoesNotContain("highlight-posters", editedHtml);
        var image = "/og/highlight/cafe-results.png";
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(image)).StatusCode);
        ChangeFirst("VisibleOnWebsite = 0");
        Assert.DoesNotContain(url, catalog.Build(default).Keys);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(image)).StatusCode);
        Assert.DoesNotContain(path + "</loc>", await client.GetStringAsync("/sitemap.xml"));
        var third = events.CreateCustomEvent("Cafe results", "Third");
        using var feed = JsonDocument.Parse(await client.GetStringAsync("/api/events"));
        var published = feed.RootElement.EnumerateArray().ToDictionary(e => e.GetProperty("Id").GetString()!);
        Assert.DoesNotContain(first, published.Keys);
        Assert.DoesNotContain(hidden, published.Keys);
        Assert.Equal(path + "-2", published[second].GetProperty("ArticlePath").GetString());
        Assert.Equal(path + "-3", published[third].GetProperty("ArticlePath").GetString());

        void ChangeFirst(string assignment)
        {
            database.Run(sqlite =>
            {
                using var cmd = sqlite.CreateCommand();
                cmd.CommandText = $"UPDATE Events SET {assignment} WHERE Id = @id";
                cmd.Parameters.AddWithValue("@id", first);
                Assert.Equal(1, cmd.ExecuteNonQuery());
            });
            events.ReloadIntoCache();
        }
    }
}
