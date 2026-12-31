using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;
using static LongevityWorldCup.Tests.PhoneKeyboardTapBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadC)]
public sealed class PhoneViewportTapBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    // Phone browser controls change the available height after a scroll. The
    // finger stays in the visible part of both viewports, with no keyboard.
    [Theory]
    [InlineData("/pheno-age", "#lwcToStep2Btn", 780, 844)]
    [InlineData("/bortz-age", "#bioageStepOneBackButton", 780, 844)]
    [InlineData("/play", "#newGameBtn", 844, 780)]
    [InlineData("/history", "footer a[href='/ruleset']", 780, 844)]
    [InlineData("/athlete/michael-lustgarten", "#ageTabPheno", 780, 844)]
    [InlineData("/athlete/patrick-ruff?guessmyage=1", ".gma-btn--ghost:visible", 760, 844)]
    [InlineData("/review", ".application-review-foot a[href^='mailto:']", 844, 760)]
    public async Task BrowserControls_KeepThePressedActionThroughClick(string path, string selector, int from, int to)
    {
        await using var context = await PhoneAsync(from);
        var page = await OpenAsync(context, path);
        var target = page.Locator(selector).First;
        await Assertions.Expect(target).ToBeVisibleAsync();
        await ExpectClickAcrossResizeAsync(target, to);
        await Assertions.Expect(target).ToBeInViewportAsync();
        if (path is "/pheno-age" or "/bortz-age" or "/play")
            await AssertDockFollowsViewportAsync(target);
    }

    [Theory]
    [InlineData(".podium-item.first .podium-rank", 390, 844, 780)]
    [InlineData("label[for=view-pheno]", 390, 844, 780)]
    [InlineData("#athleteSearch", 390, 780, 844)]
    [InlineData(".podium-item.first .podium-score", 1366, 844, 780)]
    public async Task Homepage_KeepsThePressedTargetWhenThePodiumResizes(string selector, int width, int from, int to)
    {
        await using var context = await PhoneAsync(from, width);
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await ExpectClickAcrossResizeAsync(page.Locator(selector), to);
    }

    [Fact]
    public async Task BrowserControls_KeepTopEdgeOfButtonWhenPageSpacingAlsoGrows()
    {
        await using var context = await PhoneAsync(780);
        var page = await OpenAsync(context, "/unsubscribe");
        // The page's height-relative padding moves the button a few more
        // pixels than the change in scroll range. A center tap misses this.
        await ExpectClickAcrossResizeAsync(page.Locator("#unsubscribe-button"), topInset: 2);
    }

    [Fact]
    public async Task BrowserControls_LastRankStillOpensThePressedAthlete()
    {
        await using var context = await PhoneAsync(780);
        var page = await OpenAsync(context, "/leaderboard");
        var row = page.Locator("tbody tr[data-athlete-name]:visible").Last;
        var href = await row.Locator("a[href*='/athlete/']").First.EvaluateAsync<string>("a => a.href");
        await TapAcrossResizeAsync(row.Locator(".rank-td"));
        await Assertions.Expect(page.Locator("#leaderboard-peek .lb-peek-top")).ToHaveAttributeAsync("href", href);
    }

    [Fact]
    public async Task BrowserControls_CancelReleasesDockWithoutClicking()
    {
        await using var context = await PhoneAsync(780);
        var page = await OpenAsync(context, "/pheno-age");
        var next = page.Locator("#lwcToStep2Btn");
        await page.EvaluateAsync("() => window.addEventListener('click', () => window.unexpectedClick = true, true)");
        await TapAcrossResizeAsync(next, cancel: true);
        await AssertDockFollowsViewportAsync(next);
        Assert.False(await page.EvaluateAsync<bool>("window.unexpectedClick === true"));
    }

    private Task<IBrowserContext> PhoneAsync(int height, int width = 390) => NewContextAsync(Browser, App, new()
    {
        ViewportSize = new() { Width = width, Height = height }, HasTouch = true, IsMobile = true,
        ReducedMotion = ReducedMotion.Reduce
    });

    private static async Task<IPage> OpenAsync(IBrowserContext context, string path)
    {
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, path);
        if (path == "/leaderboard")
            await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await page.EvaluateAsync("""
            async () => {
                document.activeElement?.blur();
                scrollTo({ top: document.documentElement.scrollHeight - innerHeight - 8, behavior: 'instant' });
                await new Promise(done => requestAnimationFrame(() => requestAnimationFrame(done)));
            }
            """);
        return page;
    }

    private static async Task AssertDockFollowsViewportAsync(ILocator target)
    {
        var gap = await target.EvaluateAsync<double>("""
            async el => {
                await new Promise(done => requestAnimationFrame(() => requestAnimationFrame(done)));
                return innerHeight - el.closest('.flow-action-stack--docked').getBoundingClientRect().bottom;
            }
            """);
        Assert.InRange(gap, -1, 1);
    }
}
