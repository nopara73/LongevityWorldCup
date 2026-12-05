using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadA)]
public sealed class HomepageArrivalBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture) : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData(1440, 0)]
    [InlineData(390, 0)]
    [InlineData(1440, 3)]
    [InlineData(390, 3)]
    public async Task Arrival_KeepsServerContentVisible_AndDoesNotReplayOnHydration(int width, int visits)
    {
        await using var context = await NewContextAsync(width);
        await context.AddInitScriptAsync($"localStorage.setItem('lwcHomepageVisitCount:v1', '{visits}');");
        await HoldOpeningFrameAsync(context);
        await context.AddInitScriptAsync("""
            window.arrivalStarts = [];
            window.hiddenPodiumFrames = 0;
            window.arrivalReachedPaint = false;
            window.observeOpeningFrame = () => {
                window.arrivalReachedPaint ||= document.getAnimations().some(animation =>
                    animation.id === 'homepage-arrival' && animation.playState === 'running'
                    && animation.effect.target.getClientRects().length > 0);
            };
            const animate = Element.prototype.animate;
            Element.prototype.animate = function(...args) {
                const animation = animate.apply(this, args);
                queueMicrotask(() => {
                    if (animation.id !== 'homepage-arrival') return;
                    const timing = animation.effect.getTiming();
                    window.arrivalStarts.push({
                        podium: this.classList.contains('podium-rank'),
                        readingContent: !this.matches('.main-logo-image, .podium-rank'),
                        startTime: animation.startTime,
                        end: timing.duration + timing.delay,
                        opacity: Number(getComputedStyle(this).opacity)
                    });
                });
                return animation;
            };
            // Observe the synchronous hydration mutation, before its next frame:
            // a frame-delayed reveal must not blank already visible athletes.
            new MutationObserver(() => {
                if ([...document.querySelectorAll('.podium-item:not(.podium-skeleton-item) > *')]
                    .some(child => getComputedStyle(child).opacity === '0')) window.hiddenPodiumFrames++;
            }).observe(document, { childList: true, subtree: true });
            """);
        var releaseAthletes = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/data/athletes", async route =>
        {
            await releaseAthletes.Task;
            await route.ContinueAsync();
        });
        if (width == 390 && visits == 3)
        {
            // A parser script after the podium can outlive the entrance clock.
            // The frame hold must survive other consumers such as icon sizing.
            await context.RouteAsync("**/js/custom-event-markup.js*", async route =>
            {
                await Task.Delay(1200);
                await route.ContinueAsync();
            });
        }
        var page = await context.NewPageAsync();
        try
        {
            await page.GotoAsync("/", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.Locator(".podium[data-server-rendered='true'] .athlete-name")).ToHaveCountAsync(3);
            await Assertions.Expect(page.Locator("header .join-game:not(.scrolled-button)")).ToBeVisibleAsync();
            await page.WaitForFunctionAsync("() => !document.documentElement.classList.contains('homepage-arriving')");
            Assert.Equal(3, await page.EvaluateAsync<int>("arrivalStarts.filter(a => a.podium).length"));
            Assert.Equal(4, await page.EvaluateAsync<int>("arrivalStarts.length"));
            Assert.False(await page.EvaluateAsync<bool>("arrivalStarts.some(a => a.readingContent)"));
            Assert.True(await page.EvaluateAsync<bool>("arrivalStarts.every(a => a.opacity >= 0.89 && a.end <= 300)"));
            var startTimes = await page.EvaluateAsync<double[]>("arrivalStarts.map(a => a.startTime)");
            // Browser timestamp conversion can round fractional milliseconds.
            Assert.InRange(startTimes.Max() - startTimes.Min(), 0, 1);
            Assert.True(await page.EvaluateAsync<bool>("window.arrivalReachedPaint"));
            await page.Locator(".podium-link-row a[href]").First.EvaluateAsync("""
                async link => {
                    await document.fonts.ready;
                    link.focus({ preventScroll: true });
                    window.initialPodiumLink = link;
                    window.controlsOffset = () => document.querySelector('.leaderboard-controls').getBoundingClientRect().top
                        - document.querySelector('.podium').getBoundingClientRect().top;
                    window.serverControlsOffset = controlsOffset();
                }
                """);
            await CaptureAsync(page, $"{width}-{visits}-server");
        }
        finally
        {
            releaseAthletes.TrySetResult();
        }

        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await Assertions.Expect(page.Locator("#eventsStatus")).ToHaveTextAsync("Events loaded.");
        Assert.True(await page.EvaluateAsync<bool>("initialPodiumLink === document.activeElement"));
        Assert.InRange(await page.EvaluateAsync<double>("Math.abs(controlsOffset() - serverControlsOffset)"), 0, 1);
        Assert.Equal(0, await page.EvaluateAsync<int>("hiddenPodiumFrames"));
        Assert.Equal(3, await page.EvaluateAsync<int>("arrivalStarts.filter(a => a.podium).length"));
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
        var startCount = await page.EvaluateAsync<int>("arrivalStarts.length");
        await page.Locator("#faq").ScrollIntoViewIfNeededAsync();
        await page.Locator(".podium").ScrollIntoViewIfNeededAsync();
        Assert.Equal(startCount, await page.EvaluateAsync<int>("arrivalStarts.length"));
        await CaptureAsync(page, $"{width}-{visits}-hydrated");
    }

    [Theory]
    [InlineData(1440)]
    [InlineData(390)]
    public async Task DelayedRuntime_KeepsTheParsedSectionsVisibleWithoutRestartingTheEntrance(int width)
    {
        await using var context = await NewContextAsync(width);
        await HoldOpeningFrameAsync(context);
        await context.AddInitScriptAsync("""
            window.arrivalTargets = [];
            const animate = Element.prototype.animate;
            Element.prototype.animate = function(...args) {
                const animation = animate.apply(this, args);
                queueMicrotask(() => {
                    if (animation.id === 'homepage-arrival')
                        window.arrivalTargets.push(this.closest('.podium-item')?.className || this.className);
                });
                return animation;
            };
            """);
        var parserBlocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releasePage = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/js/leaderboard-page.js*", async route =>
        {
            parserBlocked.TrySetResult();
            await releasePage.Task;
            await route.ContinueAsync();
        });
        await context.RouteAsync("**/api/data/athletes", async route =>
        {
            await releasePage.Task;
            await route.ContinueAsync();
        });
        var page = await context.NewPageAsync();
        try
        {
            await page.GotoAsync("/", new() { WaitUntil = WaitUntilState.Commit });
            await parserBlocked.Task.WaitAsync(TimeSpan.FromSeconds(30));
            // Both sections are available before the shared board runtime runs.
            await Assertions.Expect(page.Locator("#lwc-countdown-box")).ToBeAttachedAsync();
            await Assertions.Expect(page.Locator("#lwc-countdown-box")).ToBeVisibleAsync();
            await page.WaitForFunctionAsync("() => typeof window.releaseOpeningFrame === 'function'");
            await page.EvaluateAsync("window.releaseOpeningFrame()");
            await page.WaitForFunctionAsync("() => !document.documentElement.classList.contains('homepage-arriving')");
            Assert.Equal(new[] { "main-logo-image", "podium-item first", "podium-item second", "podium-item third" },
                await page.EvaluateAsync<string[]>("arrivalTargets"));
            Assert.DoesNotContain("events-root-index", await page.EvaluateAsync<string[]>("arrivalTargets"));
            await Assertions.Expect(page.Locator("#lwc-countdown-box")).ToBeVisibleAsync();
        }
        finally
        {
            releasePage.TrySetResult();
        }

        await page.WaitForDocumentContentLoadedAsync();
        await Assertions.Expect(page.Locator("#lwc-countdown-box")).ToBeVisibleAsync();
        // Late content must not replay the opening entrance. It can now join the
        // separate scroll entrance when the reader actually reaches it.
        await page.Locator("#lwc-countdown-box").ScrollIntoViewIfNeededAsync();
        await Assertions.Expect(page.Locator("#lwc-countdown-box")).ToHaveCSSAsync("opacity", "1");
        Assert.Equal(4, await page.EvaluateAsync<int>("arrivalTargets.length"));
        Assert.False(await page.EvaluateAsync<bool>("arrivalTargets.includes('events-root-index')"));
        Assert.DoesNotContain("lwc-countdown-box", await page.EvaluateAsync<string[]>("arrivalTargets"));
        Assert.Equal(0, await page.EvaluateAsync<int>("document.getAnimations().filter(a => a.id === 'homepage-arrival').length"));
        await CaptureAsync(page, $"{width}-late-parsed");
    }

    [Theory]
    [InlineData("reduced")]
    [InlineData("no-js")]
    [InlineData("fragment")]
    [InlineData("history")]
    [InlineData("profile")]
    public async Task AccessibleAndReturningVisits_SkipArrival(string mode)
    {
        await using var context = await NewContextAsync(390, mode);
        var page = await context.NewPageAsync();
        var url = mode switch { "fragment" => "/#faq", "profile" => "/athlete/michael-lustgarten", _ => "/" };
        await page.GotoAsync(url, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        if (mode == "history")
        {
            await page.GotoAsync("/about", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.GoBackAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        }
        Assert.False(await page.EvaluateAsync<bool>("document.documentElement.classList.contains('homepage-arriving')"));
        Assert.Equal("1", await page.Locator(".podium").EvaluateAsync<string>("el => getComputedStyle(el).opacity"));
        await Assertions.Expect(page.Locator(".podium .athlete-name")).ToHaveCountAsync(3);
        if (mode == "fragment") await Assertions.Expect(page.Locator("#faq")).ToBeInViewportAsync();
    }

    [Theory]
    [InlineData("focusin")]
    [InlineData("wheel")]
    [InlineData("pointerdown")]
    public async Task EarlyInteraction_ImmediatelyFinishesArrival(string interaction)
    {
        await using var context = await NewContextAsync(1440);
        // Exercise interaction on the first animation frame after the parser
        // has attached the focusable athlete name inside the podium card.
        await HoldOpeningFrameAsync(context);
        await context.AddInitScriptAsync("""
            const animate = Element.prototype.animate;
            Element.prototype.animate = function(...args) {
                const animation = animate.apply(this, args);
                if (this.matches('.podium-item.first .podium-rank')) queueMicrotask(() => {
                    if (animation.id !== 'homepage-arrival') return;
                    window.interactedDuringArrival = document.documentElement.classList.contains('homepage-arriving');
                    if (INTERACTION === 'focusin') this.closest('.podium-item').querySelector('.athlete-name').focus();
                    else window.dispatchEvent(new Event(INTERACTION));
                    window.arrivalStoppedOnInteraction = !document.documentElement.classList.contains('homepage-arriving');
                });
                return animation;
            };
            """.Replace("INTERACTION", System.Text.Json.JsonSerializer.Serialize(interaction)));
        var page = await context.NewPageAsync();
        await page.GotoAsync("/", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync("() => window.arrivalStoppedOnInteraction");
        Assert.True(await page.EvaluateAsync<bool>("interactedDuringArrival && arrivalStoppedOnInteraction"));
        // The existing filter feedback can still run as data arrives; the
        // stronger opening choreography must stop without disabling that feedback.
        Assert.InRange(await page.Locator(".podium-item.first").EvaluateAsync<double>("el => Number(getComputedStyle(el).opacity)"), .8, 1);
        Assert.Equal(0, await page.EvaluateAsync<int>("document.getAnimations().filter(a => a.id === 'homepage-arrival').length"));
    }

    [Fact]
    public async Task ReplacingAnArrivingCard_PreservesTheOriginalAnimationDeadline()
    {
        await using var context = await NewContextAsync(1440);
        // This exercises replacement during an active entrance. Keep parsing
        // from consuming that entrance before the podium card is attached.
        await HoldOpeningFrameAsync(context);
        await context.AddInitScriptAsync("""
            window.podiumStartTimes = [];
            const animate = Element.prototype.animate;
            Element.prototype.animate = function(...args) {
                const animation = animate.apply(this, args);
                if (this.matches('.podium-item.first .podium-rank')) queueMicrotask(() => {
                    if (animation.id !== 'homepage-arrival') return;
                    window.podiumStartTimes.push(animation.startTime);
                    // Force the same node replacement hydration performs, while
                    // the entrance is active, without a wall-clock race in CI.
                    if (window.podiumStartTimes.length === 1) {
                        const card = this.closest('.podium-item');
                        card.replaceWith(card.cloneNode(true));
                    }
                });
                return animation;
            };
            """);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync("() => window.podiumStartTimes.length >= 2");
        var startTimes = await page.EvaluateAsync<double[]>("podiumStartTimes");
        Assert.InRange(startTimes.Max() - startTimes.Min(), 0, 1);
        await page.WaitForFunctionAsync("() => !document.documentElement.classList.contains('homepage-arriving')");
        Assert.Equal(0, await page.EvaluateAsync<int>("document.getAnimations().filter(a => a.id === 'homepage-arrival').length"));
    }

    private async Task<IBrowserContext> NewContextAsync(int width, string mode = "normal")
    {
        var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            ViewportSize = new() { Width = width, Height = 900 },
            ReducedMotion = mode == "reduced" ? ReducedMotion.Reduce : ReducedMotion.NoPreference,
            JavaScriptEnabled = mode != "no-js"
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        return context;
    }

    private static Task HoldOpeningFrameAsync(IBrowserContext context) => context.AddInitScriptAsync("""
        // Make static-content availability explicit. Parser-blocking scripts may
        // otherwise consume the bounded entrance before its final target exists.
        // The late-parser test releases this frame while the final target is absent.
        const requestFrame = window.requestAnimationFrame.bind(window);
        const cancelFrame = window.cancelAnimationFrame.bind(window);
        const heldFrames = new Map();
        let nextHeldHandle = -1;
        let openingReleased = false;
        window.requestAnimationFrame = callback => {
            if (openingReleased || !document.documentElement.classList.contains('homepage-arriving'))
                return requestFrame(callback);
            const handle = nextHeldHandle--;
            heldFrames.set(handle, { callback, nativeHandle: null });
            return handle;
        };
        window.cancelAnimationFrame = handle => {
            const frame = heldFrames.get(handle);
            if (!frame) return cancelFrame(handle);
            if (frame.nativeHandle !== null) cancelFrame(frame.nativeHandle);
            heldFrames.delete(handle);
        };
        window.releaseOpeningFrame = () => {
            if (openingReleased) return;
            openingReleased = true;
            heldFrames.forEach((frame, handle) => {
                frame.nativeHandle = requestFrame(time => {
                    if (!heldFrames.delete(handle)) return;
                    frame.callback(time);
                    // Observe the frame that starts the animation. A busy renderer can
                    // finish the entire bounded entrance before its next frame runs.
                    if (window.observeOpeningFrame) queueMicrotask(window.observeOpeningFrame);
                });
            });
        };
        if (document.readyState === 'loading')
            document.addEventListener('DOMContentLoaded', window.releaseOpeningFrame, { once: true });
        else window.releaseOpeningFrame();
        """);

    private static async Task CaptureAsync(IPage page, string name)
    {
        var directory = Environment.GetEnvironmentVariable("LWC_ARRIVAL_CAPTURE_DIR");
        if (string.IsNullOrEmpty(directory)) return;
        Directory.CreateDirectory(directory);
        await page.ScreenshotAsync(new() { Path = Path.Combine(directory, $"{name}.png") });
    }
}
