using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadD)]
public sealed class LeagueFilterBoardBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Tiles_KeepTheirNamesWholeAndTheirCountsOnTheSameLine(bool phone)
    {
        (int Width, int Height, int Columns)[] sizes = phone
            ? [(390, 844, 2), (360, 740, 2), (195, 422, 1)]
            : [(1440, 900, 5), (1024, 768, 5), (820, 1180, 0)];
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = sizes[0].Width, Height = sizes[0].Height }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await OpenFiltersAsync(page, "/leaderboard");
        await Assert.AllAsync(sizes, async size =>
        {
            await page.SetViewportSizeAndWaitForLayoutAsync(size.Width, size.Height);
            await AssertTileLayoutAsync(page, size.Columns);
        });
    }

    private static async Task AssertTileLayoutAsync(IPage page, int columns)
    {
        var problems = await page.Locator("#leaderboardFilters").EvaluateAsync<string[]>("""
            (panel, columns) => {
                const problems = [], lefts = new Set();
                for (const tile of panel.querySelectorAll('.filter-section li > label')) {
                    if (!tile.getClientRects().length) continue;
                    const name = tile.textContent.trim().replace(/\s+/g, ' ');
                    const box = tile.getBoundingClientRect(), count = tile.querySelector('.filter-count').getBoundingClientRect();
                    const words = document.createTreeWalker(tile.querySelector('.filter-label-copy'), NodeFilter.SHOW_TEXT);
                    while (words.nextNode()) {
                        const text = words.currentNode;
                        if (text.parentElement.closest('.filter-count-group')) continue;
                        for (const word of text.textContent.matchAll(/\p{L}+/gu)) {
                            const range = document.createRange();
                            range.setStart(text, word.index); range.setEnd(text, word.index + word[0].length);
                            const rects = [...range.getClientRects()];
                            if (new Set(rects.map(r => Math.round(r.top))).size > 1) problems.push('Broken word: ' + name);
                            if (rects.some(r => r.right > count.left || r.top < box.top - 1 || r.bottom > box.bottom + 1)) problems.push('Name leaves its place: ' + name);
                        }
                    }
                    if (Math.abs((count.top + count.bottom - box.top - box.bottom) / 2) > 2 || count.right > box.right) problems.push('Count leaves its line: ' + name);
                    if (box.height < 44) problems.push('Small target: ' + name);
                    lefts.add(Math.round(box.left));
                }
                if (!lefts.size || (columns && lefts.size !== columns)) problems.push('Columns: ' + [...lefts]);
                return problems;
            }
            """, columns);
        Assert.Empty(problems);
    }

    [Fact]
    public async Task DockedDeck_StandsOverTheRailWithoutBlankingIt()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1440, Height = 900 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        var row = page.Locator("#athleteLeaderboard tbody tr[data-athlete-name]").Nth(30);
        await row.EvaluateAsync("e => scrollTo({ top: scrollY + e.getBoundingClientRect().top - 700, behavior: 'instant' })");
        await Assertions.Expect(page.Locator(".leaderboard-toolbar.is-docked")).ToBeVisibleAsync();
        await page.Locator(".sidebar-toggle").ClickAsync();
        await Assertions.Expect(page.Locator(".sidebar.docked-deck")).ToBeVisibleAsync();
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        Assert.True(await page.EvaluateAsync<bool>("""
            () => {
                const at = (x, y) => document.elementFromPoint(x, y);
                const panel = document.querySelector('.sidebar-panel'), p = panel.getBoundingClientRect();
                const rail = document.querySelector('.sidebar-rail').getBoundingClientRect();
                const overlaps = [...Array(9).keys()].some(i => !panel.contains(at(rail.left + 25, p.top + (i + 1) * p.height / 10)));
                return !overlaps && at(rail.left + 25, p.bottom + 60).closest('.sidebar-rail') !== null;
            }
            """));
    }

    [Theory]
    [InlineData("/league/womens")]
    [InlineData("/flag/hungary")]
    public async Task LeagueArrival_KeepsTheMastheadAndDocksToolsOnUserScroll(string path)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1440, Height = 900 }, ReducedMotion = ReducedMotion.NoPreference
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync(path);
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        Assert.Equal(0, await page.EvaluateAsync<int>("() => scrollY"));
        // Stop at the first docked pixel. Beyond this point the status line
        // deliberately scrolls behind the toolbar.
        var distance = await page.EvaluateAsync<float>("""
            () => Math.ceil(document.querySelector('.leaderboard-toolbar').getBoundingClientRect().top
                - document.querySelector('#site-sticky-header').offsetHeight)
            """);
        Assert.True(distance > 0);
        await page.Mouse.WheelAsync(0, distance);
        await page.WaitForFunctionAsync("""
            () => Math.abs(document.querySelector('.leaderboard-toolbar').getBoundingClientRect().top
                - document.querySelector('#site-sticky-header').getBoundingClientRect().bottom) < 1.5
            """);
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        var gap = await page.EvaluateAsync<double>("""
            () => document.querySelector('.leaderboard-controls-status').getBoundingClientRect().top
                - document.querySelector('.leaderboard-toolbar').getBoundingClientRect().bottom
            """);
        Assert.InRange(gap, -1.5, 1.5);
    }

    [Fact]
    public async Task LinkedRank_DoesNotPullTheReaderBackWhenTheDirectoryArrives()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync("**/api/data/athletes", async route =>
        {
            await release.Task;
            await route.ContinueAsync();
        });
        try
        {
            await page.GotoAsync("/leaderboard#rank-27", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.WaitForFunctionAsync("() => scrollY > 500 && document.querySelector('#rank-27')?.getBoundingClientRect().top > 0");
            await page.Mouse.WheelAsync(0, 450);
            await page.WaitForFunctionAsync("() => document.querySelector('#rank-27').getBoundingClientRect().bottom < 0");
            var position = await page.EvaluateAsync<double>("() => scrollY");
            release.TrySetResult();
            await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
            await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
            Assert.InRange(await page.EvaluateAsync<double>("() => scrollY"), position - 2, position + 2);
            await Assertions.Expect(page.Locator("#rank-27")).ToHaveAttributeAsync("aria-current", "location");
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [Fact]
    public async Task OpeningDeck_ReservesKeyboardClearanceWithoutRestylingEveryResult()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1440, Height = 900 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        var link = page.Locator("#athleteLeaderboard tbody a.athlete-name").First;
        var row = link.Locator("xpath=ancestor::tr");
        const string clearance = "e => getComputedStyle(e).getPropertyValue('--lb-result-clearance')";
        await page.WaitForFunctionAsync("() => document.querySelector('main.has-dock-layout')");
        var closed = await row.EvaluateAsync<string>(clearance);
        var margin = await link.EvaluateAsync<double>("e => parseFloat(getComputedStyle(e).scrollMarginBlockStart)");
        await page.Locator(".sidebar-toggle").ClickAsync();
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        Assert.Equal(closed, await row.EvaluateAsync<string>(clearance));
        await link.EvaluateAsync("e => e.focus({ preventScroll: true })");
        var height = await page.Locator(".sidebar-panel").EvaluateAsync<double>("e => e.offsetHeight");
        Assert.InRange(await link.EvaluateAsync<double>("e => parseFloat(getComputedStyle(e).scrollMarginBlockStart)") - margin, height - 1, height + 1);
    }

    [Fact]
    public async Task DeckGlide_LeavesNothingBehindWhenOpenedClosedOrReversed()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1440, Height = 900 }, ReducedMotion = ReducedMotion.NoPreference
        });
        await context.AddInitScriptAsync("""
            window.headGlides = 0;
            (animate => Element.prototype.animate = function (...args) {
                if (this.matches('#athleteLeaderboard > table > thead')) window.headGlides++;
                return animate.apply(this, args);
            })(Element.prototype.animate);
            """);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await WaitForFiniteAnimationsAsync(page);
        const string glides = "() => window.headGlides";
        const string settled = """
            () => {
                const table = document.querySelector('#athleteLeaderboard > table'), panel = document.querySelector('.sidebar-panel');
                const open = document.querySelector('.sidebar').classList.contains('expanded');
                const top = table.tHead.getBoundingClientRect().top;
                return table.style.overflow === '' && table.tHead.getAnimations().length === 0
                    && Math.abs(top - (open ? panel.getBoundingClientRect().bottom : table.getBoundingClientRect().top)) < 2;
            }
            """;
        for (var cycle = 0; cycle < 3; cycle++)
        {
            await page.Locator(".sidebar-toggle").ClickAsync();
            await WaitForFiniteAnimationsAsync(page);
            await page.WaitForFunctionAsync(settled);
            Assert.Equal(cycle * 2 + 1, await page.EvaluateAsync<int>(glides));
            await page.Keyboard.PressAsync("Escape");
            await Assertions.Expect(page.Locator(".sidebar-panel")).ToBeHiddenAsync();
            await page.WaitForFunctionAsync(settled);
            Assert.Equal(cycle * 2 + 2, await page.EvaluateAsync<int>(glides));
        }
        // Closing and reopening at once reverses without a stale offset.
        await page.EvaluateAsync("() => { const toggle = document.querySelector('.sidebar-toggle'); for (let i = 0; i < 5; i++) toggle.click(); }");
        await WaitForFiniteAnimationsAsync(page);
        await page.WaitForFunctionAsync(settled);
        await Assertions.Expect(page.Locator(".sidebar-toggle")).ToHaveAttributeAsync("aria-expanded", "true");
    }

    [Theory]
    [InlineData("/", 1440, 900, ReducedMotion.Reduce)]
    [InlineData("/", 1440, 900, ReducedMotion.NoPreference)]
    [InlineData("/leaderboard", 1366, 650, ReducedMotion.Reduce)]
    [InlineData("/leaderboard", 1366, 650, ReducedMotion.NoPreference)]
    public async Task DeckEndingBelowTheScreen_ComesUpWithItsTools(string path, int width, int height, ReducedMotion motion)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height }, ReducedMotion = motion
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync(path);
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        if (path == "/")
            await page.Locator(".sidebar-toggle").EvaluateAsync("e => scrollTo({ top: Math.max(0, scrollY + e.getBoundingClientRect().top - 820), behavior: 'instant' })");
        await page.Locator(".sidebar-toggle").ClickAsync();
        // A click retry on a moving tile can scroll the toolbar into its docked state.
        await WaitForFiniteAnimationsAsync(page, "#division-filter-section li:first-child");
        await page.WaitForFunctionAsync("""
            () => {
                const panel = document.querySelector('.sidebar-panel').getBoundingClientRect();
                const toolbar = document.querySelector('.leaderboard-toolbar').getBoundingClientRect();
                const header = document.querySelector('#site-sticky-header').getBoundingClientRect();
                return panel.bottom <= innerHeight && toolbar.top >= header.bottom - 1;
            }
            """);
        // Choosing there keeps the deck open, as it does where no scrolling was needed.
        await page.Locator("#division-filter-section label").First.ClickAsync();
        await Assertions.Expect(page.Locator(".leaderboard-selection-chip")).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator(".sidebar-toggle")).ToHaveAttributeAsync("aria-expanded", "true");
    }

    internal static async Task AssertColumnBoundaryAsync(IPage page, ResponsiveContainerCondition[] conditions)
    {
        var condition = Assert.Single(conditions, c => c.Name == "leaderboard-results");
        var finder = Assert.Single(conditions, c => c.Name != condition.Name);
        Assert.Equal("league-finder", finder.Name);
        Assert.Equal("max", finder.Bound);
        Assert.Equal("rem", finder.Unit);
        Assert.Equal("min", condition.Bound);
        Assert.Equal("rem", condition.Unit);
        await page.SetViewportSizeAsync(1440, 900);
        await OpenFiltersAsync(page, "/leaderboard");
        // Probe the rendered board without its observers changing its state.
        var root = await page.EvaluateAsync<double>("""
            () => {
                const board = document.querySelector('#athleteLeaderboard');
                board.replaceWith(board.cloneNode(true));
                return parseFloat(getComputedStyle(document.documentElement).fontSize);
            }
            """);
        foreach (var delta in condition.BoundaryOffsets)
        {
            var width = condition.Value * root + delta;
            var result = await page.EvaluateAsync<double[]>("""
                async width => {
                    const board = document.querySelector('#athleteLeaderboard');
                    Object.assign(board.style, { boxSizing: 'content-box', inlineSize: `${width}px`, maxInlineSize: 'none' });
                    await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                    const lefts = new Set([...board.querySelectorAll('.filter-section li > label')]
                        .filter(tile => tile.getClientRects().length).map(tile => Math.round(tile.getBoundingClientRect().left)));
                    return [getComputedStyle(board.querySelector('.sidebar-filter-list')).display === 'grid' ? 1 : 0, lefts.size, board.scrollWidth - board.clientWidth];
                }
                """, width);
            Assert.Equal(delta >= 0 ? 1 : 0, result[0]);
            Assert.True(delta < 0 || result[1] == 5, $"The deck has {result[1]} columns at {width}px.");
            Assert.True(result[2] <= 1, $"The deck overflowed by {result[2]}px at {width}px.");
        }
        foreach (var delta in finder.BoundaryOffsets)
        {
            var showTitle = await page.Locator(".sidebar-heading").EvaluateAsync<bool>("""
                (heading, width) => {
                    Object.assign(heading.style, { boxSizing: 'content-box', inlineSize: `${width}px` });
                    return !!heading.querySelector('.sidebar-title').getClientRects().length;
                }
                """, finder.Value * root + delta);
            Assert.Equal(delta > 0, showTitle);
        }
    }

    private static async Task OpenFiltersAsync(IPage page, string path)
    {
        await page.GotoAsync(path);
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await page.Locator(".sidebar-toggle").ClickAsync();
        await Assertions.Expect(page.Locator(".sidebar-panel")).Not.ToHaveAttributeAsync("inert", "");
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
    }
}
