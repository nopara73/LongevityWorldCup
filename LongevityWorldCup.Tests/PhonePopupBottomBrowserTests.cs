using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadC)]
public sealed class PhonePopupBottomBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Fact]
    public async Task TouchRowPreview_LeavesTheGestureAreaClear()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 320, Height = 568 }, IsMobile = true, HasTouch = true,
            ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await SetBottomInsetAsync(page, 34);
        await NavigateAndSettleAsync(page, "/leaderboard");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await page.AddStyleTagAsync(new() { Content = "html { font-size: 22px; }" });
        var rank = page.Locator("tbody tr[data-athlete-name='Wen Z'] .rank-td");
        await StickyHeaderPopupBrowserTests.PositionAsync(rank, 325);
        await rank.TapAsync();
        var preview = page.Locator("#leaderboard-peek");
        await Assertions.Expect(preview).ToBeVisibleAsync();
        await AssertAboveAsync(preview, 568 - 34);
    }

    [Fact]
    public async Task LandscapeResultShare_LeavesTheDockUsableWhenItsHeightChanges()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 844, Height = 390 }, IsMobile = true, HasTouch = true,
            ReducedMotion = ReducedMotion.Reduce
        });
        await context.AddInitScriptAsync("Object.defineProperty(navigator, 'share', {value: undefined});");
        var page = await context.NewPageAsync();
        await SetBottomInsetAsync(page, 21);
        await NavigateAndSettleAsync(page, "/pheno-age");
        await FlowActionDockBrowserTests.FillBioageStepOneAsync(page, DateTime.UtcNow.AddDays(-9).ToString("yyyy-MM-dd"));
        await FlowActionDockBrowserTests.FillPhenoBiomarkersAsync(page);
        await FlowActionDockBrowserTests.RevealBioageResultAsync(page);
        var trigger = page.Locator(".bioage-result-share");
        var dock = page.Locator(".flow-action-stack--docked");
        await Assertions.Expect(dock).ToBeVisibleAsync();
        await StickyHeaderPopupBrowserTests.PositionAsync(trigger, 185);
        await trigger.TapAsync();
        var menu = page.Locator(".lwc-share");
        await Assertions.Expect(menu).ToHaveAttributeAsync("aria-modal", "false");
        var progress = page.Locator("#site-sticky-progress.visible");
        await Assertions.Expect(progress).ToBeVisibleAsync();
        Assert.True(await menu.EvaluateAsync<bool>("e => e.getBoundingClientRect().top >= document.querySelector('#site-sticky-progress').getBoundingClientRect().bottom"));
        Assert.True(await menu.EvaluateAsync<bool>("e => e.scrollHeight <= e.clientHeight + 1"));
        await AssertAboveAsync(menu, await dock.EvaluateAsync<double>("e => e.getBoundingClientRect().top"));

        // A wrapped action can grow the existing dock without a window resize.
        var oldHeight = await dock.EvaluateAsync<double>("e => e.getBoundingClientRect().height");
        await dock.EvaluateAsync("e => e.style.paddingTop = '36px'");
        await page.WaitForFunctionAsync("height => parseFloat(document.documentElement.style.getPropertyValue('--flow-action-dock-height')) > height + 12", oldHeight);
        await AssertAboveAsync(menu, await dock.EvaluateAsync<double>("e => e.getBoundingClientRect().top"));
        var last = menu.Locator(".lwc-share__destination").Last;
        await last.ScrollIntoViewIfNeededAsync();
        Assert.True(await last.EvaluateAsync<bool>("e => { const r = e.getBoundingClientRect(); return e.contains(document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2)); }"));
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(menu).ToBeHiddenAsync();
        await Assertions.Expect(trigger).ToBeFocusedAsync();
    }

    internal static async Task SetBottomInsetAsync(IPage page, int inset)
    {
        var session = await page.Context.NewCDPSessionAsync(page);
        await session.SendAsync("Emulation.setSafeAreaInsetsOverride", new()
        {
            ["insets"] = new Dictionary<string, object> { ["bottom"] = inset }
        });
    }

    internal static async Task AssertAboveAsync(ILocator popup, double boundary)
    {
        var bottom = await popup.EvaluateAsync<double>("e => e.getBoundingClientRect().bottom");
        Assert.True(bottom <= boundary + 0.5, $"Popup ends at {bottom:F1}px, below the usable edge at {boundary:F1}px.");
    }
}
