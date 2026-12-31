using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadD)]
public sealed class TabsAndAccordionsBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    private Task<IBrowserContext> AtWidthAsync(int width) => NewContextAsync(Browser, App, new()
    {
        ViewportSize = new() { Width = width, Height = 844 }, ReducedMotion = ReducedMotion.Reduce
    });

    private static async Task ResizeAndCheckFocusAsync(IPage page, ILocator target, int width, int height)
    {
        await Assertions.Expect(target).ToBeFocusedAsync();
        await page.SetViewportSizeAsync(width, height);
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        await Assertions.Expect(target).ToBeFocusedAsync();
        await Assertions.Expect(target).ToBeInViewportAsync(new() { Ratio = 0.99f });
        // A fixed header can obscure a target even with a perfect intersection ratio.
        Assert.True(await target.EvaluateAsync<bool>("""
            el => {
                const r = el.getBoundingClientRect();
                return [r.top + 3, r.bottom - 3].every(y => el.contains(document.elementFromPoint(r.left + r.width / 2, y)));
            }
            """));
    }

    [Theory]
    [InlineData("/join", ".play-join-card--pro .play-join-biomarkers summary", 390)]
    [InlineData("/join", ".play-join-card--pro .play-join-biomarkers summary", 320)]
    [InlineData("/plugin/support", "details summary", 1440)]
    public async Task Resize_KeepsTheOpenDisclosureAndKeyboardFocus(string path, string selector, int width)
    {
        await using var context = await AtWidthAsync(width);
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, path);
        var summary = page.Locator(selector).Last;
        if (width == 320)
        {
            await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
            await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
            Assert.True(await summary.EvaluateAsync<bool>("""
                s => s.closest('.play-join-card').scrollWidth <= s.closest('.play-join-card').clientWidth + 1
                """));
        }
        await summary.PressAsync("Enter");
        await ResizeAndCheckFocusAsync(page, summary, width, 340);
        Assert.True(await summary.EvaluateAsync<bool>("s => s.parentElement.open"));
        if (path == "/join")
        {
            // A fully visible control can still lose its keyboard outline at either edge.
            const string outlineFits = """
                el => {
                    const style = getComputedStyle(el);
                    const ring = parseFloat(style.outlineWidth) + parseFloat(style.outlineOffset);
                    const r = el.getBoundingClientRect();
                    return el.matches(':focus-visible') && ring > 0 && r.top >= ring && r.bottom + ring <= innerHeight;
                }
                """;
            Assert.True(await summary.EvaluateAsync<bool>(outlineFits));
            await ResizeAndCheckFocusAsync(page, summary, 844, 390);
            Assert.True(await summary.EvaluateAsync<bool>(outlineFits));
            await page.Keyboard.PressAsync("Tab");
            var share = page.Locator(".play-join-card--pro .play-join-biomarkers-share");
            await ResizeAndCheckFocusAsync(page, share, width, 340);
            Assert.True(await share.EvaluateAsync<bool>(outlineFits));
        }
    }

    [Theory]
    [InlineData(1440, 390)]
    [InlineData(390, 390)]
    [InlineData(320, 320)]
    public async Task FlagRoster_KeepsTheSummaryAndAthleteInView(int width, int newWidth)
    {
        await using var context = await AtWidthAsync(width);
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/leaderboard?group=flags");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        if (width == 320) await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);

        var team = page.Locator(".flag-team:visible").Nth(6);
        var summary = team.Locator("summary");
        var first = team.Locator(".flag-athlete-link").First;
        // Open from the bottom edge, with the whole roster below the fold.
        await summary.EvaluateAsync("s => s.scrollIntoView({ block: 'end', behavior: 'instant' })");
        await summary.PressAsync("Enter");
        await Assertions.Expect(first).ToBeInViewportAsync(new() { Ratio = 0.99f });
        await ResizeAndCheckFocusAsync(page, summary, newWidth, width == newWidth ? 370 : 530);
        if (width == 390)
            await ResizeAndCheckFocusAsync(page, summary, 1240, 515);
        await page.Keyboard.PressAsync("Tab");
        await ResizeAndCheckFocusAsync(page, first, newWidth, 340);
    }

    [Fact]
    public async Task Resize_KeepsTheSelectedClockTabInsideTheProfile()
    {
        await using var context = await AtWidthAsync(390);
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/athlete/benjamin-garden");
        await page.Locator("#ageTabBortz").PressAsync("ArrowRight");
        var tab = page.Locator("#ageTabPheno");
        await ResizeAndCheckFocusAsync(page, tab, 390, 370);
        await Assertions.Expect(tab).ToHaveAttributeAsync("aria-selected", "true");
    }
}
