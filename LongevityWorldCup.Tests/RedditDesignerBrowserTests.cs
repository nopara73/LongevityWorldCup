using System.Text.Json;
using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadA)]
public sealed class RedditDesignerBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Fact]
    public async Task CopyPreview_BlockedClipboardSelectsTheExactTextAndAllowsRetry()
    {
        await using var context = await Browser.NewContextAsync(new() { BaseURL = App.BaseAddress.ToString() });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.RouteAsync("**/api/custom-event-preview/**", route => route.FulfillAsync(new() { Status = 503 }));
        var page = await context.NewPageAsync();
        await page.Clock.InstallAsync();
        await page.GotoAsync("/internal/custom-event-designer.html");
        await page.EvaluateAsync("""
            () => Object.defineProperty(navigator, 'clipboard', { value: {
                async writeText(text) {
                    if (window.blockedText) { window.copiedText = text; return; }
                    window.blockedText = text;
                    throw new DOMException('Denied', 'NotAllowedError');
                }
            }})
            """);
        await page.Locator("#titleInput").FillAsync("Season standings");
        await page.Locator("#contentInput").FillAsync("Week one\n**New results**");
        var copy = page.Locator("[data-copy-source=webpage]");
        await copy.ClickAsync();
        var manual = page.GetByRole(AriaRole.Textbox, new() { Name = "Copy manually" });
        await Assertions.Expect(manual).ToBeFocusedAsync();
        var selected = await manual.EvaluateAsync<string>("el => el.value.slice(el.selectionStart, el.selectionEnd)");
        Assert.Contains("Week one\n**New results**", selected);
        Assert.Equal(await page.EvaluateAsync<string>("() => window.blockedText"), selected);
        await DialogKeyboardBrowserTests.AssertTabLoopAsync(manual, page.Locator("#manualCopyDialog button"));
        Assert.Equal(selected, await manual.EvaluateAsync<string>("field => field.value.slice(field.selectionStart, field.selectionEnd)"));
        Assert.True(await manual.EvaluateAsync<bool>("""
            field => field.scrollHeight <= field.clientHeight + 1 && field.scrollWidth <= field.clientWidth + 1
                && field.clientHeight <= 5 * parseFloat(getComputedStyle(field).lineHeight) + 20
            """), "Four short lines should fit without a scrollbar or a large empty area.");
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(copy).ToBeFocusedAsync();
        await PauseBrowserClockAsync(page);
        await copy.ClickAsync();
        await Assertions.Expect(copy).ToHaveTextAsync("Copied");
        Assert.Equal(selected, await page.EvaluateAsync<string>("() => window.copiedText"));
        await Assertions.Expect(manual).ToBeHiddenAsync();
        await page.Clock.RunForAsync(1400);
        await Assertions.Expect(copy).ToHaveTextAsync("Copy Text");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CopyPreview_LateReplyCannotConfirmOrSelectAnEarlierDraft(bool retry)
    {
        await using var context = await Browser.NewContextAsync(new() { BaseURL = App.BaseAddress.ToString() });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.RouteAsync("**/api/**", route => route.FulfillAsync(new() { Status = 503 }));
        var page = await context.NewPageAsync();
        await page.Clock.InstallAsync();
        await page.GotoAsync("/internal/custom-event-designer.html");
        await page.EvaluateAsync("""
            () => Object.defineProperty(navigator, 'clipboard', { value: {
                writeText(text) {
                    if (window.firstCopy) { window.copied = text; return Promise.resolve(); }
                    return new Promise((resolve, reject) => { window.firstCopy = { resolve, reject }; });
                }
            }})
            """);
        var content = page.Locator("#contentInput");
        var copy = page.Locator("[data-copy-key=slack]");
        await content.FillAsync("Meet at 11");
        await copy.ClickAsync();
        await content.FillAsync("Meet at 12");
        if (retry)
        {
            // Hold the timer so only the next edit can clear the newer confirmation.
            await PauseBrowserClockAsync(page);
            await copy.ClickAsync();
            await Assertions.Expect(copy).ToHaveTextAsync("Copied");
            Assert.Contains("Meet at 12", await page.EvaluateAsync<string>("window.copied"));
            await page.EvaluateAsync("window.firstCopy.reject()");
            await Assertions.Expect(copy).ToHaveTextAsync("Copied");
            await Assertions.Expect(page.Locator("#manualCopyDialog")).ToBeHiddenAsync();
            await content.FillAsync("Meet at 13");
        }
        else
        {
            await page.EvaluateAsync("window.firstCopy.resolve()");
        }
        Assert.Equal("Copy Text", await copy.TextContentAsync());
    }

    [Fact]
    public async Task Queue_LostResponseKeepsTheSameKeyOnlyForTheSameEvent()
    {
        await using var context = await Browser.NewContextAsync(new() { BaseURL = App.BaseAddress.ToString() });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.RouteAsync("**/api/**", route => route.Request.Method == "GET"
            ? route.FallbackAsync() : route.FulfillAsync(new() { Status = 503 }));
        var ids = new List<string?>();
        await context.RouteAsync("**/api/custom-events", route =>
        {
            ids.Add(route.Request.Headers.GetValueOrDefault("idempotency-key"));
            return route.AbortAsync("connectionreset");
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/internal/custom-event-designer.html");
        foreach (var title in new[] { "A mock event", "A mock event", "Another mock event" })
        {
            await page.Locator("#titleInput").FillAsync(title);
            await page.Locator("#postEventBtn").ClickAsync();
            await Assertions.Expect(page.Locator("#directPostStatus.is-error")).ToBeVisibleAsync();
        }
        Assert.Equal(3, ids.Count);
        Assert.All(ids, id => Assert.True(Guid.TryParse(id, out _)));
        Assert.Equal(ids[0], ids[1]);
        Assert.NotEqual(ids[1], ids[2]);
    }

    [Theory]
    [InlineData(1280)]
    [InlineData(360)]
    public async Task RedditDestination_PreviewsPersistsAndQueuesIndependently(int width)
    {
        await using var context = await Browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = App.BaseAddress.ToString(),
            ViewportSize = new ViewportSize { Width = width, Height = 850 },
            ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.RouteAsync("**/api/custom-event-preview/**", route => route.FulfillAsync(new() { Status = 503 }));
        var payload = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/custom-events", async route =>
        {
            using var json = JsonDocument.Parse(route.Request.PostData!);
            payload.TrySetResult(json.RootElement.Clone());
            await route.FulfillAsync(new RouteFulfillOptions
            {
                Status = 200, ContentType = "application/json",
                Body = JsonSerializer.Serialize(new { success = true, eventId = new string('a', 32), queuedTargets = new[] { "reddit" } })
            });
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/internal/custom-event-designer.html", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        foreach (var id in new[] { "sendWebpage", "sendSlack", "sendX" }) await page.Locator("#" + id).UncheckAsync();
        await page.GetByLabel("Reddit", new PageGetByLabelOptions { Exact = true }).CheckAsync();
        await page.Locator("#titleInput").FillAsync("An LWC announcement!");
        await page.Locator("#contentInput").FillAsync("Keep the complete announcement copy.");
        var preview = page.Locator(".preview-block").Filter(new LocatorFilterOptions { HasText = "Reddit Preview" });
        await preview.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
        Assert.Contains("r/LongevityWorldCup", await preview.InnerTextAsync());
        Assert.Contains("Keep the complete announcement copy.", await preview.InnerTextAsync());
        Assert.Equal(1, await preview.Locator("svg").CountAsync());
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= window.innerWidth"));

        var screenshotDirectory = Environment.GetEnvironmentVariable("LWC_REDDIT_SCREENSHOT_DIRECTORY");
        if (!string.IsNullOrWhiteSpace(screenshotDirectory))
        {
            Directory.CreateDirectory(screenshotDirectory);
            await preview.ScreenshotAsync(new LocatorScreenshotOptions { Path = Path.Combine(screenshotDirectory, $"reddit-preview-{width}.png") });
        }

        await page.Locator("#designerSecretInput").FillAsync("test-only-designer-key");
        await page.Locator("#postEventBtn").ClickAsync();
        var sent = await payload.Task.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.True(sent.GetProperty("sendToReddit").GetBoolean());
        foreach (var name in new[] { "sendToWebpage", "sendToSlack", "sendToX", "sendToThreads", "sendToFacebook", "sendToMastodon", "sendToNostr" })
            Assert.False(sent.GetProperty(name).GetBoolean());
        await page.ReloadAsync();
        Assert.True(await page.Locator("#sendReddit").IsCheckedAsync());
        Assert.False(await page.Locator("#sendX").IsCheckedAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Queue_CleanupOnlyAppliesToTheSubmittedDraft(bool editWhileQueueing)
    {
        await using var context = await Browser.NewContextAsync(new() { BaseURL = App.BaseAddress.ToString() });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.RouteAsync("**/api/custom-event-preview/**", route => route.FulfillAsync(new() { Status = 503 }));
        var request = new TaskCompletionSource<IRoute>(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/custom-events", route =>
        {
            request.TrySetResult(route);
            return Task.CompletedTask;
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/internal/custom-event-designer.html");
        await page.Locator("#titleInput").FillAsync("Standings");
        var content = page.Locator("#contentInput");
        await content.FillAsync("First post");
        await page.Locator("#postEventBtn").ClickAsync();
        var pending = await request.Task.WaitAsync(TimeSpan.FromSeconds(15));
        if (editWhileQueueing) await content.FillAsync("Next post");
        var eventId = new string('a', 32);
        await pending.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = JsonSerializer.Serialize(new { success = true, eventId, queuedTargets = new[] { "webpage" } })
        });
        await Assertions.Expect(page.Locator("#directPostStatus.is-success")).ToContainTextAsync(eventId);
        var command = page.Locator("#cleanupCommandOutput");
        if (!editWhileQueueing)
        {
            await Assertions.Expect(command).ToBeVisibleAsync();
            await content.SelectTextAsync();
            await page.Locator("#insertBoldBtn").ClickAsync();
        }
        await Assertions.Expect(content).ToHaveValueAsync(editWhileQueueing ? "Next post" : "[bold](First post)");
        await Assertions.Expect(command).ToBeHiddenAsync();
        await Assertions.Expect(command).ToHaveValueAsync("");
        await Assertions.Expect(page.Locator("#copyCleanupCommandBtn")).ToBeDisabledAsync();
    }

    [Theory]
    [InlineData("text/html", "<h1>Unavailable</h1>")]
    [InlineData("application/json", "{\"success\":true,\"queuedTargets\":[\"webpage\"]}")]
    [InlineData("application/json", "{\"success\":false,\"eventId\":\"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\",\"queuedTargets\":[\"webpage\"]}")]
    public async Task Queue_RequiresAnEventReceiptBeforeOfferingCleanup(string type, string body)
    {
        await using var context = await Browser.NewContextAsync(new() { BaseURL = App.BaseAddress.ToString() });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.RouteAsync("**/api/**", route => route.Request.Method == "GET"
            ? route.FallbackAsync() : route.FulfillAsync(new() { Status = 503 }));
        await context.RouteAsync("**/api/custom-events", route => route.FulfillAsync(new() { ContentType = type, Body = body }));
        var page = await context.NewPageAsync();
        await page.GotoAsync("/internal/custom-event-designer.html");
        await page.Locator("#titleInput").FillAsync("Retain this title");
        await page.Locator("#postEventBtn").ClickAsync();
        await Assertions.Expect(page.Locator("#directPostStatus.is-error")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#cleanupCommandOutput")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#titleInput")).ToHaveValueAsync("Retain this title");
        await Assertions.Expect(page.Locator("#postEventBtn")).ToBeEnabledAsync();
    }

    [Theory]
    [InlineData(1280)]
    [InlineData(360)]
    public async Task RedditDestination_ShowsBlockedLinkAlongsideSuccessfulQueue(int width)
    {
        await using var context = await Browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = App.BaseAddress.ToString(),
            ViewportSize = new ViewportSize { Width = width, Height = 850 },
            ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.RouteAsync("**/api/custom-event-preview/**", route => route.FulfillAsync(new() { Status = 503 }));
        var link = "https://ift.tt/" + new string('a', 150);
        await context.RouteAsync("**/api/custom-events", route => route.FulfillAsync(new RouteFulfillOptions
        {
            Status = 200, ContentType = "application/json",
            Body = JsonSerializer.Serialize(new { success = true, eventId = new string('b', 32), queuedTargets = new[] { "webpage" }, blockedRedditLink = link })
        }));

        var page = await context.NewPageAsync();
        await page.GotoAsync("/internal/custom-event-designer.html", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.Locator("#sendReddit").CheckAsync();
        await page.Locator("#titleInput").FillAsync("An LWC announcement!");
        await page.Locator("#contentInput").FillAsync($"Source {link}");
        await page.Locator("#postEventBtn").ClickAsync();

        var notice = page.Locator("#redditLinkNotice");
        await Assertions.Expect(notice).ToBeVisibleAsync();
        await Assertions.Expect(notice).ToContainTextAsync(link);
        await Assertions.Expect(page.Locator("#directPostStatus")).ToContainTextAsync("for webpage");
        Assert.True(await notice.EvaluateAsync<bool>("el => el.scrollWidth <= el.clientWidth"));
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= window.innerWidth"));
    }
}
