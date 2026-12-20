using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed class ProofPreviewBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    private static string Original(int n) => $"/athletes/michael_lustgarten/proof_preview_test_{n}.png?v=original-{n}";
    private const string PreviewPattern = "**/api/proof-previews/michael_lustgarten/proof_preview_test_*.png?*";
    private const string OriginalPattern = "**/athletes/michael_lustgarten/proof_preview_test_*.png?*";

    [Theory]
    [InlineData(390)]
    [InlineData(1280)]
    public async Task GalleryLoadsOnlyPreviewsAndReaderNavigationAlwaysLoadsOriginals(int width)
    {
        var requests = new ConcurrentQueue<string>();
        await using var context = await CreateContextAsync(width, requests);
        var page = await OpenAsync(context);
        var proofs = page.Locator("#proofsGallery img");
        await page.WaitForFunctionAsync("() => [...document.querySelectorAll('#proofsGallery img')].every(i => i.complete && i.naturalWidth === 90)");
        Assert.Empty(requests);
        Assert.False(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth > innerWidth"));

        await proofs.First.ClickAsync();
        var viewer = page.Locator(".lwc-viewer");
        await Assertions.Expect(viewer).ToHaveAttributeAsync("data-image-state", "ready");
        await Assertions.Expect(viewer.Locator(".lwc-viewer-stage img")).ToHaveAttributeAsync("src", Original(1));
        Assert.Equal(2400, await viewer.Locator(".lwc-viewer-stage img").EvaluateAsync<int>("i => i.naturalWidth"));
        Assert.Equal([Original(1)], requests.Select(u => new Uri(u).PathAndQuery));

        await page.Keyboard.PressAsync("ArrowRight");
        await Assertions.Expect(viewer.Locator(".lwc-viewer-position")).ToHaveTextAsync("Proof 2 of 3");
        await Assertions.Expect(viewer).ToHaveAttributeAsync("data-image-state", "ready");
        await Assertions.Expect(viewer.Locator(".lwc-viewer-stage img")).ToHaveAttributeAsync("src", Original(2));
        Assert.Equal([Original(1), Original(2)], requests.Select(u => new Uri(u).PathAndQuery));
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(viewer).ToBeHiddenAsync();
        await Assertions.Expect(proofs.Nth(1)).ToBeFocusedAsync();
        await page.GoForwardAsync();
        await Assertions.Expect(viewer).ToBeVisibleAsync();
        await Assertions.Expect(viewer).ToHaveAttributeAsync("data-image-state", "ready");
        await Assertions.Expect(viewer.Locator(".lwc-viewer-stage img")).ToHaveAttributeAsync("src", Original(2));
        Assert.Equal(Original(2), await page.EvaluateAsync<string>("history.state.enlargedImage.source"));
    }

    [Theory]
    [InlineData(390, false)]
    [InlineData(1280, true)]
    public async Task ReaderHoldsTheGalleryPreviewInPlaceUntilTheOriginalSettles(int width, bool originalFails)
    {
        var requests = new ConcurrentQueue<string>();
        await using var context = await CreateContextAsync(width, requests);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync(OriginalPattern, async route =>
        {
            await release.Task;
            if (originalFails) await route.FulfillAsync(new() { Status = 503, ContentType = "text/plain", Body = "" });
            else await route.FallbackAsync();
        });
        try
        {
            var page = await OpenAsync(context);
            await page.WaitForFunctionAsync("() => [...document.querySelectorAll('#proofsGallery img')].every(i => i.complete && i.naturalWidth === 90)");
            var first = page.Locator("#proofsGallery img").First;
            var preview = await first.EvaluateAsync<string>("i => i.currentSrc");
            await first.ClickAsync();
            var viewer = page.Locator(".lwc-viewer");
            await Assertions.Expect(viewer).ToHaveAttributeAsync("data-image-state", "loading");
            var standIn = viewer.Locator(".lwc-viewer-ghost:not([hidden])");
            await Assertions.Expect(standIn).ToHaveCountAsync(1);
            await Assertions.Expect(standIn).ToHaveAttributeAsync("data-role", "placeholder");
            Assert.Contains(preview, await standIn.EvaluateAsync<string>("g => g.style.backgroundImage"));
            var waiting = await standIn.BoundingBoxAsync();
            Assert.NotNull(waiting);

            release.TrySetResult();
            await Assertions.Expect(viewer).ToHaveAttributeAsync("data-image-state", originalFails ? "error" : "ready");
            await Assertions.Expect(standIn).ToHaveCountAsync(0);
            if (originalFails) return;
            // Same proportions, so the original takes the preview's place around the same middle.
            var arrived = await viewer.Locator(".lwc-viewer-stage img").BoundingBoxAsync();
            Assert.NotNull(arrived);
            var shiftX = arrived.X + arrived.Width / 2 - waiting.X - waiting.Width / 2;
            var shiftY = arrived.Y + arrived.Height / 2 - waiting.Y - waiting.Height / 2;
            Assert.InRange(shiftX, -1, 1);
            Assert.InRange(shiftY, -1, 1);
            Assert.InRange(arrived.Width / arrived.Height, waiting.Width / waiting.Height - .01, waiting.Width / waiting.Height + .01);
            Assert.Equal([Original(1)], requests.Select(u => new Uri(u).PathAndQuery));
        }
        finally { release.TrySetResult(); }
    }

    [Fact]
    public async Task JumpFromALoadingProof_CarriesItsPreviewBesideTheSelectedPage()
    {
        var requests = new ConcurrentQueue<string>();
        await using var context = await CreateContextAsync(1280, requests);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**" + Original(1), async route =>
        {
            await release.Task;
            await route.FallbackAsync();
        });
        try
        {
            var page = await OpenAsync(context);
            await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.NoPreference });
            await page.WaitForFunctionAsync("() => [...document.querySelectorAll('#proofsGallery img')].every(i => i.complete && i.naturalWidth === 90)");
            var first = page.Locator("#proofsGallery img").First;
            await first.ClickAsync();
            var viewer = page.Locator(".lwc-viewer");
            await Assertions.Expect(viewer).ToHaveAttributeAsync("data-state", "open");
            await Assertions.Expect(viewer).ToHaveAttributeAsync("data-image-state", "loading");
            var placeholder = viewer.Locator("[data-role='placeholder']");
            var currentPreview = await placeholder.EvaluateAsync<string>("g => g.style.backgroundImage");
            var nextPreview = await page.Locator("#proofsGallery img").Nth(1).EvaluateAsync<string>("i => i.currentSrc");
            await page.Mouse.MoveAsync(640, 420);
            await page.Mouse.DownAsync();
            await page.Mouse.MoveAsync(560, 420);
            var peek = viewer.Locator("[data-role='peek']");
            await Assertions.Expect(peek).ToBeVisibleAsync();
            Assert.Contains(nextPreview, await peek.EvaluateAsync<string>("g => g.style.backgroundImage"));
            Assert.Equal(currentPreview, await placeholder.EvaluateAsync<string>("g => g.style.backgroundImage"));
            await page.Mouse.MoveAsync(634, 420);
            await page.Mouse.UpAsync();
            await Assertions.Expect(peek).ToHaveCountAsync(0);
            await Assertions.Expect(viewer).ToHaveAttributeAsync("aria-label", "Proof 1 of 3");
            await Assertions.Expect(placeholder).ToBeVisibleAsync();
            var gap = await viewer.EvaluateAsync<double?>("""
                d => {
                    const before = d.querySelector('[data-role="placeholder"]').style.backgroundImage;
                    d.dispatchEvent(new KeyboardEvent('keydown', {key:'End', bubbles:true}));
                    const outgoing = d.querySelector('[data-role="leaving"]');
                    const incoming = d.querySelector('[data-role="placeholder"]');
                    if (!outgoing || outgoing.style.backgroundImage !== before || !incoming) return null;
                    const animations = d.getAnimations({subtree:true});
                    for (const a of animations) { a.pause(); a.currentTime = 0; }
                    const gap = incoming.getBoundingClientRect().left - outgoing.getBoundingClientRect().right;
                    for (const a of animations) a.play();
                    return gap;
                }
                """);
            Assert.NotNull(gap);
            Assert.InRange(gap.Value, 23, 25);
            release.TrySetResult();
            await Assertions.Expect(viewer).ToHaveAttributeAsync("aria-label", "Proof 3 of 3");
            await Assertions.Expect(viewer.Locator("img")).ToHaveAttributeAsync("src", Original(3));
            await Assertions.Expect(viewer.Locator(".lwc-viewer-ghost:not([hidden])")).ToHaveCountAsync(0);
        }
        finally { release.TrySetResult(); }
    }

    [Fact]
    public async Task LargerOriginal_GrowsOverTheStationaryLoadingPreview()
    {
        var requests = new ConcurrentQueue<string>();
        await using var context = await CreateContextAsync(1280, requests);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**" + Original(1), async route =>
        {
            await release.Task;
            await route.FallbackAsync();
        });
        try
        {
            var page = await OpenAsync(context);
            await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.NoPreference });
            var source = page.Locator("#proofsGallery img").First;
            await source.EvaluateAsync("i => i.decode()");
            await source.ClickAsync();
            var viewer = page.Locator(".lwc-viewer");
            await Assertions.Expect(viewer).ToHaveAttributeAsync("data-state", "open");
            var preview = viewer.Locator("[data-role='placeholder']");
            var before = await preview.BoundingBoxAsync();
            Assert.NotNull(before);
            await viewer.EvaluateAsync("""
                d => new MutationObserver((_, observer) => {
                    if (d.dataset.imageState !== 'ready') return;
                    observer.disconnect();
                    for (const a of d.getAnimations({subtree:true})) { a.pause(); a.currentTime = 0; }
                }).observe(d, {attributes:true, attributeFilter:['data-image-state']})
                """);
            release.TrySetResult();
            await Assertions.Expect(viewer).ToHaveAttributeAsync("data-image-state", "ready");
            foreach (var layer in new[] { preview, viewer.Locator("img") })
            {
                var firstFrame = await layer.BoundingBoxAsync();
                Assert.NotNull(firstFrame);
                Assert.InRange(firstFrame.X, before.X - 1, before.X + 1);
                Assert.InRange(firstFrame.Y, before.Y - 1, before.Y + 1);
                Assert.InRange(firstFrame.Width, before.Width - 1, before.Width + 1);
                Assert.InRange(firstFrame.Height, before.Height - 1, before.Height + 1);
            }
            await viewer.EvaluateAsync("d => d.getAnimations({subtree:true}).forEach(a => a.play())");
            await Assertions.Expect(preview).ToHaveCountAsync(0);
            await WaitForFiniteAnimationsAsync(page, ".lwc-viewer-picture");
            Assert.True((await viewer.Locator("img").BoundingBoxAsync())!.Width > before.Width + 1);
        }
        finally { release.TrySetResult(); }
    }

    [Fact]
    public async Task FailedPreviewFallsBackToOriginalAndStillOpensInReader()
    {
        var requests = new ConcurrentQueue<string>();
        await using var context = await CreateContextAsync(390, requests, failPreview: true);
        var page = await OpenAsync(context);
        await page.WaitForFunctionAsync("() => [...document.querySelectorAll('#proofsGallery img')].every(i => i.complete && i.naturalWidth === 2400)");
        await Assertions.Expect(page.Locator("#proofsGallery img").First).ToHaveAttributeAsync("src", Original(1));
        await page.Locator("#proofsGallery img").First.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        var viewer = page.Locator(".lwc-viewer");
        await Assertions.Expect(viewer).ToHaveAttributeAsync("data-image-state", "ready");
        await Assertions.Expect(viewer.Locator(".lwc-viewer-stage img")).ToHaveAttributeAsync("src", Original(1));
    }

    [Fact]
    public async Task OpenGalleryRecoversWhenPreviewAndOriginalFailDuringTheSameOutage()
    {
        var originals = new ConcurrentQueue<string>();
        await using var context = await CreateContextAsync(390, originals);
        var failures = new ConcurrentQueue<string>();
        await context.RouteAsync("**/michael_lustgarten/proof_preview_test_1.png?*", route =>
        {
            failures.Enqueue(new Uri(route.Request.Url).PathAndQuery);
            return route.FulfillAsync(new() { Status = 502, ContentType = "text/html", Body = "Bad Gateway" });
        }, new() { Times = 2 });

        var page = await OpenAsync(context);
        var first = page.Locator("#proofsGallery img").First;
        await first.FocusAsync();
        await page.WaitForFunctionAsync("() => document.querySelector('#proofsGallery img').naturalWidth === 90");
        Assert.Equal([Original(1).Replace("/athletes/", "/api/proof-previews/"), Original(1)], failures);
        await Assertions.Expect(first).ToHaveAccessibleNameAsync("Enlarge proof image 1");
        await Assertions.Expect(first).ToBeFocusedAsync();
        Assert.Empty(originals);
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(page.Locator(".lwc-viewer")).ToHaveAttributeAsync("data-image-state", "ready");
        Assert.Equal([Original(1)], originals.Select(url => new Uri(url).PathAndQuery));
    }

    [Theory]
    [InlineData("anton-eich", 390)]
    [InlineData("roman-v", 1280)]
    [InlineData("ricardo-di-lazzaro-filho", 390)]
    public async Task RealAthleteGalleriesUseBoundedPreviewsBeforeOpeningOriginals(string slug, int width)
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 900 }, ReducedMotion = ReducedMotion.Reduce
        });
        await context.AddInitScriptAsync("localStorage.setItem('gmaSkipAll','true')");
        var page = await context.NewPageAsync();
        var originals = new ConcurrentQueue<string>();
        var previews = new ConcurrentQueue<IResponse>();
        page.Request += (_, request) =>
        {
            var path = new Uri(request.Url).AbsolutePath;
            if (path.StartsWith("/athletes/") && Path.GetFileName(path).StartsWith("proof_")) originals.Enqueue(request.Url);
        };
        page.Response += (_, response) =>
        {
            if (new Uri(response.Url).AbsolutePath.StartsWith("/api/proof-previews/")) previews.Enqueue(response);
        };
        await page.GotoAsync($"/athlete/{slug}");
        await page.Locator("#athlete-proofs").ScrollIntoViewIfNeededAsync();
        await page.WaitForFunctionAsync("""
            () => {
                const images = [...document.querySelectorAll('#proofsGallery .proof-item:not([hidden]) img')];
                return images.length > 0 && images.every(i => i.complete && i.naturalWidth > 0);
            }
            """);
        Assert.Empty(originals);
        Assert.NotEmpty(previews);
        foreach (var response in previews)
        {
            Assert.True(response.Ok, response.Url);
            Assert.InRange((await response.BodyAsync()).Length, 1, 128 * 1024);
        }
        var first = page.Locator("#proofsGallery img").First;
        var original = await first.GetAttributeAsync("data-full-src");
        Assert.StartsWith("/athletes/", original);
        await first.ClickAsync();
        await Assertions.Expect(page.Locator(".lwc-viewer")).ToHaveAttributeAsync("data-image-state", "ready");
        await Assertions.Expect(page.Locator(".lwc-viewer .lwc-viewer-stage img")).ToHaveAttributeAsync("src", original!);
        Assert.Contains(originals, url => new Uri(url).PathAndQuery == original);
    }

    private async Task<IBrowserContext> CreateContextAsync(int width, ConcurrentQueue<string> requests, bool failPreview = false)
    {
        var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 900 },
            ColorScheme = ColorScheme.Dark, ReducedMotion = ReducedMotion.Reduce
        });
        await context.AddInitScriptAsync("localStorage.setItem('gmaSkipAll','true')");
        await RouteAthleteFixtureAsync(context, athletes =>
        {
            foreach (var athlete in athletes.OfType<JsonObject>())
                athlete["Proofs"] = new JsonArray(Original(1), Original(2), Original(3));
        });
        await context.RouteAsync(PreviewPattern, route => route.FulfillAsync(new()
        {
            Status = failPreview ? 503 : 200, ContentType = "image/svg+xml", Body = failPreview ? "" : Svg(90, 120)
        }));
        await context.RouteAsync(OriginalPattern, route =>
        {
            requests.Enqueue(route.Request.Url);
            return route.FulfillAsync(new() { Status = 200, ContentType = "image/svg+xml", Body = Svg(2400, 3200) });
        });
        return context;
    }

    private static string Svg(int width, int height) =>
        $"<svg xmlns='http://www.w3.org/2000/svg' width='{width}' height='{height}'><rect width='100%' height='100%' fill='white'/><text x='10' y='30'>Synthetic proof</text></svg>";

    private static async Task<IPage> OpenAsync(IBrowserContext context)
    {
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard");
        await page.WaitForFunctionAsync("() => document.querySelector('#leaderboardStatus')?.textContent === 'Leaderboard loaded.'");
        await page.EvaluateAsync("window.openAthleteModalBySlug('michael-lustgarten',{suppressGuessMyAge:true})");
        await page.WaitForFunctionAsync("() => document.querySelector('#detailsModal .modal-content:not(.is-loading) #proofsGallery')");
        await page.Locator("#athlete-proofs").ScrollIntoViewIfNeededAsync();
        return page;
    }
}
