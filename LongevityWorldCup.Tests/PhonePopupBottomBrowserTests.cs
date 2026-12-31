using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadC)]
public sealed class PhonePopupBottomBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData("/leaderboard", "#sample", ".lwc-tip.is-open", 390)]
    // Keep the athlete card scrollable even with the compact landscape header and no badges.
    [InlineData("/events", ".event-message a[data-athlete-slug]", "#eventAthletePreview", 320)]
    public async Task ReadingPopup_EndSurvivesKeyboardResize(string path, string trigger, string selector, int height)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 844, Height = height }, ReducedMotion = ReducedMotion.Reduce
        });
        await MockBadgeAwardAsync(context);
        var page = await context.NewPageAsync();
        if (trigger == "#sample") await page.Clock.InstallAsync();
        await NavigateAndSettleAsync(page, path);
        await page.AddStyleTagAsync(new() { Content = "html { font-size: 200% !important; }" });
        await page.Keyboard.PressAsync("Tab");
        var owner = page.Locator(trigger).First;
        if (trigger == "#sample")
        {
            await page.EvaluateAsync("""
                () => {
                    const button = document.createElement('button');
                    button.id = 'sample';
                    button.textContent = 'Details';
                    button.title = 'Long content with all words preserved. '.repeat(80);
                    button.style.cssText = 'position:fixed;top:120px;left:30%';
                    document.body.append(button);
                }
                """);
        }
        else await StickyHeaderPopupBrowserTests.PositionAsync(owner, 202);
        await owner.EvaluateAsync("e => e.focus({preventScroll:true})");
        var panel = page.Locator(selector);
        await Assertions.Expect(panel).ToBeVisibleAsync();
        await owner.PressAsync("Tab");
        await AssertEndSurvivesRefitAsync(panel, () => SetKeyboardViewportAsync(page, height - 64));
        if (trigger == "#sample")
        {
            // Two keyboard updates in a frame can clamp the scroll position
            // without giving ResizeObserver a different final box to report.
            var remaining = await panel.EvaluateAsync<double>("""
                popup => {
                    const reduced = visualViewport.height;
                    for (const height of [innerHeight, reduced]) {
                        Object.defineProperty(visualViewport, 'height', { configurable: true, value: height });
                        visualViewport.dispatchEvent(new Event('resize'));
                    }
                    return popup.scrollHeight - popup.clientHeight - popup.scrollTop;
                }
                """);
            Assert.InRange(remaining, -1, 1);
        }
        await page.Keyboard.PressAsync("Control+Home");
        await SetKeyboardViewportAsync(page, height - 90);
        Assert.Equal(0, await panel.EvaluateAsync<double>("e => e.scrollTop"));
        if (selector == "#eventAthletePreview") await StickyHeaderPopupBrowserTests.AssertMidpointSurvivesRefitAsync(panel);
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(owner).ToBeFocusedAsync();
        // Cross both the warm and the ordinary keyboard tooltip delays.
        if (trigger == "#sample") await page.Clock.RunForAsync(1000);
        await Assertions.Expect(panel).ToBeHiddenAsync();
    }

    [Theory]
    [InlineData("/leaderboard", "#leaderboardTitle [data-lwc-share]", ".lwc-share", 844, 390)]
    [InlineData("/athlete/michael-lustgarten", "#shareAthleteProfile", "#athleteShareMenu", 844, 270)]
    [InlineData("/leaderboard", "[aria-controls=site-menu]:visible", ".site-menu-body", 1024, 470)]
    public async Task Menu_JumpsKeepTheEdgeActionVisible(string path, string trigger, string selector, int width, int height)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height }, ReducedMotion = ReducedMotion.Reduce
        });
        await context.AddInitScriptAsync("Object.defineProperty(navigator, 'share', {value: undefined});");
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, path);
        await page.AddStyleTagAsync(new() { Content = "html { font-size: 200% !important; }" });
        var owner = page.Locator(trigger).First;
        await owner.PressAsync("Enter");
        var panel = page.Locator(selector);
        await Assertions.Expect(panel).ToBeVisibleAsync();
        var actions = panel.Locator("button:enabled:visible, a[href]:visible");
        await AssertEndSurvivesRefitAsync(panel, () => selector == ".site-menu-body"
            ? page.SetViewportSizeAsync(width, height - 64) : SetKeyboardViewportAsync(page, height - 64));
        await Assertions.Expect(actions.Last).ToBeFocusedAsync();
        await Assertions.Expect(actions.Last).ToBeInViewportAsync(new() { Ratio = 1 });
        await page.Keyboard.PressAsync("Control+Home");
        await Assertions.Expect(actions.First).ToBeFocusedAsync();
        await Assertions.Expect(actions.First).ToBeInViewportAsync(new() { Ratio = 1 });
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(owner).ToBeFocusedAsync();
    }

    internal static async Task AssertEndSurvivesRefitAsync(ILocator panel, Func<Task> refit)
    {
        var page = panel.Page;
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        Assert.True(await panel.EvaluateAsync<bool>("e => e.contains(document.activeElement)"));
        var previous = await panel.EvaluateAsync<int>("e => e.scrollHeight - e.clientHeight");
        Assert.True(previous > 0);
        await page.Keyboard.PressAsync("Control+End");
        await page.WaitForFunctionAsync("e => e.scrollTop + e.clientHeight >= e.scrollHeight - 1", await panel.ElementHandleAsync());
        await refit();
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        var edges = await panel.EvaluateAsync<double[]>("e => [e.scrollTop, e.scrollHeight - e.clientHeight]");
        Assert.True(edges[1] > previous, $"The scroll range should grow beyond {previous}px, got {edges[1]}px.");
        Assert.InRange(edges[0], edges[1] - 1, edges[1] + 1);
        Assert.True(await panel.EvaluateAsync<bool>("e => e.contains(document.activeElement)"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TouchRowPreview_LeavesTheGestureAreaClear(bool ordered)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 320, Height = 568 }, IsMobile = true, HasTouch = true,
            ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await SetBottomInsetAsync(page, 34);
        await NavigateAndSettleAsync(page, ordered ? "/leaderboard?sort=glucose&then=hba1c" : "/leaderboard");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await page.AddStyleTagAsync(new() { Content = "html { font-size: 22px; }" });
        var target = ordered
            ? page.Locator("tbody td[data-order-key='glucose'][title]").First
            : page.Locator("tbody tr[data-athlete-name='Wen Z'] .rank-td");
        await StickyHeaderPopupBrowserTests.PositionAsync(target, 325);
        await target.TapAsync(new() { Force = true }); // The row's name link covers the cell.
        var preview = page.Locator("#leaderboard-peek");
        await Assertions.Expect(preview).ToBeVisibleAsync();
        await AssertAboveAsync(preview, 568 - 34);
        if (ordered)
        {
            var results = preview.Locator(".lb-peek-results");
            await Assertions.Expect(results.Locator(".lb-peek-value")).ToHaveCountAsync(2);
            await Assertions.Expect(results.Locator(".lb-peek-field").First).ToHaveTextAsync((await target.GetAttributeAsync("data-label"))!);
            await Assertions.Expect(results.Locator(".lb-peek-result").First).ToHaveTextAsync(await target.InnerTextAsync());
            var tested = (await target.GetAttributeAsync("title"))!.Split("Tested ")[1];
            await Assertions.Expect(results).ToContainTextAsync($"Tested {tested}");
            await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
        }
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
        await Assertions.Expect(page.Locator("#site-sticky-progress")).ToBeHiddenAsync();
        Assert.True(await menu.EvaluateAsync<bool>("e => e.getBoundingClientRect().top >= 0"));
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

    [Theory]
    [InlineData("#leaderboardTitle [data-lwc-share]", ".lwc-share.is-sheet", ".lwc-share__destination:last-child")]
    [InlineData(".sidebar-toggle", "#leaderboardFilters.expanded", "#showLeaderboardResults")]
    public async Task PhoneSheet_FollowsTheKeyboardAsLeaderboardSearchLosesFocus(string trigger, string panel, string action)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 722 }, IsMobile = true, HasTouch = true,
            ReducedMotion = ReducedMotion.Reduce
        });
        await context.AddInitScriptAsync("Object.defineProperty(navigator, 'share', {value: undefined});");
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/leaderboard");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        var search = page.Locator("#athleteSearch");
        await search.TapAsync();
        await SetKeyboardViewportAsync(page, 444);
        await search.FillAsync("mar");
        var opener = page.Locator(trigger);
        await StickyHeaderPopupBrowserTests.PositionAsync(opener, 175);
        await opener.TapAsync();
        var sheet = page.Locator(panel);
        await Assertions.Expect(sheet).ToBeVisibleAsync();
        await AssertAboveAsync(sheet, 444);
        await SetKeyboardViewportAsync(page, 310, 34);
        await AssertAboveAsync(sheet, 344);
        Assert.True(await sheet.EvaluateAsync<bool>("e => e.getBoundingClientRect().top >= visualViewport.offsetTop - 1"));
        var last = sheet.Locator(action);
        await last.ScrollIntoViewIfNeededAsync();
        Assert.True(await last.EvaluateAsync<bool>("e => { const r = e.getBoundingClientRect(); return r.top >= visualViewport.offsetTop && r.bottom <= visualViewport.offsetTop + visualViewport.height + 1 && e.contains(document.elementFromPoint(r.x + r.width/2, r.y + r.height/2)); }"));
        await SetKeyboardViewportAsync(page, 722);
        Assert.InRange(await sheet.EvaluateAsync<double>("e => e.getBoundingClientRect().bottom"), 721, 723);
        await Assertions.Expect(search).ToHaveValueAsync("mar");
    }

    [Fact]
    public async Task TappingRankAfterTyping_KeepsTheSamePreviewWhenTheKeyboardCloses()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 722 }, IsMobile = true, HasTouch = true,
            ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/leaderboard");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        var search = page.Locator("#athleteSearch");
        await search.TapAsync();
        await SetKeyboardViewportAsync(page, 444);
        await search.FillAsync("michael");
        var athlete = page.Locator(".leaderboard tbody .athlete-name[href='/athlete/michael-lustgarten']");
        var rank = athlete.Locator("xpath=ancestor::tr").Locator(".rank-td");
        await StickyHeaderPopupBrowserTests.PositionAsync(rank, 210);
        await rank.TapAsync(new() { Force = true }); // The row's name link covers the rank.
        var preview = page.Locator("#leaderboard-peek");
        await Assertions.Expect(preview).ToBeVisibleAsync();
        await AssertAboveAsync(preview, 444);
        await SetKeyboardViewportAsync(page, 722);
        await Assertions.Expect(preview).ToBeVisibleAsync();
        Assert.Equal("/athlete/michael-lustgarten", await preview.Locator("a.lb-peek-top").EvaluateAsync<string>("a => new URL(a.href).pathname"));
        await Assertions.Expect(athlete).ToHaveAttributeAsync("aria-details", "leaderboard-peek");
        await search.TapAsync();
        await Assertions.Expect(preview).ToBeHiddenAsync();
        await Assertions.Expect(search).ToHaveValueAsync("michael");
    }

    [Theory]
    [InlineData("/events", ".event-message .badge-explained[role=button]", ".badge-tip[open]")]
    [InlineData("/athlete/michael-lustgarten", "#shareAthleteProfile", "#athleteShareMenu")]
    public async Task OpenBadgeAndProfileShare_StayInsideThePannedVisualViewport(string path, string trigger, string panel)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 722 }, IsMobile = true, HasTouch = true,
            ReducedMotion = ReducedMotion.Reduce
        });
        await context.AddInitScriptAsync("Object.defineProperty(navigator, 'share', {value: undefined});");
        await MockBadgeAwardAsync(context);
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, path);
        await page.Locator(trigger).First.TapAsync();
        var popup = page.Locator(panel);
        await Assertions.Expect(popup).ToBeVisibleAsync();
        await SetKeyboardViewportAsync(page, 410, 34);
        await AssertAboveAsync(popup, 444);
        Assert.True(await popup.EvaluateAsync<bool>("e => e.getBoundingClientRect().top >= visualViewport.offsetTop - 1"));
        await SetKeyboardViewportAsync(page, 410, 0);
        await AssertAboveAsync(popup, 410);
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(popup).ToBeHiddenAsync();
    }

    [Fact]
    public async Task ShortBadgeExplanation_FitsBesideItsOwnerAboveTheKeyboard()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 720, Height = 450 },
            ReducedMotion = ReducedMotion.Reduce
        });
        await MockBadgeAwardAsync(context);
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/events");
        var badge = page.Locator(".event-message .badge-explained[role=button]").First;
        await SetKeyboardViewportAsync(page, 268, 14);
        await StickyHeaderPopupBrowserTests.PositionAsync(badge, 155);
        await badge.PressAsync("Enter");
        var tip = page.Locator(".badge-tip[open]");
        await Assertions.Expect(tip).ToBeVisibleAsync();
        var content = tip.Locator(".badge-tip-content");
        var scroll = await content.EvaluateAsync<int>("e => e.scrollHeight - e.clientHeight");
        Assert.InRange(scroll, 0, 1);
        await AssertAboveAsync(tip, 282);
    }

    private static Task MockBadgeAwardAsync(IBrowserContext context) =>
        context.RouteAsync("**/api/events", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = """[{"Id":"domain-badge","Type":5,"Text":"slug[michael_lustgarten] badge[Best domain – vitamin D] cat[Global] val[] place[1]","OccurredAt":"2026-06-01T12:00:00Z","Relevance":8}]"""
        }));

    internal static Task SetKeyboardViewportAsync(IPage page, int height, int top = 0) => page.EvaluateAsync("""
        async ({height, top}) => {
            const oldHeight = visualViewport.height;
            const oldTop = visualViewport.offsetTop;
            Object.defineProperties(visualViewport, {
                height: { configurable: true, value: height },
                offsetTop: { configurable: true, value: top }
            });
            if (height !== oldHeight) visualViewport.dispatchEvent(new Event('resize'));
            if (top !== oldTop) visualViewport.dispatchEvent(new Event('scroll'));
            await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
        }
        """, new { height, top });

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
