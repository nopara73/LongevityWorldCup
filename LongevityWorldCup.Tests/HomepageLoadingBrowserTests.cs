using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadA)]
public sealed class HomepageLoadingBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData(390, ColorScheme.Dark)]
    [InlineData(1440, ColorScheme.Light)]
    public async Task Homepage_PaintsBeforeAnyExternalStylesArrive(int width, ColorScheme scheme)
    {
        await using var context = await NewContextAsync(width);
        var page = await context.NewPageAsync();
        await page.EmulateMediaAsync(new() { ColorScheme = scheme });
        await ObserveFirstScreenPaintAsync(page);
        var portrait = page.Locator(".second .podium-portrait");
        double top;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync("**/*.css*", async route =>
        {
            await release.Task;
            await route.ContinueAsync();
        });

        try
        {
            await page.GotoAsync("/", new() { WaitUntil = WaitUntilState.Commit });
            await page.WaitForFunctionAsync("""
                () => ['header-title', 'champion-name'].every(id => window.firstScreenPaints.has(id))
                """);
            await Assertions.Expect(page.Locator("header .join-game")).ToBeInViewportAsync();
            await Assertions.Expect(page.Locator(".first .podium-portrait")).ToHaveCSSAsync("border-radius", "50%");
            top = await portrait.EvaluateAsync<double>("image => image.getBoundingClientRect().top");
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
        }
        finally { release.TrySetResult(); }

        await ExpectHomepageLoadedAsync(page);
        await Assertions.Expect(page.Locator("#home-preview")).ToHaveCountAsync(0);
        // Loading the champion's links and prize must leave the next portrait in place.
        var settled = await portrait.EvaluateAsync<double>("image => image.getBoundingClientRect().top");
        Assert.InRange(Math.Abs(settled - top), 0, 8);
    }

    [Fact]
    public async Task Homepage_MobileToolbarFitsBeforeResponsiveStylesArrive()
    {
        await using var context = await NewContextAsync(390, true);
        var page = await context.NewPageAsync();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync("**/css/mobile-roughness.css*", async route =>
        {
            await release.Task;
            await route.ContinueAsync();
        });

        var toolbar = page.Locator(".leaderboard-controls .leaderboard-toolbar");
        double width;
        try
        {
            await page.GotoAsync("/", new() { WaitUntil = WaitUntilState.Commit });
            await ExpectHomepageLoadedAsync(page);
            width = await toolbar.EvaluateAsync<double>("bar => bar.getBoundingClientRect().width");
            Assert.InRange(width, 1, await toolbar.EvaluateAsync<double>("bar => bar.parentElement.clientWidth"));
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
        }
        finally { release.TrySetResult(); }

        await ExpectStyleActiveAsync(page, "mobile-roughness");
        Assert.Equal(width, await toolbar.EvaluateAsync<double>("bar => bar.getBoundingClientRect().width"), 1);
    }

    [Fact]
    public async Task Homepage_MerchThumbnailsKeepTheirAspectRatioBeforeResponsiveStylesArrive()
    {
        await using var context = await NewContextAsync(1440);
        await context.AddInitScriptAsync("localStorage.setItem('lwcHomepageVisitCount:v1', '4')");
        var page = await context.NewPageAsync();
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync("**/css/mobile-roughness.css*", async route =>
        {
            requested.TrySetResult();
            await release.Task;
            await route.ContinueAsync();
        });
        var grid = page.Locator(".lwc-merch-grid");
        var thumbnails = grid.Locator(".lwc-merch-thumb");
        try
        {
            await page.GotoAsync("/", new() { WaitUntil = WaitUntilState.Commit });
            await requested.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await Assertions.Expect(grid).ToHaveCSSAsync("display", "grid");
            await Assertions.Expect(page.Locator("#events-root-index tr.main-row").First).ToBeVisibleAsync();
            await AssertMerchThumbnailAspectRatiosAsync(thumbnails);
        }
        finally { release.TrySetResult(); }

        await ExpectStyleActiveAsync(page, "mobile-roughness");
        await AssertMerchThumbnailAspectRatiosAsync(thumbnails);
    }

    private static async Task AssertMerchThumbnailAspectRatiosAsync(ILocator thumbnails)
    {
        var sizes = await thumbnails.EvaluateAllAsync<double[][]>("""
            images => images.map(img => {
                const { width, height } = img.getBoundingClientRect();
                return [width, height];
            })
            """);
        Assert.NotEmpty(sizes);
        Assert.All(sizes, size =>
        {
            Assert.True(size[0] > 0);
            var expectedHeight = size[0] * 418 / 428;
            Assert.InRange(size[1], expectedHeight - 1, expectedHeight + 1);
        });
    }

    [Fact]
    public async Task Homepage_ReleasesPreviewWhileIconsAndDarkStylesArePending()
    {
        await using var context = await NewContextAsync(390);
        var page = await context.NewPageAsync();
        await page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Light });
        await ObserveFirstScreenPaintAsync(page);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task Hold(IRoute route)
        {
            await release.Task;
            await route.ContinueAsync();
        }
        await page.RouteAsync("**/css/portrait-system.css*", Hold);
        await page.RouteAsync("**/css/dark-system.css*", Hold);
        await page.RouteAsync("**/css/icons.css*", Hold);
        await page.RouteAsync("**/js/icons.js*", Hold);
        await page.RouteAsync("**/vendor/font-awesome/**/all.min.css*", Hold);
        try
        {
            await page.GotoAsync("/", new() { WaitUntil = WaitUntilState.Commit });
            await page.WaitForFunctionAsync("() => window.firstScreenPaints.has('header-title')");
            await Assertions.Expect(page.Locator("#home-preview")).ToHaveCountAsync(0);
        }
        finally
        {
            release.TrySetResult();
        }
        await page.WaitForFunctionAsync("() => !!window.LwcIcons && !!document.querySelector('i[data-lwc-icon] svg')");
        await Assertions.Expect(page.Locator("link[rel=stylesheet][href*='font-awesome']")).ToHaveAttributeAsync("media", "all");
    }

    [Theory]
    [InlineData(390)]
    [InlineData(1440)]
    public async Task Homepage_PaintsTheStyledChampionWhileTableStylesAndHeaderScriptsArePending(int width)
    {
        await using var context = await NewContextAsync(width);
        var page = await context.NewPageAsync();
        await ObserveFirstScreenPaintAsync(page);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task Hold(IRoute route)
        {
            await release.Task;
            await route.ContinueAsync();
        }
        await page.RouteAsync("**/css/leaderboard-content.css*", Hold);
        await page.RouteAsync("**/css/homepage.css*", Hold);
        await page.RouteAsync("**/css/portrait-system.css*", Hold);
        await page.RouteAsync("**/css/share-sheet.css*", Hold);
        await page.RouteAsync("**/js/celebration.js*", Hold);
        await page.RouteAsync("**/js/site-header.js*", Hold);

        var portrait = page.Locator(".podium-item.first img.podium-portrait");
        double paintedWidth;
        try
        {
            await page.GotoAsync("/", new() { WaitUntil = WaitUntilState.Commit });
            await page.WaitForFunctionAsync("""
                () => ['header-title', 'champion-name', 'champion-portrait'].every(id => window.firstScreenPaints.has(id))
                """);
            await Assertions.Expect(page.Locator("head link[rel=preload][as=image]")).ToHaveAttributeAsync("href", (await portrait.GetAttributeAsync("src"))!);
            await Assertions.Expect(portrait).ToHaveCSSAsync("border-radius", "50%");
            paintedWidth = await portrait.EvaluateAsync<double>("img => img.getBoundingClientRect().width");
        }
        finally
        {
            release.TrySetResult();
        }
        await ExpectHomepageLoadedAsync(page);
        await ExpectStyleActiveAsync(page, "portrait-system");
        Assert.Equal(paintedWidth, await portrait.EvaluateAsync<double>("img => img.getBoundingClientRect().width"), 1);
        await ExpectStyleActiveAsync(page, "share-sheet");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task FirstScreen_RespondsBeforeInteractionAssetsArrive(bool touch, bool reduceMotion)
    {
        await using var context = await NewContextAsync(touch ? 390 : 1440, touch);
        var page = await context.NewPageAsync();
        await page.EmulateMediaAsync(new() { ReducedMotion = reduceMotion ? ReducedMotion.Reduce : ReducedMotion.NoPreference });
        await ObserveFirstScreenPaintAsync(page);
        var styles = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scripts = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string[] layers = ["pointer", "touch", "motion"];
        foreach (var layer in layers)
        {
            await page.RouteAsync($"**/css/{layer}.css*", async route => { await styles.Task; await route.ContinueAsync(); });
            await page.RouteAsync($"**/js/{layer}.js*", async route => { await scripts.Task; await route.ContinueAsync(); });
        }

        async Task ReleaseStylesAsync()
        {
            styles.TrySetResult();
            foreach (var layer in layers)
                await ExpectStyleActiveAsync(page, layer);
        }

        var link = page.Locator(".podium-item.first .athlete-profile-link").First;
        try
        {
            await page.GotoAsync("/", new() { WaitUntil = WaitUntilState.Commit });
            await page.WaitForFunctionAsync("() => window.firstScreenPaints.has('champion-portrait')");
            if (touch)
            {
                var cdp = await context.NewCDPSessionAsync(page);
                var image = link.Locator("img");
                await image.EvaluateAsync("img => img.scrollIntoView({ block: 'center' })");
                async Task PressAsync()
                {
                    var box = (await image.BoundingBoxAsync())!;
                    await cdp.SendAsync("Input.dispatchTouchEvent", new Dictionary<string, object> {
                        ["type"] = "touchStart", ["touchPoints"] = new[] { new { x = box.X + box.Width / 2, y = box.Y + box.Height / 2 } }
                    });
                }
                Task CancelAsync() => cdp.SendAsync("Input.dispatchTouchEvent", new Dictionary<string, object> {
                    ["type"] = "touchCancel", ["touchPoints"] = Array.Empty<object>()
                });

                await PressAsync();
                await Assertions.Expect(link).ToHaveCSSAsync("filter", "brightness(0.86)");
                if (reduceMotion) await Assertions.Expect(link).ToHaveCSSAsync("scale", "none");
                await CancelAsync();
                await Assertions.Expect(link).ToHaveCSSAsync("filter", "none");
                scripts.TrySetResult();
                await page.WaitForFunctionAsync("() => !!window.LwcTouch");
                await PressAsync();
                await Assertions.Expect(link).ToHaveAttributeAsync("data-lwc-pressed", "control");
                await Assertions.Expect(link).ToHaveCSSAsync("filter", "brightness(0.86)");
                await CancelAsync();
                await ReleaseStylesAsync();
                await PressAsync();
                if (reduceMotion)
                {
                    await Assertions.Expect(link).ToHaveCSSAsync("filter", "brightness(0.86)");
                    await Assertions.Expect(link).ToHaveCSSAsync("scale", "none");
                }
                else await Assertions.Expect(link).ToHaveCSSAsync("scale", "0.95");
                await CancelAsync();
                await Assertions.Expect(link).ToHaveCSSAsync("filter", "none");
                await cdp.DetachAsync();
            }
            else
            {
                var image = link.Locator("img");
                await image.HoverAsync();
                await Assertions.Expect(link).ToHaveCSSAsync("translate", "none");
                await Assertions.Expect(image).ToHaveCSSAsync("translate", "none");
                await Assertions.Expect(image).ToHaveCSSAsync("transform", "none");
                await Assertions.Expect(image).ToHaveCSSAsync("outline-style", "solid");
                await page.Keyboard.PressAsync("Tab");
                await link.FocusAsync();
                await Assertions.Expect(link).ToHaveCSSAsync("outline-style", "solid");
                scripts.TrySetResult();
                await ReleaseStylesAsync();
            }
        }
        finally { styles.TrySetResult(); scripts.TrySetResult(); }
    }

    // The homepage switches a deferred stylesheet to "all" only on its load event.
    private static Task ExpectStyleActiveAsync(IPage page, string name) =>
        Assertions.Expect(page.Locator($"link[rel=stylesheet][href*='/css/{name}.css']")).ToHaveAttributeAsync("media", "all");

    private static Task ObserveFirstScreenPaintAsync(IPage page) => page.AddInitScriptAsync("""
        const pending = new Map([
            ['header-title', 'header .bannertext'],
            ['champion-name', '.podium-item.first:not(.podium-skeleton-item) .athlete-name'],
            ['champion-portrait', '.podium-item.first:not(.podium-skeleton-item) img.podium-portrait']
        ]);
        const marker = new MutationObserver(() => {
            for (const [id, selector] of pending) {
                const node = document.querySelector(selector);
                if (!node) continue;
                node.setAttribute('elementtiming', id);
                pending.delete(id);
            }
            if (!pending.size) marker.disconnect();
        });
        marker.observe(document, { childList: true, subtree: true });
        window.firstScreenPaints = new Set();
        new PerformanceObserver(list => {
            for (const entry of list.getEntries())
                if (entry.renderTime > 0) window.firstScreenPaints.add(entry.identifier);
        }).observe({ type: 'element', buffered: true });
        """);

    [Fact]
    public async Task Homepage_KeepsPaintedAthletesAndCanFindAthletesOutsideTheTopTen()
    {
        await using var context = await NewContextAsync(390);
        await context.AddInitScriptAsync("""
            document.addEventListener('DOMContentLoaded', () => {
                window.originalChampion = document.querySelector('.podium-item.first img');
                window.originalRow = document.querySelector('tbody[data-server-rendered] tr[data-athlete-name]:has(img.portrait)');
            }, { capture: true, once: true });
            """);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await ExpectHomepageLoadedAsync(page);
        var rows = page.Locator(".leaderboard tbody tr[data-athlete-name]");
        await Assertions.Expect(rows).ToHaveCountAsync(10);
        Assert.True(await page.EvaluateAsync<bool>("() => window.originalChampion === document.querySelector('.podium-item.first img') && window.originalRow.isConnected"));

        var outsideTopTen = await page.EvaluateAsync<string>("""
            async () => {
                const names = new Set([...document.querySelectorAll('.leaderboard tbody tr[data-athlete-name]')].map(row => row.dataset.athleteName));
                return (await window.getSharedAthletes()).find(athlete => !names.has(athlete.Name)).Name;
            }
            """);
        await page.Locator("#athleteSearch").FillAsync(outsideTopTen);
        await Assertions.Expect(page.Locator(".leaderboard tbody tr[data-athlete-name]:visible").First).ToHaveAttributeAsync("data-athlete-name", outsideTopTen);
        await page.Locator("#athleteSearch").FillAsync("");
        await Assertions.Expect(page.Locator(".leaderboard tbody tr[data-athlete-name]:visible")).ToHaveCountAsync(7);
    }

    [Theory]
    [InlineData(390, "improvement")]
    [InlineData(1440, "bortz-improvement")]
    public async Task Homepage_KeepsFilteredPreviewRowsAndKeyboardFocusDuringHydration(int width, string view)
    {
        await using var context = await NewContextAsync(width);
        var page = await context.NewPageAsync();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync("**/api/data/athletes", async route =>
        {
            await release.Task;
            await route.ContinueAsync();
        });

        try
        {
            await page.GotoAsync($"/?view={view}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var preview = page.Locator(".leaderboard tbody[data-server-rendered] tr[data-athlete-name]:visible");
            await Assertions.Expect(preview.First).ToBeVisibleAsync();
            await preview.EvaluateAllAsync<object?>("""
                rows => {
                    window.paintedRows = rows.map(row => ({ row, portrait: row.querySelector('img.portrait') }));
                    window.focusedAthlete = rows.at(-1).querySelector('.athlete-name');
                    window.focusedAthlete.focus({ preventScroll: true });
                }
                """);
        }
        finally
        {
            release.TrySetResult();
        }

        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        Assert.True(await page.EvaluateAsync<bool>(
            "() => window.paintedRows.every(({row, portrait}) => row.isConnected && (!portrait || portrait === row.querySelector('img.portrait')))"));
        Assert.True(await page.EvaluateAsync<bool>("() => document.activeElement === window.focusedAthlete"));
    }

    [Theory]
    [InlineData(320, "improvement", "Improvement")]
    [InlineData(1440, "bortz-improvement", "Bortz improvement")]
    public async Task Homepage_LabelsNewlyDisplayedRowsWithTheSelectedMetric(int width, string view, string metric)
    {
        await using var context = await NewContextAsync(width);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await ExpectHomepageLoadedAsync(page);
        await page.Locator(".sidebar-toggle").ClickAsync();
        await page.Locator($"label[data-aging-clock-view='{view}']").ClickAsync();

        await Assertions.Expect(page.Locator("#leaderboardMetricHeader")).ToHaveTextAsync(metric);
        var scores = page.Locator(".leaderboard tbody tr[data-athlete-name]:visible .age-reduction-td");
        await Assertions.Expect(scores.First).ToBeVisibleAsync();
        Assert.All(await scores.EvaluateAllAsync<string[]>("cells => cells.map(cell => cell.dataset.label)"),
            label => Assert.Equal(metric, label));
    }

    [Fact]
    public async Task Homepage_FetchesItsDataWhileModulesAreStillLoading()
    {
        await using var context = await NewContextAsync(1440);
        var page = await context.NewPageAsync();
        var releaseModule = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var athletesRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var eventsRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var eventRequests = 0;
        await page.RouteAsync("**/api/events", route => Interlocked.Increment(ref eventRequests) == 1
            ? route.FulfillAsync(new() { Status = 404, Body = "Unavailable" })
            : route.ContinueAsync());
        var errors = new List<string>();
        page.PageError += (_, error) => errors.Add(error);
        page.Request += (_, request) =>
        {
            var path = new Uri(request.Url).AbsolutePath;
            if (path == "/api/data/athletes") athletesRequested.TrySetResult();
            if (path == "/api/events") eventsRequested.TrySetResult();
        };
        await page.RouteAsync("**/js/misc.js*", async route =>
        {
            await releaseModule.Task;
            await route.ContinueAsync();
        });

        try
        {
            await page.GotoAsync("/", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Task.WhenAll(athletesRequested.Task, eventsRequested.Task).WaitAsync(TimeSpan.FromSeconds(3));
            // The failed prefetch finishes while the first readers are still waiting for the module.
            await page.EvaluateAsync("() => Promise.allSettled([window.__sharedEventsRequest])");
        }
        finally
        {
            releaseModule.TrySetResult();
        }

        var retry = page.Locator(".events-retry-button");
        await Assertions.Expect(retry).ToBeVisibleAsync();
        Assert.Equal(1, eventRequests);
        await retry.PressAsync("Enter");
        await ExpectHomepageLoadedAsync(page);
        Assert.Equal(2, eventRequests);
        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("/api/data/athletes", 1440)]
    [InlineData("/api/data/athletes", 320)]
    [InlineData("/api/events", 390)]
    public async Task StalledResponseBody_IsAbortedAndRetried_ThenOffersWorkingRecovery(string target, int width)
    {
        await using var context = await NewContextAsync(width, touch: width == 320);
        await context.AddInitScriptAsync(
            """
            (() => {
                const fetchNormally = window.fetch.bind(window);
                window.publicDataAttempts = {};
                window.publicDataAborts = 0;
                window.holdPublicData = true;
                window.fetch = (input, options) => {
                    const path = new URL(input, location.href).pathname;
                    if (path.startsWith('/api/')) {
                        window.publicDataAttempts[path] = (window.publicDataAttempts[path] || 0) + 1;
                    }
                    if (path === '/api/bitcoin/total-received') return Promise.resolve(Response.json({ totalReceivedSatoshis: 100000000 }));
                    if (path === '/api/bitcoin/btcusd') return Promise.resolve(Response.json({ btcToUsdRate: 50000 }));
                    if (path === TARGET && window.holdPublicData) {
                        // Headers arrive, but the JSON body never finishes. A timeout
                        // around fetch() alone cannot recover from this failure.
                        return Promise.resolve(new Response(new ReadableStream({
                            start(controller) {
                                options?.signal?.addEventListener('abort', () => {
                                    window.publicDataAborts++;
                                    controller.error(new DOMException('Aborted', 'AbortError'));
                                }, { once: true });
                            }
                        }), { headers: { 'Content-Type': 'application/json' } }));
                    }
                    return fetchNormally(input, options);
                };
            })();
            """.Replace("TARGET", System.Text.Json.JsonSerializer.Serialize(target)));
        var page = await context.NewPageAsync();
        var pausedTime = DateTime.UtcNow;
        await page.Clock.InstallAsync(new() { TimeDate = pausedTime.AddHours(-1) });
        // Module loading must not consume the request timeout before the test advances time.
        await page.Clock.PauseAtAsync(pausedTime);
        await page.GotoAsync("/", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.EvaluateAsync("() => window.modulesReady");
        await page.WaitForFunctionAsync("path => window.publicDataAttempts[path] === 1", target);
        // Only the held response should cross the synthetic deadline. Let the other
        // shared request finish consuming its real response body before advancing time.
        await page.EvaluateAsync("path => path === '/api/events' ? window.getSharedAthletes() : window.getSharedEvents()", target);
        await page.Clock.FastForwardAsync(10_001);
        await page.WaitForFunctionAsync("path => window.publicDataAttempts[path] === 2", target,
            new() { Timeout = 3000 });
        await page.Clock.FastForwardAsync(10_001);
        await page.WaitForFunctionAsync("() => window.publicDataAborts === 2");
        // Font/size observers can request a fit as the final timeout settles.
        // Fitting must not consume recovery by starting another data request.
        await page.EvaluateAsync("fitHomepageHighlights()");
        await Assertions.Expect(page.Locator("#eventsStatus")).ToHaveTextAsync("Events could not load.");
        Assert.Equal(2, await page.EvaluateAsync<int>("path => window.publicDataAttempts[path]", target));
        Assert.Equal(2, await page.EvaluateAsync<int>("window.publicDataAborts"));
        Assert.Equal(0, await page.Locator("#eventsTable .events-skeleton-row").CountAsync());
        if (target == "/api/data/athletes")
        {
            await Assertions.Expect(page.Locator(".leaderboard-retry-button")).ToBeVisibleAsync();
            Assert.Equal(0, await page.Locator(".podium-skeleton-item").CountAsync());
            // The timeout sequence is complete. Let the score tooltip run its timer.
            await page.Clock.ResumeAsync();
            // Prize amounts and the ranked ages are independent of the directory.
            var score = page.Locator(".podium-item.first button.podium-score");
            await score.ClickAsync();
            await Assertions.Expect(page.Locator("#lwc-tip:visible")).ToContainTextAsync("Age at blood test");
            Assert.Matches(@"Tested\s+\d{4}-\d{2}-\d{2}", await page.Locator("#lwc-tip").InnerTextAsync());
            await page.Keyboard.PressAsync("Escape");
            await Assertions.Expect(page.Locator(".podium-item.first .prize-money")).ToHaveTextAsync("$27,000.00");
        }
        await CaptureAsync(page, $"failure-{width}");

        await page.EvaluateAsync("window.holdPublicData = false");
        // Either Retry restores both sections after a shared failure.
        if (target == "/api/data/athletes" && width > 768)
            await page.Locator(".leaderboard-retry-button").ClickAsync();
        else
            await page.Locator("#events-root").GetByRole(AriaRole.Button, new() { Name = "Retry", Exact = true }).ClickAsync();
        await ExpectHomepageLoadedAsync(page);
        await Assertions.Expect(page.Locator(".archive-face[data-champion] img").First).ToBeAttachedAsync();
        Assert.Equal(3, await page.EvaluateAsync<int>("path => window.publicDataAttempts[path]", target));
        Assert.Equal(1, await page.EvaluateAsync<int>("window.publicDataAttempts['/api/bitcoin/btcusd']"));
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
        await CaptureAsync(page, $"recovered-{width}");
    }

    [Fact]
    public async Task ProgressingDirectoryDownload_KeepsTheOriginalRequestAndCompletesTheSearch()
    {
        await using var context = await NewContextAsync(390);
        await context.AddInitScriptAsync("""
            const fetchNormally = window.fetch.bind(window);
            window.directoryRequests = 0;
            window.fetch = async (input, options) => {
                if (new URL(input, location.href).pathname !== '/api/data/athletes') return fetchNormally(input, options);
                window.directoryRequests++;
                const response = await fetchNormally(input, options);
                const bytes = new Uint8Array(await response.arrayBuffer());
                const first = Math.ceil(bytes.length / 3);
                const parts = [bytes.subarray(0, first), bytes.subarray(first, first * 2), bytes.subarray(first * 2)];
                return new Response(new ReadableStream({
                    start(controller) {
                        window.deliverDirectoryChunk = () => {
                            controller.enqueue(parts.shift());
                            if (!parts.length) controller.close();
                        };
                    }
                }));
            };
            """);
        var page = await context.NewPageAsync();
        await page.Clock.InstallAsync();
        await page.GotoAsync("/flag/sweden", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync("() => typeof window.deliverDirectoryChunk === 'function'");
        await page.Locator("#athleteSearch").FillAsync("markus");
        for (var part = 0; part < 3; part++)
        {
            await page.Clock.FastForwardAsync(6000);
            await page.EvaluateAsync("window.deliverDirectoryChunk()");
        }
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        var matches = page.Locator(".leaderboard tbody .athlete-name:visible");
        await Assertions.Expect(matches).ToHaveCountAsync(1);
        await Assertions.Expect(matches).ToContainTextAsync("Markus Mattiasson");
        Assert.Equal(1, await page.EvaluateAsync<int>("window.directoryRequests"));
    }

    [Theory]
    [InlineData("/api/bitcoin/total-received", 1440, 100)]
    [InlineData("/api/bitcoin/total-received", 390, 200)]
    [InlineData("/api/bitcoin/btcusd", 1440, 100)]
    public async Task Podium_ShowsAthletesBeforePrizeData_ThenUpdatesAmountsWithoutReplacingCards(string slowPath, int width, int textPercent)
    {
        await using var context = await NewContextAsync(width);
        var releasePrize = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var prizeRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var totalRequests = 0;
        await context.RouteAsync("**/api/bitcoin/*", async route =>
        {
            var path = new Uri(route.Request.Url).AbsolutePath;
            if (path == "/api/bitcoin/total-received") Interlocked.Increment(ref totalRequests);
            if (path == slowPath)
            {
                prizeRequested.TrySetResult();
                await releasePrize.Task;
            }
            if (path is not ("/api/bitcoin/total-received" or "/api/bitcoin/btcusd"))
            {
                await route.ContinueAsync();
                return;
            }
            await route.FulfillAsync(new()
            {
                ContentType = "application/json",
                Body = path.EndsWith("total-received", StringComparison.Ordinal)
                    ? """{"totalReceivedSatoshis":100000000}"""
                    : """{"btcToUsdRate":50000}"""
            });
        });
        var page = await context.NewPageAsync();
        var firstPrize = page.Locator(".podium-item.first .podium-item-lower");
        float pendingHeight;
        try
        {
            await page.GotoAsync("/", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await prizeRequested.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await ExpectHomepageLoadedAsync(page);
            if (slowPath == "/api/bitcoin/btcusd")
                await Assertions.Expect(page.Locator(".podium-item.first .btc-amount")).ToHaveTextAsync("(0.54000000 BTC)");
            if (textPercent != 100) await page.SetRootFontSizeAsync(textPercent);
            await page.Locator(".podium-item.first .athlete-name").FocusAsync();
            await page.EvaluateAsync("window.originalPodiumCard = document.querySelector('.podium-item.first')");
            pendingHeight = (await firstPrize.BoundingBoxAsync())!.Height;
        }
        finally
        {
            releasePrize.TrySetResult();
        }

        await Assertions.Expect(page.Locator(".podium-item.first .prize-money")).ToHaveTextAsync("$27,000.00");
        await Assertions.Expect(page.Locator(".podium-item.first .btc-amount")).ToHaveTextAsync("(0.54000000 BTC)");
        await Assertions.Expect(page.Locator(".podium-item.second .prize-money")).ToHaveTextAsync("$11,250.00");
        await Assertions.Expect(page.Locator(".podium-item.third .prize-money")).ToHaveTextAsync("$6,750.00");
        await Assertions.Expect(firstPrize).ToHaveAccessibleDescriptionAsync("$27,000.00 (0.54000000 BTC)");
        Assert.InRange(Math.Abs((await firstPrize.BoundingBoxAsync())!.Height - pendingHeight), 0, 1);
        await Assertions.Expect(page.Locator(".podium-item.first .athlete-name")).ToBeFocusedAsync();
        Assert.True(await page.EvaluateAsync<bool>("window.originalPodiumCard === document.querySelector('.podium-item.first')"));
        Assert.Equal(1, totalRequests);
    }

    [Theory]
    [InlineData(1440)]
    [InlineData(390)]
    public async Task Podium_LoadingPlaceholdersReserveVisiblePrizeSteps(int width)
    {
        await using var context = await NewContextAsync(width);
        await context.AddInitScriptAsync(
            """
            document.addEventListener('DOMContentLoaded', () => {
                // Exercise the client-rendered loading state, even when SSR is available.
                const podium = document.querySelector('.podium');
                podium.replaceChildren();
                delete podium.dataset.serverRendered;
            });
            """);
        var releaseAthletes = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/data/athletes", async route =>
        {
            await releaseAthletes.Task;
            await route.ContinueAsync();
        });
        var page = await context.NewPageAsync();
        double[] stepHeights = [];
        try
        {
            await page.GotoAsync("/", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.Locator(".podium-skeleton-item")).ToHaveCountAsync(3);
            await Assertions.Expect(page.Locator(".podium-skeleton-item .podium-item-lower")).ToHaveCountAsync(3);
            foreach (var step in await page.Locator(".podium-skeleton-item .podium-item-lower").AllAsync())
            {
                await Assertions.Expect(step).ToBeVisibleAsync();
                var bounds = await step.BoundingBoxAsync();
                Assert.NotNull(bounds);
                Assert.True(bounds.Height >= 40, "Loading prize steps must reserve visible space.");
            }
            stepHeights = await page.EvaluateAsync<double[]>(
                """
                () => ['first', 'second', 'third'].map(rank =>
                    document.querySelector(`.podium-skeleton-item.${rank} .podium-item-lower`)
                        .getBoundingClientRect().height)
                """);
            var geometry = await page.EvaluateAsync<double[]>(
                """
                () => ['first', 'second', 'third'].map(rank =>
                    document.querySelector(`.podium-skeleton-item.${rank} .podium-item-lower`)
                        .getBoundingClientRect().top)
                """);
            if (width > 768)
            {
                Assert.True(geometry[0] < geometry[1] && geometry[1] < geometry[2]);
            }
            else
            {
                Assert.True(geometry[0] < geometry[1] && geometry[0] < geometry[2]);
            }
        }
        finally
        {
            releaseAthletes.TrySetResult();
        }
        await ExpectHomepageLoadedAsync(page);
        Assert.Equal(0, await page.Locator(".podium-skeleton-item").CountAsync());
        var ranks = new[] { "first", "second", "third" };
        for (var index = 0; index < ranks.Length; index++)
        {
            var card = page.Locator($".podium-item.{ranks[index]}");
            var medal = card.Locator(".podium-rank");
            Assert.Equal(index == 0 ? "" : (index + 1).ToString(), await medal.TextContentAsync());
            if (index == 0)
                Assert.NotEqual("none", await medal.EvaluateAsync<string>("el => getComputedStyle(el, '::before').maskImage"));
            var bounds = await card.Locator(".podium-item-lower").BoundingBoxAsync();
            Assert.NotNull(bounds);
            Assert.InRange(Math.Abs(bounds.Height - stepHeights[index]), 0, 1);
        }
    }

    [Theory]
    [InlineData("/api/data/athletes")]
    [InlineData("/api/events")]
    public async Task TransientDataFailure_RecoversAutomaticallyWithoutDuplicateConsumerRequests(string target)
    {
        await using var context = await NewContextAsync(390);
        var attempts = 0;
        await context.RouteAsync($"**{target}", async route =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
                await route.FulfillAsync(new() { Status = 503, Body = "Temporarily unavailable" });
            else
                await route.ContinueAsync();
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await ExpectHomepageLoadedAsync(page);
        Assert.Equal(2, attempts);
    }

    [Theory]
    [InlineData(1440)]
    [InlineData(390)]
    public async Task UnavailableExchangeRate_KeepsBitcoinPrizesAndDonationLinks(int width)
    {
        await using var context = await NewContextAsync(width, touch: width == 390);
        await context.RouteAsync("**/api/bitcoin/total-received", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = """{"totalReceivedSatoshis":100000000}"""
        }));
        var attempts = 0;
        await context.RouteAsync("**/api/bitcoin/btcusd", async route =>
        {
            Interlocked.Increment(ref attempts);
            await route.FulfillAsync(new() { Status = 503, Body = "Temporarily unavailable" });
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await ExpectHomepageLoadedAsync(page);
        await Assertions.Expect(page.Locator(".podium-item-lower[aria-busy='false'][href='#contribute']")).ToHaveCountAsync(3);
        await Assertions.Expect(page.Locator(".podium-item.first .btc-amount")).ToHaveTextAsync("(0.54000000 BTC)");
        await Assertions.Expect(page.Locator(".podium-item.second .btc-amount")).ToHaveTextAsync("(0.22500000 BTC)");
        await Assertions.Expect(page.Locator(".podium-item.third .btc-amount")).ToHaveTextAsync("(0.13500000 BTC)");
        await Assertions.Expect(page.Locator(".podium-item .prize-money")).ToHaveTextAsync(new[] { "—", "—", "—" });
        await Assertions.Expect(page.Locator(".podium-item.first .podium-item-lower")).ToHaveAccessibleDescriptionAsync("(0.54000000 BTC)");
        Assert.Equal(2, attempts);
    }

    private async Task<IBrowserContext> NewContextAsync(int width, bool touch = false)
    {
        var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            Locale = "en-US",
            HasTouch = touch,
            IsMobile = touch,
            ViewportSize = new() { Width = width, Height = 1000 },
            ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        return context;
    }

    private static async Task ExpectHomepageLoadedAsync(IPage page)
    {
        // pageReady waits for DOMContentLoaded before starting the standings.
        await page.WaitForLoadStateAsync(LoadState.DOMContentLoaded);
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await Assertions.Expect(page.Locator("#eventsStatus")).ToHaveTextAsync("Events loaded.");
        await Assertions.Expect(page.Locator(".podium-item:not(.podium-skeleton-item)")).ToHaveCountAsync(3);
        Assert.True(await page.Locator("#eventsTable tr.main-row").CountAsync() > 0);
    }

    private static async Task CaptureAsync(IPage page, string name)
    {
        var directory = Environment.GetEnvironmentVariable("LWC_LOADING_CAPTURE_DIR");
        if (string.IsNullOrEmpty(directory)) return;
        Directory.CreateDirectory(directory);
        await page.Locator("#events-root-index").ScreenshotAsync(new() { Path = Path.Combine(directory, $"{name}.png") });
    }
}
