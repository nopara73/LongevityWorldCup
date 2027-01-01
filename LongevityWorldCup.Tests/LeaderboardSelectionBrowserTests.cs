using Microsoft.Playwright;
using System.Text.Json.Nodes;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadC)]
public sealed class LeaderboardSelectionBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    internal static async Task AssertMastheadContainerBoundaryAsync(IPage page, ResponsiveContainerCondition[] conditions)
    {
        var condition = Assert.Single(conditions);
        Assert.Equal("league-masthead", condition.Name);
        Assert.Equal("max", condition.Bound);
        Assert.Equal("rem", condition.Unit);
        await NavigateAndSettleAsync(page, "/league/millennials");
        var masthead = page.Locator("main[data-league] .leaderboard-masthead");
        var threshold = condition.Value * await page.EvaluateAsync<double>("parseFloat(getComputedStyle(document.documentElement).fontSize)");
        foreach (var delta in condition.BoundaryOffsets)
        {
            var width = threshold + delta;
            var measurements = await masthead.EvaluateAsync<double[]>("""
                async (masthead, width) => {
                    Object.assign(masthead.style, { boxSizing: 'content-box', width: width + 'px' });
                    await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                    const title = masthead.querySelector('#leaderboardLeagueTitle').getBoundingClientRect();
                    const emblem = masthead.querySelector('.league-emblem').getBoundingClientRect();
                    return [parseFloat(getComputedStyle(masthead).width), title.top - emblem.bottom,
                        Math.max(0, masthead.scrollWidth - masthead.clientWidth)];
                }
                """, width);
            Assert.Equal(width, measurements[0], 1);
            Assert.Equal(width <= threshold, measurements[1] >= 0);
            Assert.InRange(measurements[2], 0, 1);
        }
    }

    [Theory]
    [InlineData(1440, true, "/leaderboard")]
    [InlineData(390, true, "/leaderboard")]
    [InlineData(390, false, "/leaderboard")]
    [InlineData(1440, true, "/")]
    [InlineData(390, true, "/")]
    [InlineData(390, false, "/")]
    public async Task FilteredLeague_KeepsItsIdentityAcrossClocksAndInitialRendering(int width, bool javaScript, string path)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 900 },
            ReducedMotion = ReducedMotion.Reduce,
            JavaScriptEnabled = javaScript
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync(path + "?filters=hungary,women%27s&view=pheno");
        if (javaScript)
            await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        var heading = page.Locator("#leaderboardLeagueTitle");
        await Assertions.Expect(heading).ToHaveCountAsync(1);
        var slot = path == "/leaderboard" ? ".leaderboard-masthead" : ".leaderboard-identity";
        await Assertions.Expect(page.Locator($"{slot} #leaderboardLeagueTitle")).ToBeVisibleAsync();
        await Assertions.Expect(heading).ToHaveTextAsync("Hungary Women's League");
        await Assertions.Expect(heading).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator(".collapsed-title")).ToHaveTextAsync("HUNGARY WOMEN'S LEAGUE");
        if (path == "/leaderboard")
        {
            Assert.Equal("Hungary Women's League · Pheno Age | Longevity World Cup", await page.TitleAsync());
            var emblem = page.Locator("main[data-league] .league-emblem");
            await Assertions.Expect(emblem.Locator(".league-emblem-mark.fa-venus")).ToBeVisibleAsync();
            var flag = emblem.Locator(".league-emblem-badge.fi-hu");
            await Assertions.Expect(flag).ToBeVisibleAsync();
            Assert.Contains("hu.svg", await flag.EvaluateAsync<string>("e => getComputedStyle(e).backgroundImage"));
        }
        Assert.False(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth > innerWidth"));
        var output = Environment.GetEnvironmentVariable("LWC_LEAGUE_SCREENSHOTS");
        if (!string.IsNullOrEmpty(output))
        {
            Directory.CreateDirectory(output);
            await page.Locator(".leaderboard-controls").ScrollIntoViewIfNeededAsync();
            await page.ScreenshotAsync(new() { Path = Path.Combine(output, $"league-{width}-{javaScript}-{(path == "/" ? "home" : "full")}.png") });
        }
        if (!javaScript) return;

        await page.Locator("label[for=view-bortz]").ClickAsync();
        await Assertions.Expect(heading).ToHaveTextAsync("Hungary Women's League");
        if (path == "/leaderboard")
            await Assertions.Expect(page).ToHaveTitleAsync("Hungary Women's League · Bortz Age | Longevity World Cup");
        await page.Locator("#athleteSearch").FillAsync("nobody-matches-this-phrase");
        await Assertions.Expect(page.Locator("#leaderboardResultCount")).ToHaveTextAsync("0 athletes");
        await Assertions.Expect(heading).ToHaveTextAsync("Hungary Women's League");
        await page.Locator("#clearLeaderboardSelection").ClickAsync();
        await Assertions.Expect(page.Locator("#restoreLeaderboardSelection")).ToBeFocusedAsync();
        await Assertions.Expect(heading).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator(".collapsed-title")).ToHaveTextAsync("ULTIMATE LEAGUE");
    }

    [Theory]
    [InlineData(1440, false)]
    [InlineData(390, true)]
    public async Task FlagLeagueEmblems_ShowBothCompleteFlags(int width, bool javaScript)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 900 }, JavaScriptEnabled = javaScript
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard?filters=cyberspace,hungary");
        if (javaScript)
            await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");

        var mark = page.Locator(".league-emblem-mark.fi-cyberspace");
        var badge = page.Locator(".league-emblem-badge.fi-hu");
        await Assertions.Expect(page.Locator(".league-emblem")).ToHaveAttributeAsync("data-share-card", "generic");
        // The sidebar lists Hungary first by popularity. Hydration must keep
        // the shared link's chips in the same order as the two flags.
        var chips = page.Locator(".leaderboard-selection-chip");
        await Assertions.Expect(chips.First).ToHaveAttributeAsync("data-chip-key", "flag:Cyberspace");
        await Assertions.Expect(chips.Last).ToHaveAttributeAsync("data-chip-key", "flag:Hungary");
        await Assertions.Expect(mark).ToHaveCSSAsync("background-image", new System.Text.RegularExpressions.Regex(@"/assets/flags/cyberspace\.svg"));
        var first = await mark.BoundingBoxAsync();
        var second = await badge.BoundingBoxAsync();
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.True(first.Width > 0 && first.Height > 0 && second.Width > 0 && second.Height > 0);
        Assert.True(first.X + first.Width <= second.X || first.Y + first.Height <= second.Y, "The badge obscures the first flag.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LeagueMasthead_ChangesOnlyForTheChosenLeague(bool reduced)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1440, Height = 900 },
            ReducedMotion = reduced ? ReducedMotion.Reduce : ReducedMotion.NoPreference
        });
        await context.AddInitScriptAsync("""
            window.mastheadAnimations = 0;
            const animate = Element.prototype.animate;
            Element.prototype.animate = function(...args) {
                if (this.matches('.league-emblem, #leaderboardLeagueTitle')) window.mastheadAnimations++;
                return animate.apply(this, args);
            };
            """);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard?filters=gen%20x,men%27s");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        var emblem = page.Locator("main[data-league] .league-emblem");
        await Assertions.Expect(emblem.Locator(".league-emblem-mark.fa-mars")).ToBeVisibleAsync();
        await Assertions.Expect(emblem.Locator(".league-emblem-badge.fa-desktop")).ToBeVisibleAsync();
        Assert.Equal(0, await page.EvaluateAsync<int>("window.mastheadAnimations"));
        await page.GetByRole(AriaRole.Button, new() { Name = "Remove Men's filter", Exact = true }).ClickAsync();
        await Assertions.Expect(emblem.Locator(".league-emblem-mark.fa-desktop")).ToBeVisibleAsync();
        await Assertions.Expect(emblem.Locator(".league-emblem-badge")).ToHaveCountAsync(0);
        Assert.Equal(reduced ? 0 : 2, await page.EvaluateAsync<int>("window.mastheadAnimations"));

        // Searching, changing the clock and restoring native controls must
        // preserve the mark and must not replay the visitor's last choice.
        await page.EvaluateAsync("""
            window.leagueControls = [...document.querySelectorAll(
                '.league-emblem-mark, #leaderboardLeagueTitle, #leaderboardTitle [data-lwc-share], .leaderboard-selection-chip')]
            """);
        await page.Locator("#athleteSearch").FillAsync("a");
        await page.WaitForFunctionAsync("() => new URL(location.href).searchParams.get('search') === 'a'");
        await page.Locator("label[for=view-pheno]").ClickAsync();
        await Assertions.Expect(page.Locator("#view-pheno")).ToBeCheckedAsync();
        Assert.True(await page.EvaluateAsync<bool>("leagueControls.length === 4 && leagueControls.every(e => e.isConnected)"));
        await page.EvaluateAsync("""
            () => {
                document.querySelector('input[name=generation][value="Gen X"]').checked = false;
                document.querySelector('input[name=generation][value="Millennials"]').checked = true;
                window.dispatchEvent(new PageTransitionEvent('pageshow'));
            }
            """);
        await Assertions.Expect(emblem.Locator(".league-emblem-mark.fa-laptop")).ToBeVisibleAsync();
        Assert.Equal(reduced ? 0 : 2, await page.EvaluateAsync<int>("window.mastheadAnimations"));
    }

    [Fact]
    public async Task LeagueMasthead_ReservesShareButtonSpaceBeforeMount()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 360, Height = 800 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/flag/live-long-enough-to-live-forever");
        var sizes = await page.Locator("#leaderboardTitle [data-lwc-share]").EvaluateAsync<double[]>("""
            share => {
                const host = share.parentElement;
                const title = document.getElementById('leaderboardLeagueTitle');
                share.remove();
                const pending = title.getBoundingClientRect();
                host.append(share);
                const ready = title.getBoundingClientRect();
                return [pending.width, ready.width, pending.height, ready.height];
            }
            """);
        Assert.Equal(sizes[0], sizes[1], 1);
        Assert.Equal(sizes[2], sizes[3], 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClearingLeagueByKeyboard_KeepsTheNextControlInView(bool clearAll)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 195, Height = 422 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/leaderboard?filters=cyberspace,hungary");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        var chips = page.Locator(".leaderboard-selection-chip");
        if (clearAll)
            await page.Locator("#clearLeaderboardSelection").PressAsync("Enter");
        else
        {
            await chips.Last.PressAsync("Enter");
            await Assertions.Expect(chips).ToHaveCountAsync(1);
            await Assertions.Expect(chips).ToBeFocusedAsync();
            await Assertions.Expect(page.Locator("#clearLeaderboardSelection")).ToBeHiddenAsync();
            await page.Keyboard.PressAsync("Enter");
        }
        await Assertions.Expect(chips).ToHaveCountAsync(0);
        var target = page.Locator(clearAll ? "#restoreLeaderboardSelection" : ".sidebar-toggle");
        await Assertions.Expect(target).ToBeFocusedAsync();
        await Assertions.Expect(target).ToBeInViewportAsync(new() { Ratio = 1 });
        Assert.True(await target.EvaluateAsync<bool>("""
            e => {
                const r = e.getBoundingClientRect();
                return e.contains(document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2));
            }
            """));
    }

    [Theory]
    [InlineData(1280, false)]
    [InlineData(390, false)]
    [InlineData(390, true)]
    public async Task ClearAndItsWayBack_DoOneThingPerGesture(int width, bool sheet)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/leaderboard?filters=women%27s,amateur&view=pheno");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        if (sheet)
        {
            await page.Locator(".sidebar-toggle").ClickAsync();
            await Assertions.Expect(page.Locator(".sidebar-panel")).Not.ToHaveAttributeAsync("inert", "");
        }
        var chips = page.Locator(".leaderboard-selection-chip");
        await Assertions.Expect(chips).ToHaveCountAsync(3);
        // The clear and its way back trade places, so the second press of a
        // double click and a held key's repeats land on the other one.
        var clear = page.Locator(sheet ? "#clearSidebarFiltersBtn" : "#clearLeaderboardSelection");
        var back = page.Locator(sheet ? "#restoreSidebarSelection" : "#restoreLeaderboardSelection");
        await clear.DblClickAsync();
        await Assertions.Expect(chips).ToHaveCountAsync(0);
        await Assertions.Expect(back).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Control+z");
        await Assertions.Expect(chips).ToHaveCountAsync(3);
        await Assertions.Expect(clear).ToBeFocusedAsync();
        await HoldKeyAsync(page, "Enter");
        await Assertions.Expect(chips).ToHaveCountAsync(0);
        await Assertions.Expect(back).ToBeFocusedAsync();
        await HoldKeyAsync(page, "Enter");
        await Assertions.Expect(chips).ToHaveCountAsync(3);
        await Assertions.Expect(clear).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(back).ToBeFocusedAsync();
        await back.DblClickAsync();
        await Assertions.Expect(chips).ToHaveCountAsync(3);
        await Assertions.Expect(back).ToBeHiddenAsync();
    }

    // Four keydowns: the first press and three repeats.
    private static async Task HoldKeyAsync(IPage page, string key)
    {
        for (var i = 0; i < 4; i++)
            await page.Keyboard.DownAsync(key);
        await page.Keyboard.UpAsync(key);
    }

    [Theory]
    [InlineData(195, 100)]
    [InlineData(390, 200)]
    public async Task ConstrainedMasthead_PutsTheLeagueNameUnderItsEmblem(int width, int textPercent)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 422 }, JavaScriptEnabled = false
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/league/silent-generation");
        await page.EvaluateAsync("size => document.documentElement.style.fontSize = size + '%'", textPercent);
        var masthead = page.Locator("main[data-league] .leaderboard-masthead");
        await Assertions.Expect(masthead.Locator(".league-emblem-mark")).ToBeVisibleAsync();
        Assert.True(await masthead.EvaluateAsync<bool>("""
            e => {
                const title = e.querySelector('#leaderboardLeagueTitle').getBoundingClientRect();
                const emblem = e.querySelector('.league-emblem').getBoundingClientRect();
                return title.top >= emblem.bottom && Math.abs(title.left - e.getBoundingClientRect().left) <= 1 && e.scrollWidth <= e.clientWidth + 1;
            }
            """));
    }

    [Theory]
    [InlineData(1440)]
    [InlineData(390)]
    public async Task EnlargedType_KeepsTheProTrophyAndDivisionMarkInsideTheirTiles(int width)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard?filters=professional,men%27s");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await page.EvaluateAsync("async () => { document.documentElement.style.fontSize = '200%'; await document.fonts.ready; }");
        Assert.True(await page.Locator(".league-emblem").EvaluateAsync<bool>("""
            e => {
                const tile = e.getBoundingClientRect();
                const mark = e.querySelector('.league-emblem-mark.fa-trophy').getBoundingClientRect();
                const badge = e.querySelector('.league-emblem-badge.fa-mars');
                return mark.left >= tile.left - 1 && mark.right <= tile.right + 1 &&
                    mark.top >= tile.top - 1 && mark.bottom <= tile.bottom + 1 && badge.scrollWidth <= badge.clientWidth + 1;
            }
            """));
    }

    [Fact]
    public async Task SmallLeague_EndsAtItsTableAndRetainsTheFilterButton()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1440, Height = 900 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/league/silent-generation");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await Assertions.Expect(page.Locator(".league-emblem-mark.fa-radio")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator(".collapsed-title")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator(".sidebar-rail")).ToBeVisibleAsync();
        await page.WaitForFunctionAsync("""
            () => {
                const board = document.querySelector('#athleteLeaderboard');
                return Math.abs(board.getBoundingClientRect().height - board.querySelector(':scope > table').getBoundingClientRect().height) <= 4;
            }
            """);
    }

    [Theory]
    [InlineData("ultimate", "ULTIMATE LEAGUE", 100)]
    [InlineData("pheno", "PHENO AGE LEAGUE", 100)]
    [InlineData("bortz-improvement", "BORTZ IMPROVEMENT LEAGUE", 100)]
    [InlineData("improvement", "PHENO IMPROVEMENT LEAGUE", 200)]
    public async Task ShortResults_KeepTheFullLeagueNameVisibleWithoutStretchingRows(string view, string title, int textPercent)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = 1280, Height = 844 }, ReducedMotion = ReducedMotion.Reduce });
        await context.AddInitScriptAsync("localStorage.setItem('gmaSkipAll','true')");
        await RouteSelectionRosterAsync(context);

        var page = await context.NewPageAsync();
        await page.GotoAsync(view == "ultimate" ? "/leaderboard" : $"/league/{view}");
        await page.EvaluateAsync("async percent => { document.documentElement.style.fontSize = percent + '%'; await document.fonts.ready; }", textPercent);
        await Assertions.Expect(page.Locator(".leaderboard-selection-chip")).ToHaveCountAsync(view == "ultimate" ? 0 : 1);
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        var originalCount = await Rows(page).CountAsync();
        var name = (await Rows(page).First.GetAttributeAsync("data-athlete-name"))!;
        var row = Rows(page).Filter(new() { Has = page.Locator(".athlete-name").Filter(new() { HasText = name }) }).First;
        var originalHeight = (await row.BoundingBoxAsync())!.Height;
        await page.Locator("#athleteSearch").FillAsync(name);
        await Assertions.Expect(Rows(page)).ToHaveCountAsync(1);
        await AssertVisibleRailAsync(page, title);
        Assert.InRange(Math.Abs((await Rows(page).BoundingBoxAsync())!.Height - originalHeight), 0, 1);

        if (view is "pheno" or "improvement")
        {
            await page.SetViewportSizeAsync(800, 844);
            await AssertVisibleRailAsync(page, title);
            await page.SetViewportSizeAsync(390, 844);
            await Assertions.Expect(page.Locator(".collapsed-title")).ToBeHiddenAsync();
            await page.WaitForFunctionAsync("() => !document.querySelector('.leaderboard').style.getPropertyValue('--leaderboard-title-height')");
            await page.WaitForFunctionAsync(
                """
                () => {
                    const frame = document.querySelector('.leaderboard').getBoundingClientRect();
                    const table = document.querySelector('.leaderboard > table').getBoundingClientRect();
                    return Math.abs(frame.height - table.height) <= 2.5;
                }
                """);
            await page.SetViewportSizeAsync(1280, 844);
            await AssertVisibleRailAsync(page, title);
        }

        await page.Locator("#athleteSearch").FillAsync("nobody-matches-this-phrase");
        await Assertions.Expect(page.Locator("#leaderboardResultCount")).ToHaveTextAsync("0 athletes");
        await AssertVisibleRailAsync(page, title);
        await page.Locator("#athleteSearch").FillAsync("");
        await Assertions.Expect(Rows(page)).ToHaveCountAsync(originalCount);
        await AssertVisibleRailAsync(page, title);
    }

    private static Task AssertVisibleRailAsync(IPage page, string title) => page.WaitForFunctionAsync(
        """
        expected => {
            const title = document.querySelector('.collapsed-title');
            const rail = document.querySelector('.sidebar').getBoundingClientRect();
            const frame = document.querySelector('.leaderboard').getBoundingClientRect();
            const rect = title.getBoundingClientRect();
            return title.textContent.trim() === expected && rect.height > 0
                && rect.top >= rail.top && rect.bottom <= rail.bottom + 1
                && title.scrollHeight <= title.clientHeight + 1
                && Math.abs(frame.bottom - rail.bottom) <= 2
                && document.documentElement.scrollWidth <= innerWidth;
        }
        """, title);

    [Theory]
    [InlineData("/leaderboard", 0)]
    [InlineData("/league/bortz-improvement", 1)]
    [InlineData("/league/crowd", 1)]
    [InlineData("/league/amateur", 1)]
    [InlineData("/flag/hungary", 1)]
    [InlineData("/leaderboard?filters=women%27s,gen%20x&view=pheno", 3)]
    public async Task Searching_PreservesTheSelectedLeagueRanksThroughReloadAndClear(string path, int filterCount)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        await context.AddInitScriptAsync("localStorage.setItem('gmaSkipAll','true')");
        if (path == "/league/crowd")
        {
            await RouteAthleteFixtureAsync(context, athletes =>
            {
                foreach (var athlete in athletes.OfType<JsonObject>().Take(5))
                {
                    athlete["CrowdAge"] = 30;
                    athlete["CrowdCount"] = 150;
                }
            });
        }

        var page = await context.NewPageAsync();
        await page.GotoAsync(path, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await Assertions.Expect(page.Locator("#leaderboardResultCount")).ToHaveTextAsync(new System.Text.RegularExpressions.Regex(@"^\d+ athletes?$"));
        await Assertions.Expect(page.Locator(".leaderboard-selection-chip")).ToHaveCountAsync(filterCount);
        var initialCount = await Rows(page).CountAsync();
        Assert.True(initialCount > 1);
        var row = Rows(page).Nth(initialCount / 2);
        // Read the rendered rank and score of a result well below the fold.
        await row.ScrollIntoViewIfNeededAsync();
        await Assertions.Expect(row.Locator(".rank")).ToBeInViewportAsync();
        var name = (await row.GetAttributeAsync("data-athlete-name"))!;
        var rank = await row.Locator(".rank").InnerTextAsync();
        var metric = await row.Locator(".age-reduction").InnerTextAsync();
        var athleteLabel = (await row.Locator(".athlete-name").GetAttributeAsync("aria-label"))!;
        var targetRow = Rows(page).Filter(new() { Has = page.GetByRole(AriaRole.Link, new() { Name = athleteLabel, Exact = true }) });
        Assert.NotEqual("1", rank);

        await page.Locator("#athleteSearch").FillAsync(name);
        await Assertions.Expect(page.Locator(".leaderboard-selection-chip")).ToHaveCountAsync(filterCount + 1);
        var matchingCount = await Rows(page).CountAsync();
        Assert.InRange(matchingCount, 1, initialCount - 1);
        await Assertions.Expect(targetRow.Locator(".rank")).ToHaveTextAsync(rank);
        await Assertions.Expect(targetRow.Locator(".age-reduction")).ToHaveTextAsync(metric);
        await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await Assertions.Expect(page.Locator(".leaderboard-selection-chip")).ToHaveCountAsync(filterCount + 1);
        await Assertions.Expect(Rows(page)).ToHaveCountAsync(matchingCount);
        await Assertions.Expect(targetRow.Locator(".rank")).ToHaveTextAsync(rank);
        await Assertions.Expect(targetRow.Locator(".age-reduction")).ToHaveTextAsync(metric);

        await page.Locator("#athleteSearch").FillAsync("");
        await Assertions.Expect(Rows(page)).ToHaveCountAsync(initialCount);
        await Assertions.Expect(targetRow.Locator(".rank")).ToHaveTextAsync(rank);
        await Assertions.Expect(targetRow.Locator(".age-reduction")).ToHaveTextAsync(metric);
    }

    [Fact]
    public async Task SearchingByRank_UsesTheDisplayedRankAndRecomputesAfterAViewChange()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        await RouteSelectionRosterAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/league/pheno?search=quartz%20runner%202");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await Assertions.Expect(Rows(page)).ToHaveCountAsync(1);
        await Assertions.Expect(Rows(page).Locator(".rank")).ToHaveTextAsync("2");

        await page.Locator("#athleteSearch").FillAsync("quartz runner");
        await page.GetByRole(AriaRole.Button, new() { Name = "Remove Pheno age filter", Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator("#view-ultimate")).ToBeCheckedAsync();
        var ultimateRank = (await Rows(page).First.GetAttributeAsync("data-rank"))!;
        Assert.Equal("4", ultimateRank);
        await Assertions.Expect(Rows(page).Locator(".rank")).ToHaveTextAsync(ultimateRank);
        await page.Locator("#athleteSearch").FillAsync($"quartz runner {ultimateRank}");
        await Assertions.Expect(Rows(page)).ToHaveCountAsync(1);
        await Assertions.Expect(Rows(page).Locator(".rank")).ToHaveTextAsync(ultimateRank);
        await page.GotoAsync($"/league/pheno?search=quartz%20runner%20{ultimateRank}");
        await Assertions.Expect(page.Locator("#leaderboardResultCount")).ToHaveTextAsync("0 athletes");
    }

    [Fact]
    public async Task SearchingByDisplayedScore_PreservesItsPrecisionThroughReloadAndClear()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/league/pheno", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.Locator(".leaderboard-selection-chip")).ToHaveCountAsync(1);
        var row = Rows(page).Filter(new() { Has = page.Locator(".age-reduction").Filter(new() { HasTextRegex = new(@"\d+\.\d{2} years") }) }).First;
        var name = (await row.GetAttributeAsync("data-athlete-name"))!;
        var rank = await row.Locator(".rank").InnerTextAsync();
        var metric = await row.Locator(".age-reduction").InnerTextAsync();
        var label = (await row.Locator(".athlete-name").GetAttributeAsync("aria-label"))!;
        var target = Rows(page).Filter(new() { Has = page.GetByRole(AriaRole.Link, new() { Name = label, Exact = true }) });

        await page.Locator("#athleteSearch").FillAsync($"{name} {metric}");
        await Assertions.Expect(page.Locator(".leaderboard-selection-chip")).ToHaveCountAsync(2);
        await Assertions.Expect(target).ToHaveCountAsync(1);
        await Assertions.Expect(target.Locator(".rank")).ToHaveTextAsync(rank);
        await Assertions.Expect(target.Locator(".age-reduction")).ToHaveTextAsync(metric);
        await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.Locator(".leaderboard-selection-chip")).ToHaveCountAsync(2);
        await Assertions.Expect(target.Locator(".rank")).ToHaveTextAsync(rank);
        await Assertions.Expect(target.Locator(".age-reduction")).ToHaveTextAsync(metric);

        var oldScore = double.Parse(metric.Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture)
            .ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
        await page.Locator("#athleteSearch").FillAsync($"{name} {oldScore}");
        await Assertions.Expect(page.Locator(".leaderboard-selection-chip").Last).ToContainTextAsync(oldScore);
        await Assertions.Expect(target).ToHaveCountAsync(1);
        await page.Locator("#athleteSearch").FillAsync("");
        await Assertions.Expect(page.Locator(".leaderboard-selection-chip")).ToHaveCountAsync(1);
        await Assertions.Expect(target.Locator(".rank")).ToHaveTextAsync(rank);
        await Assertions.Expect(target.Locator(".age-reduction")).ToHaveTextAsync(metric);
    }

    [Fact]
    public async Task SidebarViewSwitch_UsesTheProposedCompetitionRanksDuringSearch()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        await RouteSelectionRosterAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard?search=quartz%20runner%202");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await Assertions.Expect(page.Locator("#leaderboardResultCount")).ToHaveTextAsync("0 athletes");
        await OpenSidebarAsync(page);
        var pheno = page.Locator("input[name=agingClockView][value=pheno]");
        await Assertions.Expect(pheno).ToBeVisibleAsync();
        await Assertions.Expect(pheno).ToBeEnabledAsync();
        await Assertions.Expect(pheno.Locator("..").Locator(".filter-count")).ToHaveTextAsync("1");
        await pheno.CheckAsync();
        await Assertions.Expect(page.Locator("#view-pheno")).ToBeCheckedAsync();
        await Assertions.Expect(Rows(page)).ToHaveCountAsync(1);
        await Assertions.Expect(Rows(page)).ToHaveAttributeAsync("data-athlete-name", "Quartz Runner");
        await Assertions.Expect(Rows(page).Locator(".rank")).ToHaveTextAsync("2");
        await Assertions.Expect(page.Locator("#athleteSearch")).ToHaveValueAsync("quartz runner 2");
        await page.ReloadAsync();
        await Assertions.Expect(page.Locator(".leaderboard-selection-chip")).ToHaveCountAsync(2);
        await Assertions.Expect(Rows(page).Locator(".rank")).ToHaveTextAsync("2");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DefaultLeaderboard_InitializesClockCountsAndPreservesDirectLinks(bool profileLink)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        var path = profileLink ? "/leaderboard?athlete=michael-lustgarten" : "/leaderboard?utm_source=rank-link#rank-37";
        await page.GotoAsync(path, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        if (profileLink)
        {
            await Assertions.Expect(page.Locator("#detailsModal")).ToBeVisibleAsync();
            await page.Locator("#closeAthleteDetailsModal").ClickAsync();
            await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
            Assert.Equal("/leaderboard", new Uri(page.Url).AbsolutePath);
        }
        var pheno = page.Locator("label[data-aging-clock-view=pheno]");
        var bortz = page.Locator("label[data-aging-clock-view=bortz]");
        await Assertions.Expect(pheno.Locator(".filter-count")).ToHaveTextAsync((await Rows(page).CountAsync()).ToString());
        // These counts are initialized even while their sidebar is collapsed.
        Assert.True(int.Parse((await bortz.Locator(".filter-count").TextContentAsync())!) > 0);
        if (!profileLink) Assert.Equal(path, new Uri(page.Url).PathAndQuery + new Uri(page.Url).Fragment);
    }

    [Fact]
    public async Task SidebarMultiSelect_CanChangeTheRankOfAnAlreadyMatchingAthlete()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        await RouteSelectionRosterAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard?filters=open&search=quartz%20runner");
        await Assertions.Expect(page.Locator(".leaderboard-selection-chip")).ToHaveCountAsync(2);
        await Assertions.Expect(Rows(page)).ToHaveCountAsync(1);
        var originalRank = await Rows(page).Locator(".rank").InnerTextAsync();
        await page.Locator(".sidebar-toggle").ClickAsync();
        var women = page.Locator("input[name=division][value=\"Women's\"]");
        await Assertions.Expect(women.Locator("..").Locator(".filter-count")).ToHaveTextAsync("0");
        await Assertions.Expect(women).ToBeEnabledAsync();
        await women.CheckAsync();
        await Assertions.Expect(page.Locator(".leaderboard-selection-chip")).ToHaveCountAsync(3);
        await Assertions.Expect(Rows(page)).ToHaveCountAsync(1);
        Assert.True(int.Parse(await Rows(page).Locator(".rank").InnerTextAsync()) > int.Parse(originalRank));
        var combinedRank = await Rows(page).Locator(".rank").InnerTextAsync();
        await page.ReloadAsync();
        await Assertions.Expect(page.Locator(".leaderboard-selection-chip")).ToHaveCountAsync(3);
        await Assertions.Expect(Rows(page).Locator(".rank")).ToHaveTextAsync(combinedRank);
    }

    [Fact]
    public async Task SidebarMultiSelect_HidesEmptyFlagsThatCannotChangeTheResult()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        await RouteSelectionRosterAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/league/pheno?search=cedar%20runner");
        await Assertions.Expect(Rows(page)).ToHaveCountAsync(1);
        await Assertions.Expect(Rows(page).Locator(".rank")).ToHaveTextAsync("1");
        await OpenSidebarAsync(page);
        var flags = page.Locator("#flag-filter-section input[name=flag]");
        Assert.True(await flags.CountAsync() > 1);
        await page.Locator("#flag-filter-section input:not(:disabled)").First.CheckAsync();
        await Assertions.Expect(page.Locator(".leaderboard-selection-chip")).ToHaveCountAsync(3);
        await OpenSidebarAsync(page);
        await Assertions.Expect(page.Locator("#flag-filter-section li:visible")).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator("#flag-filter-section input:not(:disabled)")).ToHaveCountAsync(1);
        await Assertions.Expect(Rows(page).Locator(".rank")).ToHaveTextAsync("1");

        // Clearing the search restores alternative members in the same group.
        await page.Locator("#athleteSearch").FillAsync("");
        await Assertions.Expect(page.Locator(".leaderboard-selection-chip")).ToHaveCountAsync(2);
        await Assertions.Expect(page.Locator("#flag-filter-section input:not(:disabled)")).ToHaveCountAsync(await flags.CountAsync());
    }

    [Theory]
    [InlineData("division", false)]
    [InlineData("flag", true)]
    [InlineData("generation", false)]
    [InlineData("leagueTrack", false)]
    public async Task SidebarMultiSelect_KeepsOtherMembersOfTheSameGroupAvailable(string group, bool docked)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        // Only flags need a long list to dock, and generations need the real disqualified cohort.
        if (group is "division" or "leagueTrack") await RouteSelectionRosterAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        if (docked)
        {
            await Rows(page).Nth(24).EvaluateAsync("row => row.scrollIntoView({ block: 'center', behavior: 'instant' })");
            await Assertions.Expect(page.Locator(".leaderboard-toolbar.is-docked:not(.is-away)")).ToBeVisibleAsync();
        }
        await OpenSidebarAsync(page);
        var options = page.Locator($"input[name={group}]");
        // A generation or flag may include unranked profiles in the footer.
        var results = Rows(page).Or(page.Locator(".leaderboard-archives tr:visible"));
        var first = options.Nth(0);
        var second = options.Nth(1);
        var firstCount = await ReadVisibleFilterCountAsync(first.Locator("..").Locator(".filter-count"));
        var secondCount = await ReadVisibleFilterCountAsync(second.Locator("..").Locator(".filter-count"));
        await first.CheckAsync();
        await Assertions.Expect(results).ToHaveCountAsync(firstCount);
        if (docked)
            await Assertions.Expect(page.Locator(".sidebar-toggle")).ToHaveAttributeAsync("aria-expanded", "false");
        // Applied filters close the docked desktop panel.
        await OpenSidebarAsync(page);
        await Assertions.Expect(second).ToBeEnabledAsync();
        await Assertions.Expect(second).ToBeVisibleAsync();
        await Assertions.Expect(second.Locator("..").Locator(".filter-count")).ToHaveTextAsync(secondCount.ToString());
        await second.CheckAsync();
        await Assertions.Expect(first).ToBeCheckedAsync();
        await Assertions.Expect(results).ToHaveCountAsync(firstCount + secondCount);
        if (group == "generation")
        {
            await Assertions.Expect(Rows(page)).ToHaveCountAsync(secondCount);
            await Assertions.Expect(page.Locator("#leaderboardResultCount")).ToHaveTextAsync($"{secondCount} ranked · {firstCount} disqualified");
            await Assertions.Expect(Rows(page).First.Locator(".rank")).ToHaveTextAsync("1");
        }
        if (group == "leagueTrack")
        {
            Assert.True(await Rows(page).EvaluateAllAsync<bool>("rows => rows.every(row => row.querySelector('.rank').textContent === row.dataset.rank)"));
        }
        await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await Assertions.Expect(page.Locator(".leaderboard-selection-chip")).ToHaveCountAsync(group == "leagueTrack" ? 0 : 2);
        await Assertions.Expect(results).ToHaveCountAsync(firstCount + secondCount);
    }

    [Fact]
    public async Task RemovingOneSelection_PreservesTheOthersAndTheSharedUrl()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        await context.AddInitScriptAsync("localStorage.setItem('gmaSkipAll','true')");
        var page = await context.NewPageAsync();
        await OpenFilteredAsync(page);
        var initialCount = await Rows(page).CountAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Remove Hungary filter", Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator(".leaderboard-selection-chip")).ToHaveCountAsync(2);
        Assert.True(await Rows(page).CountAsync() > initialCount);
        Assert.True(await page.Locator("input[name=division][value=\"Women's\"]").IsCheckedAsync());
        Assert.True(await page.Locator("#view-pheno").IsCheckedAsync());
        Assert.Contains("view=pheno", page.Url);
        Assert.DoesNotContain("hungary", page.Url);
        Assert.True(await page.Locator(".leaderboard-selection-chip").Last.EvaluateAsync<bool>("e=>e===document.activeElement"));

        await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await Assertions.Expect(page.Locator(".leaderboard-selection-chip")).ToHaveCountAsync(2);
        Assert.True(await page.Locator("#view-pheno").IsCheckedAsync());
        await page.GetByRole(AriaRole.Button, new() { Name = "Remove Pheno age filter", Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator(".leaderboard-selection-chip")).ToHaveCountAsync(1);
        Assert.True(await page.Locator("#view-ultimate").IsCheckedAsync());
        Assert.True(await page.Locator("input[name=division][value=\"Women's\"]").IsCheckedAsync());
        // The last chip clears the selection itself, so Clear all steps aside.
        await Assertions.Expect(page.Locator("#clearLeaderboardSelection")).ToBeHiddenAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Remove Women's filter", Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator(".leaderboard-selection-chip")).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator(".sidebar-toggle")).ToBeFocusedAsync();
        Assert.Equal("/leaderboard", new Uri(page.Url).PathAndQuery);
        Assert.Equal($"{await Rows(page).CountAsync()} athletes", await page.Locator("#leaderboardResultCount").InnerTextAsync());
    }

    [Fact]
    public async Task TrackChips_UseTheSameProAndAmateurLabelsAsTheSelectedFilters()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        await RouteSelectionRosterAsync(context);
        var page = await context.NewPageAsync();
        foreach (var (filter, label) in new[] { ("professional", "Pro"), ("amateur", "Amateur") })
        {
            await page.GotoAsync($"/leaderboard?filters={filter}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var chip = page.GetByRole(AriaRole.Button, new() { Name = $"Remove {label} filter", Exact = true });
            await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
            Assert.Equal(1, await page.Locator(".leaderboard-selection-chip").CountAsync());
            var selectedTrack = page.Locator("input[name=leagueTrack]:checked");
            Assert.Equal(filter, (await selectedTrack.InputValueAsync()).ToLowerInvariant());
            Assert.Contains(label, await page.Locator("#rankingExplanation").InnerTextAsync());
            await chip.ClickAsync();
            await Assertions.Expect(page.Locator(".leaderboard-selection-chip")).ToHaveCountAsync(0);
            Assert.Equal("/leaderboard", new Uri(page.Url).PathAndQuery);
        }
    }

    [Theory]
    [InlineData("/league/millennials", "athlete", "tr[data-athlete-name]")]
    [InlineData("/leaderboard?group=flags", "flag", ".flag-team")]
    public async Task KnownTotal_IsVisibleBeforeHydration(string path, string unit, string selector)
    {
        await using var context = await NewContextAsync(Browser, App, new() { JavaScriptEnabled = false });
        var page = await context.NewPageAsync();
        await page.GotoAsync(path);
        var count = await page.Locator($"#athleteLeaderboard {selector}:visible").CountAsync();
        Assert.True(count > 0);
        var total = page.Locator("#leaderboardResultCount");
        await Assertions.Expect(total).ToBeVisibleAsync();
        await Assertions.Expect(total).ToHaveTextAsync($"{count} {unit}{(count == 1 ? "" : "s")}");
    }

    [Fact]
    public async Task RemovingAFlagByKeyboard_KeepsItsNeighborAboveTheStandings()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 720, Height = 450 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/leaderboard?filters=australia,canada,cyberspace,france,germany,hungary,italy,"
            + "netherlands,norway,poland,portugal,singapore,sweden,switzerland,thailand,united-kingdom,united-states");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        var chips = page.Locator("#leaderboardSelectionChips button");
        await chips.Nth(-2).FocusAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(chips.Last).ToBeFocusedAsync();
        // Start below the docking threshold even with overlay scrollbars.
        await chips.Last.EvaluateAsync("button => button.scrollIntoView({ block: 'center', behavior: 'instant' })");
        await Assertions.Expect(page.Locator(".leaderboard-toolbar.is-docked")).ToBeVisibleAsync();
        var count = await chips.CountAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(chips).ToHaveCountAsync(count - 1);
        await ExpectNeighborVisibleAsync();
        await page.SetViewportSizeAsync(320, 410);
        await ExpectNeighborVisibleAsync();
        await page.SetViewportSizeAsync(1440, 900);
        await ExpectNeighborVisibleAsync();

        async Task ExpectNeighborVisibleAsync()
        {
            await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
            await Assertions.Expect(chips.Last).ToBeFocusedAsync();
            Assert.True(await chips.Last.EvaluateAsync<bool>("""
                button => {
                    const r = button.getBoundingClientRect();
                    return [r.top + 2, r.bottom - 2].every(y => button.contains(document.elementFromPoint(r.x + r.width / 2, y)));
                }
                """), "The next keyboard target must clear both pinned bars.");
        }
    }

    [Fact]
    public async Task NarrowEnlargedSelection_KeepsLeagueNamesReadable()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = 320, Height = 720 } });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard?filters=millennials,women%27s");
        var labels = page.Locator("#leaderboardSelectionChips button span:first-child");
        await Assertions.Expect(labels).ToHaveCountAsync(2);
        await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
        Assert.True(await labels.EvaluateAllAsync<bool>("""
            labels => labels.every(label => label.clientWidth > 0 && label.scrollWidth <= label.clientWidth + 1
                && label.scrollHeight <= label.clientHeight + 1)
            """));
        Assert.False(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth > innerWidth"));

        var chips = page.Locator("#leaderboardSelectionChips button");
        await chips.First.FocusAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(chips.Last).ToBeFocusedAsync();
        await page.SetViewportSizeAsync(320, 390);
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        await Assertions.Expect(chips.Last).ToBeInViewportAsync(new() { Ratio = 1 });
    }

    [Theory]
    [InlineData(390)]
    [InlineData(1440)]
    public async Task EditingSearch_PreservesChipNodesAndFocusWithoutMeasuringThem(int width)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = width, Height = 844 } });
        var page = await context.NewPageAsync();
        await OpenFilteredAsync(page);
        var search = page.Locator("#athleteSearch");
        await search.PressAsync("z");
        await page.GetByRole(AriaRole.Button, new() { Name = "Remove Search: z filter" }).WaitForAsync();
        await page.Locator("#leaderboardSelectionChips button").First.FocusAsync();
        await page.EvaluateAsync("""
            () => {
                window.originalChips = [...document.querySelectorAll('#leaderboardSelectionChips button')];
                window.chipReads = 0;
                // Instrument only the selected chips; updating search text needs no chip geometry.
                for (const chip of originalChips) {
                    const original = chip.getBoundingClientRect.bind(chip);
                    chip.getBoundingClientRect = () => { chipReads++; return original(); };
                }
                const input = document.getElementById('athleteSearch');
                input.value = 'zz';
                input.dispatchEvent(new Event('input', { bubbles: true }));
            }
            """);
        await page.GetByRole(AriaRole.Button, new() { Name = "Remove Search: zz filter" }).WaitForAsync();
        Assert.True(await page.EvaluateAsync<bool>("originalChips.every(chip => chip.isConnected)"));
        Assert.True(await page.EvaluateAsync<bool>("document.activeElement === originalChips[0]"));
        Assert.Equal(0, await page.EvaluateAsync<int>("chipReads"));
    }

    [Fact]
    public async Task EmptySearch_CanBeRemovedWithoutLosingTheSelectedLeague()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await context.NewPageAsync();
        await OpenFilteredAsync(page);
        var initialCount = await Rows(page).CountAsync();
        await page.Locator("#athleteSearch").FillAsync("nobody-matches-this-phrase");
        await Assertions.Expect(page.Locator("#leaderboardResultCount")).ToHaveTextAsync("0 athletes");
        await page.GetByRole(AriaRole.Button, new() { Name = "Remove Search: nobody-matches-this-phrase filter", Exact = true }).ClickAsync();
        await Assertions.Expect(Rows(page)).ToHaveCountAsync(initialCount);
        Assert.Equal("", await page.Locator("#athleteSearch").InputValueAsync());
        Assert.Equal(3, await page.Locator(".leaderboard-selection-chip").CountAsync());
        Assert.True(await page.Locator("#view-pheno").IsCheckedAsync());
        Assert.DoesNotContain("search=", page.Url);
    }

    [Theory]
    [InlineData(320, 720, false)]
    [InlineData(390, 844, true)]
    [InlineData(844, 390, false)]
    public async Task MobileDrawer_KeepsItsResultsActionVisibleWhileFiltersScroll(int width, int height, bool dark)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light,
            ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await OpenFilteredAsync(page);
        var toggle = page.Locator(".sidebar-toggle");
        Assert.Equal("3", await toggle.GetAttributeAsync("data-filter-count"));
        await toggle.ClickAsync();
        await Assertions.Expect(toggle).ToHaveAttributeAsync("aria-expanded", "true");
        var results = page.Locator("#showLeaderboardResults");
        await Assertions.Expect(results).ToBeVisibleAsync();
        var before = await results.BoundingBoxAsync();
        Assert.NotNull(before);
        Assert.InRange(before.Y + before.Height, 44, height);
        var list = page.Locator(".sidebar-filter-list");
        await list.EvaluateAsync("e=>e.scrollTop=e.scrollHeight");
        Assert.True(await list.EvaluateAsync<bool>("e=>e.scrollTop>0"));
        var after = await results.BoundingBoxAsync();
        Assert.NotNull(after);
        Assert.InRange(Math.Abs(before.Y - after.Y), 0, 1);
        Assert.InRange(Math.Abs(after.Width - (await list.BoundingBoxAsync())!.Width), 0, 1);
        await Assertions.Expect(results).ToHaveTextAsync("Show " + await page.Locator("#leaderboardResultCount").InnerTextAsync(), new() { UseInnerText = true });
        await page.Locator("#clearSidebarFiltersBtn").ClickAsync();
        await Assertions.Expect(toggle).ToHaveAttributeAsync("data-filter-count", "0");
        await Assertions.Expect(results).ToHaveTextAsync("Show " + await page.Locator("#leaderboardResultCount").InnerTextAsync(), new() { UseInnerText = true });
        await results.ClickAsync();
        await Assertions.Expect(toggle).ToHaveAttributeAsync("aria-expanded", "false");
        await Assertions.Expect(toggle).ToBeFocusedAsync();
        await page.Mouse.MoveAsync(100, 100);
        await Assertions.Expect(page.Locator(".sidebar")).ToBeHiddenAsync();
        Assert.False(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth>innerWidth"));
    }

    // Fixed identities, dates and biomarkers keep rank/unique-match assertions independent
    // of athlete submissions. Quartz is #2 in Pheno and #4 in Ultimate (both pros lead
    // the amateurs there); its score text contains neither rank digit. Only its name
    // contains "quartz", so bios, flags, badges and other ranks cannot add matches.
    private static Task RouteSelectionRosterAsync(IBrowserContext context)
    {
        var athletes = new JsonArray(
            SelectionAthlete("Cedar Runner", "cedar_runner", "Open", "Canada", 0.05),
            SelectionAthlete("Quartz Runner", "quartz_runner", "Open", "Hungary", 0.1),
            SelectionAthlete("Birch Runner", "birch_runner", "Women's", "France", 2, professional: true),
            SelectionAthlete("Willow Runner", "willow_runner", "Women's", "France", 3, professional: true));
        return context.RouteAsync("**/api/data/athletes", route => route.FulfillAsync(new()
        {
            Status = 200, ContentType = "application/json", Body = athletes.ToJsonString()
        }));
    }

    private static JsonObject SelectionAthlete(string name, string slug, string division, string flag, double crp, bool professional = false)
    {
        JsonObject Biomarkers(string date, double inflammation)
        {
            var markers = new JsonObject
            {
                ["Date"] = date, ["AlbGL"] = 48, ["CreatUmolL"] = 70,
                ["GluMmolL"] = 5, ["CrpMgL"] = inflammation, ["LymPc"] = 35,
                ["McvFL"] = 90, ["RdwPc"] = 12, ["AlpUL"] = 50, ["Wbc1000cellsuL"] = 5
            };
            if (professional)
            {
                markers["NeutrophilPc"] = 50;
                markers["MonocytePc"] = 8;
                markers["Rbc10e12L"] = 4.8;
                markers["MchPg"] = 30;
                markers["UreaMmolL"] = 5;
                markers["CystatinCMgL"] = 0.8;
                markers["Hba1cMmolMol"] = 32;
                markers["CholesterolMmolL"] = 4;
                markers["ApoA1GL"] = 1.5;
                markers["AltUL"] = 20;
                markers["GgtUL"] = 20;
                markers["ShbgNmolL"] = 40;
                markers["VitaminDNmolL"] = 100;
            }
            return markers;
        }

        return new JsonObject
        {
            ["Name"] = name, ["AthleteSlug"] = slug, ["DisplayName"] = null,
            ["DateOfBirth"] = new JsonObject { ["Year"] = 1975, ["Month"] = 1, ["Day"] = 1 },
            ["Division"] = division, ["Flag"] = flag, ["Why"] = "",
            ["Biomarkers"] = new JsonArray(Biomarkers("2024-01-01", crp + 5), Biomarkers("2025-01-01", crp)),
            ["PhenoAgeImprovementFromWorst"] = -2.5,
            ["BortzAgeImprovementFromWorst"] = professional ? JsonValue.Create(-1.5) : null,
            ["CrowdAge"] = 30, ["CrowdCount"] = 150,
            ["Placements"] = new JsonArray(), ["Badges"] = new JsonArray()
        };
    }

    private static ILocator Rows(IPage page) => page.Locator(".leaderboard tbody tr[data-athlete-name]:visible");

    private static async Task OpenSidebarAsync(IPage page)
    {
        var toggle = page.Locator(".sidebar-toggle");
        if (await toggle.GetAttributeAsync("aria-expanded") != "true")
            await toggle.ClickAsync();
        await Assertions.Expect(toggle).ToHaveAttributeAsync("aria-expanded", "true");
    }

    private static async Task<int> ReadVisibleFilterCountAsync(ILocator count)
    {
        // The opening panel intentionally hides controls until its rail fits.
        // InnerText is empty during that reveal, even after the toggle was clicked.
        await Assertions.Expect(count).ToBeVisibleAsync();
        return int.Parse(await count.InnerTextAsync());
    }

    private static async Task OpenFilteredAsync(IPage page)
    {
        await page.GotoAsync("/leaderboard?filters=hungary,women%27s&view=pheno");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await Assertions.Expect(page.Locator(".leaderboard-selection-chip")).ToHaveCountAsync(3);
        await Assertions.Expect(page.Locator("#leaderboardResultCount")).ToHaveTextAsync($"{await Rows(page).CountAsync()} athletes");
    }
}
