using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadD)]
public sealed partial class StickyPlayScrollBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture) : BrowserIntegrationTest(browserFixture, appFixture)
{
    private const string Snapshot = """
        () => {
            const usable = element => {
                if (!element) return false;
                const r = element.getBoundingClientRect(), s = getComputedStyle(element);
                let opacity = 1;
                for (let p = element; p; p = p.parentElement) opacity *= Number(getComputedStyle(p).opacity);
                return !element.inert && s.display !== 'none' && s.visibility === 'visible' && opacity >= .98
                    && s.pointerEvents !== 'none' && r.width >= 44 && r.height >= 44
                    && r.left >= 0 && r.right <= innerWidth && r.top >= 0 && r.bottom <= innerHeight
                    && [[.5,.5],[.15,.25],[.85,.25],[.15,.75],[.85,.75]].every(([x,y]) =>
                        element.contains(document.elementFromPoint(r.left + r.width*x, r.top + r.height*y)));
            };
            const bar = document.querySelector('#site-sticky-header'), b = bar.getBoundingClientRect(), s = getComputedStyle(bar);
            const painted = s.display !== 'none' && Number(s.opacity) >= .98 && b.height > 0
                && bar.contains(document.elementFromPoint(b.left + b.width/2, b.top + b.height/2));
            const play = document.querySelector('.scrolled-button'), f = play.getBoundingClientRect();
            const menu = bar.querySelector('.site-menu-toggle'), m = menu.getBoundingClientRect();
            const progress = document.querySelector('.documentation-progress'), ps = progress && getComputedStyle(progress);
            const progressAligned = !progress || ps.display === 'none' || Number(ps.opacity) < .01
                || Math.abs(progress.getBoundingClientRect().top - (painted ? b.bottom : 0)) <= 1;
            return {
                Y: scrollY,
                PastBanner: scrollY > document.querySelector('header[role=banner]').offsetHeight + 1,
                AnyPlay: [...document.querySelectorAll('.join-game')].some(usable),
                StickyPlay: usable(play),
                InsideBar: bar.contains(play) && f.top >= b.top && f.bottom <= b.bottom
                    && f.left >= b.left && f.right <= m.left - 4 && m.right <= b.right,
                BarPainted: painted,
                ProgressAligned: progressAligned
            };
        }
        """;

