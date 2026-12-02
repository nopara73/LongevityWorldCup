using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadD)]
public sealed class ShareCardReadinessBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    private const string Preview = "[...document.querySelectorAll('.lwc-share__preview, #detailsModal .athlete-share-preview')].find(f => f.getClientRects().length)";

    [Theory]
    [InlineData("/leaderboard", "#leaderboardTitle [data-lwc-share]", "board")]
    [InlineData("/flag/hungary", "#leaderboardTitle [data-lwc-share]", "flag")]
    [InlineData("/athlete/michael-lustgarten", "#shareAthleteProfile", "athlete")]
    public async Task SlowCard_WaitsInItsOwnLayoutAndThenSettlesWhole(string path, string trigger, string kind)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1280, Height = 900 }, ReducedMotion = ReducedMotion.NoPreference
        });
        var release = new TaskCompletionSource();
        var cards = 0;
        await context.RouteAsync(new System.Text.RegularExpressions.Regex(@"/og/.*\.png"), async route =>
        {
            Interlocked.Increment(ref cards);
            await release.Task;
            await route.FallbackAsync();
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync(path);
        var share = page.Locator(trigger).First;
        await Assertions.Expect(share).ToBeVisibleAsync();
        await share.ClickAsync();

        // While the card is on its way, the preview holds that card's layout and nothing half drawn.
        await page.WaitForFunctionAsync($"() => {Preview}?.dataset.card === '{kind}'");
        var waiting = await page.EvaluateAsync<string[]>($$"""
            () => {
                const figure = {{Preview}};
                const shapes = [...figure.querySelectorAll('.lwc-share__ghost > span')].filter(s => getComputedStyle(s).display !== 'none');
                const issues = [];
                if (figure.classList.contains('is-loaded')) issues.push('loaded too early');
                if (shapes.length < 2) issues.push('only ' + shapes.length + ' shapes');
                const box = figure.getBoundingClientRect();
                for (const shape of shapes) {
                    const r = shape.getBoundingClientRect();
                    if (r.left < box.left - 1 || r.right > box.right + 1 || r.top < box.top - 1 || r.bottom > box.bottom + 1) issues.push('shape outside the card');
                }
                const img = figure.querySelector('img');
                if (img && getComputedStyle(img).opacity !== '0') issues.push('image shows before it is ready');
                return issues;
            }
            """);
        Assert.Empty(waiting);
        if (kind == "athlete")
        {
            // The portrait sits where the card will put it.
            var face = await page.EvaluateAsync<string>($"() => {Preview}.style.getPropertyValue('--lwc-share-face')");
            var portrait = await page.Locator("#modalProfilePic").EvaluateAsync<string>("img => img.currentSrc || img.src");
            Assert.Contains(new Uri(portrait).AbsolutePath, face);
        }

        release.SetResult();
        await page.WaitForFunctionAsync($"() => {Preview}?.classList.contains('is-loaded')");
        await WaitForFiniteAnimationsAsync(page);
        var settled = await page.EvaluateAsync<bool[]>($$"""
            () => {
                const figure = {{Preview}}, img = figure.querySelector('img');
                return [img.complete && img.naturalWidth === 1200, getComputedStyle(img).opacity === '1',
                    getComputedStyle(figure.querySelector('.lwc-share__ghost')).visibility === 'hidden', figure.querySelectorAll('img').length === 1];
            }
            """);
        Assert.All(settled, Assert.True);
        Assert.Equal(1, Volatile.Read(ref cards));
    }

    [Theory]
    [InlineData("/league/millennials", "#leaderboardTitle [data-lwc-share]")]
    [InlineData("/athlete/michael-lustgarten", "#shareAthleteProfile")]
    public async Task ReachingForShare_FetchesTheCardOnceAndOpensItAtOnce(string path, string trigger)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1280, Height = 900 }, ReducedMotion = ReducedMotion.NoPreference
        });
        var cards = 0;
        await context.RouteAsync(new System.Text.RegularExpressions.Regex(@"/og/.*\.png"), async route =>
        {
            Interlocked.Increment(ref cards);
            await route.FallbackAsync();
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync(path);
        var share = page.Locator(trigger).First;
        await Assertions.Expect(share).ToBeVisibleAsync();
        await share.FocusAsync();
        // Focus is a reach: the card is fetched and decoded before the sheet is asked for.
        await page.WaitForFunctionAsync("() => performance.getEntriesByType('resource').some(e => /\\/og\\/.*\\.png/.test(e.name))");
        await page.EvaluateAsync("""
            async () => {
                // The sheet keeps page cards by path, the dialog by the address its metadata names.
                const entry = performance.getEntriesByType('resource').find(e => /\/og\/.*\.png/.test(e.name));
                const url = new URL(entry.name);
                await window.LwcShare.warm(url.pathname.startsWith('/og/athlete/') ? url.href : url.pathname + url.search);
            }
            """);
        for (var round = 0; round < 2; round++)
        {
            await page.Keyboard.PressAsync("Enter");
            await page.WaitForFunctionAsync($"() => {Preview}?.classList.contains('is-loaded')");
            Assert.True(await page.EvaluateAsync<bool>($"() => {Preview}.classList.contains('is-instant')"),
                "A card that was ready must appear with the sheet, without settling in.");
            await page.Keyboard.PressAsync("Escape");
            await Assertions.Expect(page.Locator(".lwc-share:not([hidden]), #athleteShareMenu:not([hidden])")).ToHaveCountAsync(0);
            await share.FocusAsync();
        }
        Assert.Equal(1, Volatile.Read(ref cards));
    }

    [Fact]
    public async Task MissingCard_HidesThePreviewAndLeavesTheSheetWhole()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, ReducedMotion = ReducedMotion.Reduce
        });
        await context.RouteAsync(new System.Text.RegularExpressions.Regex(@"/og/.*\.png"), route => route.FulfillAsync(new() { Status = 500 }));
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard");
        await page.Locator("#leaderboardTitle [data-lwc-share]").ClickAsync();
        await Assertions.Expect(page.Locator(".lwc-share__preview")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator(".lwc-share__copy")).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator(".lwc-share__destination")).ToHaveCountAsync(4);
    }
}
