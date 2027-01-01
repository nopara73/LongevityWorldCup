using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadC)]
public sealed class LeaderboardSidebarScrollBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData("/")]
    [InlineData("/leaderboard?search=Valerie")]
    [InlineData("/leaderboard?search=NoMatchingAthleteForSidebarHeight")]
    [InlineData("/leaderboard?group=flags&search=Valerie")]
    [InlineData("/flag/united-states")]
    public async Task Deck_ReservesOnlyItsVisibleHeightAndDoesNotChangeTheRankings(string path)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1440, Height = 900 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, path);
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        await Assertions.Expect(page.Locator(".sidebar-toggle")).ToHaveAttributeAsync("aria-expanded", "false");
        var before = await page.Locator(".leaderboard").BoundingBoxAsync();
        var ranks = await page.Locator(".leaderboard > table tbody tr:visible, .flag-team > summary").AllTextContentsAsync();
        await page.Locator(".sidebar-rail").HoverAsync(new() { Position = new() { X = 20, Y = 20 } });
        await Assertions.Expect(page.Locator(".sidebar-panel")).ToBeHiddenAsync();
        Assert.True(await page.Locator(".sidebar-panel").EvaluateAsync<bool>("e => e.inert"));
        await page.Locator(".sidebar-toggle").ClickAsync();
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        Assert.True(await page.EvaluateAsync<bool>("""
            () => {
                const board = document.querySelector('.leaderboard');
                const panel = board.querySelector('.sidebar-panel');
                const results = board.classList.contains('leaderboard--flags') ? board.querySelector('.flag-leaderboard') : board.querySelector('table');
                const p = panel.getBoundingClientRect(), r = results.getBoundingClientRect();
                return r.top >= p.bottom - 1 && Math.abs(r.left - p.left) <= 2
                    && Math.abs(r.right - p.right) <= 2 && panel.scrollWidth <= panel.clientWidth + 1;
            }
            """));
        Assert.Equal(ranks, await page.Locator(".leaderboard > table tbody tr:visible, .flag-team > summary").AllTextContentsAsync());
        await page.Locator(".sidebar-close").ClickAsync();
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        Assert.InRange(Math.Abs((await page.Locator(".leaderboard").BoundingBoxAsync())!.Height - before!.Height), 0, 2);
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
    }

    [Fact]
    public async Task DesktopDeck_LeavesTheFirstAthleteVisibleAndPreservesTheScrolledResultOnClose()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1440, Height = 900 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await page.Locator(".sidebar-toggle").ClickAsync();
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        var first = page.Locator(".leaderboard tbody .athlete-name").First;
        await first.FocusAsync();
        await Assertions.Expect(first).ToBeFocusedAsync();
        Assert.True(await first.EvaluateAsync<bool>("e => { const r=e.getBoundingClientRect(); return r.top >= 52 && r.bottom <= innerHeight && e.contains(document.elementFromPoint(r.x+r.width/2,r.y+r.height/2)); }"));
        var row = page.Locator(".leaderboard tbody tr[data-athlete-name]").Nth(10);
        await row.EvaluateAsync("e => scrollTo({top:scrollY+e.getBoundingClientRect().top-150,behavior:'instant'})");
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        var top = (await row.BoundingBoxAsync())!.Y;
        // The panel opened above the table must still be operable after scrolling into the rows.
        await page.WaitForFunctionAsync("""
            () => ['.sidebar-close', '.sidebar-toggle'].every(selector => {
                const control = document.querySelector(selector), r = control.getBoundingClientRect();
                return control.contains(document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2));
            })
            """);
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator(".sidebar-toggle")).ToHaveAttributeAsync("aria-expanded", "false");
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        Assert.InRange(Math.Abs((await row.BoundingBoxAsync())!.Y - top), 0, 2);
        await Assertions.Expect(page.Locator(".sidebar-toggle")).ToBeFocusedAsync();
        await page.Locator(".sidebar-rail").EvaluateAsync("e => e.click()");
        var close = (await page.Locator(".sidebar-close").BoundingBoxAsync())!;
        Assert.InRange(close.Y, 52, 900 - close.Height);
    }

    [Fact]
    public async Task OpenDesktopFilters_KeepToolsAndColumnLabelsInViewWhileRowsScroll()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1706, Height = 880 }, DeviceScaleFactor = 1.25f
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        var toggle = page.Locator(".sidebar-toggle");
        // Read the board while the deck is opening, even on a slow runner.
        // Its sticky headings must already be usable while the results move.
        await toggle.EvaluateAsync("""
            button => button.addEventListener('click', () => {
                const head = document.querySelector('#athleteLeaderboard > table > thead');
                for (const animation of head.getAnimations({ subtree: true })) {
                    const duration = animation.effect.getComputedTiming().activeDuration;
                    if (Number.isFinite(duration)) {
                        animation.pause();
                        animation.currentTime = duration / 2;
                    }
                }
            }, { once: true })
            """);
        await toggle.ClickAsync();
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);

        var failures = await page.EvaluateAsync<string[]>("""
            async () => {
                const q = s => document.querySelector(s);
                const header = q('#site-sticky-header'), tools = q('.leaderboard-toolbar');
                const panel = q('.sidebar-panel'), label = q('#athleteLeaderboard > table th:nth-child(2)');
                const frame = () => new Promise(resolve => requestAnimationFrame(resolve));
                const center = el => {
                    const r = el.getBoundingClientRect();
                    return document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2);
                };
                const hit = el => el.contains(center(el));
                const errors = [];
                for (const rank of [10, 45, 12]) {
                    const row = document.querySelectorAll('#athleteLeaderboard tbody tr[data-athlete-name]')[rank - 1];
                    scrollTo({ top: scrollY + row.getBoundingClientRect().top - innerHeight * .8, behavior: 'instant' });
                    await frame();
                    const layers = [header, tools, panel, label].map(el => el.getBoundingClientRect());
                    if (layers.slice(1).some((r, i) => Math.abs(r.top - layers[i].bottom) > 1))
                        errors.push('Separated or overlapping layers at rank ' + rank + ': ' + layers.map(r => [r.top, r.bottom]));
                    const controls = [q('#athleteSearch'), q('.sidebar-toggle'), q('.sidebar-close'), label];
                    const name = row.querySelector('.athlete-name');
                    // Before the first paint the row can receive the hit at the name.
                    // Keep the tools clear throughout and require the painted link itself.
                    const target = center(name);
                    if (!controls.every(hit) || (target !== row && !name.contains(target)))
                        errors.push('Covered tools, column heading or row at rank ' + rank);
                    await frame();
                    if (!controls.every(hit) || !hit(name))
                        errors.push('Covered tools, column heading or athlete at rank ' + rank);
                }
                for (const animation of label.closest('thead').getAnimations({ subtree: true })) {
                    if (animation.playState === 'paused') animation.play();
                }
                return errors;
            }
            """);
        Assert.Empty(failures);
        // Watch the actual scroll frames while the browser reflows the open
        // board. A toolbar that returns after a resize callback still flashes.
        await page.EvaluateAsync("""
            () => {
                const search = document.querySelector('#athleteSearch');
                window.missedToolbarFrames = 0;
                const sample = () => {
                    const r = search.getBoundingClientRect();
                    if (!search.contains(document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2)))
                        window.missedToolbarFrames++;
                    window.toolbarFrame = requestAnimationFrame(sample);
                };
                sample();
            }
            """);
        foreach (var width in new[] { 1560, 1440, 1706 })
        {
            await page.SetViewportSizeAsync(width, 880);
            await page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
        }
        Assert.Equal(0, await page.EvaluateAsync<int>("() => { cancelAnimationFrame(window.toolbarFrame); return window.missedToolbarFrames; }"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DesktopFilters_RemainUsableWhenTheDockDownloadFails(bool connectionRecovers)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1440, Height = 900 }, ReducedMotion = ReducedMotion.Reduce
        });
        var requests = 0;
        await context.RouteAsync("**/js/leaderboard-dock.js*", async route =>
        {
            if (Interlocked.Increment(ref requests) == 1 || !connectionRecovers)
                await route.AbortAsync("connectionreset");
            else
                await route.FallbackAsync();
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await page.Locator(".sidebar-toggle").ClickAsync();
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        var row = page.Locator("#athleteLeaderboard tbody tr[data-athlete-name]").Nth(20);
        await row.EvaluateAsync("e => scrollTo({top: scrollY + e.getBoundingClientRect().top - 700, behavior: 'instant'})");
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        if (connectionRecovers)
        {
            Assert.True(await page.EvaluateAsync<bool>("""
                () => ['#athleteSearch', '.sidebar-close', '#athleteLeaderboard > table th:nth-child(2)'].every(s => {
                    const el = document.querySelector(s), r = el.getBoundingClientRect();
                    return el.contains(document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2));
                })
                """));
        }
        else
        {
            // The unenhanced page must leave the table legible and its filters operable.
            var label = page.Locator("#athleteLeaderboard > table th:nth-child(2)");
            Assert.True(await label.EvaluateAsync<bool>("e => { const r=e.getBoundingClientRect(); return e.contains(document.elementFromPoint(r.x+r.width/2,r.y+r.height/2)); }"));
            await page.EvaluateAsync("scrollTo({top:0,behavior:'instant'})");
        }
        await page.Locator(".sidebar-close").ClickAsync();
        await Assertions.Expect(page.Locator(".sidebar-toggle")).ToHaveAttributeAsync("aria-expanded", "false");
        Assert.Equal(2, Volatile.Read(ref requests));
    }

    [Fact]
    public async Task ShortDesktop_RailPreservesTheRowAndAnAppliedChoiceShowsTheFirstMatch()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1000, Height = 560 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await page.EvaluateAsync("document.documentElement.style.fontSize = '150%'");
        var row = page.Locator("#athleteLeaderboard tbody tr[data-athlete-name]").Nth(44);
        await row.EvaluateAsync("e => scrollTo({ top: scrollY + e.getBoundingClientRect().top - 420, behavior: 'instant' })");
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        var y = await page.EvaluateAsync<double>("scrollY");
        var rowTop = (await row.BoundingBoxAsync())!.Y;
        var rail = (await page.Locator(".sidebar-rail").BoundingBoxAsync())!;
        await page.Mouse.ClickAsync(rail.X + rail.Width / 2, 360);
        await Assertions.Expect(page.Locator(".sidebar-toggle")).ToHaveAttributeAsync("aria-expanded", "true");
        Assert.InRange(Math.Abs(await page.EvaluateAsync<double>("scrollY") - y), 0, 1);
        Assert.InRange(Math.Abs((await row.BoundingBoxAsync())!.Y - rowTop), 0, 1);
        await page.EvaluateAsync("scrollTo({ top: 0, behavior: 'instant' })");
        await page.WaitForFunctionAsync("""
            () => document.querySelector('#athleteLeaderboard > table th').getBoundingClientRect().top >=
                document.querySelector('.sidebar-panel').getBoundingClientRect().bottom - 1
            """);
        await page.Keyboard.PressAsync("Escape");
        await page.EvaluateAsync("y => scrollTo({ top: y, behavior: 'instant' })", y);
        await page.Mouse.ClickAsync(rail.X + rail.Width / 2, 360);
        await page.Locator("input[name=leagueTrack][value=Amateur i]").CheckAsync();
        await Assertions.Expect(page.Locator(".sidebar-toggle")).ToHaveAttributeAsync("aria-expanded", "false");
        await page.WaitForFunctionAsync("""
            () => {
                const grid = document.querySelector('#athleteLeaderboard > table');
                const row = [...grid.tBodies[0].rows].find(row => row.dataset.athleteName && row.offsetHeight);
                const r = row.getBoundingClientRect(), head = grid.tHead.querySelector('th').getBoundingClientRect();
                return r.top >= head.bottom - 1 && r.bottom <= innerHeight;
            }
            """);
    }

    [Fact]
    public async Task DesktopFilters_ContinueScrollingTheStandingsAtBothEndsOfTheFlagList()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1440, Height = 900 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await page.Locator(".sidebar-toggle").ClickAsync();
        await page.WheelAndWaitForInputAsync(0, 400);
        await Assertions.Expect(page.Locator(".leaderboard-toolbar.is-docked")).ToBeVisibleAsync();

        var flags = page.Locator("#flag-filter-section ul");
        await flags.HoverAsync();
        await page.WheelAndWaitForInputAsync(0, 10000);
        await page.WaitForFunctionAsync("""
            () => {
                const flags = document.querySelector('#flag-filter-section ul');
                return flags.scrollTop > 0 && flags.scrollHeight - flags.clientHeight - flags.scrollTop <= 1;
            }
            """);
        var before = await page.EvaluateAsync<double>("scrollY");
        await page.WheelAndWaitForInputAsync(0, 300);
        await page.WaitForFunctionAsync("y => scrollY > y + 100", before, new() { Timeout = 5000 });

        await page.WheelAndWaitForInputAsync(0, -10000);
        await page.WaitForFunctionAsync("() => document.querySelector('#flag-filter-section ul').scrollTop <= 1");
        var after = await page.EvaluateAsync<double>("scrollY");
        await page.WheelAndWaitForInputAsync(0, -200);
        await page.WaitForFunctionAsync("y => scrollY < y - 100", after, new() { Timeout = 5000 });
        Assert.True(await page.Locator(".sidebar-close").EvaluateAsync<bool>("""
            close => {
                const r = close.getBoundingClientRect();
                return close.contains(document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2));
            }
            """));
        await Assertions.Expect(page.Locator(".sidebar-toggle")).ToHaveAttributeAsync("aria-expanded", "true");
    }

    [Theory]
    [InlineData(1440, 900, 16)]
    [InlineData(800, 900, 20)]
    [InlineData(390, 844, 16)]
    [InlineData(844, 390, 16)]
    public async Task LongFilters_KeepTheLastOptionReachableWithoutMovingThePage(int width, int height, int fontSize)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await page.EvaluateAsync("size => document.documentElement.style.fontSize = size + 'px'", fontSize);
        await page.Locator(".sidebar-toggle").ClickAsync();
        var mobile = width <= 768 || width <= 932 && height <= 480;
        var selector = mobile ? ".sidebar-filter-list" : "#flag-filter-section ul";
        var list = page.Locator(selector);
        await list.ScrollIntoViewIfNeededAsync();
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        var before = await page.EvaluateAsync<double>("scrollY");
        var box = (await list.BoundingBoxAsync())!;
        await page.Mouse.MoveAsync(box.X + box.Width / 2, box.Y + Math.Min(70, box.Height / 2));
        await page.WheelAndWaitForInputAsync(0, 100000);
        await page.WaitForFunctionAsync("selector => {const e=document.querySelector(selector);return e.scrollTop>0 && e.scrollHeight-e.clientHeight-e.scrollTop<=1;}", selector);
        Assert.InRange(Math.Abs(before - await page.EvaluateAsync<double>("scrollY")), 0, 1);
        var last = list.Locator("label:visible").Last;
        Assert.True(await last.EvaluateAsync<bool>("e => {const r=e.getBoundingClientRect();return r.top>=0 && r.bottom<=innerHeight && e.contains(document.elementFromPoint(r.x+r.width/2,r.y+r.height/2));}"));
        Assert.True(await list.EvaluateAsync<bool>("e => e.scrollWidth <= e.clientWidth + 1"));
    }
}
