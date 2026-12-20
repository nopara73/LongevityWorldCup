using System.Text.Json.Nodes;
using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed class ProofReaderRecoveryBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    private const string FirstProof = "/proof-reader-test/page-1.png?v=original-version";
    private const string SecondProof = "/proof-reader-test/page-2.png?v=original-version";
    private const string ThirdProof = "/proof-reader-test/page-3.png?v=original-version";

    [Theory]
    [InlineData(320, 568)]
    [InlineData(390, 844)]
    public async Task MobileReader_KeepsNavigationZoomAndReadingAreaSeparate(int width, int height)
    {
        await using var context = await CreateContextAsync(width, height: height);
        await context.RouteAsync("**/proof-reader-test/**", FulfillImageAsync);
        var page = await OpenProfileAsync(context);
        await page.Locator("#proofsGallery img").Nth(1).ClickAsync();
        var viewer = page.Locator(".lwc-viewer");
        await ExpectStateAsync(viewer, "ready");
        var overlaps = await viewer.EvaluateAsync<string[]>(
            """
            viewer => {
                const elements = [...viewer.querySelectorAll('button, .lwc-viewer-stage')]
                    .filter(element => element.checkVisibility() && !element.closest('[hidden]'));
                const failures = [];
                for (let i = 0; i < elements.length; i++) {
                    const a = elements[i].getBoundingClientRect();
                    const name = elements[i].getAttribute('aria-label') || elements[i].className;
                    if (a.left < 0 || a.top < 0 || a.right > innerWidth || a.bottom > innerHeight)
                        failures.push(`${name} is outside the viewport`);
                    for (let j = i + 1; j < elements.length; j++) {
                        const b = elements[j].getBoundingClientRect();
                        if (a.left < b.right && a.right > b.left && a.top < b.bottom && a.bottom > b.top)
                            failures.push(`${name} overlaps ${elements[j].getAttribute('aria-label') || elements[j].className}`);
                    }
                }
                return failures;
            }
            """);
        Assert.Empty(overlaps);

        // The outer edges of these targets used to be covered by other controls.
        await viewer.Locator(".lwc-viewer-next").ClickAsync(new() { Position = new() { X = 2, Y = 24 } });
        await Assertions.Expect(viewer.Locator(".lwc-viewer-position")).ToHaveTextAsync("Proof 3 of 3");
        await viewer.Locator(".lwc-viewer-prev").ClickAsync(new() { Position = new() { X = 46, Y = 24 } });
        await ExpectStateAsync(viewer, "ready");
        await viewer.Locator(".lwc-viewer-zoom-in").ClickAsync();
        await viewer.Locator(".lwc-viewer-zoom-in").ClickAsync();
        await Assertions.Expect(viewer.Locator(".lwc-viewer-zoom-status")).ToHaveTextAsync("200%");
        await viewer.Locator(".lwc-viewer-zoom-out").ClickAsync(new() { Position = new() { X = 2, Y = 22 } });
        await Assertions.Expect(viewer.Locator(".lwc-viewer-zoom-status")).ToHaveTextAsync("150%");

        var stage = viewer.Locator(".lwc-viewer-stage");
        await stage.FocusAsync();
        await page.Keyboard.PressAsync("ArrowDown");
        const string readingPosition = """
            stage => {
                const page = stage.querySelector('img').getBoundingClientRect();
                const room = stage.getBoundingClientRect();
                return [(room.top + room.height / 2 - page.top) / page.height, page.width / room.width];
            }
            """;
        var before = await stage.EvaluateAsync<double[]>(readingPosition);
        await page.SetViewportSizeAsync(height, width);
        await page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
        var landscape = await stage.EvaluateAsync<double[]>(readingPosition);
        Assert.InRange(landscape[0], before[0] - .01, before[0] + .01);
        Assert.InRange(landscape[1], 1.49, 1.51);
        await viewer.Locator(".lwc-viewer-zoom-in").ClickAsync();
        var enlarged = await stage.EvaluateAsync<double[]>(readingPosition);
        Assert.InRange(enlarged[0], before[0] - .01, before[0] + .01);
        Assert.InRange(enlarged[1], 1.99, 2.01);
    }

    [Theory]
    [InlineData(320)]
    [InlineData(1280)]
    public async Task LoadingHighlights_KeepsTheProofUnderThePointer(int width)
    {
        await using var context = await CreateContextAsync(width);
        await context.RouteAsync("**/proof-reader-test/**", FulfillImageAsync);
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/event-board-embed.html?athlete=**", async route =>
        {
            requested.TrySetResult();
            await release.Task;
            await route.ContinueAsync();
        });
        try
        {
            var page = await OpenProfileAsync(context, waitForHighlights: false);
            await requested.Task.WaitAsync(TimeSpan.FromSeconds(15));
            var proof = page.Locator("#proofsGallery img").First;
            var before = await proof.BoundingBoxAsync();
            Assert.NotNull(before);
            var x = before.X + before.Width / 2;
            var y = before.Y + before.Height / 2;
            await page.Mouse.MoveAsync(x, y);
            release.TrySetResult();
            await WaitForHighlightsAsync(page);
            var after = await proof.BoundingBoxAsync();
            Assert.NotNull(after);
            Assert.InRange(Math.Abs(after.Y - before.Y), 0, 1);
            await page.Mouse.ClickAsync(x, y);
            await Assertions.Expect(page.Locator(".lwc-viewer")).ToBeVisibleAsync();
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [Fact]
    public async Task EmbeddedReader_KeepsKeyboardNavigationWhenTheFocusedControlBecomesDisabled()
    {
        await using var context = await CreateContextAsync(1280);
        await context.RouteAsync("**/proof-reader-test/**", FulfillImageAsync);
        var page = await OpenProfileAsync(context, "/about");
        await page.Locator("#proofsGallery img").First.ClickAsync();
        var viewer = page.Locator(".lwc-viewer");
        await ExpectStateAsync(viewer, "ready");
        await viewer.GetByRole(AriaRole.Button, new() { Name = "Fit proof to viewer" }).ClickAsync();
        await page.Keyboard.PressAsync("ArrowRight");
        await ExpectStateAsync(viewer, "ready");
        await Assertions.Expect(viewer.Locator(".lwc-viewer-picture")).ToHaveAttributeAsync("src", new Uri(App.BaseAddress, SecondProof).AbsoluteUri);
        await page.Keyboard.PressAsync("ArrowRight");
        await Assertions.Expect(viewer.Locator(".lwc-viewer-picture")).ToHaveAttributeAsync("src", new Uri(App.BaseAddress, ThirdProof).AbsoluteUri);
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(viewer).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#proofsGallery img").Nth(2)).ToBeFocusedAsync();
    }

    [Theory]
    [InlineData("/leaderboard", 390, false)]
    [InlineData("/about", 320, true)]
    [InlineData("/leaderboard", 1280, false)]
    public async Task FailedProof_RetriesTheVersionedImageAndKeepsPositionZoomAndFocus(string path, int width, bool dark)
    {
        await using var context = await CreateContextAsync(width, dark);
        var failSecond = true;
        var secondRequests = new List<string>();
        await context.RouteAsync("**/proof-reader-test/**", async route =>
        {
            if (route.Request.Url.Contains("page-2"))
            {
                secondRequests.Add(route.Request.Url);
                if (failSecond)
                {
                    await FailImageAsync(route);
                    return;
                }
            }
            await FulfillImageAsync(route);
        });
        var page = await OpenProfileAsync(context, path);
        await page.Locator("#proofsGallery img").First.ClickAsync();
        var viewer = page.Locator(".lwc-viewer");
        await ExpectStateAsync(viewer, "ready");
        var zoomIn = viewer.GetByRole(AriaRole.Button, new() { Name = "Zoom proof in", Exact = true });
        while (await zoomIn.IsEnabledAsync()) await zoomIn.ClickAsync();
        await viewer.Locator(".lwc-viewer-next").ClickAsync();
        await ExpectStateAsync(viewer, "error");
        await Assertions.Expect(viewer.Locator(".lwc-viewer-position")).ToHaveTextAsync("Proof 2 of 3");
        await Assertions.Expect(viewer.Locator(".lwc-viewer-zoom-status")).ToHaveTextAsync("300%");
        await Assertions.Expect(viewer.Locator(".lwc-viewer-stage")).ToHaveAttributeAsync("aria-busy", "false");
        await Assertions.Expect(viewer.Locator(".lwc-viewer-stage img")).ToBeHiddenAsync();
        foreach (var button in await viewer.Locator("[data-zoom]").AllAsync())
            await Assertions.Expect(button).ToBeDisabledAsync();
        await Assertions.Expect(viewer.Locator(".lwc-viewer-prev")).ToBeEnabledAsync();
        await Assertions.Expect(viewer.Locator(".lwc-viewer-next")).ToBeEnabledAsync();
        var retry = viewer.GetByRole(AriaRole.Button, new() { Name = "Try again", Exact = true });
        var retryBox = await retry.BoundingBoxAsync();
        Assert.NotNull(retryBox);
        Assert.True(retryBox.Width >= 44 && retryBox.Height >= 44);
        var panelBox = await viewer.Locator(".lwc-viewer-feedback").BoundingBoxAsync();
        Assert.NotNull(panelBox);
        Assert.InRange(panelBox.X, 0, width - panelBox.Width + 1);
        var toolbarBox = (await viewer.Locator(".lwc-viewer-toolbar").BoundingBoxAsync())!;
        Assert.InRange(panelBox.Y, 60, toolbarBox.Y - panelBox.Height);
        Assert.True(await viewer.Locator(".lwc-viewer-feedback").EvaluateAsync<bool>("e=>e.scrollHeight<=e.clientHeight+1 && e.scrollWidth<=e.clientWidth+1"));

        failSecond = false;
        var attemptsBeforeRetry = secondRequests.Count;
        await retry.ClickAsync();
        await ExpectStateAsync(viewer, "ready");
        Assert.True(secondRequests.Count > attemptsBeforeRetry);
        Assert.All(secondRequests, url => Assert.Equal(SecondProof, new Uri(url).PathAndQuery));
        await Assertions.Expect(viewer.Locator(".lwc-viewer-position")).ToHaveTextAsync("Proof 2 of 3");
        await Assertions.Expect(viewer.Locator(".lwc-viewer-zoom-status")).ToHaveTextAsync("300%");
        await Assertions.Expect(viewer.Locator(".lwc-viewer-stage")).ToBeFocusedAsync();
        await Assertions.Expect(viewer.Locator(".lwc-viewer-feedback")).ToBeHiddenAsync();
        await Assertions.Expect(viewer.Locator(".lwc-viewer-zoom-fit")).ToBeEnabledAsync();
        Assert.True(await viewer.Locator(".lwc-viewer-stage img").EvaluateAsync<bool>("image => image.getBoundingClientRect().width >= Math.min(760, image.parentElement.clientWidth) * 2.9"));
        Assert.False(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth > innerWidth"));
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(viewer).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#proofsGallery img").Nth(1)).ToBeFocusedAsync();
        await page.GoForwardAsync();
        await ExpectStateAsync(viewer, "ready");
        await Assertions.Expect(viewer.Locator(".lwc-viewer-position")).ToHaveTextAsync("Proof 2 of 3");
    }

    [Fact]
    public async Task FailedProof_KeyboardNavigationWorksFromTheRecoveryPanelAtMobileZoom()
    {
        await using var context = await CreateContextAsync(390);
        await context.RouteAsync("**/proof-reader-test/**", route => route.Request.Url.Contains("page-2")
            ? FulfillImageAsync(route) : FailImageAsync(route));
        var page = await OpenProfileAsync(context);
        await page.Locator("#proofsGallery img").First.ClickAsync();
        var viewer = page.Locator(".lwc-viewer");
        await ExpectStateAsync(viewer, "error");
        await viewer.Locator(".lwc-viewer-retry").FocusAsync();
        await page.Keyboard.PressAsync("ArrowRight");
        await ExpectStateAsync(viewer, "ready");
        await Assertions.Expect(viewer.Locator(".lwc-viewer-position")).ToHaveTextAsync("Proof 2 of 3");
        await Assertions.Expect(viewer.Locator(".lwc-viewer-stage")).ToBeFocusedAsync();
        // Once an image is ready, arrows in the zoomed stage scroll the proof.
        await page.Keyboard.PressAsync("=");
        await page.Keyboard.PressAsync("ArrowRight");
        await Assertions.Expect(viewer.Locator(".lwc-viewer-position")).ToHaveTextAsync("Proof 2 of 3");
        await viewer.Locator(".lwc-viewer-close").FocusAsync();
        await page.Keyboard.PressAsync("ArrowLeft");
        await ExpectStateAsync(viewer, "error");
        await Assertions.Expect(viewer.Locator(".lwc-viewer-position")).ToHaveTextAsync("Proof 1 of 3");
        await viewer.Locator(".lwc-viewer-close").FocusAsync();
        for (var tab = 0; tab < 8; tab++)
        {
            await page.Keyboard.PressAsync("Tab");
            Assert.True(await viewer.EvaluateAsync<bool>("e => e.contains(document.activeElement) && !document.activeElement.disabled && document.activeElement.checkVisibility()"));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DelayedProof_CannotReplaceTheNewSelectionOrReopenAClosedReader(bool closeWhileLoading)
    {
        await using var context = await CreateContextAsync(390);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/proof-reader-test/**", async route =>
        {
            if (route.Request.Url.Contains("page-2"))
            {
                started.TrySetResult();
                await release.Task;
            }
            await FulfillImageAsync(route);
            if (route.Request.Url.Contains("page-2")) completed.TrySetResult();
        });
        var page = await OpenProfileAsync(context);
        try
        {
            await page.Locator("#proofsGallery img").Nth(1).ClickAsync();
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var viewer = page.Locator(".lwc-viewer");
            await ExpectStateAsync(viewer, "loading");
            await Assertions.Expect(viewer.Locator(".lwc-viewer-stage")).ToHaveAttributeAsync("aria-busy", "true");
            await Assertions.Expect(viewer.Locator(".lwc-viewer-load-title")).ToHaveTextAsync("Loading proof…");
            await Assertions.Expect(viewer.Locator(".lwc-viewer-zoom-in")).ToBeDisabledAsync();
            if (closeWhileLoading)
            {
                await viewer.Locator(".lwc-viewer-close").ClickAsync();
                await Assertions.Expect(viewer).ToBeHiddenAsync();
                await Assertions.Expect(page.Locator("#proofsGallery img").Nth(1)).ToBeFocusedAsync();
            }
            else
            {
                await viewer.Locator(".lwc-viewer-next").ClickAsync();
                await ExpectStateAsync(viewer, "ready");
            }
            release.TrySetResult();
            await completed.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
            if (closeWhileLoading)
            {
                await Assertions.Expect(viewer).ToBeHiddenAsync();
                await Assertions.Expect(page.Locator("#proofsGallery img").Nth(1)).ToBeFocusedAsync();
                await page.Locator("#proofsGallery img").Nth(2).ClickAsync();
            }
            await ExpectStateAsync(viewer, "ready");
            await Assertions.Expect(viewer.Locator(".lwc-viewer-position")).ToHaveTextAsync("Proof 3 of 3");
            Assert.Equal(ThirdProof, new Uri(await viewer.Locator(".lwc-viewer-stage img").GetAttributeAsync("src") ?? "").PathAndQuery);
            await Assertions.Expect(viewer.Locator(".lwc-viewer-feedback")).ToBeHiddenAsync();
        }
        finally { release.TrySetResult(); }
    }

    [Fact]
    public async Task StalledImage_TimesOutAndCanBeRetriedWithoutReloadingTheProfile()
    {
        await using var context = await CreateContextAsync(390);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delay = true;
        await context.RouteAsync("**/proof-reader-test/**", async route =>
        {
            if (delay)
            {
                started.TrySetResult();
                await release.Task;
            }
            await FulfillImageAsync(route);
        });
        var page = await OpenProfileAsync(context);
        await page.Clock.InstallAsync();
        try
        {
            await page.Locator("#proofsGallery img").First.ClickAsync();
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var viewer = page.Locator(".lwc-viewer");
            await ExpectStateAsync(viewer, "loading");
            await page.Clock.FastForwardAsync(15001);
            await ExpectStateAsync(viewer, "error");
            await Assertions.Expect(viewer.Locator(".lwc-viewer-retry")).ToBeVisibleAsync();
            await Assertions.Expect(viewer.Locator(".lwc-viewer-stage")).ToHaveAttributeAsync("aria-busy", "false");
            delay = false;
            release.TrySetResult();
            await viewer.Locator(".lwc-viewer-retry").ClickAsync();
            await ExpectStateAsync(viewer, "ready");
            await Assertions.Expect(viewer.Locator(".lwc-viewer-position")).ToHaveTextAsync("Proof 1 of 3");
        }
        finally { release.TrySetResult(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SingleImage_RecoveryKeepsOnlyVisibleControlsInTheFocusLoop(bool portrait)
    {
        await using var context = await CreateContextAsync(320, true, singleProof: true);
        await context.RouteAsync("**/proof-reader-test/**", FailImageAsync);
        var page = await OpenProfileAsync(context, "/about");
        if (portrait)
        {
            var photo = page.Locator("#modalProfilePic");
            // Exercise recovery when neither the portrait nor its full image
            // is available. A loaded portrait now remains usable on failure.
            await photo.EvaluateAsync("""
                async (image, url) => {
                    image.onerror = null;
                    image.dataset.fullSrc = url;
                    image.src = url;
                    await image.decode().catch(() => {});
                }
                """, FirstProof);
            await photo.ClickAsync();
        }
        else await page.Locator("#proofsGallery img").First.ClickAsync();
        var viewer = page.Locator(".lwc-viewer");
        await ExpectStateAsync(viewer, "error");
        await Assertions.Expect(viewer.Locator(".lwc-viewer-load-title")).ToHaveTextAsync(portrait ? "This image couldn't load" : "This proof couldn't load");
        await Assertions.Expect(viewer.Locator(".lwc-viewer-next")).ToBeHiddenAsync();
        await Assertions.Expect(viewer.Locator(".lwc-viewer-prev")).ToBeHiddenAsync();
        if (!portrait) await Assertions.Expect(viewer.Locator(".lwc-viewer-position")).ToHaveTextAsync("Proof 1 of 1");
        var close = viewer.Locator(".lwc-viewer-close");
        var retry = viewer.Locator(".lwc-viewer-retry");
        await close.FocusAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(retry).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(viewer.Locator(".lwc-viewer-stage")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(close).ToBeFocusedAsync();
    }

    [Fact]
    public async Task ClosingLoadedImage_KeepsTheProofRenderedDuringTheFade()
    {
        await using var context = await CreateContextAsync(390);
        await context.RouteAsync("**/proof-reader-test/**", FulfillImageAsync);
        var page = await OpenProfileAsync(context);
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.NoPreference });
        await page.Locator("#proofsGallery img").First.ClickAsync();
        var viewer = page.Locator(".lwc-viewer");
        await ExpectStateAsync(viewer, "ready");
        await Assertions.Expect(viewer).ToHaveCSSAsync("opacity", "1");
        await viewer.EvaluateAsync("""
            viewer => {
                const observer = new MutationObserver(() => {
                    if (viewer.dataset.state !== 'closing') return;
                    const image = viewer.querySelector('.lwc-viewer-stage img');
                    window.__closingProofRendered = viewer.open && !image.hidden
                        && image.complete && image.naturalWidth > 0;
                    observer.disconnect();
                });
                observer.observe(viewer, { attributes: true, attributeFilter: ['data-state'] });
            }
            """);
        await page.Keyboard.PressAsync("Escape");
        await page.WaitForFunctionAsync("() => typeof window.__closingProofRendered === 'boolean'");
        Assert.True(await page.EvaluateAsync<bool>("window.__closingProofRendered"));
        await Assertions.Expect(viewer).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#proofsGallery img").First).ToBeFocusedAsync();
    }

    private async Task<IBrowserContext> CreateContextAsync(int width, bool dark = false, bool singleProof = false, int height = 900)
    {
        var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light,
            ReducedMotion = ReducedMotion.Reduce
        });
        await context.AddInitScriptAsync("localStorage.setItem('gmaSkipAll', 'true');");
        await context.RouteAsync("**/api/data/athletes", async route =>
        {
            var response = await route.FetchAsync();
            var athletes = JsonNode.Parse(await response.TextAsync())!.AsArray();
            foreach (var athlete in athletes.OfType<JsonObject>())
                athlete["Proofs"] = singleProof ? new JsonArray(FirstProof) : new JsonArray(FirstProof, SecondProof, ThirdProof);
            await route.FulfillAsync(new() { Status = 200, ContentType = "application/json", Body = athletes.ToJsonString() });
        });
        return context;
    }

    private static async Task<IPage> OpenProfileAsync(IBrowserContext context, string path = "/leaderboard", bool waitForHighlights = true)
    {
        var page = await context.NewPageAsync();
        await page.GotoAsync(path);
        await page.WaitForFunctionAsync("() => typeof window.openAthleteModalBySlug === 'function' && window.modulesReady");
        await page.EvaluateAsync("() => window.modulesReady");
        if (path == "/leaderboard")
            await page.WaitForFunctionAsync("() => document.querySelector('#leaderboardStatus')?.textContent === 'Leaderboard loaded.'");
        await page.EvaluateAsync("window.openAthleteModalBySlug('michael-lustgarten', { suppressGuessMyAge: true })");
        await page.WaitForFunctionAsync("""
            () => {
                const dialog = document.querySelector('#detailsModal');
                const content = dialog?.querySelector('.modal-content');
                return dialog?.style.display === 'block'
                    && content?.dataset.athleteSlug === 'michael-lustgarten'
                    && !content.classList.contains('is-loading')
                    && document.querySelectorAll('#proofsGallery img').length > 0;
            }
            """);
        await page.Locator("#proofsGallery").ScrollIntoViewIfNeededAsync();
        await page.EvaluateAsync("() => document.fonts.ready");
        if (waitForHighlights) await WaitForHighlightsAsync(page);
        return page;
    }

    private static Task WaitForHighlightsAsync(IPage page)
        => page.WaitForFunctionAsync("""
            () => {
                const frame = document.getElementById('events-frame');
                const embedded = frame?.contentDocument;
                const root = embedded?.getElementById('events-embed-root');
                return root && embedded.fonts.status === 'loaded'
                    && embedded.getElementById('events-root')?.getAttribute('aria-busy') === 'false'
                    && parseFloat(frame.style.height) === Math.ceil(root.getBoundingClientRect().height);
            }
            """);

    private async Task FulfillImageAsync(IRoute route)
    {
        // Serve a real repository proof through a controlled image endpoint.
        using var client = App.CreateClient();
        var bytes = await client.GetByteArrayAsync("/athletes/christopher_yamba/proof_1.webp");
        await route.FulfillAsync(new() { Status = 200, ContentType = "image/webp", BodyBytes = bytes });
    }

    private static Task FailImageAsync(IRoute route)
        => route.FulfillAsync(new() { Status = 503, ContentType = "text/plain", Body = "Temporarily unavailable" });

    private static Task ExpectStateAsync(ILocator viewer, string state)
        => Assertions.Expect(viewer).ToHaveAttributeAsync("data-image-state", state);
}
