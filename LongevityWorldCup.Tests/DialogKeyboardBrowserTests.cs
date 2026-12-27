using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadC)]
public sealed class DialogKeyboardBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    internal static async Task AssertTabLoopAsync(ILocator first, ILocator last)
    {
        await last.FocusAsync();
        await last.Page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(first).ToBeFocusedAsync();
        await last.Page.Keyboard.PressAsync("Shift+Tab");
        await Assertions.Expect(last).ToBeFocusedAsync();
    }

    [Theory]
    [InlineData("profile")]
    [InlineData("stories")]
    [InlineData("filters")]
    [InlineData("alert")]
    public async Task Dialog_EndTracksTheNewBottomUntilTheReaderMovesOn(string view)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 560 }, HasTouch = true, IsMobile = true,
            ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        ILocator panel, focus;
        switch (view)
        {
            case "profile":
                await NavigateAndSettleAsync(page, "/athlete/michael-lustgarten");
                panel = page.Locator("#detailsModal .modal-content:not(.is-loading)");
                await panel.WaitForAsync();
                await page.Locator("#closeAthleteDetailsModal").FocusAsync();
                focus = page.Locator("#stickyCloseBtn");
                break;
            case "stories":
                await NavigateAndSettleAsync(page, "/athlete/zhivko-gichev");
                await page.Locator(".am-badge").ClickAsync();
                panel = page.Locator(".am-items");
                await panel.Locator("button").First.FocusAsync();
                focus = panel.Locator("button").Last;
                break;
            case "filters":
                await NavigateAndSettleAsync(page, "/leaderboard");
                await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
                await page.Locator(".sidebar-toggle:visible").PressAsync("Enter");
                panel = page.Locator(".sidebar-filter-list");
                await panel.Locator("input:enabled:visible").First.FocusAsync();
                focus = panel.Locator("input:enabled:visible").Last;
                break;
            default:
                await NavigateAndSettleAsync(page, "/apply");
                await page.EvaluateAsync("() => { void customAlert('Failed to submit.\\n\\n' + 'Long detail. '.repeat(300)); }");
                await Assertions.Expect(page.Locator("#custom-alert-close")).ToBeFocusedAsync();
                await page.Keyboard.PressAsync("Tab");
                panel = focus = page.Locator("#custom-alert-message");
                break;
        }

        await PhonePopupBottomBrowserTests.AssertEndSurvivesRefitAsync(panel, () => page.SetViewportSizeAsync(390, 440));
        await Assertions.Expect(focus).ToBeFocusedAsync();
        await Assertions.Expect(focus).ToBeInViewportAsync(new() { Ratio = 0.99f });
        await page.Keyboard.PressAsync("Control+Home");
        await page.SetViewportSizeAsync(390, 400);
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        Assert.Equal(0, await panel.EvaluateAsync<double>("e => e.scrollTop"));
    }

    [Fact]
    public async Task Profile_EndReachesHighlightsThatArriveDuringTheScroll()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.NoPreference });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/athlete/michael-lustgarten");
        var panel = page.Locator("#detailsModal .modal-content:not(.is-loading)");
        await panel.WaitForAsync();
        await page.Locator("#closeAthleteDetailsModal").FocusAsync();
        // Reproduce the late section sizing without depending on network timing.
        var previous = await panel.EvaluateAsync<int>("""
            panel => {
                const highlights = panel.querySelector('#athleteHighlights');
                panel.addEventListener('scroll', () => {
                    highlights.style.minHeight = (highlights.offsetHeight + 170) + 'px';
                }, { once: true });
                panel.addEventListener('scrollend', () => panel.dataset.finished = 'true', { once: true });
                return panel.scrollHeight;
            }
            """);
        await page.Keyboard.PressAsync("End");
        await Assertions.Expect(panel).ToHaveAttributeAsync("data-finished", "true");
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        Assert.True(await panel.EvaluateAsync<int>("e => e.scrollHeight") > previous);
        Assert.InRange(await panel.EvaluateAsync<double>("e => e.scrollHeight - e.clientHeight - e.scrollTop"), -1, 1);
    }

    [Fact]
    public async Task Stories_TabStaysInTheActiveLayerAndEscapeReturnsToTheStory()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/athlete/martin-helstab");
        await page.Locator(".am-badge").ClickAsync();
        var shelf = page.Locator(".am-shelf");
        await AssertTabLoopAsync(shelf.Locator("[data-close]"), shelf.Locator(".am-all"));
        var story = shelf.Locator(".am-items button").First;
        await story.PressAsync("Enter");
        var detail = page.Locator(".am-detail");
        await AssertTabLoopAsync(detail.Locator(".am-top button").First, detail.Locator(".am-adjacent button").Last);
        await page.SetViewportSizeAsync(844, 390);
        await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
        var credit = detail.Locator(".am-reader a").First;
        await credit.FocusAsync();
        await page.SetViewportSizeAsync(844, 326);
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        await Assertions.Expect(credit).ToBeInViewportAsync(new() { Ratio = 0.99f });
        await Assertions.Expect(credit).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(story).ToBeFocusedAsync();
    }

    [Fact]
    public async Task QueuedAlert_StartsAtItsOwnFirstLine()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/apply");
        await page.EvaluateAsync("""
            () => {
                void customAlert('First\n\n' + 'Long detail. '.repeat(350));
                void customAlert('Second\n\n' + 'Another detail. '.repeat(350));
            }
            """);
        var reading = page.Locator("#custom-alert-message");
        await Assertions.Expect(page.Locator("#custom-alert-close")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.PressAsync("Control+End");
        await page.WaitForFunctionAsync("e => e.scrollTop > 0 && e.scrollTop + e.clientHeight >= e.scrollHeight - 1",
            await reading.ElementHandleAsync());
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(reading.Locator(".custom-alert-lead")).ToHaveTextAsync("Second");
        await Assertions.Expect(page.Locator("#custom-alert-close")).ToBeFocusedAsync();
        Assert.Equal(0, await reading.EvaluateAsync<double>("e => e.scrollTop"));
    }
}
