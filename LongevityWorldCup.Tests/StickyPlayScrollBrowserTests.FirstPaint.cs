using System.Collections.Concurrent;
using Microsoft.Playwright;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed partial class StickyPlayScrollBrowserTests
{
    [Fact]
    public async Task HistoryScrollAfterPageShow_RestoresTheCompactControlsByFirstPaint()
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            ViewportSize = new() { Width = 390, Height = 844 }
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/ruleset");
        await page.EvaluateAsync("() => document.fonts.ready");
        await page.WaitForFunctionAsync("() => document.documentElement.hasAttribute('data-header-condense')");
        var restored = await page.EvaluateAsync<ScrollState>($$"""
            () => new Promise(resolve => requestAnimationFrame(() => {
                // WebKit can report pageshow at the top, then restore scroll before paint.
                dispatchEvent(new PageTransitionEvent('pageshow', { persisted: true }));
                scrollTo({ top: 700, behavior: 'instant' });
                requestAnimationFrame(() => resolve(({{Snapshot}})()));
            }))
            """);
        Assert.True(restored.PastBanner);
        AssertScrolledState(restored);
    }

    [Theory]
    [InlineData(1440, ColorScheme.Dark)]
    [InlineData(390, ColorScheme.Light)]
    public async Task VisibleCompactPlay_StaysPaintedWhenTheScrollTimelineLags(int width, ColorScheme colorScheme)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            ViewportSize = new() { Width = width, Height = 844 },
            ColorScheme = colorScheme,
            ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await page.EvaluateAsync("() => document.fonts.ready");
        await page.EvaluateAsync("() => scrollTo({ top: 700, behavior: 'instant' })");
        await page.WaitForFunctionAsync("""
            () => {
                const bar = document.querySelector('#site-sticky-header[data-scroll-handoff].visible');
                return scrollY > 500 && bar && Number(getComputedStyle(bar).opacity) === 1;
            }
            """);
        var restored = await page.EvaluateAsync<ScrollState>($$"""
            () => {
                const bar = document.getElementById('site-sticky-header');
                const presence = bar.getAnimations().find(animation => animation.animationName === 'site-sticky-presence');
                const currentTime = presence.currentTime;
                // Reproduce the previous timeline sample seen after Back changed the scroll range.
                presence.currentTime = CSS.percent(currentTime.value * .985);
                const state = ({{Snapshot}})();
                presence.currentTime = currentTime;
                return state;
            }
            """);
        Assert.True(restored.PastBanner);
        AssertScrolledState(restored);

        var bar = page.Locator("#site-sticky-header");
        await page.EvaluateAsync("() => scrollTo({ top: 0, behavior: 'instant' })");
        await page.WaitForFunctionAsync("""
            () => {
                const bar = document.getElementById('site-sticky-header');
                return scrollY === 0 && !bar.classList.contains('visible') && bar.getAnimations().some(animation =>
                    animation.animationName === 'site-sticky-presence' && animation.effect.getComputedTiming().progress === 0);
            }
            """);
        var reverseOpacity = await bar.EvaluateAsync<double>("""
            bar => {
                // The compositor can already have the new offset while script still has the old class.
                bar.classList.add('visible');
                const opacity = Number(getComputedStyle(bar).opacity);
                bar.classList.remove('visible');
                return opacity;
            }
            """);
        Assert.Equal(0, reverseOpacity);
    }

    [Theory]
    [InlineData(1440, false)]
    [InlineData(1440, true)]
    [InlineData(390, false)]
    [InlineData(390, true)]
    public async Task FirstNativeWheel_PaintsPlayInTheFirstScrolledFrame(int width, bool dark)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            ViewportSize = new() { Width = width, Height = 900 },
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/about", new() { WaitUntil = WaitUntilState.Load });
        await page.EvaluateAsync("async () => { await document.fonts.ready; await new Promise(requestAnimationFrame); await new Promise(requestAnimationFrame); }");
        var startPlay = (await page.Locator("header[role=banner] .join-game").BoundingBoxAsync())!;
        var cdp = await context.NewCDPSessionAsync(page);
        var paints = new ConcurrentQueue<(double Y, byte[] Pixels)>();
        var initialPaint = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scrolledPaint = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        cdp.Event("Page.screencastFrame").OnEvent += (_, value) =>
        {
            var frame = value!.Value;
            var y = frame.GetProperty("metadata").GetProperty("scrollOffsetY").GetDouble();
            paints.Enqueue((y, Convert.FromBase64String(frame.GetProperty("data").GetString()!)));
            _ = cdp.SendAsync("Page.screencastFrameAck", new() { ["sessionId"] = frame.GetProperty("sessionId").GetInt32() });
            initialPaint.TrySetResult();
            if (y >= 79) scrolledPaint.TrySetResult();
        };
        byte[] settledPixels;
        try
        {
            await cdp.SendAsync("Page.startScreencast", new() { ["format"] = "png", ["everyNthFrame"] = 1 });
            await initialPaint.Task.WaitAsync(TimeSpan.FromSeconds(15));
            // This is the first input. DOM reads after a scroll event miss the
            // compositor frame that can scroll the banner away ahead of script.
            await page.Mouse.WheelAsync(0, 80);
            await scrolledPaint.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await page.WaitForFunctionAsync("() => scrollY >= 79 && document.querySelector('#site-sticky-header').classList.contains('visible')");
            settledPixels = await page.ScreenshotAsync();
        }
        finally
        {
            await cdp.SendAsync("Page.stopScreencast");
            await cdp.DetachAsync();
        }
        var play = (await page.Locator("#site-sticky-header .scrolled-button").BoundingBoxAsync())!;
        // Keep the same compact-sized sample and green-pixel threshold throughout.
        // During a fast scroll that sample travels with PLAY between its two known bounds.
        int GreenPixels(byte[] bytes, bool moving)
        {
            using var image = Image.Load<Rgba32>(bytes);
            var left = (int)(moving ? Math.Min(startPlay.X, play.X) : play.X) + 4;
            var top = (int)(moving ? Math.Min(startPlay.Y, play.Y) : play.Y) + 4;
            var right = Math.Min(image.Width, (int)Math.Ceiling(moving
                ? Math.Max(startPlay.X + startPlay.Width, play.X + play.Width) : play.X + play.Width) - 4);
            var bottom = Math.Min(image.Height, (int)Math.Ceiling(moving
                ? Math.Max(startPlay.Y + startPlay.Height, play.Y + play.Height) : play.Y + play.Height) - 4);
            var sampleWidth = (int)Math.Ceiling(play.X + play.Width) - (int)play.X - 8;
            var sampleHeight = (int)Math.Ceiling(play.Y + play.Height) - (int)play.Y - 8;
            // Prefix sums give the count for each possible position without decoding
            // the image again or counting pixels from outside one button-sized window.
            var sums = new int[bottom - top + 1, right - left + 1];
            var best = 0;
            for (var y = 1; y <= bottom - top; y++)
            for (var x = 1; x <= right - left; x++)
            {
                var pixel = image[left + x - 1, top + y - 1];
                var green = pixel.G > 85 && pixel.G > pixel.R * 1.35 && pixel.G > pixel.B * 1.2;
                sums[y, x] = sums[y - 1, x] + sums[y, x - 1] - sums[y - 1, x - 1] + (green ? 1 : 0);
                if (x >= sampleWidth && y >= sampleHeight)
                    best = Math.Max(best, sums[y, x] - sums[y, x - sampleWidth]
                        - sums[y - sampleHeight, x] + sums[y - sampleHeight, x - sampleWidth]);
            }
            return best;
        }
        var reference = GreenPixels(settledPixels, moving: false);
        Assert.True(reference > 500, "The settled PLAY reference must contain its approved green action surface.");
        var scrolled = paints.Where(frame => frame.Y >= 79).ToArray();
        Assert.NotEmpty(scrolled);
        Assert.All(scrolled, frame => Assert.True(GreenPixels(frame.Pixels, moving: true) >= reference * .95,
            $"PLAY disappeared in a native scroll paint at y={frame.Y}; reference contains {reference} green pixels."));
        Assert.True((await page.EvaluateAsync<ScrollState>(Snapshot)).AnyPlay);
    }
}