    [Theory]
    [InlineData("/", 1440, false, false)]
    [InlineData("/", 1440, true, true)]
    [InlineData("/", 390, false, true)]
    [InlineData("/", 390, true, false)]
    [InlineData("/ruleset", 1440, false, true)]
    [InlineData("/ruleset", 1440, true, false)]
    [InlineData("/ruleset", 390, false, false)]
    [InlineData("/ruleset", 390, true, true)]
    public async Task IncrementalWheelScroll_KeepsPlayOperableAndNavigationStableInEveryFrame(
        string route, int width, bool dark, bool reduced)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            ViewportSize = new() { Width = width, Height = 844 },
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light,
            ReducedMotion = reduced ? ReducedMotion.Reduce : ReducedMotion.NoPreference
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        // Native transition snapshots own hit testing until the incoming
        // transition ends, even after the restored document has parsed.
        await context.AddInitScriptAsync("""
            (() => {
                const supportsReveal = 'onpagereveal' in window;
                let navigation = 0;
                window.__stickyPageShown = false;
                window.__stickyTransitionSettled = !supportsReveal;
                window.addEventListener('pagehide', () => {
                    navigation++;
                    window.__stickyPageShown = false;
                    window.__stickyTransitionSettled = !supportsReveal;
                });
                window.addEventListener('pageshow', () => window.__stickyPageShown = true);
                window.addEventListener('pagereveal', event => {
                    const current = ++navigation;
                    window.__stickyTransitionSettled = !event.viewTransition;
                    const settled = () => {
                        if (current === navigation) window.__stickyTransitionSettled = true;
                    };
                    event.viewTransition?.finished.then(settled, settled);
                });
            })();
            """);
        var page = await context.NewPageAsync();
        await page.GotoAsync(route, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.EvaluateAsync("() => document.fonts.ready");
        await page.Locator("#site-sticky-header .site-menu-toggle").WaitForAsync(new() { State = WaitForSelectorState.Attached });
        await page.Mouse.MoveAsync(width / 2, 500);
        await page.EvaluateAsync($$"""
            () => {
                const read = {{Snapshot}};
                window.playScrollFrames = [];
                window.recordPlayScroll = true;
                const tick = () => {
                    if (!window.recordPlayScroll) return;
                    // Sample after all animation-frame handlers for this paint.
                    setTimeout(() => { if (window.recordPlayScroll) window.playScrollFrames.push(read()); }, 0);
                    requestAnimationFrame(tick);
                };
                requestAnimationFrame(tick);
            }
            """);
        // Ordinary input crosses the threshold and continues down. No large
        // programmatic jump, focus reveal, or scroll-direction exception.
        for (var i = 0; i < 24; i++)
        {
            var before = await page.EvaluateAsync<double>("scrollY");
            await page.Mouse.WheelAsync(0, 30);
            await page.WaitForFunctionAsync("y => scrollY > y", before);
        }
        await page.EvaluateAsync("async () => { await new Promise(requestAnimationFrame); await new Promise(requestAnimationFrame); window.recordPlayScroll = false; }");
        var frames = await page.EvaluateAsync<ScrollState[]>("() => window.playScrollFrames");
        Assert.True(frames.Length >= 20, $"Only {frames.Length} scroll frames were sampled.");
        Assert.All(frames, frame => Assert.True(frame.AnyPlay, $"PLAY was not painted and hit-testable at y={frame.Y}."));
        var scrolled = frames.Where(frame => frame.PastBanner && frame.Y > 200).ToArray();
        Assert.NotEmpty(scrolled);
        Assert.All(scrolled, AssertScrolledState);
        Assert.All(frames, frame => Assert.True(frame.ProgressAligned, $"Reading progress floated over content at y={frame.Y}."));

        foreach (var delta in new[] { -120, 180, -60, 240, -360, 300 })
        {
            var before = await page.EvaluateAsync<double>("scrollY");
            await page.Mouse.WheelAsync(0, delta);
            await page.WaitForFunctionAsync("y => scrollY !== y", before);
            await AssertControlsAsync(page);
        }

        await page.Locator(".site-sticky-menu-toggle").ClickAsync();
        await Assertions.Expect(page.Locator("#site-menu")).ToBeVisibleAsync();
        Assert.False((await page.EvaluateAsync<ScrollState>(Snapshot)).StickyPlay, "The modal must own hit testing while open.");
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator(".site-sticky-menu-toggle")).ToBeFocusedAsync();
        await AssertControlsAsync(page);
        await page.Locator(".scrolled-button").FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await page.WaitForDomContentLoadedUrlAsync("**/play");
        await page.GoBackAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        // History restoration can replace the document after GoBack returns.
        // Wait across that navigation before reading the returned controls.
        await using var restored = await page.WaitForFunctionAsync($$"""
            route => {
                // Playwright polls truthiness synchronously: an async predicate's
                // Promise succeeds even when it will resolve to false.
                if (location.pathname !== route || document.readyState === 'loading'
                    || !window.__stickyPageShown || !window.__stickyTransitionSettled
                    || document.fonts.status !== 'loaded'
                    || [...document.querySelectorAll('link[rel=stylesheet]')].some(link => !link.sheet)
                    || !document.querySelector('.scrolled-button')
                    || !document.querySelector('#site-sticky-header .site-menu-toggle')
                    || document.documentElement.hasAttribute('data-initial-view')) return false;
                // Read in the same document/turn as readiness. A later protocol
                // command can race the document replacement during restoration.
                const read = {{Snapshot}};
                return read();
            }
            """, route);
        // The leaderboard and play flow deliberately use manual restoration.
        // Both a restored scroll position and a return to the banner need PLAY.
        var returned = await restored.JsonValueAsync<ScrollState>();
        Assert.True(returned.AnyPlay, "Back navigation lost the Play action.");
        if (returned.PastBanner) AssertScrolledState(returned);
        await page.GoForwardAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        // The homepage saves FAQ and Highlights state during pageswap.
        // That same-document navigation can finish before Forward reaches PLAY.
        await page.WaitForDomContentLoadedUrlAsync("**/play");
        Assert.EndsWith("/play", new Uri(page.Url).AbsolutePath);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/ruleset")]
    public async Task TouchScrolling_ResizeAndEnlargedText_PreserveTheHeaderAction(string route)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            ViewportSize = new() { Width = 390, Height = 844 }, HasTouch = true,
            IsMobile = true, ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync(route, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.EvaluateAsync("() => document.fonts.ready");
        var session = await context.NewCDPSessionAsync(page);
        for (var gesture = 0; gesture < 2; gesture++)
        {
            await session.SendAsync("Input.dispatchTouchEvent", new() { ["type"] = "touchStart", ["touchPoints"] = new[] { new { x = 195, y = 660, id = 1 } } });
            for (var step = 1; step <= 8; step++)
            {
                await session.SendAsync("Input.dispatchTouchEvent", new() { ["type"] = "touchMove", ["touchPoints"] = new[] { new { x = 195, y = 660 - step * 40, id = 1 } } });
                await page.WaitForTimeoutAsync(20);
            }
            // End with the finger at rest, so the later tap activates PLAY
            // instead of stopping a still-active native fling.
            await page.WaitForTimeoutAsync(150);
            await session.SendAsync("Input.dispatchTouchEvent", new() { ["type"] = "touchEnd", ["touchPoints"] = Array.Empty<object>() });
        }
        await session.DetachAsync();
        await page.WaitForFunctionAsync("() => scrollY > 400");
        await AssertControlsAsync(page);
        await page.SetViewportSizeAsync(844, 390);
        await page.EvaluateAsync("() => { document.documentElement.style.fontSize = '200%'; }");
        await AssertControlsAsync(page);
        await page.SetViewportSizeAsync(320, 640);
        await AssertControlsAsync(page);
        await page.Locator(".scrolled-button").TapAsync();
        await page.WaitForDomContentLoadedUrlAsync("**/play");
    }

