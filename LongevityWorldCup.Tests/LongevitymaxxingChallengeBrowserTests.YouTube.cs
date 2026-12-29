using Microsoft.Playwright;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

public sealed partial class LongevitymaxxingChallengeBrowserTests
{
    private const string YouTubeTitle = "Prolactin Is THE Root Cause of Hair Loss?! Absci’s New Drug May Prove It";
    [Theory]
    [InlineData(1280, ColorScheme.Light, true)]
    [InlineData(844, ColorScheme.Dark, false)]
    [InlineData(390, ColorScheme.Dark, true)]
    [InlineData(320, ColorScheme.Light, false)]
    public async Task DiscussionYouTube_CardsFitPostsAndRepliesAndRetainOriginalLinks(int width, ColorScheme theme, bool signedIn)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 900 }, ColorScheme = theme
        });
        await StubDiscussionThumbnailAsync(context);
        const string postUrl = "https://www.youtube.com/watch?v=usE4x1Gyss0&t=93s&list=PLtest";
        const string replyUrl = "https://youtu.be/usE4x1Gyss0?t=42";
        var state = YouTubeDiscussionState($"@Ari Able check this out if you have time:\n{postUrl}", $"Try this part: {replyUrl}");
        var page = await OpenDiscussionPolishAsync(context, state, "#discussion/post/p7/5", signedIn);
        var thread = DiscussionThread(page, "p7", 5);
        var post = thread.Locator(":scope > p .lmx-discussion-video");
        var reply = thread.Locator("[data-discussion-reply-body] .lmx-discussion-video");
        await Assertions.Expect(post).ToHaveAttributeAsync("href", postUrl);
        await Assertions.Expect(reply).ToHaveAttributeAsync("href", replyUrl);
        await Assertions.Expect(thread.Locator(":scope > p .lmx-note-mention")).ToHaveTextAsync("@Ari Able");
        await Assertions.Expect(thread.Locator(":scope > p")).ToContainTextAsync("check this out if you have time:");
        await Assertions.Expect(thread.Locator("iframe")).ToHaveCountAsync(0);
        foreach (var card in new[] { post, reply })
        {
            await Assertions.Expect(card.Locator(".lmx-discussion-video-title")).ToHaveTextAsync(YouTubeTitle);
            await Assertions.Expect(card.Locator(".lmx-discussion-video-author")).ToHaveTextAsync("Perfect Hair Health");
            await Assertions.Expect(card).ToHaveAttributeAsync("aria-label", $"Watch {YouTubeTitle} on YouTube (opens in a new tab)");
            await card.ScrollIntoViewIfNeededAsync();
            await Assertions.Expect(card).ToBeVisibleAsync();
            await Assertions.Expect(card).ToHaveAttributeAsync("target", "_blank");
            await Assertions.Expect(card).ToHaveAttributeAsync("rel", "noopener noreferrer ugc");
            await card.FocusAsync();
            await Assertions.Expect(card).ToBeFocusedAsync();
            Assert.True(await card.EvaluateAsync<bool>("e => getComputedStyle(e).outlineStyle !== 'none'"));
            Assert.True(await card.EvaluateAsync<bool>("e => { const r = e.getBoundingClientRect(), p = e.parentElement.getBoundingClientRect(), m = e.querySelector('.lmx-discussion-video-media').getBoundingClientRect(), t = e.querySelector('.lmx-discussion-video-title'); return r.width <= 360 && Math.abs(m.width / m.height - 16 / 9) < .02 && r.left >= p.left && r.right <= p.right + 1 && t.scrollHeight <= t.clientHeight && getComputedStyle(t).webkitLineClamp === 'none'; }"));
            await Assertions.Expect(card.Locator("img")).ToHaveAttributeAsync("loading", "lazy");
        }
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
        var captureDirectory = Environment.GetEnvironmentVariable("LWC_DISCUSSION_CAPTURE_DIR");
        if (!string.IsNullOrEmpty(captureDirectory))
        {
            Directory.CreateDirectory(captureDirectory);
            await thread.ScreenshotAsync(new() { Path = Path.Combine(captureDirectory, $"youtube-{width}-{theme}.png") });
        }
        if (width == 390)
        {
            // Keep the entire keyboard target between the sticky header and the bottom edge.
            await reply.PressAsync("Shift+Tab");
            await page.Keyboard.PressAsync("Tab");
            await Assertions.Expect(reply).ToBeFocusedAsync();
            await Assertions.Expect(reply).ToBeInViewportAsync(new() { Ratio = 0.99f });
            await page.SetViewportSizeAsync(844, 280);
            await Assertions.Expect(reply).ToBeInViewportAsync(new() { Ratio = 0.99f });
            await Assertions.Expect(reply).ToBeFocusedAsync();
            Assert.True(await reply.EvaluateAsync<bool>("""
                card => {
                    const box = card.getBoundingClientRect();
                    return box.top >= window.lwcPageHeaderInset(card) + 5 && box.bottom <= innerHeight - 5
                        && card.scrollWidth <= card.clientWidth && card.scrollHeight <= card.clientHeight;
                }
                """));
        }
    }

    [Fact]
    public async Task DiscussionYouTube_RecognizesVideoUrlsWithoutTurningOtherLinksIntoPreviews()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        await StubDiscussionThumbnailAsync(context);
        var videos = new[] { "https://youtu.be/usE4x1Gyss0", "www.youtube.com/watch?v=usE4x1Gyss0", "https://m.youtube.com/shorts/usE4x1Gyss0", "https://music.youtube.com/watch?v=usE4x1Gyss0", "https://www.youtube.com/live/usE4x1Gyss0", "https://www.youtube.com/embed/usE4x1Gyss0" };
        var ordinary = new[] { "https://youtube.com.evil.test/watch?v=usE4x1Gyss0", "https://example.com/watch?v=usE4x1Gyss0", "https://youtube.com/@channel", "https://youtube.com/playlist?list=PLtest", "https://youtube.com/watch?v=too-short", "https://youtu.be/usE4x1Gyss0/extra", "https://youtube.com:8443/watch?v=usE4x1Gyss0" };
        var state = YouTubeDiscussionState(string.Join("\n", videos.Select(url => $"({url}).")), string.Join("\n", ordinary) + " <script>alert(1)</script>");
        var page = await OpenDiscussionPolishAsync(context, state, "#discussion/post/p7/5", signedIn: false);
        var thread = DiscussionThread(page, "p7", 5);
        await Assertions.Expect(thread.Locator(":scope > p .lmx-discussion-video")).ToHaveCountAsync(videos.Length);
        await Assertions.Expect(thread.Locator("[data-discussion-reply-body] .lmx-discussion-video")).ToHaveCountAsync(0);
        await Assertions.Expect(thread.Locator("[data-discussion-reply-body] .lmx-discussion-text-link")).ToHaveCountAsync(ordinary.Length);
        await Assertions.Expect(thread.Locator("script")).ToHaveCountAsync(0);
        await Assertions.Expect(thread.Locator("[data-discussion-reply-body]")).ToContainTextAsync("<script>alert(1)</script>");
        foreach (var card in await thread.Locator(".lmx-discussion-video").AllAsync())
            await Assertions.Expect(card.Locator("img")).ToHaveAttributeAsync("src", "https://i.ytimg.com/vi/usE4x1Gyss0/hqdefault.jpg");
    }

    [Fact]
    public async Task DiscussionYouTube_FailedThumbnailKeepsTheCardAndLinkUsable()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        await context.RouteAsync("https://i.ytimg.com/**", route => route.AbortAsync());
        const string url = "https://www.youtube.com/watch?v=usE4x1Gyss0";
        var page = await OpenDiscussionPolishAsync(context, YouTubeDiscussionState(url, "A reply."), "#discussion/post/p7/5", signedIn: false);
        var card = DiscussionThread(page, "p7", 5).Locator(".lmx-discussion-video");
        await Assertions.Expect(card.Locator(".lmx-discussion-video-title")).ToHaveTextAsync(YouTubeTitle);
        await card.ScrollIntoViewIfNeededAsync();
        await Assertions.Expect(card).ToHaveClassAsync("lmx-discussion-video has-error");
        await Assertions.Expect(card.Locator("img")).ToBeHiddenAsync();
        await Assertions.Expect(card.Locator(".lmx-discussion-video-play")).ToBeVisibleAsync();
        await Assertions.Expect(card).ToHaveAttributeAsync("href", url);
        await card.FocusAsync();
        await Assertions.Expect(card).ToBeFocusedAsync();
        // Exercise native keyboard navigation without depending on YouTube availability.
        await context.RouteAsync(url, route => route.FulfillAsync(new() { ContentType = "text/html", Body = "Video destination" }));
        var popup = await page.RunAndWaitForPopupAsync(() => page.Keyboard.PressAsync("Enter"));
        await popup.WaitForDocumentLoadedAsync();
        Assert.Equal(url, popup.Url);
    }

    [Fact]
    public async Task DiscussionYouTube_RetriesMissingMetadataWithoutReplacingCardsOrDrafts()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        await StubDiscussionThumbnailAsync(context);
        var calls = 0;
        await context.RouteAsync("**/api/previews/youtube/*", async route =>
        {
            if (++calls == 1) await route.FulfillAsync(new() { Status = 503 });
            else await FulfillJsonAsync(route, JsonSerializer.Serialize(new { videoId = "usE4x1Gyss0", title = YouTubeTitle, authorName = "Perfect Hair Health" }));
        });
        var page = await OpenDiscussionPolishAsync(context,
            YouTubeDiscussionState("https://youtu.be/usE4x1Gyss0", "https://www.youtube.com/watch?v=usE4x1Gyss0&t=20"), "#discussion/post/p7/5");
        var thread = DiscussionThread(page, "p7", 5);
        var cards = thread.Locator(".lmx-discussion-video");
        await Assertions.Expect(cards.First.Locator(".lmx-discussion-video-title")).ToHaveTextAsync("Watch on YouTube");
        await Assertions.Expect(cards.Last.Locator(".lmx-discussion-video-title")).ToHaveTextAsync("Watch on YouTube");
        Assert.Equal(1, calls);
        await thread.Locator("[data-discussion-reply]").ClickAsync();
        await thread.Locator("textarea").FillAsync("Keep my draft while the title loads.");
        await cards.First.EvaluateAsync("e => window.originalVideoCard = e");
        // The fallback title is also the initial markup. Retry is armed only
        // after the response is consumed and hydration removes is-loading.
        await Assertions.Expect(thread.Locator(".lmx-discussion-video.is-loading")).ToHaveCountAsync(0);
        await page.Clock.FastForwardAsync(31_100);
        await Assertions.Expect(cards.First.Locator(".lmx-discussion-video-title")).ToHaveTextAsync(YouTubeTitle);
        await Assertions.Expect(cards.Last.Locator(".lmx-discussion-video-title")).ToHaveTextAsync(YouTubeTitle);
        Assert.Equal(2, calls);
        Assert.True(await cards.First.EvaluateAsync<bool>("e => e === window.originalVideoCard"));
        await Assertions.Expect(thread.Locator("textarea")).ToBeFocusedAsync();
        await Assertions.Expect(thread.Locator("textarea")).ToHaveValueAsync("Keep my draft while the title loads.");
    }

    [Fact]
    public async Task DiscussionYouTube_MetadataIsPlainTextAndLongTitlesRemainReadable()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = 320, Height = 900 } });
        await StubDiscussionThumbnailAsync(context);
        var title = "A very long video title about a careful experiment and what its findings mean <img src=x onerror=alert(1)> & more";
        await context.RouteAsync("**/api/previews/youtube/*", route => FulfillJsonAsync(route,
            JsonSerializer.Serialize(new { videoId = "usE4x1Gyss0", title, authorName = "Channel <script>alert(1)</script>" })));
        var page = await OpenDiscussionPolishAsync(context, YouTubeDiscussionState("https://youtu.be/usE4x1Gyss0", "A reply."), "#discussion/post/p7/5", signedIn: false);
        var card = DiscussionThread(page, "p7", 5).Locator(".lmx-discussion-video");
        await Assertions.Expect(card.Locator(".lmx-discussion-video-title")).ToHaveTextAsync(title);
        await Assertions.Expect(card.Locator(".lmx-discussion-video-details img, .lmx-discussion-video-details script")).ToHaveCountAsync(0);
        Assert.True(await card.EvaluateAsync<bool>("e => { const t=e.querySelector('.lmx-discussion-video-title'), a=e.querySelector('.lmx-discussion-video-author'); return t.scrollHeight <= t.clientHeight && t.getBoundingClientRect().bottom <= a.getBoundingClientRect().top && document.documentElement.scrollWidth <= innerWidth; }"));
    }

    private static JsonObject YouTubeDiscussionState(string note, string reply)
    {
        var state = DiscussionWorkspaceState();
        foreach (var collection in new[] { state["notes"]!, state["public"]!["notes"]! })
        {
            var post = collection.AsArray()[0]!;
            post["note"] = note;
            post["replies"] = JsonSerializer.SerializeToNode(new[] { Reply("youtube-reply", "p1", "Browser Tester", reply, "2026-07-01T09:59:30Z") });
            post["replyCount"] = 1;
            post["lastActivityAtUtc"] = "2026-07-01T09:59:30Z";
        }
        return state;
    }

    private static Task StubDiscussionThumbnailAsync(IBrowserContext context) => context.RouteAsync("https://i.ytimg.com/**", route => route.FulfillAsync(new()
    {
        ContentType = "image/svg+xml",
        Body = "<svg xmlns='http://www.w3.org/2000/svg' width='480' height='360'><rect width='480' height='360' fill='#202d38'/><rect y='45' width='480' height='270' fill='#4d7184'/></svg>"
    }));
}
