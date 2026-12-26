using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadD)]
public sealed class AthleteMediaBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture) : BrowserIntegrationTest(browserFixture, appFixture)
{
    private async Task<IBrowserContext> ContextAsync(int width)
    {
        var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            ViewportSize = new() { Width = width, Height = 844 },
            HasTouch = width < 600,
            ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.AddInitScriptAsync("localStorage.setItem('gmaSkipAll', 'true')");
        return context;
    }

    [Theory]
    [InlineData(390)]
    [InlineData(1280)]
    public async Task ViewingNewStoriesKeepsTheWholeCollectionAccessible(int width)
    {
        await using var context = await ContextAsync(width);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/martin-helstab");
        var badge = page.Locator("#athlete-profile .am-badge");
        await Assertions.Expect(badge).ToBeVisibleAsync();
        var total = await badge.InnerTextAsync();
        if (width < 600) await badge.TapAsync();
        else await badge.ClickAsync();
        var list = page.Locator(".am-items button");
        await Assertions.Expect(page.Locator(".am-shelf h2")).ToHaveTextAsync("Martin Helstáb");
        var count = await list.CountAsync();
        Assert.True(count > 2);
        Assert.Equal($"{count} stories", total);
        await list.First.ClickAsync();
        await Assertions.Expect(page.Locator(".am-detail .am-action")).ToHaveAttributeAsync("target", "_blank");
        await page.Keyboard.PressAsync("ArrowRight");
        await Assertions.Expect(page.Locator(".am-top > span")).ToHaveTextAsync($"2 / {count}");
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator(".am-shelf")).ToContainTextAsync("Caught up");
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator(".am-caught .am-badge")).ToBeVisibleAsync();
        await page.ReloadAsync();
        await page.Locator(".am-caught .am-badge").ClickAsync();
        await Assertions.Expect(list).ToHaveCountAsync(count);
        await page.Locator(".am-shelf [data-filter=listen]").ClickAsync();
        await list.First.ClickAsync();
        await Assertions.Expect(page.Locator(".am-detail .am-type")).ToHaveTextAsync("audio");
        await page.GoBackAsync();
        await Assertions.Expect(page.Locator(".am-shelf [data-filter=listen]")).ToHaveAttributeAsync("aria-pressed", "true");
    }

    [Fact]
    public async Task ANewPublicationRelightsTheRingWithoutMarkingTheExistingStoryNew()
    {
        await using var context = await ContextAsync(390);
        var page = await context.NewPageAsync();
        var titles = new[] { "First" };
        await page.RouteAsync("**/assets/athlete-media.json*", route => route.FulfillAsync(new()
        {
            Json = titles.Select(title => new
            {
                title,
                source = "Test",
                format = "article",
                kind = "read",
                credits = new { martin_helstab = "by" },
                url = $"https://example.org/{title}"
            }).ToArray()
        }));

        await page.GotoAsync("/athlete/martin-helstab");
        await page.Locator(".am-badge").TapAsync();
        await Assertions.Expect(page.Locator(".am-detail h2")).ToHaveTextAsync("First");
        await Assertions.Expect(page.Locator(".am-detail [data-move]")).ToHaveCountAsync(0);
        await page.Locator(".am-detail [data-close]").TapAsync();
        await Assertions.Expect(page.Locator(".am-dialog")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator(".am-caught .am-badge")).ToBeVisibleAsync();

        titles = ["First", "Second"];
        await page.ReloadAsync();
        await page.Locator(".am-badge").TapAsync();
        await Assertions.Expect(page.Locator(".am-shelf .am-top p")).ToHaveTextAsync("2 stories · 1 new");
        await Assertions.Expect(page.Locator(".am-items button").First).ToContainTextAsync("Second");
    }

    [Fact]
    public async Task SharedPanelReturnsFromGuestAndClipsLinkToFullConversation()
    {
        await using var context = await ContextAsync(1100);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/dave-pascoe");
        await page.Locator(".am-badge").ClickAsync();
        await page.Locator(".am-items button").Filter(new() { HasText = "Four sleep trackers" }).ClickAsync();
        await page.Locator(".am-credits a[href='/athlete/siim-land']").ClickAsync();
        await Assertions.Expect(page.Locator("#athleteName")).ToContainTextAsync("Siim Land");
        await page.GoBackAsync();
        await Assertions.Expect(page.Locator(".am-detail h2")).ToContainTextAsync("Four sleep trackers");
        await page.Locator(".am-detail [data-back]").ClickAsync();
        await page.Locator(".am-items button").Filter(new() { HasText = "basement herb garden" }).ClickAsync();
        await Assertions.Expect(page.Locator(".am-full")).ToHaveAttributeAsync("href", "https://www.youtube.com/watch?v=b3D1k1-w9K4");
    }

    [Fact]
    public async Task BrowseFindsAuthoredWorkAndRecoversFromAnUnavailableCatalog()
    {
        await using var context = await ContextAsync(320);
        var page = await context.NewPageAsync();
        await page.RouteAsync("**/assets/athlete-media.json*", r => r.FulfillAsync(new() { Status = 503 }));
        await page.GotoAsync("/stories");
        var retry = page.Locator("#am-status button");
        await Assertions.Expect(retry).ToBeVisibleAsync();
        await page.UnrouteAsync("**/assets/athlete-media.json*");
        await retry.ClickAsync();
        await page.Locator("#am-filters [data-filter=by]").ClickAsync();
        await page.Locator("#athlete-media input").FillAsync("Klaus Townsend");
        await page.Locator(".am-card").First.ClickAsync();
        await Assertions.Expect(page.Locator(".am-credits a[href='/athlete/klaus-townsend']")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator(".am-credits").First).ToContainTextAsync("by");
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator(".am-dialog")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#athlete-media input")).ToHaveValueAsync("Klaus Townsend");
    }
}