    [Theory]
    [InlineData(390, 844)]
    [InlineData(844, 390)]
    public async Task SafeAreas_KeepNavigationAndPlayOutsideScreenObstructions(int width, int height)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), ViewportSize = new() { Width = width, Height = height },
            ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/ruleset", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var session = await context.NewCDPSessionAsync(page);
        await session.SendAsync("Emulation.setSafeAreaInsetsOverride", new()
        {
            ["insets"] = new { top = 44, right = 44, bottom = 34, left = 44 }
        });
        await page.Mouse.WheelAsync(0, 600);
        await page.WaitForFunctionAsync("() => scrollY > 400");
        await page.EvaluateAsync("async () => { await document.fonts.ready; await new Promise(requestAnimationFrame); await new Promise(requestAnimationFrame); }");
        var state = await page.EvaluateAsync<ScrollState>(Snapshot);
        AssertScrolledState(state);
        var rightGap = await page.Locator(".site-sticky-menu-toggle").EvaluateAsync<double>("e => innerWidth - e.getBoundingClientRect().right");
        Assert.InRange(rightGap, 43, 45);
        var tops = await page.Locator(".site-sticky-header-link, .scrolled-button, .site-sticky-menu-toggle")
            .EvaluateAllAsync<double[]>("elements => elements.map(e => e.getBoundingClientRect().top)");
        Assert.All(tops, top => Assert.True(top >= 44, $"Navigation overlaps the screen inset at {top}px."));
        await session.DetachAsync();
    }

    internal static async Task AssertControlsAsync(IPage page)
    {
        await page.EvaluateAsync("async () => { await new Promise(requestAnimationFrame); await new Promise(requestAnimationFrame); }");
        AssertScrolledState(await page.EvaluateAsync<ScrollState>(Snapshot));
    }

    [Theory]
    [InlineData("/", 1440)]
    [InlineData("/ruleset", 1440)]
    [InlineData("/history", 820)]
    [InlineData("/leaderboard", 390)]
    public async Task Banner_CondensesIntoTheSameBarItHandsOverTo(string route, int width)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            ViewportSize = new() { Width = width, Height = 844 },
            ReducedMotion = ReducedMotion.NoPreference
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync(route, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.EvaluateAsync("() => document.fonts.ready");
        await page.WaitForFunctionAsync("() => document.documentElement.hasAttribute('data-header-condense')");
        var range = await page.EvaluateAsync<double>("() => parseFloat(document.documentElement.style.getPropertyValue('--condense-range'))");
        Assert.InRange(range, 8, 200);

        var fullPlayWidth = await page.Locator("header[role=banner] .join-game").EvaluateAsync<double>("e => e.getBoundingClientRect().width");
        // At the hand-over the banner has become the bar: every control stands where the bar's does.
        await page.EvaluateAsync("y => scrollTo({ top: y, behavior: 'instant' })", range);
        await page.WaitForFunctionAsync("() => !document.querySelector('#site-sticky-header').inert");
        var offsets = await page.EvaluateAsync<double[]>("""
            async () => {
                await new Promise(requestAnimationFrame);
                await new Promise(requestAnimationFrame);
                const banner = document.querySelector('header[role=banner]');
                const bar = document.getElementById('site-sticky-header');
                const pairs = [
                    [banner.querySelector('.header-link > .main-logo-image'), bar.querySelector('.site-sticky-header-logo')],
                    [banner.querySelector('.join-game:not(.scrolled-button)'), bar.querySelector('.scrolled-button')],
                    [banner.querySelector('.site-menu-toggle'), bar.querySelector('.site-menu-toggle')]
                ];
                const out = pairs.flatMap(([a, b]) => {
                    const r = a.getBoundingClientRect(), s = b.getBoundingClientRect();
                    return [r.left - s.left, r.top - s.top, r.width - s.width, r.height - s.height];
                });
                return out;
            }
            """);
        Assert.All(offsets, offset => Assert.InRange(offset, -2, 2));

        // A wheel gesture can skip the final fraction of the animation. Check the
        // outgoing button at its smallest scale, even after the bar takes over.
        var condensedHeight = await page.Locator("header[role=banner] .join-game")
            .EvaluateAsync<double>("el => el.getBoundingClientRect().height");
        Assert.True(condensedHeight >= 44, $"Banner PLAY shrank to {condensedHeight}px at handoff.");

        // Back at the top the banner is whole again.
        await page.EvaluateAsync("() => scrollTo({ top: 0, behavior: 'instant' })");
        await page.WaitForFunctionAsync(
            "width => document.querySelector('#site-sticky-header').inert && Math.abs(document.querySelector('header[role=banner] .join-game').getBoundingClientRect().width - width) < 0.25",
            fullPlayWidth);
        await Assertions.Expect(page.Locator("header[role=banner] .join-game:not(.scrolled-button)")).ToContainTextAsync("PLAY");
    }

    [Theory]
    [InlineData(1440, 900)]
    [InlineData(390, 844)]
    public async Task FastScroll_ReversesThroughIntermediateFramesWithPlayAndMenuUsable(int width, int height)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), ViewportSize = new() { Width = width, Height = height },
            ReducedMotion = ReducedMotion.NoPreference
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await page.EvaluateAsync("() => document.fonts.ready");
        await page.WaitForFunctionAsync("() => document.querySelector('header .site-menu-toggle') && document.querySelector('#site-sticky-header').style.getPropertyValue('--site-sticky-threshold')");
        var evidence = await page.EvaluateAsync<string[]>("""
            async () => {
                const banner = document.querySelector('header[role=banner]'), bar = document.querySelector('#site-sticky-header');
                const play = header => header.querySelector('.join-game');
                const full = play(banner).getBoundingClientRect().width, compact = play(bar).getBoundingClientRect().width;
                const labelWidth = header => play(header).querySelector('strong').getBoundingClientRect().width;
                const widestLabel = Math.max(labelWidth(banner), labelWidth(bar));
                const issues = new Set();
                const frame = () => new Promise(requestAnimationFrame);
                const jump = top => scrollTo({ top, behavior: 'instant' });
                const between = value => value > compact + 1 && value < full - 1;
                function sample() {
                    const header = bar.inert ? banner : bar, button = play(header);
                    for (const control of [button, header.querySelector('.site-menu-toggle')]) {
                        const r = control.getBoundingClientRect();
                        if (r.width < 43.9 || r.height < 43.9 || !control.contains(document.elementFromPoint(r.left + r.width / 2, r.top + r.height / 2)))
                            issues.add('A visible control lost its hit target.');
                    }
                    const rect = button.getBoundingClientRect();
                    if (labelWidth(header) > widestLabel + 1) issues.add('PLAY stretched during the handoff.');
                    if (innerWidth < 600) {
                        if (rect.top >= bar.offsetHeight && rect.width < full - 1)
                            issues.add('The phone invitation narrowed while it still had its own row.');
                        const glyphs = document.createRange();
                        glyphs.selectNodeContents(header.querySelector('.bannertext, .site-sticky-header-title'));
                        const word = glyphs.getBoundingClientRect();
                        if (word.right > rect.left + 1 && word.bottom > rect.top + 1 && word.top < rect.bottom - 1)
                            issues.add('The phone wordmark overlapped PLAY.');
                    }
                    return rect.width;
                }
                async function follow(y, atEnd, expectIntermediate) {
                    let previous = sample();
                    jump(y);
                    const widths = new Set(), deadline = performance.now() + 4000;
                    do {
                        await frame();
                        const w = sample();
                        if (Math.abs(w - previous) > (full - compact) * .6) issues.add('The button jumped across most of its travel in one frame.');
                        if (between(w)) widths.add(Math.round(w));
                        previous = w;
                        if (atEnd(w)) {
                            if (expectIntermediate && widths.size < 2) issues.add('No intermediate widths on the way to ' + y);
                            return;
                        }
                    } while (performance.now() < deadline);
                    issues.add('The header did not reach the requested position at ' + y);
                }
                await follow(500, w => !bar.inert && Math.abs(w - compact) < 1, true);
                // Turn around again before the full banner returns.
                await follow(0, w => bar.inert && w > compact + (full - compact) * .35, true);
                await follow(500, w => !bar.inert && Math.abs(w - compact) < 1, false);
                let resized = false;
                await follow(0, w => {
                    if (!resized && between(w)) {
                        // A mobile browser bar can resize the viewport during the return.
                        resized = true;
                        window.dispatchEvent(new Event('resize'));
                    }
                    return bar.inert && Math.abs(w - full) < .25;
                }, true);
                return [...issues];
            }
            """);
        Assert.Empty(evidence);
        Assert.False(await page.Locator("#lwc-site-header").EvaluateAsync<bool>("""
            banner => banner.getAnimations({ subtree: true }).some(animation =>
                animation.timeline === document.timeline && animation.playState === 'paused')
            """), "The settled header left an unfinished clock animation on the page.");
    }

    [Fact]
    public async Task FastScroll_KeepsDockedPhoneSearchHittableDuringTheHeaderHandoff()
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            ViewportSize = new() { Width = 390, Height = 844 }, IsMobile = true, HasTouch = true
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard");
        await page.WaitForFunctionAsync("() => document.querySelector('main.has-dock-layout tr[data-athlete-name]') && document.fonts.status === 'loaded'");
        var failure = await page.EvaluateAsync<string?>("""
            async () => {
                const toolbar = document.querySelector('.leaderboard-toolbar');
                const search = document.querySelector('#athleteSearch');
                const controls = document.querySelector('.leaderboard-controls');
                scrollTo({top: controls.getBoundingClientRect().bottom + scrollY + 130, behavior: 'instant'});
                const deadline = performance.now() + 2000;
                do {
                    await new Promise(requestAnimationFrame);
                    if (!toolbar.classList.contains('is-docked') || toolbar.classList.contains('is-away')) continue;
                    const r = search.getBoundingClientRect();
                    for (const y of [r.top + 4, r.top + r.height / 2, r.bottom - 4]) {
                        if (!search.contains(document.elementFromPoint(r.left + 20, y)))
                            return 'The moving header intercepted a tap on the docked search field.';
                    }
                    if (!document.querySelector('#site-sticky-header').inert) return null;
                } while (performance.now() < deadline);
                return 'The toolbar and compact header never docked together.';
            }
            """);
        Assert.Null(failure);
    }

    [Theory]
    [InlineData(390, 530)]
    [InlineData(1240, 520)]
    public async Task LeaderboardToolbar_ReturnsAtItsFinalHitPosition(int width, int height)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), ViewportSize = new() { Width = width, Height = height },
            ReducedMotion = ReducedMotion.NoPreference
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard");
        await page.WaitForFunctionAsync("() => document.querySelector('main.has-dock-layout tr[data-athlete-name]') && document.fonts.status === 'loaded'");
        await page.EvaluateAsync("scrollTo({ top: document.documentElement.scrollHeight, behavior: 'instant' })");
        await page.WaitForFunctionAsync("() => document.querySelector('.leaderboard-toolbar.is-away')");
        await WaitForFiniteAnimationsAsync(page, ".leaderboard-toolbar");

        // Sample the first interactive frame, before a locator click would wait for stability.
        var firstFrame = await page.EvaluateAsync<double[]>("""
            async () => {
                const toolbar = document.querySelector('.leaderboard-toolbar');
                const search = document.getElementById('athleteSearch');
                scrollBy({ top: -600, behavior: 'instant' });
                const deadline = performance.now() + 3000;
                while (toolbar.classList.contains('is-away')) {
                    if (performance.now() > deadline) throw Error('Leaderboard tools did not return');
                    await new Promise(requestAnimationFrame);
                }
                return [search.getBoundingClientRect().top, Number(getComputedStyle(toolbar).opacity)];
            }
            """);
        await WaitForFiniteAnimationsAsync(page, ".leaderboard-toolbar");
        Assert.Equal(1, firstFrame[1]);
        Assert.Equal(firstFrame[0], await page.Locator("#athleteSearch").EvaluateAsync<double>("el => el.getBoundingClientRect().top"));
    }

    [Theory]
    [InlineData(1440, ".join-game", 0, 250, 80)]
    [InlineData(390, ".site-menu-toggle", 0, 250, 80)]
    [InlineData(1440, ".site-menu-toggle", 0, 250, 0)]
    [InlineData(390, ".site-menu-toggle", 250, 0, 0)]
    public async Task HeaderHandoff_KeepsThePressedControlUntilRelease(
        int width, string selector, int startY, int endY, int motionBeforePress)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), ViewportSize = new() { Width = width, Height = 844 },
            ReducedMotion = ReducedMotion.NoPreference
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await page.Clock.InstallAsync();
        await page.GotoAsync("/ruleset");
        await page.EvaluateAsync("() => document.fonts.ready");
        await page.WaitForFunctionAsync("() => document.documentElement.hasAttribute('data-header-condense')");
        await PauseBrowserClockAsync(page);
        await ScrollToAsync(startY);
        await page.Clock.RunForAsync(500);

        // Identical controls in the other header cannot finish the same native click.
        var control = page.Locator((startY == 0 ? "#lwc-site-header " : "#site-sticky-header ") + selector);
        await control.EvaluateAsync("""
            el => el.addEventListener('click', event => {
                event.preventDefault();
                el.dataset.clicked = 'true';
            }, { once: true })
            """);
        if (motionBeforePress > 0)
        {
            await ScrollToAsync(endY);
            await page.Clock.RunForAsync(motionBeforePress);
        }
        var box = (await control.BoundingBoxAsync())!;
        var x = box.X + box.Width / 2;
        var y = box.Y + box.Height / 2;
        await page.Mouse.MoveAsync(x, y);
        Assert.True(await control.EvaluateAsync<bool>("(el, p) => el.contains(document.elementFromPoint(p.x, p.y))", new { x, y }));
        await page.Mouse.DownAsync();
        if (motionBeforePress == 0) await ScrollToAsync(endY);
        await page.Clock.RunForAsync(350);
        await page.Mouse.UpAsync();
        Assert.Equal("true", await control.GetAttributeAsync("data-clicked"));
        await page.Clock.RunForAsync(350);
        await Assertions.Expect(page.Locator("#site-sticky-header")).ToHaveAttributeAsync("aria-hidden", endY == 0 ? "true" : "false");

        Task ScrollToAsync(int top) => page.EvaluateAsync("""
            top => {
                scrollTo({ top, behavior: 'instant' });
                dispatchEvent(new Event('scroll'));
            }
            """, top);
    }

    [Fact]
    public async Task CondensingControls_KeepTheirLayoutAndHandOffKeyboardFocusInBothDirections()
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), ViewportSize = new() { Width = 1440, Height = 900 },
            ReducedMotion = ReducedMotion.NoPreference
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await page.EvaluateAsync("() => document.fonts.ready");
        await page.WaitForFunctionAsync("() => document.documentElement.hasAttribute('data-header-condense')");
        var range = await page.EvaluateAsync<double>("parseFloat(document.documentElement.style.getPropertyValue('--condense-range'))");
        var play = page.Locator("#lwc-site-header .join-game");
        var layoutWidth = await play.EvaluateAsync<int>("el => el.offsetWidth");
        var bannerMenu = page.Locator("#lwc-site-header .site-menu-toggle");
        await bannerMenu.FocusAsync();
        await ScrollAsync(range / 2);
        var midway = await play.EvaluateAsync<double[]>("""
            el => {
                const box = el.getBoundingClientRect();
                const hit = document.elementFromPoint(box.left + box.width / 2, box.top + box.height / 2);
                return [el.offsetWidth, box.width, box.height, Number(el.contains(hit))];
            }
            """);
        Assert.Equal(layoutWidth, midway[0]);
        Assert.InRange(midway[1], 44, layoutWidth - 1);
        Assert.True(midway[2] >= 44 && midway[3] == 1);
        await Assertions.Expect(bannerMenu).ToBeFocusedAsync();

        await ScrollAsync(range + 4);
        await Assertions.Expect(page.Locator("#site-sticky-header .site-menu-toggle")).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator("#lwc-site-header")).ToHaveAttributeAsync("aria-hidden", "true");
        Assert.True(await page.Locator("#lwc-site-header").EvaluateAsync<bool>(
            "el => [...el.querySelectorAll('a[href], button')].every(control => control.tabIndex < 0)"));
        await ScrollAsync(range / 2);
        await Assertions.Expect(bannerMenu).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(page.Locator("#site-menu")).ToBeVisibleAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(bannerMenu).ToBeFocusedAsync();

        async Task ScrollAsync(double y) => await page.EvaluateAsync("""
            async y => {
                scrollTo({ top: y, behavior: 'instant' });
                await new Promise(requestAnimationFrame);
                await new Promise(requestAnimationFrame);
            }
            """, y);
    }

    [Fact]
    public async Task PlainHandoff_DoesNotRestartTheCompactPlayInvitation()
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), ReducedMotion = ReducedMotion.NoPreference
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.AddInitScriptAsync("""
            const supports = CSS.supports.bind(CSS);
            CSS.supports = (...args) => args[0] !== 'animation-timeline' && supports(...args);
            window.compactInvitations = 0;
            document.addEventListener('animationstart', event => {
                if (event.animationName === 'play-invitation' && event.target.matches('.scrolled-button'))
                    window.compactInvitations++;
            });
            """);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/history");
        await page.EvaluateAsync("() => document.fonts.ready");
        foreach (var y in new[] { 150, 0, 150, 0 })
        {
            await page.EvaluateAsync("y => scrollTo({ top: y, behavior: 'instant' })", y);
            await page.WaitForFunctionAsync("y => document.querySelector('#site-sticky-header').inert === (y === 0)", y);
            await page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
        }
        Assert.False(await page.Locator("#site-sticky-header").EvaluateAsync<bool>("bar => bar.hasAttribute('data-scroll-handoff')"));
        Assert.Equal(1, await page.EvaluateAsync<int>("window.compactInvitations"));
    }

    private static void AssertScrolledState(ScrollState state)
    {
        Assert.True(state.StickyPlay, $"Header PLAY is not painted and hit-testable at y={state.Y}.");
        Assert.True(state.BarPainted, $"Navigation flashed away at y={state.Y}.");
        Assert.True(state.ProgressAligned, $"Reading progress is detached at y={state.Y}.");
        Assert.True(state.InsideBar, $"PLAY must stay inside the header, clear of Menu at y={state.Y}.");
    }

    private sealed class ScrollState
    {
        public double Y { get; set; }
        public bool PastBanner { get; set; }
        public bool AnyPlay { get; set; }
        public bool StickyPlay { get; set; }
        public bool InsideBar { get; set; }
        public bool BarPainted { get; set; }
        public bool ProgressAligned { get; set; }
    }
}
