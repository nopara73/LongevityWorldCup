using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;
using static LongevityWorldCup.Tests.FlowActionDockBrowserTests;

namespace LongevityWorldCup.Tests;

/// <summary>
/// The /leaderboard page reads as one board: header band with underline tabs
/// and tools, the ranking's meaning, then column heads that stay in view.
/// </summary>
[Collection(BrowserTestCollections.WorkloadD)]
public sealed class LeaderboardBoardBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    private async Task<(IBrowserContext Context, IPage Page)> OpenAsync(int width, int height, bool dark, string path = "/leaderboard", bool hasTouch = false)
    {
        var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            HasTouch = hasTouch,
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light,
            ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, path);
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        return (context, page);
    }

    [Theory]
    [InlineData(1440, 900, false)]
    [InlineData(1024, 768, true)]
    [InlineData(768, 1024, false)]
    [InlineData(390, 844, true)]
    [InlineData(320, 640, false)]
    public async Task ControlsAndResults_AreOneCardWithoutASeam(int width, int height, bool dark)
    {
        var (context, page) = await OpenAsync(width, height, dark);
        await using var _ = context;
        var issues = await page.EvaluateAsync<string[]>(
            """
            () => {
                const issues = [];
                const box = selector => document.querySelector(selector).getBoundingClientRect();
                const controls = box('.leaderboard-controls');
                const board = box('#athleteLeaderboard');
                if (Math.abs(board.top - controls.bottom) > 1) issues.push('gap or overlap between controls and results');
                if (Math.abs(board.left - controls.left) > 1 || Math.abs(board.right - controls.right) > 1)
                    issues.push('controls and results have different edges');
                const tab = box('label[for="view-ultimate"]');
                if (Math.abs(tab.bottom - box('.view-switcher-chips').bottom) > 1)
                    issues.push('ranking tab is off the band edge');
                const search = box('#athleteSearch');
                if ((search.top < tab.bottom) !== (innerWidth >= 1024)) issues.push('search is on the wrong row');
                if (innerWidth >= 1024) {
                    const filters = box('.leaderboard-controls .sidebar-toggle');
                    for (const tool of [box('.leaderboard-group-switcher .view-badge'), box('#leaderboardOrderToggle'), filters, search]) {
                        if (tool.height < 44) issues.push('toolbar target below 44px');
                        if (Math.abs(tool.top - search.top) > 1) issues.push('tools are off the search line');
                    }
                    const bar = document.querySelector('.leaderboard-toolbar');
                    const end = bar.getBoundingClientRect().right - parseFloat(getComputedStyle(bar).paddingRight);
                    if (Math.abs(filters.right - end) > 1) issues.push('filters are off the toolbar edge');
                    if (search.width < 192 || search.left - box('.leaderboard-view-switcher').right < 12)
                        issues.push('search is squeezed against the ranking labels');
                }
                return issues;
            }
            """);
        Assert.True(issues.Length == 0, $"{width}px: {string.Join(", ", issues)}");
        await ExpectNoHorizontalOverflowAsync(page);
    }

    [Theory]
    [InlineData(1440, 900, false, 100)]
    [InlineData(1440, 900, true, 200)]
    [InlineData(1100, 900, false, 200)]
    [InlineData(901, 900, true, 200)]
    [InlineData(769, 900, false, 200)]
    [InlineData(768, 1024, true, 100)]
    [InlineData(481, 900, false, 200)]
    [InlineData(480, 900, true, 200)]
    [InlineData(390, 844, false, 100)]
    [InlineData(390, 844, true, 200)]
    public async Task ColumnHeads_StayUnderTheDockedToolsWhileRowsScroll(int width, int height, bool dark, int textPercent)
    {
        var (context, page) = await OpenAsync(width, height, dark);
        await using var _ = context;
        await page.EvaluateAsync("percent => document.documentElement.style.fontSize = `${percent}%`", textPercent);
        await page.EvaluateAsync(
            "() => { document.documentElement.style.scrollBehavior = 'auto'; const row = document.querySelector('#athleteLeaderboard tbody tr:nth-child(40)'); scrollTo(0, row.getBoundingClientRect().top + scrollY - 300); }");
        // Text resizing updates the header through ResizeObserver. Wait for
        // that measured offset, then sample both edges in the same layout.
        await page.WaitForFunctionAsync("""
            () => {
                const header = document.getElementById('site-sticky-header');
                const height = header.getBoundingClientRect().height;
                const offset = parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--site-sticky-height'));
                return header.classList.contains('visible') && height > 0 && Math.abs(offset - height) < 0.1;
            }
            """);
        // The tools dock under the site header and the column heads hold under
        // them; with text too large for a dock, the heads hold under the header.
        await page.WaitForFunctionAsync(DockedToolsAndHeadsAreStacked, textPercent == 100);
        var covered = await page.EvaluateAsync<bool>(
            "() => { const th = document.querySelectorAll('#athleteLeaderboard thead th')[1]; const box = th.getBoundingClientRect(); const hit = document.elementFromPoint(box.left + box.width / 2, box.top + box.height / 2); return !th.contains(hit); }");
        Assert.False(covered, "Rows must pass under the held column heads.");
        if (width > 768 && height > 480)
        {
            var headingHeight = await page.Locator("#athleteLeaderboard thead").EvaluateAsync<double>("head => head.getBoundingClientRect().height");
            var railHeight = await page.Locator(".sidebar-rail-icon").EvaluateAsync<double>("icon => icon.getBoundingClientRect().height");
            Assert.InRange(railHeight - headingHeight, -1, 1);
        }
    }

    [Theory]
    [InlineData(1440)]
    [InlineData(901)]
    [InlineData(769)]
    [InlineData(390)]
    public async Task FontEnlargement_RefreshesTheStickyOffsetBeforeResizeObservers(int width)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 900 },
            ReducedMotion = ReducedMotion.Reduce
        });
        await context.AddInitScriptAsync(
            """
            window.__holdHeaderResize = false;
            window.__heldHeaderResizes = [];
            const NativeResizeObserver = window.ResizeObserver;
            window.ResizeObserver = class extends NativeResizeObserver {
                constructor(callback) {
                    super((entries, observer) => {
                        const headerChanged = entries.some(entry => entry.target.matches(
                            'header[role="banner"], header[role="banner"] .header-link, #site-sticky-header, .join-game'));
                        if (window.__holdHeaderResize && headerChanged)
                            window.__heldHeaderResizes.push(() => callback(entries, observer));
                        else callback(entries, observer);
                    });
                }
            };
            """);
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/leaderboard");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
        await page.EvaluateAsync(
            """
            () => {
                window.__holdHeaderResize = true;
                document.documentElement.style.fontSize = '200%';
                document.documentElement.style.scrollBehavior = 'auto';
                const row = document.querySelector('#athleteLeaderboard tbody tr:nth-child(40)');
                scrollTo(0, row.getBoundingClientRect().top + scrollY - 300);
            }
            """);
        await page.WaitForFunctionAsync(
            "() => window.__heldHeaderResizes.length > 0 && document.querySelector('#site-sticky-header').classList.contains('visible')");
        // With the header's own observers still held, the docked tools (or, with
        // text too large for a dock, the column heads) sit on the header's new edge.
        await page.WaitForFunctionAsync(DockedToolsAndHeadsAreStacked, false);
    }

    [Theory]
    [InlineData(1440, false)]
    [InlineData(1440, true)]
    [InlineData(390, false)]
    public async Task DockedFilters_KeepTheCurrentRowUntilASelectionChanges(int width, bool rail)
    {
        var (context, page) = await OpenAsync(width, width == 390 ? 844 : 900, dark: rail);
        await using var _ = context;
        var row = page.Locator(".leaderboard > table tbody tr[data-athlete-name]:visible").Nth(44);
        await row.EvaluateAsync("e => scrollTo({top: scrollY + e.getBoundingClientRect().top - innerHeight / 2, behavior: 'instant'})");
        await page.WaitForFunctionAsync(DockedToolsAndHeadsAreStacked, true);
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        var rowTop = (await row.BoundingBoxAsync())!.Y;
        var scroll = await page.EvaluateAsync<double>("scrollY");
        var toggle = page.Locator(".sidebar-toggle");
        var close = page.Locator(".sidebar-close");
        if (rail)
        {
            // The rail spans the long table. Activate its visible portion.
            var box = (await page.Locator(".sidebar-rail").BoundingBoxAsync())!;
            await page.Mouse.ClickAsync(box.X + box.Width / 2, 440);
        }
        else await toggle.ClickAsync();
        await Assertions.Expect(toggle).ToHaveAttributeAsync("aria-expanded", "true");
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        Assert.True(await close.EvaluateAsync<bool>("e => { const r = e.getBoundingClientRect(); return e.contains(document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2)); }"));
        Assert.InRange(Math.Abs((await row.BoundingBoxAsync())!.Y - rowTop), 0, 2);
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(toggle).ToHaveAttributeAsync("aria-expanded", "false");
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        Assert.InRange(Math.Abs(await page.EvaluateAsync<double>("scrollY") - scroll), 0, 1);
        Assert.InRange(Math.Abs((await row.BoundingBoxAsync())!.Y - rowTop), 0, 2);

        await toggle.PressAsync("Enter");
        var track = page.Locator("input[name=leagueTrack][value=Amateur i]");
        await track.CheckAsync();
        if (width == 390)
        {
            await Assertions.Expect(toggle).ToHaveAttributeAsync("aria-expanded", "true");
            await page.Locator("#showLeaderboardResults").ClickAsync();
        }
        await Assertions.Expect(toggle).ToHaveAttributeAsync("aria-expanded", "false");
        await page.WaitForFunctionAsync("""
            () => {
                const row = [...document.querySelectorAll('.leaderboard > table tbody tr[data-athlete-name]')].find(e => e.offsetHeight);
                const top = row?.getBoundingClientRect().top;
                return top >= document.querySelector('.leaderboard-toolbar').getBoundingClientRect().bottom - 1 && top < innerHeight * .75;
            }
            """);
        await Assertions.Expect(track).ToBeCheckedAsync();
    }

    [Fact]
    public async Task AthleteSearch_PreservesTheBoardUntilTheInputMethodCommits()
    {
        var (context, page) = await OpenAsync(390, 844, dark: false);
        await using var _ = context;
        var search = page.Locator("#athleteSearch");
        await search.FillAsync("mi");
        await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex(@"[?&]search=mi(&|$)"));
        await search.PressAsync("End");
        var url = page.Url;
        var board = page.Locator("#athleteLeaderboard");
        var rows = await board.Locator("tbody tr").CountAsync();
        Assert.True(rows > 0);

        var cdp = await context.NewCDPSessionAsync(page);
        await cdp.SendAsync("Input.imeSetComposition", new()
        {
            ["text"] = "東京", ["selectionStart"] = 2, ["selectionEnd"] = 2
        });
        // Some keyboards report 229 without setting isComposing.
        await search.EvaluateAsync("""
            input => {
                for (const key of ['ArrowDown', 'Escape'])
                    input.dispatchEvent(new KeyboardEvent('keydown', { key, keyCode: 229, bubbles: true, cancelable: true }));
            }
            """);
        // Filtering runs in the next animation frame. An unfinished character
        // must not replace the results or the address on that frame.
        await page.EvaluateAsync("() => new Promise(requestAnimationFrame)");
        await Assertions.Expect(search).ToBeFocusedAsync();
        await Assertions.Expect(search).ToHaveValueAsync("mi東京");
        Assert.Equal(url, page.Url);
        Assert.Equal(rows, await board.Locator("tbody tr").CountAsync());

        await cdp.SendAsync("Input.insertText", new() { ["text"] = "ch" });
        await Assertions.Expect(search).ToHaveValueAsync("mich");
        await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex(@"[?&]search=mich(&|$)"));

        // Follow matching names across the track divider and return to edit.
        var names = board.Locator("tbody tr[data-athlete-name]:visible a.athlete-name");
        await search.PressAsync("ArrowDown");
        await Assertions.Expect(names.First).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("ArrowDown");
        await Assertions.Expect(names.Nth(1)).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("ArrowUp");
        await Assertions.Expect(names.First).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("ArrowUp");
        await Assertions.Expect(search).ToBeFocusedAsync();
        await Assertions.Expect(search).ToHaveCSSAsync("outline-style", "solid");
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(search).ToHaveValueAsync("");
    }

    [Theory]
    [InlineData(1440)]
    [InlineData(390)]
    public async Task RepeatedDocking_HoldsTheToolbarsSpaceAndKeepsSearchFocus(int width)
    {
        var (context, page) = await OpenAsync(width, 844, dark: false);
        await using var _ = context;
        var search = page.Locator("#athleteSearch");
        var board = page.Locator("#athleteLeaderboard");
        var boardStart = await board.EvaluateAsync<double>("e => scrollY + e.getBoundingClientRect().top");
        await search.FocusAsync();
        for (var i = 0; i < 2; i++)
        {
            await page.EvaluateAsync("scrollTo({top: 3200, behavior: 'instant'})");
            await page.WaitForFunctionAsync(DockedToolsAndHeadsAreStacked, true);
            Assert.InRange(Math.Abs(await board.EvaluateAsync<double>("e => scrollY + e.getBoundingClientRect().top") - boardStart), 0, 1);
            if (i == 0)
            {
                await page.EvaluateAsync("scrollTo({top: 0, behavior: 'instant'})");
                await page.WaitForFunctionAsync("() => !document.querySelector('.leaderboard-toolbar').classList.contains('is-docked')");
                Assert.InRange(Math.Abs(await board.EvaluateAsync<double>("e => scrollY + e.getBoundingClientRect().top") - boardStart), 0, 1);
            }
            await Assertions.Expect(search).ToBeFocusedAsync();
        }
        // A hidden print toolbar must not be measured as a zero-height screen toolbar.
        var top = await page.EvaluateAsync<double>("scrollY");
        await page.EmulateMediaAsync(new() { Media = Media.Print });
        await Assertions.Expect(search).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#athleteLeaderboard thead")).ToHaveCSSAsync("display", "table-header-group");
        await page.EmulateMediaAsync(new() { Media = Media.Screen });
        await page.WaitForFunctionAsync(DockedToolsAndHeadsAreStacked, true);
        await Assertions.Expect(search).ToBeFocusedAsync();
        Assert.Equal(top, await page.EvaluateAsync<double>("scrollY"));
        await page.Keyboard.TypeAsync("lust", new() { Delay = 40 });
        await Assertions.Expect(search).ToHaveValueAsync("lust");
        await Assertions.Expect(search).ToBeFocusedAsync();
        await page.WaitForFunctionAsync("""
            () => {
                const row = document.querySelector('tr[data-athlete-name="Michael Lustgarten"]');
                const top = row.getBoundingClientRect().top;
                return top >= document.querySelector('.leaderboard-toolbar').getBoundingClientRect().bottom - 1 && top < innerHeight;
            }
            """);
    }

    [Theory]
    [InlineData(1440, 900, false)]
    [InlineData(390, 844, false)]
    [InlineData(844, 390, false)]
    [InlineData(1440, 900, true)]
    public async Task DockedOrdering_PreservesTheRowUntilAChangeAndShowsTheFirstResult(int width, int height, bool selectImmediately)
    {
        var (context, page) = await OpenAsync(width, height, dark: false);
        await using var _ = context;
        var row = page.Locator(".leaderboard > table tbody tr[data-athlete-name]:visible").Nth(44);
        await row.EvaluateAsync("e => scrollTo({top:scrollY + e.getBoundingClientRect().top - innerHeight / 2, behavior:'instant'})");
        await page.WaitForFunctionAsync(DockedToolsAndHeadsAreStacked, true);
        var top = (await row.BoundingBoxAsync())!.Y;
        var toggle = page.Locator("#leaderboardOrderToggle");
        await toggle.ClickAsync();
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        Assert.InRange(Math.Abs((await row.BoundingBoxAsync())!.Y - top), 0, 2);
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(toggle).ToBeFocusedAsync();
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        Assert.InRange(Math.Abs((await row.BoundingBoxAsync())!.Y - top), 0, 2);
        if (selectImmediately)
        {
            // Exercise the frame before ResizeObserver delivers the open strip's new height.
            await toggle.EvaluateAsync("""
                button => {
                    button.click();
                    const primary = document.getElementById('leaderboardOrderPrimary');
                    primary.value = 'name';
                    primary.dispatchEvent(new Event('change', { bubbles: true }));
                }
                """);
        }
        else
        {
            await toggle.ClickAsync();
            await page.Locator("#leaderboardOrderPrimary").SelectOptionAsync("name");
        }
        await Assertions.Expect(page.Locator("#leaderboardOrderPrimary")).ToHaveValueAsync("name");
        await page.WaitForFunctionAsync("""
            () => {
                const row = [...document.querySelectorAll('.leaderboard > table tbody tr[data-athlete-name]')].find(e => e.offsetHeight);
                const bounds = row.getBoundingClientRect();
                const heads = [...row.closest('table').tHead.querySelectorAll('th')].filter(th => th.offsetHeight);
                const covered = Math.max(document.querySelector('.leaderboard-toolbar').getBoundingClientRect().bottom,
                    ...heads.map(th => th.getBoundingClientRect().bottom));
                return bounds.top >= covered - 1 && bounds.top < innerHeight * .75 && bounds.bottom <= innerHeight;
            }
            """);
    }

    [Fact]
    public async Task ScrollingIntoTheStandings_ShowsEveryVisibleRowOnTheFirstPaint()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1440, Height = 900 }, ReducedMotion = ReducedMotion.NoPreference
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        var opacities = await page.EvaluateAsync<double[]>("""
            async () => {
                const rows = [...document.querySelectorAll('.leaderboard > table tbody tr[data-athlete-name]')];
                scrollTo({top: scrollY + rows[44].getBoundingClientRect().top - 250, behavior: 'instant'});
                await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                return rows.filter(row => {
                    const r = row.getBoundingClientRect();
                    return r.height && r.top >= 180 && r.bottom <= innerHeight;
                }).map(row => Number(getComputedStyle(row).opacity));
            }
            """);
        Assert.NotEmpty(opacities);
        Assert.All(opacities, opacity => Assert.Equal(1d, opacity));
    }

    [Theory]
    [InlineData(390)]
    [InlineData(768)]
    public async Task Scrolling_LeavesTheRightEdgeOfTheBoardForScores(int width)
    {
        var (context, page) = await OpenAsync(width, 844, dark: false, hasTouch: true);
        await using var _ = context;
        var row = page.Locator("#rank-75");
        await row.EvaluateAsync("row => row.scrollIntoView({ block: 'center', behavior: 'instant' })");
        await page.WaitForFunctionAsync(DockedToolsAndHeadsAreStacked, true);
        await Assertions.Expect(page.Locator(".lb-rail, .lb-head-progress")).ToHaveCountAsync(0);
        var point = await row.EvaluateAsync<float[]?>("""
            row => {
                const bounds = row.getBoundingClientRect();
                const score = row.querySelector('.age-reduction');
                const text = document.createRange();
                text.selectNodeContents(score);
                const point = [bounds.right - 22, bounds.top + bounds.height / 2];
                const hits = document.elementsFromPoint(...point);
                return bounds.right - text.getBoundingClientRect().right < 24
                    && hits[0] === row.querySelector('a.athlete-name')
                    && hits.includes(score.closest('td')) ? point : null;
            }
            """);
        Assert.NotNull(point);

        var rewrites = await page.EvaluateAsync<int>("""
            async () => {
                const panel = document.querySelector('.sidebar-panel');
                let writes = 0;
                const observer = new MutationObserver(records => { writes += records.length; });
                observer.observe(panel, {attributes: true, attributeFilter: ['aria-hidden', 'inert']});
                window.dispatchEvent(new Event('scroll'));
                await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                observer.disconnect();
                return writes;
            }
            """);
        Assert.Equal(0, rewrites);
        await page.Touchscreen.TapAsync(point[0], point[1]);
        await Assertions.Expect(page.Locator("#leaderboard-peek.is-open .lb-peek-name"))
            .ToHaveTextAsync(await row.Locator("a.athlete-name").InnerTextAsync());
    }

    private const string DockedToolsAndHeadsAreStacked = """
        requireDock => {
            const header = document.getElementById('site-sticky-header');
            const dock = document.querySelector('.leaderboard-toolbar.is-docked:not(.is-away)');
            const head = document.querySelectorAll('#athleteLeaderboard thead th')[1];
            if (!header.classList.contains('visible') || !head) return false;
            const headerBottom = header.getBoundingClientRect().bottom;
            if (!dock) return !requireDock && Math.abs(head.getBoundingClientRect().top - headerBottom) <= 1;
            const box = dock.getBoundingClientRect();
            return Math.abs(box.top - headerBottom) <= 1 && Math.abs(head.getBoundingClientRect().top - box.bottom) <= 1;
        }
        """;

    [Fact]
    public async Task WideRows_ShowMoreAthletesPerScreen()
    {
        var (context, page) = await OpenAsync(1440, 900, false);
        await using var _ = context;
        var heights = await page.EvaluateAsync<double[]>(
            "() => [...document.querySelectorAll('#athleteLeaderboard tbody tr[data-athlete-name]')].slice(0, 20).map(row => row.getBoundingClientRect().height)");
        Assert.All(heights, height => Assert.InRange(height, 44, 60));
        var head = await page.Locator("#athleteLeaderboard thead th").Nth(3).EvaluateAsync<string[]>(
            "th => [getComputedStyle(th).textTransform, getComputedStyle(th).whiteSpace, String(th.getBoundingClientRect().height)]");
        Assert.Equal("uppercase", head[0]);
        Assert.True(await page.Locator(".leaderboard-metric-link").EvaluateAsync<bool>("link => link.getBoundingClientRect().height >= 44"));
    }

    [Theory]
    [InlineData(1440, 900, false)]
    [InlineData(390, 844, true)]
    public async Task FlagTeams_UseMedalsCompactRowsAndADrawnChevron(int width, int height, bool dark)
    {
        var (context, page) = await OpenAsync(width, height, dark, "/leaderboard?group=flags");
        await using var _ = context;
        var teams = await page.EvaluateAsync<string[][]>(
            """
            () => [...document.querySelectorAll('.flag-leaderboard > .flag-team')].slice(0, 4).map(team => {
                const rank = getComputedStyle(team.querySelector('.flag-team-rank'));
                const chevron = team.querySelector('.flag-team-chevron');
                return [rank.backgroundColor, String(team.querySelector('summary').getBoundingClientRect().height),
                        getComputedStyle(chevron).fontSize, String(chevron.getBoundingClientRect().width), getComputedStyle(chevron, '::before').borderRightStyle];
            })
            """);
        Assert.Equal("rgb(245, 197, 66)", teams[0][0]);
        Assert.Equal("rgb(201, 210, 218)", teams[1][0]);
        Assert.Equal("rgb(219, 160, 109)", teams[2][0]);
        Assert.Equal("rgba(0, 0, 0, 0)", teams[3][0]);
        foreach (var team in teams)
        {
            Assert.True(double.Parse(team[1], System.Globalization.CultureInfo.InvariantCulture) <= 84, $"A flag row is {team[1]}px tall.");
            Assert.Equal("0px", team[2]);
            Assert.Equal("32", team[3]);
            Assert.Equal("solid", team[4]);
        }
        await ExpectNoHorizontalOverflowAsync(page);
    }

    [Theory]
    [InlineData(1024, 768, false)]
    [InlineData(390, 844, true)]
    [InlineData(390, 844, false, "/")]
    [InlineData(768, 1024, true, "/leaderboard?sort=name")]
    public async Task NoResults_StandsOpenAndCentredOnTheBoardWithItsWayBack(int width, int height, bool dark, string path = "/leaderboard")
    {
        var (context, page) = await OpenAsync(width, height, dark, path);
        await using var _ = context;
        await page.Locator("#athleteSearch").FillAsync("zzqx");
        var state = page.Locator(".no-results-empty-state");
        await Assertions.Expect(state).ToBeVisibleAsync();
        var art = state.Locator(":scope > svg.lwc-empty__art");
        await Assertions.Expect(art).ToHaveCountAsync(1);
        await Assertions.Expect(art).ToHaveAttributeAsync("aria-hidden", "true");
        await Assertions.Expect(art).ToHaveAttributeAsync("focusable", "false");
        var style = await state.EvaluateAsync<string[]>(
            """
            element => {
                const s = getComputedStyle(element);
                const box = element.getBoundingClientRect();
                const board = element.closest('table').getBoundingClientRect();
                return [s.borderTopStyle, s.borderLeftStyle, s.backgroundColor, getComputedStyle(element, '::before').content,
                        String(Math.abs((box.left - board.left) - (board.right - box.right)))];
            }
            """);
        // No card inside the board: the scene and its words stand on the board's surface.
        Assert.Equal("none", style[0]);
        Assert.Equal("none", style[1]);
        Assert.Equal("rgba(0, 0, 0, 0)", style[2]);
        Assert.Equal("none", style[3]);
        Assert.True(double.Parse(style[4], System.Globalization.CultureInfo.InvariantCulture) <= 2, $"The empty state is {style[4]}px off the board's centre.");
        Assert.DoesNotContain("\uf002", await state.AriaSnapshotAsync());
        await page.Locator(".show-all-athletes-btn").ClickAsync();
        await Assertions.Expect(state).ToHaveCountAsync(0);
        await ExpectNoHorizontalOverflowAsync(page);
    }

    [Fact]
    public async Task HomepageEmbed_KeepsItsOwnTableAndPortraitSizing()
    {
        var (context, page) = await OpenAsync(1440, 900, false, "/");
        await using var _ = context;
        var fullPageOffset = await page.Locator("main").EvaluateAsync<string>(
            "main => getComputedStyle(main).getPropertyValue('--board-sticky-top').trim()");
        Assert.Empty(fullPageOffset);
        var headerPosition = await page.Locator("#athleteLeaderboard thead th").First.EvaluateAsync<string>("head => getComputedStyle(head).position");
        Assert.DoesNotContain(headerPosition, new[] { "sticky", "fixed" });
        var portraitWidth = await page.Locator("#athleteLeaderboard img.portrait").First.EvaluateAsync<double>(
            "image => image.getBoundingClientRect().width");
        Assert.InRange(portraitWidth, 47, 49);
    }

    [Theory]
    [InlineData(320, 100)]
    [InlineData(320, 200)]
    [InlineData(390, 200)]
    [InlineData(769, 200)]
    public async Task ExpandedFlagTeams_KeepWholeNamesCircularMedalsAndLargeDisclosures(int width, int textPercent)
    {
        var (context, page) = await OpenAsync(width, 1000, false, "/leaderboard?group=flags");
        await using var _ = context;
        await page.EvaluateAsync("percent => document.documentElement.style.fontSize = `${percent}%`", textPercent);
        var summary = page.Locator(".flag-team summary").First;
        await summary.FocusAsync();
        await page.Keyboard.PressAsync("Space");
        await Assertions.Expect(page.Locator(".flag-team").First).ToHaveAttributeAsync("open", "");
        await Assertions.Expect(summary).ToBeFocusedAsync();
        await page.Locator(".flag-team-name > span:last-child").First.EvaluateAsync("name => name.textContent = 'Liechtenstein'");
        await page.Locator(".flag-athlete-name").First.EvaluateAsync("name => name.firstChild.textContent = 'Alexandria Montgomery'");
        var brokenWords = await page.Locator(".flag-team[open] :is(.flag-team-name > span:last-child, .flag-athlete-name)").EvaluateAllAsync<string[]>("""
            names => names.flatMap(name => {
                const node = name.firstChild;
                return [...node.textContent.matchAll(/\p{Letter}+/gu)].flatMap(word => {
                    const range = document.createRange();
                    range.setStart(node, word.index);
                    range.setEnd(node, word.index + word[0].length);
                    return [...range.getClientRects()].filter(rect => rect.width && rect.height).length > 1 ? [word[0]] : [];
                });
            })
            """);
        Assert.Empty(brokenWords);
        var dimensions = await summary.EvaluateAsync<double[]>("""
            summary => {
                const box = summary.getBoundingClientRect();
                const medal = summary.querySelector('.flag-team-rank').getBoundingClientRect();
                return [box.width, box.height, Math.abs(medal.width - medal.height)];
            }
            """);
        Assert.True(dimensions[0] >= 44 && dimensions[1] >= 44, "The whole summary is the disclosure action.");
        Assert.InRange(dimensions[2], 0, 1);
        await ExpectNoHorizontalOverflowAsync(page);
    }

    [Theory]
    [InlineData(320)]
    [InlineData(390)]
    [InlineData(481)]
    [InlineData(769)]
    [InlineData(1024)]
    public async Task EnlargedText_KeepsRankingTabsReadableAndSearchFocusVisible(int width)
    {
        var (context, page) = await OpenAsync(width, 900, false);
        await using var _ = context;
        await page.SetRootFontSizeAsync(200);
        await AssertSearchLineBoxAndFocusAsync(page);
        foreach (var view in new[] { "ultimate", "pheno" })
        {
            await page.Locator($"label[for='view-{view}']").ClickAsync();
            var issues = await page.Locator(".leaderboard-view-switcher :is(.view-badge, .view-switcher-label)").EvaluateAllAsync<string[]>("""
                labels => labels.flatMap(label => {
                    const box = label.getBoundingClientRect();
                    // Phones keep the Ranking label for screen readers only.
                    if (label.matches('.view-switcher-label') && box.width <= 1) return [];
                    const issues = [];
                    if (label.matches('.view-badge') && (box.width < 44 || box.height < 44) || box.right > innerWidth + 1) issues.push(label.textContent);
                    const walker = document.createTreeWalker(label, NodeFilter.SHOW_TEXT);
                    while (walker.nextNode()) {
                        const node = walker.currentNode;
                        for (const word of node.textContent.matchAll(/\p{Letter}+/gu)) {
                            const range = document.createRange();
                            range.setStart(node, word.index);
                            range.setEnd(node, word.index + word[0].length);
                            const rects = [...range.getClientRects()].filter(rect => rect.width && rect.height);
                            if (rects.length > 1 || rects.some(rect => rect.left < box.left - 1 || rect.right > box.right + 1)) issues.push(word[0]);
                        }
                    }
                    return issues;
                })
                """);
            Assert.Empty(issues);
        }
        await ExpectNoHorizontalOverflowAsync(page);
    }

    private static async Task AssertSearchLineBoxAndFocusAsync(IPage page)
    {
        var sizing = await page.Locator("#athleteSearch").EvaluateAsync<double[]>("""
            input => {
                const style = getComputedStyle(input);
                return [input.clientHeight - parseFloat(style.paddingTop) - parseFloat(style.paddingBottom), parseFloat(style.lineHeight)];
            }
            """);
        Assert.True(sizing[0] >= sizing[1] - 1, $"Search has {sizing[0]}px for its {sizing[1]}px line box.");
        await page.Locator("#athleteSearch").FocusAsync();
        await Assertions.Expect(page.Locator("#athleteSearch")).ToHaveCSSAsync("border-color", "rgb(8, 118, 133)");
        await Assertions.Expect(page.Locator(".search-icon")).ToHaveCSSAsync("color", "rgb(8, 118, 133)");
    }

    [Theory]
    [InlineData("ultimate")]
    [InlineData("bortz")]
    [InlineData("pheno")]
    [InlineData("crowd")]
    [InlineData("improvement")]
    [InlineData("bortz-improvement")]
    public async Task EnlargedColumnLabels_KeepTheirWordsInsideTheirAssociatedColumns(string view)
    {
        var (context, page) = await OpenAsync(481, 900, false, $"/leaderboard?view={view}");
        await using var _ = context;
        await page.EvaluateAsync("() => document.documentElement.style.fontSize = '200%'");
        foreach (var width in new[] { 481, 901, 1100 })
        {
            await page.SetViewportSizeAndWaitForLayoutAsync(width, 900);
            var overflow = await page.Locator(".leaderboard table thead th").EvaluateAllAsync<string[]>("""
                heads => heads.flatMap(head => {
                    const box = head.getBoundingClientRect();
                    if (!box.width) return [];
                    const range = document.createRange();
                    range.selectNodeContents(head);
                    return [...range.getClientRects()].filter(rect => rect.width && (rect.left < box.left - 1 || rect.right > box.right + 1))
                        .map(() => head.textContent.trim());
                })
                """);
            Assert.True(overflow.Length == 0, $"{view} at {width}px: {string.Join(", ", overflow)}");
            Assert.True(await page.GetByRole(AriaRole.Columnheader).CountAsync() >= 3, "The ranking keeps its accessible column headers.");
            await ExpectNoHorizontalOverflowAsync(page);
        }
    }

    [Theory]
    [InlineData(390, false)]
    [InlineData(390, true)]
    [InlineData(1024, true)]
    [InlineData(1366, false)]
    public async Task AthleteMedals_KeepTheTintOnAlternatingRowsAfterSearch(int width, bool dark)
    {
        var (context, page) = await OpenAsync(width, 844, dark);
        await using var _ = context;
        var search = page.Locator("#athleteSearch");
        var silver = page.Locator("#rank-2");
        await Assertions.Expect(silver).ToBeVisibleAsync();
        var tint = await silver.EvaluateAsync<string>("row => getComputedStyle(row).backgroundImage");
        Assert.StartsWith("linear-gradient(", tint);

        // The medal follows the athlete, the stripe follows the visible row.
        const string background = "row => getComputedStyle(row).backgroundColor";
        var first = await page.Locator("#rank-1").EvaluateAsync<string>(background);
        var second = await silver.EvaluateAsync<string>(background);
        Assert.NotEqual(first, second);
        await search.FillAsync(await silver.Locator(".athlete-name").InnerTextAsync());
        await Assertions.Expect(page.Locator("#athleteLeaderboard tbody tr[data-athlete-name]:visible").First).ToHaveIdAsync("rank-2");
        await Assertions.Expect(silver).ToHaveCSSAsync("background-color", first);
        await Assertions.Expect(silver).ToHaveCSSAsync("background-image", tint);

        await search.FillAsync("zzzz-no-athlete");
        await Assertions.Expect(page.Locator(".no-results")).ToBeVisibleAsync();
        await search.FillAsync("");
        await Assertions.Expect(silver).ToHaveCSSAsync("background-color", second);
        await Assertions.Expect(silver).ToHaveCSSAsync("background-image", tint);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FlagMedals_FollowTheRankBeforeHydrationAndThroughSearch(bool javaScript)
    {
        await using var context = await NewContextAsync(Browser, App, new() { JavaScriptEnabled = javaScript });
        var page = await context.NewPageAsync();
        foreach (var rank in new[] { "2", "4", "" })
        {
            await page.GotoAsync("/leaderboard?group=flags");
            if (javaScript) await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
            var team = page.Locator($".flag-team:has(.flag-team-rank[data-rank='{rank}'])").First;
            var flag = (await team.GetAttributeAsync("data-flag"))!;
            var id = (await team.GetAttributeAsync("id"))!;
            if (javaScript)
                await page.Locator("#athleteSearch").FillAsync(flag);
            var medal = page.Locator($"#{id} .flag-team-rank");
            await Assertions.Expect(medal).ToHaveAttributeAsync("data-rank", rank);
            await Assertions.Expect(medal).ToHaveCSSAsync("background-color", rank == "2" ? "rgb(201, 210, 218)" : "rgba(0, 0, 0, 0)");
        }
    }
}
