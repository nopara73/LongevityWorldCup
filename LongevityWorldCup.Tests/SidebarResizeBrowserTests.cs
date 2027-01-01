using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadD)]
public sealed class SidebarResizeBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    private Task<IBrowserContext> AtSizeAsync(int width, int height)
        => NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            ReducedMotion = ReducedMotion.Reduce
        });

    private static async Task<ILocator> FocusLastFlagAsync(IPage page, string path = "/leaderboard")
    {
        await NavigateAndSettleAsync(page, path);
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await page.Locator(".sidebar-toggle").PressAsync("Enter");
        await Assertions.Expect(page.Locator(".sidebar-close")).ToBeFocusedAsync();
        var flags = page.Locator("#flag-filter-section input:visible");
        await flags.Nth(-2).FocusAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(flags.Last).ToBeFocusedAsync();
        return flags.Last;
    }

    [Theory]
    [InlineData(1440, 900, 1440, 410)]
    [InlineData(390, 844, 1240, 710)]
    [InlineData(390, 844, 320, 420)]
    [InlineData(390, 844, 390, 378)]
    public async Task FilterResize_KeepsTheWholeFocusedFlagInView(int width, int height, int nextWidth, int nextHeight)
    {
        await using var context = await AtSizeAsync(width, height);
        var page = await context.NewPageAsync();
        var flag = await FocusLastFlagAsync(page);
        var label = page.Locator("#flag-filter-section label:visible").Last;
        await Assertions.Expect(label).ToBeInViewportAsync(new() { Ratio = 0.99f });
        var initialY = await page.EvaluateAsync<double>("scrollY");
        if (width == 390 && nextWidth == 390)
            await PhonePopupBottomBrowserTests.SetKeyboardViewportAsync(page, nextHeight);
        else
            await page.SetViewportSizeAsync(nextWidth, nextHeight);
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        await Assertions.Expect(flag).ToBeFocusedAsync();
        await Assertions.Expect(label).ToBeInViewportAsync(new() { Ratio = 0.99f });
        Assert.True(await page.Locator("#flag-filter-section ul").EvaluateAsync<bool>("list => list.scrollWidth <= list.clientWidth + 1"));
        if (nextWidth <= 390)
            Assert.Equal(initialY, await page.EvaluateAsync<double>("scrollY"));
        await page.Keyboard.PressAsync("Shift+Tab");
        var previous = page.Locator("#flag-filter-section label:visible").Nth(-2);
        await Assertions.Expect(previous).ToBeInViewportAsync(new() { Ratio = 0.99f });
        if (nextWidth == 320)
        {
            await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
            await page.SetViewportSizeAsync(844, 340);
            await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
            await Assertions.Expect(previous).ToBeInViewportAsync(new() { Ratio = 0.99f });
            await page.Keyboard.PressAsync("Space");
            await Assertions.Expect(previous.Locator("input")).ToBeCheckedAsync();
            await Assertions.Expect(previous).ToBeInViewportAsync(new() { Ratio = 0.99f });
        }
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(flag).ToBeFocusedAsync();
        await Assertions.Expect(label).ToBeInViewportAsync(new() { Ratio = 0.99f });
    }

    [Fact]
    public async Task FilterResize_TransfersTheCollapsedRailAndWrapsAroundActiveFilters()
    {
        await using var context = await AtSizeAsync(1440, 900);
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/leaderboard");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        var rail = page.Locator(".sidebar-rail");
        await rail.FocusAsync();
        await Assertions.Expect(rail).ToBeFocusedAsync();
        await page.SetViewportSizeAsync(390, 844);
        var toggle = page.Locator(".sidebar-toggle");
        await Assertions.Expect(toggle).ToBeFocusedAsync();
        await Assertions.Expect(toggle).ToBeInViewportAsync(new() { Ratio = 0.99f });
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(page.Locator(".sidebar-close")).ToBeFocusedAsync();
        // A plain Tab from the header should not measure every flag to find the sheet boundaries.
        var measured = await page.EvaluateAsync<int>("""
            () => {
                const inputs = new Set();
                const bounds = Element.prototype.getBoundingClientRect;
                Element.prototype.getBoundingClientRect = function () {
                    if (this.matches('.sidebar-filter-list input')) inputs.add(this);
                    return bounds.call(this);
                };
                try {
                    document.activeElement.dispatchEvent(new KeyboardEvent('keydown', { key: 'Tab', bubbles: true, cancelable: true }));
                    return inputs.size;
                } finally {
                    Element.prototype.getBoundingClientRect = bounds;
                }
            }
            """);
        Assert.Equal(0, measured);
        await page.Locator("input[name=leagueTrack][value=Amateur i]").PressAsync("Space");
        var clear = page.Locator("#clearSidebarFiltersBtn");
        await clear.PressAsync("Shift+Tab");
        await Assertions.Expect(page.Locator("#showLeaderboardResults")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(clear).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(toggle).ToBeFocusedAsync();

        await page.SetViewportSizeAsync(1440, 900);
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        await rail.FocusAsync();
        await Assertions.Expect(rail).ToBeFocusedAsync();
    }

    [Fact]
    public async Task FilterResize_RespectsManualScrollingUntilFocusMoves()
    {
        await using var context = await AtSizeAsync(390, 844);
        var page = await context.NewPageAsync();
        await FocusLastFlagAsync(page);
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        var list = page.Locator(".sidebar-filter-list");
        // Shrink the keyboard viewport before the browser delivers the pending scroll event.
        await list.EvaluateAsync("""
            list => {
                list.scrollTop = 0;
                Object.defineProperty(visualViewport, 'height', { configurable: true, value: 378 });
                visualViewport.dispatchEvent(new Event('resize'));
            }
            """);
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        Assert.Equal(0, await list.EvaluateAsync<int>("list => list.scrollTop"));
        await page.SetViewportSizeAsync(320, 420);
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        Assert.Equal(0, await list.EvaluateAsync<int>("list => list.scrollTop"));
        await page.Keyboard.PressAsync("Shift+Tab");
        await Assertions.Expect(page.Locator("#flag-filter-section label:visible").Nth(-2)).ToBeInViewportAsync(new() { Ratio = 0.99f });
    }

    [Fact]
    public async Task FilterResize_KeepsTheLastFlagAboveTheStandingsWhenTheToolbarWraps()
    {
        await using var context = await AtSizeAsync(1440, 900);
        var page = await context.NewPageAsync();
        var flag = await FocusLastFlagAsync(page);
        await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
        await page.SetViewportSizeAsync(1440, 410);
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        await page.Keyboard.PressAsync("Shift+Tab");
        await page.Keyboard.PressAsync("Tab");
        await page.SetViewportSizeAsync(390, 844);
        await Assertions.Expect(page.Locator(".sidebar-panel")).ToHaveAttributeAsync("role", "dialog");
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        await page.SetViewportSizeAsync(1440, 900);
        await Assertions.Expect(page.Locator(".sidebar-panel")).ToHaveAttributeAsync("role", "region");
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        await Assertions.Expect(flag).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator("#flag-filter-section label:visible").Last).ToBeInViewportAsync(new() { Ratio = 0.99f });
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/leaderboard")]
    public async Task FilterResize_HandsOffThePhoneOnlyResultsButton(string path)
    {
        await using var context = await AtSizeAsync(390, 844);
        var page = await context.NewPageAsync();
        await FocusLastFlagAsync(page, path);
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.Locator("#showLeaderboardResults")).ToBeFocusedAsync();
        await page.SetViewportSizeAsync(1240, 710);
        var close = page.Locator(".sidebar-close");
        await Assertions.Expect(close).ToBeFocusedAsync();
        await Assertions.Expect(close).ToBeInViewportAsync(new() { Ratio = 1 });
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator(".sidebar-toggle")).ToBeFocusedAsync();
    }

    [Theory]
    [InlineData("/ruleset", ".documentation-nav-links a")]
    [InlineData("/plugin/censor", "aside summary")]
    public async Task AsideResize_KeepsTheLastKeyboardTargetVisible(string path, string selector)
    {
        await using var context = await AtSizeAsync(1440, 900);
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, path);
        var links = page.Locator(selector);
        await links.Nth(-2).FocusAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(links.Last).ToBeFocusedAsync();
        await page.SetViewportSizeAsync(1440, 390);
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        await Assertions.Expect(links.Last).ToBeInViewportAsync(new() { Ratio = 0.99f });
        await Assertions.Expect(links.Last).ToBeFocusedAsync();
        if (path == "/plugin/censor")
        {
            Assert.True(await links.Last.EvaluateAsync<bool>("""
                summary => {
                    const style = getComputedStyle(summary);
                    const edge = parseFloat(style.outlineWidth) + parseFloat(style.outlineOffset);
                    const rect = summary.getBoundingClientRect();
                    const panel = summary.closest('aside').getBoundingClientRect();
                    return style.outlineStyle !== 'none' && rect.left - edge >= panel.left
                        && rect.right + edge <= panel.right && rect.bottom + edge <= Math.min(panel.bottom, innerHeight);
                }
                """), "The privacy checklist should show the entire keyboard outline.");
        }
    }
}
