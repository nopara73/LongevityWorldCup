using Microsoft.Playwright;
using System.Text.Json.Nodes;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadC)]
public sealed class LeaderboardRouteBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData("/leaderboard?group=athletes&view=ultimate", "/leaderboard", "ultimate")]
    [InlineData("/leaderboard?group=flags&view=ultimate", "/leaderboard?group=flags", "ultimate")]
    [InlineData("/?view=ultimate&filters=&search=", "/", "ultimate")]
    [InlineData("/leaderboard?view=ultimate&filters=&search=&utm_source=keep&utm_source=second#rank-37", "/leaderboard?utm_source=keep&utm_source=second#rank-37", "ultimate")]
    [InlineData("/leaderboard?filters=amateur,professional&view=ultimate", "/leaderboard", "ultimate")]
    [InlineData("/leaderboard?filters=amateur,professional,open&view=ultimate", "/leaderboard?filters=open", "ultimate")]
    [InlineData("/league/pheno?view=pheno&filters=&search=&ref=keep#rank-37", "/league/pheno?ref=keep#rank-37", "pheno")]
    [InlineData("/flag/hungary?view=ultimate&search=", "/flag/hungary", "ultimate")]
    [InlineData("/league/pheno?view=ultimate", "/league/pheno?view=ultimate", "ultimate")]
    [InlineData("/league/womens?filters=amateur,professional", "/league/womens?filters=amateur,professional", "ultimate")]
    public async Task DefaultParameters_NormalizeWithoutChangingTheSelectedRanking(
        string path, string expected, string view)
    {
        await using var context = await NewContextAsync(Browser, App);
        var page = await context.NewPageAsync();
        await page.SetViewportSizeAsync(390, 844);
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
        await page.GotoAsync(path, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await WaitForLeaderboardAsync(page);
        Assert.Equal(expected, new Uri(page.Url).PathAndQuery + new Uri(page.Url).Fragment);
        await Assertions.Expect(page.Locator($"#view-{view}")).ToBeCheckedAsync();
        // Round-trip the two canonical paths carrying a rank anchor (including repeated query keys).
        if (!expected.Contains('#')) return;
        var count = await page.Locator(".leaderboard tbody tr[data-athlete-name]:visible").CountAsync();

        await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await WaitForLeaderboardAsync(page);
        Assert.Equal(expected, new Uri(page.Url).PathAndQuery + new Uri(page.Url).Fragment);
        await Assertions.Expect(page.Locator($"#view-{view}")).ToBeCheckedAsync();
        await Assertions.Expect(page.Locator(".leaderboard tbody tr[data-athlete-name]:visible")).ToHaveCountAsync(count);
    }

    [Theory]
    [InlineData("100%", false, 1)]
    [InlineData("%E0%A4%A", false, 0)]
    [InlineData("literal %20", true, 0)]
    [InlineData("michael lustgarten", true, 1)]
    public async Task SearchLinks_LoadLiteralPercentsAndPreserveSharedUrlRoundTrips(
        string query, bool legacyEncoding, int expectedRows)
    {
        await using var context = await NewContextAsync(Browser, App);
        await context.AddInitScriptAsync("localStorage.setItem('gmaSkipAll', 'true');");
        using var client = App.CreateClient();
        var athletes = JsonNode.Parse(await client.GetStringAsync("/api/data/athletes"))!.AsArray();
        var athlete = athletes.OfType<JsonObject>()
            .Single(item => item["Name"]?.GetValue<string>() == "Michael Lustgarten");
        athlete["Why"] = "100% committed";
        var searchFixture = new JsonArray(athlete.DeepClone()).ToJsonString();
        await context.RouteAsync("**/api/data/athletes", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = searchFixture
        }));
        var page = await context.NewPageAsync();
        var encoded = Uri.EscapeDataString(legacyEncoding ? Uri.EscapeDataString(query) : query);
        await page.GotoAsync("/leaderboard?search=" + encoded);
        await WaitForLeaderboardAsync(page);

        Assert.Equal(query, await page.Locator("#athleteSearch").InputValueAsync());
        await Assertions.Expect(page.Locator(".leaderboard tbody tr[data-athlete-name]:visible"))
            .ToHaveCountAsync(expectedRows);

        // Hydration and reload preserve the incoming search text and its meaning.
        await page.ReloadAsync();
        await WaitForLeaderboardAsync(page);
        Assert.Equal(query, await page.Locator("#athleteSearch").InputValueAsync());
        await Assertions.Expect(page.Locator(".leaderboard tbody tr[data-athlete-name]:visible"))
            .ToHaveCountAsync(expectedRows);
    }

    [Theory]
    [InlineData(1440, 900)]
    [InlineData(390, 844)]
    public async Task OrderingHistory_RestoresTheSearchAndItsRows(int width, int height)
    {
        await using var context = await NewContextAsync(Browser, App);
        var page = await context.NewPageAsync();
        await page.SetViewportSizeAsync(width, height);
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
        await page.GotoAsync("/leaderboard?search=ron%2520lugbill", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await WaitForLeaderboardAsync(page);

        var search = page.Locator("#athleteSearch");
        var rows = page.Locator(".leaderboard tbody tr[data-athlete-name]:visible");
        var initialUrl = page.Url;
        await Assertions.Expect(rows).ToHaveCountAsync(1);
        await Assertions.Expect(rows).ToHaveAttributeAsync("data-athlete-name", "Ron Lugbill");
        await OrderByAgeAsync(page);
        await search.FillAsync("Míchael Lustgarten");
        await Assertions.Expect(rows).ToHaveCountAsync(1);
        await Assertions.Expect(rows).ToHaveAttributeAsync("data-athlete-name", "Michael Lustgarten");
        var orderedUrl = page.Url;
        Assert.Contains("sort=age", orderedUrl);

        await page.GoBackAsync(new() { WaitUntil = WaitUntilState.Commit });
        Assert.Equal(initialUrl, page.Url);
        await Assertions.Expect(search).ToHaveValueAsync("ron lugbill");
        await Assertions.Expect(page.Locator("#leaderboardOrderPrimary")).ToHaveValueAsync("rank");
        await Assertions.Expect(rows).ToHaveCountAsync(1);
        await Assertions.Expect(rows).ToHaveAttributeAsync("data-athlete-name", "Ron Lugbill");

        await page.GoForwardAsync(new() { WaitUntil = WaitUntilState.Commit });
        Assert.Equal(orderedUrl, page.Url);
        await Assertions.Expect(search).ToHaveValueAsync("Míchael Lustgarten");
        await Assertions.Expect(page.Locator("#leaderboardOrderPrimary")).ToHaveValueAsync("age");
        await Assertions.Expect(rows).ToHaveCountAsync(1);
        await Assertions.Expect(rows).ToHaveAttributeAsync("data-athlete-name", "Michael Lustgarten");
    }

    [Theory]
    [InlineData(1440, 900)]
    [InlineData(390, 844)]
    public async Task OrderingHistory_RestoresTheLeagueClockAndGrouping(int width, int height)
    {
        await using var context = await NewContextAsync(Browser, App);
        var page = await context.NewPageAsync();
        await page.SetViewportSizeAsync(width, height);
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
        await page.GotoAsync("/league/womens", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await WaitForLeaderboardAsync(page);

        var initialUrl = page.Url;
        var women = page.Locator("input[name='division'][value=\"Women's\"]");
        var grouped = page.Locator("#group-flags");
        var flags = page.Locator("#flagLeaderboard");
        var initialCount = await CountVisibleAthleteRowsAsync(page);
        Assert.True(initialCount > 0);
        await Assertions.Expect(women).ToBeCheckedAsync();
        await OrderByAgeAsync(page);
        await page.GetByRole(AriaRole.Button, new() { Name = "Remove Women's filter", Exact = true }).ClickAsync();
        await page.Locator("label[for=view-bortz]").ClickAsync();
        await page.Locator("label[for=group-flags]").ClickAsync();
        await Assertions.Expect(flags.Locator(".flag-team").First).ToBeVisibleAsync();
        var groupedUrl = page.Url;
        Assert.Contains("group=flags", groupedUrl);

        await page.GoBackAsync(new() { WaitUntil = WaitUntilState.Commit });
        Assert.Equal(initialUrl, page.Url);
        await Assertions.Expect(grouped).Not.ToBeCheckedAsync();
        await Assertions.Expect(page.Locator("#view-ultimate")).ToBeCheckedAsync();
        await Assertions.Expect(women).ToBeCheckedAsync();
        await Assertions.Expect(flags).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator(".leaderboard tbody tr[data-athlete-name]:visible")).ToHaveCountAsync(initialCount);

        await page.GoForwardAsync(new() { WaitUntil = WaitUntilState.Commit });
        Assert.Equal(groupedUrl, page.Url);
        await Assertions.Expect(grouped).ToBeCheckedAsync();
        await Assertions.Expect(page.Locator("#view-bortz")).ToBeCheckedAsync();
        await Assertions.Expect(women).Not.ToBeCheckedAsync();
        await Assertions.Expect(flags.Locator(".flag-team").First).ToBeVisibleAsync();
    }

    [Theory]
    [InlineData("professional", "/leaderboard", "professional", "ultimate")]
    [InlineData("pheno-improvement", "/league/improvement", null, "improvement")]
    [InlineData("ultimate", "/leaderboard", null, "ultimate")]
    public async Task LegacyLeagueRoute_NormalizesWithoutLosingSearchOrRankAnchor(
        string slug, string expectedPath, string? expectedFilters, string expectedView)
    {
        await using var context = await NewContextAsync(Browser, App);
        var page = await context.NewPageAsync();
        await page.GotoAsync($"/league/{slug}?source=rank-link&search=MiChAeL#rank-37", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await WaitForLeaderboardAsync(page);
        Assert.Equal(expectedPath, new Uri(page.Url).AbsolutePath);
        Assert.Equal("#rank-37", new Uri(page.Url).Fragment);
        Assert.Equal("rank-link", await page.EvaluateAsync<string>("() => new URLSearchParams(location.search).get('source')"));
        Assert.Equal("MiChAeL", await page.EvaluateAsync<string>("() => new URLSearchParams(location.search).get('search')"));
        Assert.Equal(expectedFilters, await page.EvaluateAsync<string?>("() => new URLSearchParams(location.search).get('filters')"));
        await Assertions.Expect(page.Locator($"#view-{expectedView}")).ToBeCheckedAsync();

        var canonicalUrl = page.Url;
        await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await WaitForLeaderboardAsync(page);
        Assert.Equal(canonicalUrl, page.Url);
        await Assertions.Expect(page.Locator("#athleteSearch")).ToHaveValueAsync("MiChAeL");
    }

    [Fact]
    public async Task FlagLeaderboard_ActionAndDirectRoutes_ShowFullLeaderboardsWithBoundedAccurateTitles()
    {
        var app = App;
        var browser = Browser;
        await using var context = await NewContextAsync(browser, app);
        var page = await context.NewPageAsync();

        await page.GotoAsync("/", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await WaitForLeaderboardAsync(page);
        var homepageTitle = await page.TitleAsync();

        await page.Locator(".sidebar-toggle").ClickAsync();
        await page.Locator("#flag-filter-section input[name=\"flag\"][value=\"Hungary\"]").CheckAsync();
        await page.WaitForFunctionAsync(
            """
            () => location.pathname === '/flag/hungary'
                && document.getElementById('viewAllAthletesBtn')?.textContent?.includes('VIEW THIS LEADERBOARD')
            """);
        Assert.Equal(homepageTitle, await page.TitleAsync());

        var expectedCount = await GetActionCountAsync(page);
        Assert.True(expectedCount > 10, $"The Hungary fixture must exercise the former top-10 truncation; found {expectedCount} athletes.");
        await Assertions.Expect(page.Locator("#viewAllAthletesBtn")).ToHaveAccessibleNameAsync($"View this leaderboard ({expectedCount})");

        var documentResponse = page.WaitForResponseAsync(response =>
            response.Request.ResourceType == "document" &&
            new Uri(response.Url).AbsolutePath.Equals("/flag/hungary", StringComparison.OrdinalIgnoreCase));
        await page.Locator("#viewAllAthletesBtn").ClickAsync();
        var response = await documentResponse;
        Assert.True(response.Ok);

        await AssertFullLeaderboardAsync(page, "/flag/hungary", "#flag-filter-section input[name=\"flag\"][value=\"Hungary\"]:checked", expectedCount);
        Assert.Equal(expectedCount, await CountVisibleAthleteRowsAsync(page));
        Assert.Equal("Leaderboard: Hungary | Longevity World Cup", await page.TitleAsync());

        var directPage = await context.NewPageAsync();
        await directPage.GotoAsync("/flag/hungary", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await AssertFullLeaderboardAsync(directPage, "/flag/hungary", "#flag-filter-section input[name=\"flag\"][value=\"Hungary\"]:checked", expectedCount);
        Assert.Equal(expectedCount, await CountVisibleAthleteRowsAsync(directPage));
        Assert.Equal("Leaderboard: Hungary | Longevity World Cup", await directPage.TitleAsync());

        await directPage.Locator("#clearSidebarFiltersBtn").EvaluateAsync("button => button.click()");
        await directPage.WaitForFunctionAsync("() => location.pathname === '/leaderboard'");
        Assert.NotNull(await directPage.QuerySelectorAsync("[data-leaderboard-page=\"full\"]"));

        await directPage.GotoAsync("/flag/czech-republic", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await AssertFullLeaderboardAsync(
            directPage,
            "/flag/czech-republic",
            "#flag-filter-section input[name=\"flag\"][value=\"Czech Republic\"]:checked");
        await directPage.WaitForFunctionAsync(
            "() => document.querySelector('.collapsed-title')?.textContent?.trim() === 'CZECH REPUBLIC'");
        Assert.Equal("CZECH REPUBLIC", (await directPage.Locator(".collapsed-title").TextContentAsync())?.Trim());
        Assert.Equal("Leaderboard: Czech Republic", await directPage.Locator(".collapsed-title").GetAttributeAsync("aria-label"));
        Assert.Equal("Leaderboard: Czech Republic | Longevity World Cup", await directPage.TitleAsync());

        await directPage.GotoAsync("/flag/live-long-enough-to-live-forever", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await AssertFullLeaderboardAsync(
            directPage,
            "/flag/live-long-enough-to-live-forever",
            "#flag-filter-section input[name=\"flag\"][value=\"Live long enough to live forever\"]:checked");
        await directPage.WaitForFunctionAsync(
            """
            () => {
                const title = document.querySelector('.collapsed-title');
                return title?.textContent?.trim() === 'LIVE LONG ENOUGH TO LIVE FOREVER'
                    && title.getAttribute('title') === 'Leaderboard: Live long enough to live forever';
            }
            """);

        var collapsedTitle = directPage.Locator(".collapsed-title");
        Assert.Equal("LIVE LONG ENOUGH TO LIVE FOREVER", (await collapsedTitle.TextContentAsync())?.Trim());
        Assert.Equal("Leaderboard: Live long enough to live forever", await collapsedTitle.GetAttributeAsync("title"));
        Assert.Equal("Leaderboard: Live long enough to live forever", await collapsedTitle.GetAttributeAsync("aria-label"));
        Assert.Equal("Leaderboard: Live long enough to live forever | Longevity World Cup", await directPage.TitleAsync());

        await directPage.EvaluateAsync("() => document.fonts.ready");
        var heading = directPage.Locator("#leaderboardLeagueTitle");
        await Assertions.Expect(heading).ToHaveTextAsync("Live long enough to live forever League");
        await Assertions.Expect(heading).ToBeVisibleAsync();
        await Assertions.Expect(collapsedTitle).ToBeHiddenAsync();
        await directPage.WaitForFunctionAsync(
            """
            () => {
                const heading = document.querySelector('#leaderboardLeagueTitle');
                const title = heading.getBoundingClientRect();
                const identity = heading.closest('.leaderboard-masthead').getBoundingClientRect();
                const board = document.querySelector('.leaderboard');
                const heightDifference = board.getBoundingClientRect().height
                    - board.querySelector(':scope > .sidebar').getBoundingClientRect().height;
                return title.left >= identity.left - 1 && title.right <= identity.right + 1
                    && title.top >= identity.top - 1 && title.bottom <= identity.bottom + 1
                    && heading.scrollWidth <= heading.clientWidth + 1 && heading.scrollHeight <= heading.clientHeight + 1
                    && heightDifference >= 0 && heightDifference <= 2.5;
            }
            """);

        // Clearing the flag restores the sideways title and its fitted sidebar footprint.
        await directPage.Locator("#clearSidebarFiltersBtn").EvaluateAsync("button => button.click()");
        await directPage.WaitForFunctionAsync("() => location.pathname === '/leaderboard'");
        await Assertions.Expect(heading).ToBeHiddenAsync();
        await Assertions.Expect(collapsedTitle).ToHaveTextAsync("ULTIMATE LEAGUE");
        await directPage.WaitForFunctionAsync(
            """
            () => {
                const sidebar = document.querySelector('.leaderboard > .sidebar').getBoundingClientRect();
                const frame = document.querySelector('.leaderboard').getBoundingClientRect();
                const title = document.querySelector('.collapsed-title');
                const heightDifference = frame.height - sidebar.height;
                const overflow = title.scrollHeight - title.clientHeight;
                return title.clientHeight > 0
                    && heightDifference >= 0 && heightDifference <= 2.5
                    && title.getBoundingClientRect().bottom <= sidebar.bottom + 1
                    && overflow >= -1 && overflow <= 1.5;
            }
            """);
    }

    [Fact]
    public async Task LeaderboardPresentation_KeepsCopyRoutesAndModalTitleAlignedWithFilterState()
    {
        var app = App;
        var browser = Browser;
        await using var context = await NewContextAsync(browser, app);
        await context.AddInitScriptAsync("localStorage.setItem('gmaSkipAll', 'true');");
        var page = await context.NewPageAsync();

        await page.GotoAsync("/leaderboard", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await AssertFullLeaderboardAsync(page, "/leaderboard", "#view-ultimate:checked");

        Assert.Equal("Ultimate League | Longevity World Cup", await page.TitleAsync());
        Assert.Equal(
            "Ultimate League ranks Pro athletes before Amateur athletes, then by effective age reduction and tie-breakers within each track.",
            (await page.Locator("#rankingExplanation").InnerTextAsync()).Trim());
        Assert.Equal("Show league filters", await page.Locator(".sidebar-toggle").GetAttributeAsync("aria-label"));

        await page.Locator(".sidebar-toggle").ClickAsync();
        Assert.Equal("Hide league filters", await page.Locator(".sidebar-toggle").GetAttributeAsync("aria-label"));
        Assert.Equal("Hide league filters", await page.Locator(".sidebar-close").GetAttributeAsync("aria-label"));
        Assert.Equal("Aging clocks", (await page.Locator("#aging-clock-filter-section h3").TextContentAsync())!.Trim());
        Assert.Equal("Exclusive", (await page.Locator("#exclusive-filter-section h3").TextContentAsync())!.Trim());
        await Assertions.Expect(page.Locator("#aging-clock-filter-section h3")).ToHaveRoleAsync(AriaRole.Heading);
        await Assertions.Expect(page.Locator("#exclusive-filter-section h3")).ToHaveRoleAsync(AriaRole.Heading);

        var improvementView = page.Locator("input[name=\"agingClockView\"][value=\"improvement\"]");
        await improvementView.CheckAsync();
        await page.WaitForFunctionAsync("() => location.pathname === '/league/improvement' && document.title === 'Pheno Improvement Leaderboard | Longevity World Cup'");
        Assert.Equal("PHENO IMPROVEMENT LEAGUE", (await page.Locator(".collapsed-title").GetAttributeAsync("data-full-rail-text"))?.Trim());
        Assert.Equal(
            "Pheno improvement ranks each athlete’s latest pheno age against their worst pheno age.",
            (await page.Locator("#rankingExplanation").InnerTextAsync()).Trim());

        var crowdView = page.Locator("input[name=\"agingClockView\"][value=\"crowd\"]");
        await crowdView.EvaluateAsync(
            "input => { input.disabled = false; input.checked = true; input.dispatchEvent(new Event('change', { bubbles: true })); }");
        await page.WaitForFunctionAsync("() => location.pathname === '/league/crowd'");
        Assert.Equal(
            "Crowd age is a visual age estimate from visitors. Athletes qualify once they reach 100 accepted guesses.",
            (await page.Locator("#rankingExplanation").InnerTextAsync()).Trim());
        await crowdView.EvaluateAsync(
            "input => { input.disabled = false; input.checked = false; input.dispatchEvent(new Event('change', { bubbles: true })); }");
        await page.WaitForFunctionAsync("() => location.pathname === '/leaderboard'");

        await page.EvaluateAsync(
            """
            () => {
                const inputs = ['Silent Generation', 'Gen X']
                    .map(value => document.querySelector(`input[name="generation"][value="${value}"]`));
                inputs.forEach(input => { input.disabled = false; input.checked = true; });
                inputs.at(-1).dispatchEvent(new Event('change', { bubbles: true }));
            }
            """);
        await page.WaitForFunctionAsync("() => document.title === 'Multi-generation League | Longevity World Cup'");
        Assert.Equal("MULTI-GENERATION LEAGUE", await page.Locator(".collapsed-title").GetAttributeAsync("data-full-rail-text"));

        await page.Locator("#clearSidebarFiltersBtn").EvaluateAsync("button => button.click()");
        await page.WaitForFunctionAsync("() => location.pathname === '/leaderboard' && document.title === 'Ultimate League | Longevity World Cup'");
        await page.EvaluateAsync(
            """
            () => {
                const inputs = ["Men's", "Women's", 'Open']
                    .map(value => document.querySelector(`input[name="division"][value="${value}"]`));
                inputs.forEach(input => { input.disabled = false; input.checked = true; });
                inputs.at(-1).dispatchEvent(new Event('change', { bubbles: true }));
            }
            """);
        await page.WaitForFunctionAsync("() => document.title === 'All Divisions League | Longevity World Cup'");
        Assert.Equal("ALL DIVISIONS LEAGUE", await page.Locator(".collapsed-title").GetAttributeAsync("data-full-rail-text"));

        await page.Locator("#clearSidebarFiltersBtn").EvaluateAsync("button => button.click()");
        var proTrack = page.Locator("input[name=\"leagueTrack\"][value=\"Professional\"]");
        Assert.False(await proTrack.IsDisabledAsync());
        await proTrack.EvaluateAsync(
            "input => { input.checked = true; input.dispatchEvent(new Event('change', { bubbles: true })); }");
        await page.WaitForFunctionAsync(
            "() => location.pathname === '/leaderboard' && new URLSearchParams(location.search).get('filters') === 'professional' && document.title === 'Pro League | Longevity World Cup'");

        await page.ReloadAsync(new PageReloadOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await WaitForLeaderboardAsync(page);
        Assert.True(await proTrack.IsCheckedAsync());
        Assert.Equal("Pro League | Longevity World Cup", await page.TitleAsync());

        await page.GotoAsync("/league/professional", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await WaitForLeaderboardAsync(page);
        await page.WaitForFunctionAsync(
            "() => location.pathname === '/leaderboard' && new URLSearchParams(location.search).get('filters') === 'professional'");
        Assert.True(await proTrack.IsCheckedAsync());
        Assert.Equal("Pro League | Longevity World Cup", await page.TitleAsync());

        var leaderboardTitle = await page.TitleAsync();
        await page.Locator(".leaderboard tbody tr[data-athlete-name]:visible .athlete-name").First.ClickAsync();
        await page.WaitForFunctionAsync("() => document.getElementById('detailsModal')?.style.display === 'block' && document.title.includes('(#')");
        Assert.NotEqual(leaderboardTitle, await page.TitleAsync());
        await page.Locator("#closeAthleteDetailsModal").ClickAsync();
        await page.WaitForFunctionAsync("title => document.getElementById('detailsModal')?.style.display === 'none' && document.title === title", leaderboardTitle);
        Assert.Equal(leaderboardTitle, await page.TitleAsync());
    }

    [Theory]
    [InlineData("/league/amateur", "#league-track-filter-section input[value=\"Amateur\"]:checked")]
    [InlineData("/league/bortz", "#view-bortz:checked")]
    public async Task LeagueRoute_RendersFullLeaderboardAndPreservesCanonicalPath(
        string path,
        string activeStateSelector)
    {
        var app = App;
        var browser = Browser;
        await using var context = await NewContextAsync(browser, app);
        var page = await context.NewPageAsync();

        await page.GotoAsync(path, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });

        await AssertFullLeaderboardAsync(page, path, activeStateSelector);
    }

    private static async Task<IBrowserContext> NewContextAsync(IBrowser browser, BrowserTestApp app)
    {
        var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = app.BaseAddress.ToString(),
            Locale = "en-US",
            ViewportSize = new ViewportSize { Width = 1280, Height = 720 }
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        return context;
    }

    private static async Task WaitForLeaderboardAsync(IPage page)
    {
        await page.WaitForFunctionAsync(
            "() => document.getElementById('leaderboardStatus')?.textContent === 'Leaderboard loaded.'");
    }

    private static async Task OrderByAgeAsync(IPage page)
    {
        await page.Locator("#leaderboardOrderToggle").ClickAsync();
        await page.Locator("#leaderboardOrderPrimary").SelectOptionAsync("age");
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator("#leaderboardOrderPanel")).ToBeHiddenAsync();
    }

    private static async Task AssertFullLeaderboardAsync(
        IPage page,
        string expectedPath,
        string activeStateSelector,
        int? expectedVisibleRowCount = null)
    {
        await page.WaitForFunctionAsync(
            """
            ({ expectedPath, activeStateSelector }) =>
                location.pathname === expectedPath
                    && document.getElementById('leaderboardStatus')?.textContent === 'Leaderboard loaded.'
                    && document.querySelector('[data-leaderboard-page="full"]')
                    && document.querySelector(activeStateSelector)
                    && !document.getElementById('viewAllAthletesBtn')
            """,
            new { expectedPath, activeStateSelector });
        if (expectedVisibleRowCount is not null)
        {
            await page.WaitForFunctionAsync(
                """
                expectedCount => Array.from(document.querySelectorAll('.leaderboard tbody tr[data-athlete-name]'))
                    .filter(row => {
                        const rect = row.getBoundingClientRect();
                        const style = getComputedStyle(row);
                        return rect.width > 0 && rect.height > 0 && style.display !== 'none' && style.visibility !== 'hidden';
                    }).length === expectedCount
                """,
                expectedVisibleRowCount.Value);
        }

        Assert.Equal(expectedPath, new Uri(page.Url).AbsolutePath);
        Assert.NotNull(await page.QuerySelectorAsync("[data-leaderboard-page=\"full\"]"));
        Assert.Equal(1, await page.Locator(activeStateSelector).CountAsync());
        Assert.Null(await page.QuerySelectorAsync("#viewAllAthletesBtn"));
    }

    private static async Task<int> GetActionCountAsync(IPage page)
    {
        return await page.Locator("#viewAllAthletesBtn").EvaluateAsync<int>(
            """
            button => {
                const match = button.textContent.match(/\((\d+)\)/);
                return match ? Number(match[1]) : 0;
            }
            """);
    }

    private static Task<int> CountVisibleAthleteRowsAsync(IPage page)
    {
        return page.Locator(".leaderboard tbody tr[data-athlete-name]:visible").CountAsync();
    }
}
