using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadC)]
public sealed class StickyHeaderPopupBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData("/leaderboard?search=mar", ".search-reason--why", "#leaderboardSearchReason", 1440, 390, 32, 206)]
    [InlineData("/leaderboard", "tbody [data-athlete-name='Wen Z'] .athlete-name", "#leaderboard-peek", 844, 390, 32, 202)]
    [InlineData("/leaderboard", "#leaderboardTitle [data-lwc-share]", ".lwc-share", 1024, 320, 16, 70)]
    public async Task StandingsPopup_RefitsWhenTheHeaderAppearsAfterOpening(
        string path, string trigger, string panel, int width, int height, int textSize, int anchorTop)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height }, ReducedMotion = ReducedMotion.Reduce
        });
        // Replay focus and header scroll delivery in separate frames at the same scroll position.
        await context.AddInitScriptAsync("""
            const register = window.addEventListener;
            const deferred = [];
            window.addEventListener = function (type, callback, options) {
                if (type === 'scroll' && document.currentScript?.src.includes('/js/site-header.js')) {
                    return register.call(this, type, function (event) {
                        if (window.holdHeader) deferred.push(() => callback.call(this, event));
                        else callback.call(this, event);
                    }, options);
                }
                return register.call(this, type, callback, options);
            };
            window.releaseHeader = () => { window.holdHeader = false; for (const deliver of deferred.splice(0)) deliver(); };
            """);
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, path);
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await page.EvaluateAsync("n => document.documentElement.style.fontSize = n + 'px'", textSize);
        await page.Keyboard.PressAsync("Tab");
        await page.EvaluateAsync("() => window.scrollTo({top: 0, behavior: 'instant'})");
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        await page.EvaluateAsync("() => window.holdHeader = true");
        var owner = page.Locator(trigger).First;
        await PositionAsync(owner, anchorTop);
        await owner.EvaluateAsync("e => e.focus({preventScroll: true})");
        if (panel != "#leaderboard-peek") await page.Keyboard.PressAsync("Enter");
        var popup = page.Locator(panel);
        await Assertions.Expect(popup).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#site-sticky-header.visible")).ToHaveCountAsync(0);
        if (panel == "#leaderboard-peek")
        {
            await page.Keyboard.PressAsync("Tab");
            await Assertions.Expect(popup.Locator(".lb-peek-top")).ToBeFocusedAsync();
            await PhonePopupBottomBrowserTests.AssertEndSurvivesRefitAsync(popup, () => page.EvaluateAsync("() => window.releaseHeader()"));
            await page.Keyboard.PressAsync("Control+Home");
            await AssertMidpointSurvivesRefitAsync(popup);
        }
        else await page.EvaluateAsync("() => window.releaseHeader()");
        await AssertClearsHeaderAsync(popup);
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(owner).ToBeFocusedAsync();
    }

    [Fact]
    public async Task ProfileResultTooltip_ClearsTheAthletesOwnStickyHeader()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1100, Height = 480 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/athlete/michael-lustgarten");
        var owner = page.Locator("#detailsModal button[aria-controls^=biomarkerResultDetail]").First;
        await Assertions.Expect(owner).ToBeVisibleAsync();
        await page.Keyboard.PressAsync("Tab");
        await owner.EvaluateAsync("""
            e => e.closest('.modal-content').scrollBy({top: e.getBoundingClientRect().top - 105, behavior: 'instant'})
            """);
        const string header = "#detailsModal .modal-sticky-header.visible";
        await Assertions.Expect(page.Locator(header)).ToBeVisibleAsync();
        // Reproduce scroll anchoring after the keyboard tip has been scheduled.
        await owner.EvaluateAsync("""
            e => {
                e.focus({preventScroll: true});
                requestAnimationFrame(() => e.closest('.modal-content').scrollBy({top: 1, behavior: 'instant'}));
            }
            """);
        var tip = page.Locator("#lwc-tip");
        await Assertions.Expect(tip).ToBeVisibleAsync();
        Assert.True(await tip.EvaluateAsync<bool>("e => !e.closest('[inert]') && e.scrollHeight <= e.clientHeight && e.scrollWidth <= e.clientWidth"));
        await AssertClearsHeaderAsync(tip, header);
        await Assertions.Expect(owner).ToBeFocusedAsync();
    }

    internal static async Task AssertMidpointSurvivesRefitAsync(ILocator preview)
    {
        Assert.True(await preview.EvaluateAsync<bool>("""
            e => e.contains(document.activeElement) && getComputedStyle(document.activeElement).outlineStyle !== 'none'
                && !document.querySelector('.lwc-focus-ring.is-on')
            """), "The link needs an outline clipped by its preview, without a detached halo over the page.");
        // Measuring an unconstrained card during a refit must not reset its own scrolling.
        var middle = await preview.EvaluateAsync<double>("e => { e.scrollTop = (e.scrollHeight - e.clientHeight) / 2; return e.scrollTop; }");
        Assert.True(middle > 0);
        await preview.Page.EvaluateAsync("() => window.dispatchEvent(new Event('lwc:sticky-header-change'))");
        Assert.Equal(middle, await preview.EvaluateAsync<double>("e => e.scrollTop"));
    }

    internal static Task PositionAsync(ILocator owner, int y) => owner.EvaluateAsync("""
        async (element, y) => {
            window.scrollBy({top: element.getBoundingClientRect().top - y, behavior: 'instant'});
            await new Promise(done => requestAnimationFrame(() => requestAnimationFrame(done)));
        }
        """, y);

    internal static async Task AssertClearsHeaderAsync(ILocator popup, string header = "#site-sticky-header.visible")
    {
        await Assertions.Expect(popup.Page.Locator(header)).ToBeVisibleAsync();
        var edges = await popup.EvaluateAsync<double[]>("""
            (element, selector) => {
                const rect = element.getBoundingClientRect();
                return [rect.top, document.querySelector(selector).getBoundingClientRect().bottom, rect.bottom,
                    innerHeight, rect.left, rect.right, document.documentElement.clientWidth];
            }
            """, header);
        Assert.True(edges[0] >= edges[1] + 7 && edges[2] <= edges[3],
            $"Popup {edges[0]:F1}–{edges[2]:F1}px, header ends at {edges[1]:F1}px, viewport ends at {edges[3]:F1}px.");
        Assert.True(edges[4] >= 0 && edges[5] <= edges[6] + 0.5,
            $"Popup spans {edges[4]:F1}–{edges[5]:F1}px across a {edges[6]:F1}px viewport.");
    }
}
