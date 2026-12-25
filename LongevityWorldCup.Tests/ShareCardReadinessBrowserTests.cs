using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadD)]
public sealed class ShareCardReadinessBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    private const string Preview = "[...document.querySelectorAll('.lwc-share__preview, #detailsModal .athlete-share-preview')].find(f => f.getClientRects().length)";

    // Keep real metadata, versioned URLs and decoding. ShareSheet_PreviewsTheLinkCardAboveTheActions
    // checks the generated PNG separately, so rendering it needn't race the waiting-state assertions.
    private Task UseAthleteCardFixtureAsync(IBrowserContext context) =>
        context.RouteAsync("**/og/athlete/*.png*", route => route.ContinueAsync(new()
        {
            Url = new Uri(App.BaseAddress, "/assets/og-image.png").AbsoluteUri
        }));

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
        if (kind == "athlete") await UseAthleteCardFixtureAsync(context);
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
    [InlineData("/leaderboard?filters=Women%27s,Hungary", "flag")]
    [InlineData("/leaderboard?filters=Hungary,Germany", "generic")]
    [InlineData("/leaderboard?group=flags&filters=Hungary", "board")]
    public async Task ColdBoardUsesTheServerSelectedCardBeforeHydration(string path, string kind)
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var hydrate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/data/athletes", async route =>
        {
            await hydrate.Task;
            await route.FallbackAsync();
        });
        try
        {
            var page = await context.NewPageAsync();
            await page.GotoAsync(path, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var metadata = new Uri((await page.Locator("meta[property='og:image']").GetAttributeAsync("content"))!);
            Assert.Contains("v=", metadata.Query);
            var card = page.WaitForRequestAsync(request =>
                new Uri(request.Url).AbsolutePath is "/og/leaderboard.png" or "/assets/og-image.png");
            await page.Locator("#leaderboardTitle [data-lwc-share]").PressAsync("Enter");
            Assert.Equal(metadata.PathAndQuery, new Uri((await card).Url).PathAndQuery);
            await Assertions.Expect(page.Locator(".lwc-share__preview")).ToHaveAttributeAsync("data-card", kind);
        }
        finally { hydrate.TrySetResult(); }
    }

    [Theory]
    [InlineData("/league/millennials", "#leaderboardTitle [data-lwc-share]")]
    [InlineData("/athlete/michael-lustgarten", "#shareAthleteProfile")]
    public async Task PassiveFocusAndPassingPointerStayCold_DeliberateHoverWarmsBothOpenings(string path, string trigger)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1280, Height = 900 }, ReducedMotion = ReducedMotion.NoPreference
        });
        await context.AddInitScriptAsync("""
            const decode = HTMLImageElement.prototype.decode;
            HTMLImageElement.prototype.decode = async function () {
                await decode.call(this);
                if (new URL(this.src).pathname.startsWith('/og/')) window.decodedShareCard = this;
            };
            """);
        var page = await context.NewPageAsync();
        var cards = 0;
        var metadata = 0;
        page.Request += (_, request) =>
        {
            var path = new Uri(request.Url).AbsolutePath;
            if (!path.StartsWith("/og/")) return;
            if (path.EndsWith(".png")) Interlocked.Increment(ref cards);
            if (path.EndsWith("/preview")) Interlocked.Increment(ref metadata);
        };
        await page.GotoAsync(path);
        var share = page.Locator(trigger).First;
        await Assertions.Expect(share).ToBeVisibleAsync();
        await share.ScrollIntoViewIfNeededAsync();
        await page.Clock.InstallAsync();
        await share.FocusAsync();
        await page.Keyboard.PressAsync("Tab");
        // Cross the trigger and leave in the same event turn.
        await share.EvaluateAsync("""
            button => {
                for (const type of ['pointerover', 'pointerenter', 'pointerout', 'pointerleave']) {
                    button.dispatchEvent(new PointerEvent(type, { bubbles: type === 'pointerover' || type === 'pointerout', pointerType: 'mouse' }));
                }
            }
            """);
        await page.Clock.FastForwardAsync(500);
        Assert.Equal(0, Volatile.Read(ref cards));
        Assert.Equal(0, Volatile.Read(ref metadata));

        await share.HoverAsync();
        await page.Clock.FastForwardAsync(500);
        await page.WaitForFunctionAsync("() => window.decodedShareCard && !window.decodedShareCard.isConnected");
        await share.FocusAsync();
        for (var round = 0; round < 2; round++)
        {
            await page.Keyboard.PressAsync("Enter");
            await page.WaitForFunctionAsync($"() => {Preview}?.classList.contains('is-loaded')");
            Assert.True(await page.EvaluateAsync<bool>($"() => {Preview}.classList.contains('is-instant') && {Preview}.querySelector('img') === window.decodedShareCard"));
            await page.Keyboard.PressAsync("Escape");
            await Assertions.Expect(page.Locator(".lwc-share:not([hidden]), #athleteShareMenu:not([hidden])")).ToHaveCountAsync(0);
        }
        Assert.Equal(1, Volatile.Read(ref cards));
    }

    [Fact]
    public async Task ReducedMotion_ShowsAColdCardAsSoonAsItDecodes()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard");
        await page.WaitForFunctionAsync("() => typeof window.LwcShare?.show === 'function'");
        var visibleAtDecode = await page.EvaluateAsync<bool>("""
            async () => {
                const figure = document.createElement('figure');
                const shown = await window.LwcShare.show(figure, '/assets/og-image.png', () => true, 'board');
                return shown && figure.querySelector('img')?.naturalWidth > 0 &&
                    figure.classList.contains('is-instant') && figure.classList.contains('is-loaded');
            }
            """);
        Assert.True(visibleAtDecode);
    }

    [Fact]
    public async Task SwitchingProfiles_ReplacesTheWaitingPortraitBeforeMetadataArrives()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        await context.AddInitScriptAsync("localStorage.setItem('gmaSkipAll', 'true')");
        await UseAthleteCardFixtureAsync(context);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/og/athlete/ron-lugbill/preview", async route =>
        {
            await release.Task;
            await route.FallbackAsync();
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/michael-lustgarten");
        var share = page.Locator("#shareAthleteProfile");
        var waitingPreview = page.Locator(".athlete-share-preview:not(.is-loaded)");
        var loadedCard = page.Locator(".athlete-share-preview.is-loaded img");
        await share.ClickAsync();
        await Assertions.Expect(loadedCard).ToHaveAttributeAsync("src", new System.Text.RegularExpressions.Regex(@"/og/athlete/michael-lustgarten\.png\?v="));
        await page.Keyboard.PressAsync("Escape");
        await page.EvaluateAsync("() => window.openAthleteModalBySlug('ron-lugbill', {suppressGuessMyAge:true})");
        await Assertions.Expect(share).ToHaveAttributeAsync("data-share-url", new System.Text.RegularExpressions.Regex("/athlete/ron-lugbill$"));
        try
        {
            await share.PressAsync("Enter");
            await Assertions.Expect(waitingPreview).ToBeVisibleAsync();
            var portrait = await page.Locator("#modalProfilePic").EvaluateAsync<string>("img => img.src");
            Assert.Contains("ron", portrait, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(portrait, await waitingPreview.EvaluateAsync<string>("f => f.style.getPropertyValue('--lwc-share-face')"));
            await Assertions.Expect(page.Locator("#copyAthleteProfileLink")).ToBeFocusedAsync();
        }
        finally { release.TrySetResult(); }
        await Assertions.Expect(loadedCard).ToHaveAttributeAsync("src", new System.Text.RegularExpressions.Regex(@"/og/athlete/ron-lugbill\.png\?v="));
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
