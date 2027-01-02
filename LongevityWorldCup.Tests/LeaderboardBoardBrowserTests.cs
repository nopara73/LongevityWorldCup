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
    private async Task<(IBrowserContext Context, IPage Page)> OpenAsync(int width, int height, bool dark, string path = "/leaderboard", bool hasTouch = false, bool scrollFixture = false)
    {
        var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            HasTouch = hasTouch,
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light,
            ReducedMotion = ReducedMotion.Reduce
        });
        if (scrollFixture) await RouteScrollableBoardAsync(context);
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, path);
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        return (context, page);
    }

    // Leave a full viewport below row 45 even on desktop, without laying out the whole directory.
    private Task RouteScrollableBoardAsync(IBrowserContext context) =>
        RouteAthleteFixtureAsync(context, athletes =>
        {
            while (athletes.Count > 80) athletes.RemoveAt(athletes.Count - 1);
        });

    [Theory]
    [InlineData(900, 100, 1440)]
    [InlineData(1024, 100, 768)]
    [InlineData(844, 100, 390)]
    [InlineData(900, 200, 1440, 1100, 901, 769)]
    [InlineData(900, 200, 481, 480)]
    [InlineData(844, 200, 390)]
    public async Task ColumnHeads_StayUnderTheDockedToolsWhileRowsScroll(int height, int textPercent, params int[] widths)
    {
        var (context, page) = await OpenAsync(widths[0], height, dark: false, scrollFixture: true);
        await using var _ = context;
        if (textPercent != 100) await page.SetRootFontSizeAsync(textPercent);

        foreach (var width in widths)
        {
            if (width != widths[0]) await page.SetViewportSizeAndWaitForLayoutAsync(width, height);
            await page.Locator("#athleteLeaderboard tbody tr:nth-child(40)").EvaluateAsync(
                "row => scrollTo({ top: row.getBoundingClientRect().top + scrollY - 300, behavior: 'instant' })");
            // When the enlarged tools no longer fit, the headings can dock directly under the site header.
            await page.WaitForFunctionAsync(DockedToolsAndHeadsAreStacked, textPercent == 100);
            var exposed = await page.Locator("#athleteLeaderboard thead th").Nth(1).EvaluateAsync<bool>("""
                head => {
                    const box = head.getBoundingClientRect();
                    return head.contains(document.elementFromPoint(box.left + box.width / 2, box.top + box.height / 2));
                }
                """);
            Assert.True(exposed, $"A row covered the heading at {width}x{height}, {textPercent}% text.");
        }
    }

    [Theory]
    [InlineData(1440)]
    [InlineData(769)]
    [InlineData(390)]
    public async Task FontEnlargement_RefreshesTheStickyOffsetBeforeResizeObservers(int width)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 900 },
            ReducedMotion = ReducedMotion.Reduce
        });
        await RouteScrollableBoardAsync(context);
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
        var (context, page) = await OpenAsync(width, width == 390 ? 844 : 900, dark: rail, scrollFixture: true);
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
                for (const key of ['ArrowDown', 'Enter', 'Escape'])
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

        // Submit a selected query without opening an athlete.
        await search.SelectTextAsync();
        await search.PressAsync("Enter");
        await Assertions.Expect(names.First).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
        await page.Keyboard.PressAsync("ArrowUp");
        await Assertions.Expect(search).ToBeFocusedAsync();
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
        var (context, page) = await OpenAsync(width, height, dark: false, scrollFixture: true);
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
            // A phone held sideways docks the tools in the header's own row.
            if (dock.classList.contains('fits-header'))
                return box.top >= -1 && box.bottom <= headerBottom + 1 && Math.abs(head.getBoundingClientRect().top - headerBottom) <= 1;
            return Math.abs(box.top - headerBottom) <= 1 && Math.abs(head.getBoundingClientRect().top - box.bottom) <= 1;
        }
        """;

    [Theory]
    [InlineData(390, 844, false, "/")]
    [InlineData(768, 1024, true, "/leaderboard?sort=name")]
    public async Task NoResults_ShowAllRestoresTheRowsAndReturnsKeyboardFocus(int width, int height, bool dark, string path)
    {
        var (context, page) = await OpenAsync(width, height, dark, path);
        await using var _ = context;
        var rows = page.Locator("#athleteLeaderboard tbody tr[data-athlete-name]:visible");
        var firstName = await rows.First.GetAttributeAsync("data-athlete-name");
        var search = page.Locator("#athleteSearch");
        await search.FillAsync("zzqx");
        var state = page.Locator(".no-results-empty-state");
        await Assertions.Expect(state).ToBeVisibleAsync();
        await Assertions.Expect(state.Locator(".show-all-athletes-btn")).ToHaveAccessibleNameAsync("Clear search");
        await Assertions.Expect(rows).ToHaveCountAsync(0);
        if (width == 390)
        {
            await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
            await state.EvaluateAsync("e => e.scrollIntoView({ block: 'center', behavior: 'instant' })");
        }
        await page.Locator(".show-all-athletes-btn").PressAsync("Enter");
        await Assertions.Expect(state).ToHaveCountAsync(0);
        await Assertions.Expect(search).ToBeFocusedAsync();
        await Assertions.Expect(search).ToBeInViewportAsync(new() { Ratio = .99f });
        await Assertions.Expect(search).ToHaveValueAsync("");
        await Assertions.Expect(rows.First).ToHaveAttributeAsync("data-athlete-name", firstName!);
        await ExpectNoHorizontalOverflowAsync(page);
    }

    [Fact]
    public async Task NoResults_TappingClearKeepsTheFirstAthleteInViewWithoutReopeningTheKeyboard()
    {
        var (context, page) = await OpenAsync(320, 640, dark: false, hasTouch: true);
        await using var _ = context;
        await page.SetRootFontSizeAsync(175);
        var search = page.Locator("#athleteSearch");
        await search.TapAsync();
        await page.Keyboard.TypeAsync("zzqx");
        var clear = page.Locator(".no-results-empty-state .show-all-athletes-btn");
        await Assertions.Expect(clear).ToBeVisibleAsync();
        // Scroll far enough to expose the footer below the empty board.
        await clear.EvaluateAsync("b => scrollBy({ top: b.getBoundingClientRect().top - innerHeight / 3, behavior: 'instant' })");
        await Assertions.Expect(page.Locator("footer")).ToBeInViewportAsync();
        await clear.TapAsync();

        await Assertions.Expect(search).ToHaveValueAsync("");
        await Assertions.Expect(search).Not.ToBeFocusedAsync();
        await Assertions.Expect(page.Locator("#rank-1 a.athlete-name")).ToBeInViewportAsync(new() { Ratio = 1 });
    }

    [Theory]
    [InlineData(320, 100)]
    [InlineData(320, 200)]
    [InlineData(769, 200)]
    public async Task ExpandedFlagTeams_KeepWholeNamesAndLargeDisclosures(int width, int textPercent)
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
        var box = await summary.BoundingBoxAsync();
        Assert.NotNull(box);
        Assert.True(box.Width >= 44 && box.Height >= 44, "The whole summary is the disclosure action.");
        await ExpectNoHorizontalOverflowAsync(page);
    }

    [Theory]
    [InlineData(320)]
    [InlineData(769)]
    [InlineData(1024)]
    public async Task EnlargedText_KeepsRankingTabsReadableAndSearchFocusVisible(int width)
    {
        var (context, page) = await OpenAsync(width, 900, false, scrollFixture: true);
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
        var search = page.Locator("#athleteSearch");
        var restingBorder = await search.EvaluateAsync<string>("field => getComputedStyle(field).borderColor");
        await search.FocusAsync();
        await Assertions.Expect(search).ToBeFocusedAsync();
        await Assertions.Expect(search).Not.ToHaveCSSAsync("border-color", restingBorder);
    }

    [Theory]
    [InlineData("ultimate")]
    [InlineData("crowd")]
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
}
