using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;
using static LongevityWorldCup.Tests.FlowActionDockBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadD)]
public sealed class StandaloneRecoveryBrowserTests(
    PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    private async Task<IBrowserContext> RecoveryContextAsync(int status = 503)
    {
        var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        await context.AddInitScriptAsync($$"""
            sessionStorage.visits = Number(sessionStorage.visits || 0) + 1;
            window.probeStatus = {{status}};
            window.probes = []; window.aborts = 0; window.probeMode = 'response';
            window.testVisibility = 'visible';
            Object.defineProperty(document, 'visibilityState', {get: () => window.testVisibility});
            const originalFetch = window.fetch.bind(window);
            window.fetch = (url, options) => {
                if (options?.method !== 'HEAD') return originalFetch(url, options);
                window.probes.push({url, method: options.method, cache: options.cache, signal: !!options.signal});
                if (window.probeMode === 'offline') return Promise.reject(new TypeError('Offline fixture'));
                if (window.probeMode === 'stall') return new Promise((resolve, reject) => {
                    options.signal?.addEventListener('abort', () => {
                        window.aborts++; reject(new DOMException('Aborted', 'AbortError'));
                    }, {once: true});
                });
                return Promise.resolve(new Response(null, {status: window.probeStatus}));
            };
            """);
        return context;
    }

    [Fact]
    public async Task Outage_LoadingThePortraitDoesNotPostponeTheFirstCheck()
    {
        await using var context = await RecoveryContextAsync();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/error/herold.png", async route =>
        {
            await release.Task;
            await route.ContinueAsync();
        });
        var page = await context.NewPageAsync();
        await page.Clock.InstallAsync();
        await page.Clock.PauseAtAsync(DateTime.UtcNow.AddHours(1));
        try
        {
            await page.GotoAsync("/error/503.html", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Clock.RunForAsync(12000);
            release.TrySetResult();
            await page.WaitForLoadStateAsync(LoadState.Load);
            await page.Clock.RunForAsync(7999);
            Assert.Equal(0, await page.EvaluateAsync<int>("probes.length"));
            await page.Clock.RunForAsync(2);
            Assert.Equal(1, await page.EvaluateAsync<int>("probes.length"));
        }
        finally { release.TrySetResult(); }
    }

    [Theory]
    [InlineData("/error/503.html", ".visual img", "h1, .joke, .note, button[data-retry]")]
    [InlineData("/no-such-page", ".not-found-visual img", ".nf-rest, .not-found-copy, .not-found-actions .option-button")]
    public async Task StatusPages_ShowALightHeroldTheMessageAndTheActionOnTheFirstFrame(string path, string portrait, string message)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 },
            ReducedMotion = ReducedMotion.NoPreference,
            IsMobile = true,
            HasTouch = true
        });
        var page = await context.NewPageAsync();
        var image = page.WaitForResponseAsync(response => new Uri(response.Url).AbsolutePath == "/error/herold.png");
        await page.GotoAsync(path);
        var bytes = (await (await image).BodyAsync()).Length;
        Assert.True(bytes <= 160_000, $"{path}: Herold's portrait weighs {bytes:N0} bytes on a page people reach while waiting.");
        await page.Locator(portrait).EvaluateAsync("image => image.decode()");

        // Rewind every timed animation to its first frame: whatever is still faded
        // out there is something the visitor has to wait for. (Scroll-driven
        // header animations have no first frame in time.)
        var hidden = await page.EvaluateAsync<string[]>(
            """
            ([portrait, message]) => {
                document.getAnimations().filter(animation => animation.timeline === document.timeline)
                    .forEach(animation => { animation.pause(); animation.currentTime = 0; });
                return [...document.querySelectorAll(portrait + ', ' + message)].filter(element => {
                    let opacity = 1;
                    for (let node = element; node; node = node.parentElement) opacity *= Number(getComputedStyle(node).opacity);
                    return opacity < 0.99;
                }).map(element => element.outerHTML.slice(0, 80));
            }
            """, new[] { portrait, message });
        Assert.Empty(hidden);
    }

    [Fact]
    public async Task Outage_PendingStylesheetDoesNotBlockManualRecovery()
    {
        await using var context = await RecoveryContextAsync();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/css/error-system.css*", async route =>
        {
            await release.Task;
            await route.ContinueAsync();
        });
        var page = await context.NewPageAsync();
        await page.SetViewportSizeAsync(390, 844);
        try
        {
            await page.GotoAsync("/error/503.html", new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 5000 });
            var retry = page.GetByRole(AriaRole.Button, new() { Name = "Try again" });
            await Assertions.Expect(retry).ToBeInViewportAsync(new() { Ratio = 1 });
            await retry.PressAsync("Enter");
            await Assertions.Expect(page.Locator(".error-card")).ToHaveAttributeAsync("data-retry", "still");
        }
        finally { release.TrySetResult(); }
    }

    [Theory]
    [InlineData("/no-such-page", "Home", "/")]
    [InlineData("/error/503.html?keep=1", "Try again", "/error/503.html?keep=1")]
    public async Task StatusPages_KeyboardRecoveryWorksWithoutScriptsOrArtwork(string path, string label, string destination)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            JavaScriptEnabled = false,
            ViewportSize = new() { Width = 390, Height = 844 }
        });
        await context.RouteAsync("**/error/herold.png", route => route.AbortAsync());
        var page = await context.NewPageAsync();
        await page.GotoAsync(path);
        var action = page.Locator("main").GetByText(label, new() { Exact = true });
        var box = await action.BoundingBoxAsync();
        Assert.NotNull(box);
        Assert.True(box.Height >= 44 && box.Y >= 0 && box.Y + box.Height <= 844);
        await action.FocusAsync();
        var request = await page.RunAndWaitForRequestAsync(() => page.Keyboard.PressAsync("Enter"),
            request => request.IsNavigationRequest && request.Method == "GET", new() { Timeout = 4000 });
        Assert.Equal(destination, new Uri(request.Url).PathAndQuery);
    }

    [Theory]
    [InlineData("/no-such-page", 320, 200)]
    [InlineData("/no-such-page", 160, 100)]
    [InlineData("/error/503.html", 160, 100)]
    public async Task StatusPages_KeepThePortraitAndRecoveryLabelWholeAtZoom(string path, int width, int textPercent)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 640 },
            ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync(path);
        await page.AddStyleTagAsync(new() { Content = $"html {{ font-size: {textPercent}% !important; }}" });
        await page.EvaluateAsync("() => document.fonts.ready");
        var fits = await page.EvaluateAsync<bool>(
            """
            () => {
                const card = document.querySelector('.not-found-card, .error-card').getBoundingClientRect();
                const image = document.querySelector('main img[src="/error/herold.png"]').getBoundingClientRect();
                const action = document.querySelector('.not-found-actions .option-button, button[data-retry]');
                const label = document.createRange();
                label.selectNodeContents(action.lastChild);
                const lines = [...label.getClientRects()].filter(r => r.width > 0);
                const rect = action.getBoundingClientRect();
                return image.left >= card.left && image.right <= card.right && rect.left >= card.left && rect.right <= card.right
                    && lines.length === 1 && lines[0].left >= rect.left && lines[0].right <= rect.right;
            }
            """);
        Assert.True(fits, $"{path} at {width}px with {textPercent}% text clipped its portrait or broke its recovery label.");
        await ExpectNoHorizontalOverflowAsync(page);
    }

    [Fact]
    public async Task Outage_ForcedColorsKeepsTheCheckingRingVisible()
    {
        await using var context = await RecoveryContextAsync();
        var page = await context.NewPageAsync();
        await page.EmulateMediaAsync(new() { ForcedColors = ForcedColors.Active, ReducedMotion = ReducedMotion.Reduce });
        await page.GotoAsync("/error/504.html");
        await page.EvaluateAsync("window.probeMode = 'stall'");
        await page.Locator("button[data-retry]").ClickAsync();
        var ring = await page.Locator(".visual").EvaluateAsync<string[]>("""
            visual => {
                const style = getComputedStyle(visual, '::before');
                return [style.backgroundImage, style.getPropertyValue('--outage-ring')];
            }
            """);
        Assert.Contains("conic-gradient", ring[0]);
        Assert.Equal("360deg", ring[1]);
    }

    [Fact]
    public async Task Outage_EnablingMotionShowsTimeAlreadySpentWaiting()
    {
        await using var context = await RecoveryContextAsync();
        await context.AddInitScriptAsync("""
            const nativeTimeout = window.setTimeout.bind(window);
            window.setTimeout = function (callback, delay, ...args) {
                if (delay === 20000) window.retryStart = performance.now();
                return nativeTimeout(callback, delay, ...args);
            };
            """);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/error/502.html");
        await page.WaitForFunctionAsync("() => performance.now() - window.retryStart > 800");
        var start = await page.EvaluateAsync<double>("window.retryStart");
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.NoPreference });
        await page.WaitForFunctionAsync("""
            () => {
                const ring = document.querySelector('.error-card').getAnimations({subtree: true})
                    .find(animation => animation.animationName === 'fan-cam-countdown');
                return ring && Math.abs(ring.currentTime - (performance.now() - window.retryStart)) < 150;
            }
            """, null, new() { Timeout = 3000 });
        Assert.Equal(start, await page.EvaluateAsync<double>("window.retryStart"));
    }

    [Fact]
    public async Task Outage_ConfirmedRecoveryDoesNotWaitForDecorativeTimers()
    {
        await using var context = await RecoveryContextAsync(200);
        var page = await context.NewPageAsync();
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.NoPreference });
        await page.Clock.InstallAsync();
        await page.Clock.PauseAtAsync(DateTime.UtcNow.AddHours(1));
        await page.GotoAsync("/error/503.html");
        await page.RunAndWaitForRequestAsync(() => page.Locator("button[data-retry]").ClickAsync(),
            request => request.IsNavigationRequest && request.Method == "GET", new() { Timeout = 4000 });
    }

    [Theory]
    [InlineData(200)]
    [InlineData(204)]
    [InlineData(403)]
    [InlineData(404)]
    public async Task Outage_RecoversToSuccessfulAndClientErrorResponses(int recoveredStatus)
    {
        await using var context = await RecoveryContextAsync(recoveredStatus);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/error/503.html");
        await page.Locator("button[data-retry]").ClickAsync();
        await page.WaitForFunctionAsync("() => Number(sessionStorage.visits) === 2", null, new() { Timeout = 4000 });
    }

    [Fact]
    public async Task Outage_TimeoutOfflineAndRapidClicksRemainRetryable()
    {
        await using var context = await RecoveryContextAsync();
        var page = await context.NewPageAsync();
        await page.Clock.InstallAsync();
        await page.GotoAsync("/error/503.html");
        var button = page.Locator("button[data-retry]");
        await page.EvaluateAsync("""
            () => { probeMode = 'stall'; for (let i = 0; i < 8; i++) document.querySelector('button[data-retry]').click(); }
            """);
        Assert.Equal(1, await page.EvaluateAsync<int>("probes.length"));
        await Assertions.Expect(button).ToHaveAttributeAsync("aria-busy", "true");
        await page.Clock.RunForAsync(10001);
        await Assertions.Expect(button).Not.ToHaveAttributeAsync("aria-busy", "true");
        Assert.Equal(1, await page.EvaluateAsync<int>("aborts"));
        Assert.True(await page.EvaluateAsync<bool>("probes[0].signal && probes[0].cache === 'no-store' && probes[0].url === location.href"));
        await page.EvaluateAsync("probeMode = 'offline'");
        await page.Clock.RunForAsync(20001);
        Assert.Equal(2, await page.EvaluateAsync<int>("probes.length"));
        await Assertions.Expect(button).Not.ToHaveAttributeAsync("aria-busy", "true");
        foreach (var status in new[] { 502, 503, 504 })
        {
            await page.EvaluateAsync("status => { probeMode = 'response'; probeStatus = status; }", status);
            await button.ClickAsync();
            await Assertions.Expect(page.Locator(".error-card")).ToHaveAttributeAsync("data-retry", "still");
            await Assertions.Expect(button).Not.ToHaveAttributeAsync("aria-busy", "true");
            Assert.Equal("1", await page.EvaluateAsync<string>("sessionStorage.visits"));
        }
    }

    [Fact]
    public async Task Outage_HiddenAndDepartedPagesStopWork_AndReturnRearmsOneTimer()
    {
        await using var context = await RecoveryContextAsync();
        var page = await context.NewPageAsync();
        await page.Clock.InstallAsync();
        await page.Clock.PauseAtAsync(DateTime.UtcNow.AddHours(1));
        await page.GotoAsync("/error/503.html");
        await page.Clock.RunForAsync(19999);
        Assert.Equal(0, await page.EvaluateAsync<int>("probes.length"));
        await page.Clock.RunForAsync(2);
        Assert.Equal(1, await page.EvaluateAsync<int>("probes.length"));
        await page.EvaluateAsync("testVisibility = 'hidden'; document.dispatchEvent(new Event('visibilitychange'))");
        await page.Clock.RunForAsync(60000);
        Assert.Equal(1, await page.EvaluateAsync<int>("probes.length"));
        Assert.False(await page.Locator(".retry-meter").EvaluateAsync<bool>("e => e.classList.contains('is-running')"));
        await page.EvaluateAsync("testVisibility = 'visible'; document.dispatchEvent(new Event('visibilitychange'))");
        await page.Clock.RunForAsync(20001);
        Assert.Equal(2, await page.EvaluateAsync<int>("probes.length"));
        await page.EvaluateAsync("probeMode = 'stall'; document.querySelector('button[data-retry]').click(); window.dispatchEvent(new Event('pagehide'))");
        await page.Clock.RunForAsync(60000);
        Assert.Equal(3, await page.EvaluateAsync<int>("probes.length"));
        Assert.Equal(1, await page.EvaluateAsync<int>("aborts"));
        await page.EvaluateAsync("probeMode = 'response'; window.dispatchEvent(new PageTransitionEvent('pageshow', {persisted:true}))");
        await page.Clock.RunForAsync(20001);
        Assert.Equal(4, await page.EvaluateAsync<int>("probes.length"));
    }

    [Theory]
    [InlineData(200, "done")]
    [InlineData(503, "error")]
    public async Task Unsubscribe_TracksBusyOutcomeAndClearsStaleStateOnEdit(int status, string state)
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/home/unsubscribe", async route => {
            await release.Task;
            await route.FulfillAsync(new() { Status = status, Body = status == 200 ? "Unsubscription successful." : "Unavailable" });
        });
        var page = await context.NewPageAsync();
        try
        {
            await page.GotoAsync("/unsubscribe");
            var input = page.Locator("#email");
            var panel = page.Locator(".unsubscribe-panel");
            await input.FillAsync("reader@example.test");
            await page.Locator("#unsubscribe-button").ClickAsync();
            await Assertions.Expect(panel).ToHaveAttributeAsync("data-unsubscribe-state", "busy");
            release.TrySetResult();
            await Assertions.Expect(panel).ToHaveAttributeAsync("data-unsubscribe-state", state);
            await input.FillAsync("next@example.test");
            Assert.Null(await panel.GetAttributeAsync("data-unsubscribe-state"));
            await Assertions.Expect(page.Locator("#message")).ToBeEmptyAsync();
        }
        finally { release.TrySetResult(); }
    }
}
