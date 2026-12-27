using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadD)]
public sealed class DelayedClipboardBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OldDenialCannotNavigateAfterCopyingAgain(bool menu)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, HasTouch = true, IsMobile = true,
            ReducedMotion = ReducedMotion.Reduce
        });
        await context.RouteAsync("**/api/events", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = """
                [{"Id":"one","Type":1,"Text":"slug[michael_lustgarten]","OccurredAt":"2026-06-01T12:00:00Z","Relevance":10},
                 {"Id":"two","Type":1,"Text":"slug[wen_z]","OccurredAt":"2026-05-01T12:00:00Z","Relevance":9}]
                """
        }));
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, menu ? "/" : "/events");
        if (menu) await page.Locator("header .site-menu-toggle").TapAsync();
        await page.EvaluateAsync("""
            () => {
                window.copies = [];
                Object.defineProperty(navigator, 'clipboard', { value: {
                    writeText: () => new Promise((resolve, reject) => copies.push({ resolve, reject }))
                }});
                window.opened = [];
                window.open = url => opened.push(url);
                navigation.addEventListener('navigate', e => { opened.push(e.destination.url); e.preventDefault(); });
            }
            """);
        var links = page.Locator(menu ? "#site-menu a[data-mcp-url]" : ".event-permalink:not([data-lwc-share])");
        await links.First.PressAsync("Enter");
        await links.Last.PressAsync("Enter");
        await page.EvaluateAsync("copies[1].resolve()");
        await page.EvaluateAsync("copies[0].reject()");
        Assert.Empty(await page.EvaluateAsync<string[]>("opened"));
        Assert.True(await links.Last.EvaluateAsync<bool>("e => e.classList.contains('is-copied')"));

        await links.First.PressAsync("Enter");
        await page.EvaluateAsync("copies[2].reject()");
        Assert.Equal(await links.First.EvaluateAsync<string>("e => e.href"), Assert.Single(await page.EvaluateAsync<string[]>("opened")));
    }
}
