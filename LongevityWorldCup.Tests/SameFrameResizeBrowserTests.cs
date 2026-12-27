using System.Text.Json;
using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadC)]
public sealed class SameFrameResizeBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    // A child viewport can grow, lay out a control and return to its original
    // size in one task. Separate SetViewportSizeAsync calls can paint in between.
    internal static async Task<IFrame> OpenFrameAsync(IBrowserContext context, string path, int width, int height)
    {
        var page = await context.NewPageAsync();
        await page.RouteAsync("**/resize-test", route => route.FulfillAsync(new()
        {
            ContentType = "text/html",
            Body = $"""<!doctype html><body style="margin:0"><iframe name="app" width="{width}" height="{height}" style="border:none" src="{path}"></iframe>"""
        }));
        await page.GotoAsync("/resize-test");
        var frame = page.Frame("app")!;
        await frame.EvaluateAsync("() => document.fonts.ready");
        return frame;
    }

    internal static Task ResizeDuringFocusAsync(ILocator control) =>
        control.EvaluateAsync("""
            async item => {
                await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                const original = frameElement.height;
                frameElement.height = 1020;
                item.focus();
                frameElement.height = original;
            }
            """);

    [Theory]
    [InlineData("/leaderboard", "[aria-controls=site-menu]:visible", ".site-menu-body a[href]")]
    [InlineData("/leaderboard", "#leaderboardTitle [data-lwc-share]", ".lwc-share :is(a[href], button:enabled)")]
    [InlineData("/leaderboard", ".sidebar-toggle:visible", ".sidebar-filter-list input:enabled")]
    [InlineData("/athlete/zhivko-gichev", "button.am-ring", ".am-items button")]
    public async Task ResizeDuringFocus_KeepsTheActionVisible(string path, string trigger, string selector)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        await context.AddInitScriptAsync("Object.defineProperty(navigator, 'share', { value: undefined })");
        var frame = await OpenFrameAsync(context, path, 390, 360);
        if (path == "/leaderboard")
            await Assertions.Expect(frame.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await frame.EvaluateAsync("() => document.documentElement.style.fontSize = '150%'");
        await frame.Locator(trigger).First.PressAsync("Enter");
        var actions = frame.Locator(selector + ":visible");
        await actions.First.FocusAsync();
        await ResizeDuringFocusAsync(actions.Last);
        await Assertions.Expect(actions.Last).ToBeFocusedAsync();
        await Assertions.Expect(actions.Last).ToBeInViewportAsync(new() { Ratio = 0.99f });
    }

    [Theory]
    [InlineData("/pheno-age", "#dob-day", ".bioage-date-glide")]
    [InlineData("/", ".footer-column--explore .footer-link", ".footer .nav-glide")]
    public async Task ResizeDuringFocus_AlignsTheIndicatorWithItsControl(string path, string selector, string indicator)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var frame = await OpenFrameAsync(context, path, 390, 790);
        await frame.Page.Keyboard.PressAsync("Shift");
        var item = frame.Locator(selector).Last;
        await frame.Locator(indicator).WaitForAsync(new() { State = WaitForSelectorState.Attached });
        var error = await item.EvaluateAsync<double>("""
            async (control, selector) => {
                await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                frameElement.width = 1100;
                control.focus();
                frameElement.width = 390;
                await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                const box = control.getBoundingClientRect();
                const marker = document.querySelector(selector).getBoundingClientRect();
                return Math.max(Math.abs(marker.left - box.left), Math.abs(marker.right - box.right));
            }
            """, indicator);
        await Assertions.Expect(item).ToBeFocusedAsync();
        Assert.InRange(error, 0, 2);
    }

    [Fact]
    public async Task ResizeDuringFocus_KeepsTheCalendarDayVisible()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var start = new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
        await context.Clock.SetFixedTimeAsync(start.UtcDateTime.AddDays(1));
        await context.RouteAsync("**/api/events", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = JsonSerializer.Serialize(Enumerable.Range(0, 48).Select(i => new
            {
                Id = $"week-{i}", Type = 6, Text = $"Story {i}", OccurredAt = start.AddDays(-7 * i).ToString("O")
            }))
        }));
        var frame = await OpenFrameAsync(context, "/events", 360, 700);
        var days = frame.Locator(".event-pulse-grid button:visible");
        await Assertions.Expect(days).ToHaveCountAsync(48);
        await days.First.PressAsync("End");
        await Assertions.Expect(days.Last).ToBeFocusedAsync();
        await days.Last.EvaluateAsync("""
            async day => {
                await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                frameElement.width = 1100;
                day.getBoundingClientRect();
                frameElement.width = 360;
            }
            """);
        await Assertions.Expect(days.Last).ToBeFocusedAsync();
        await Assertions.Expect(days.Last).ToBeInViewportAsync(new() { Ratio = 1 });
    }

    [Fact]
    public async Task ResizeAfterEnd_HoldsTheProfileBottomUntilTheReaderMoves()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var frame = await OpenFrameAsync(context, "/athlete/michael-lustgarten", 390, 465);
        var panel = frame.Locator("#detailsModal .modal-content:not(.is-loading)");
        await panel.WaitForAsync();
        await frame.Locator("#closeAthleteDetailsModal").PressAsync("Control+End");
        await Assertions.Expect(frame.Locator("#stickyCloseBtn")).ToBeFocusedAsync();
        var remaining = await panel.EvaluateAsync<double>("""
            async panel => {
                await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                frameElement.height = 1020;
                const expanded = panel.clientHeight;
                frameElement.height = 465;
                await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                if (expanded <= panel.clientHeight) throw Error('Profile did not expand');
                return panel.scrollHeight - panel.clientHeight - panel.scrollTop;
            }
            """);
        Assert.InRange(remaining, -1, 1);
        await frame.Page.Keyboard.PressAsync("Control+Home");
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(frame.Page);
        Assert.Equal(0, await panel.EvaluateAsync<double>("e => e.scrollTop"));
    }
}
