using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadC)]
public sealed class PublicPageRenderingBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData(1280)]
    [InlineData(390)]
    public async Task ProfileText_ContainsOnlyTheCurrentAthletesAvailableFacts(int width)
    {
        await using (var context = await NewContextAsync(Browser, App, new()
        {
            JavaScriptEnabled = false, ViewportSize = new() { Width = width, Height = 844 }
        }))
        {
            var page = await context.NewPageAsync();
            foreach (var (slug, pro) in new[] { ("michael-lustgarten", false), ("benjamin-garden", true) })
            {
                await page.GotoAsync("/athlete/" + slug);
                await AssertReadableProfile(page, pro);
            }
        }

        await using var interactive = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 }, ReducedMotion = ReducedMotion.Reduce
        });
        await interactive.AddInitScriptAsync("localStorage.setItem('gmaSkipAll', 'true')");
        var live = await interactive.NewPageAsync();
        await live.GotoAsync("/athlete/michael-lustgarten");
        await live.WaitForFunctionAsync("() => !document.querySelector('#detailsModal .modal-content').hasAttribute('data-server-rendered-profile') && document.querySelector('#modalProfilePic').hasAttribute('data-full-src')");
        await AssertReadableProfile(live, false);
        foreach (var (slug, pro) in new[] { ("benjamin-garden", true), ("michael-lustgarten", false), ("benjamin-garden", true) })
        {
            await live.EvaluateAsync("slug => window.openAthleteModalBySlug(slug)", slug);
            await AssertReadableProfile(live, pro);
        }
    }

    private static async Task AssertReadableProfile(IPage page, bool pro)
    {
        // textContent deliberately ignores CSS. Inert template contents are not
        // page text; a hidden element alone still publishes its dormant copy.
        var text = await page.Locator("#detailsModal").TextContentAsync();
        Assert.DoesNotContain("We could not load this profile", text);
        Assert.DoesNotContain("My real age is:", text);
        var badges = await page.Locator("#detailsModal .pro-badge, #stickyProBadge")
            .EvaluateAllAsync<string[]>("badges => badges.map(badge => badge.textContent.trim())");
        Assert.All(badges, value => Assert.Equal(pro ? "PRO" : "", value));
        var unavailable = await page.Locator(".athlete-info-table tr[hidden]")
            .EvaluateAllAsync<string[]>("rows => rows.map(row => row.textContent.trim())");
        Assert.All(unavailable, value => Assert.Empty(value));
        Assert.Empty(await page.Locator(".athlete-info-table tr:not([hidden])").EvaluateAllAsync<string[]>(
            "rows => rows.filter(row => !row.querySelector('th[scope=row]')).map(row => row.id)"));
        Assert.Equal(pro, await page.Locator("#lowestBortzAgeContainer").IsVisibleAsync());
    }

    [Theory]
    [InlineData(1280)]
    [InlineData(390)]
    public async Task DirectProfile_NeverPaintsTheGuessGameDuringHydration(int width)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 },
            ReducedMotion = ReducedMotion.NoPreference
        });
        await context.AddInitScriptAsync("""
            window.paintedGuessGame = false;
            function observeFrame() {
                const modal = document.getElementById('detailsModal');
                const game = document.getElementById('guessAgeContainer');
                if (modal?.checkVisibility() && game?.checkVisibility({ checkOpacity: true }))
                    window.paintedGuessGame = true;
                requestAnimationFrame(observeFrame);
            }
            requestAnimationFrame(observeFrame);
            """);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/michael-lustgarten");
        await page.WaitForFunctionAsync("() => !document.querySelector('#detailsModal .modal-content').hasAttribute('data-server-rendered-profile') && document.querySelector('#modalProfilePic').hasAttribute('data-full-src')");
        await page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
        Assert.False(await page.EvaluateAsync<bool>("window.paintedGuessGame"),
            "Opening a profile must never paint the game, including its exit animation.");
        await Assertions.Expect(page.Locator("#guessAgeContainer")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#athleteBio")).ToBeVisibleAsync();
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/contribute")]
    [InlineData("/contribute?view=pheno")]
    [InlineData("/?filters=amateur")]
    [InlineData("/?view=pheno")]
    [InlineData("/?filters=women%27s,gen%2520x&view=pheno")]
    [InlineData("/leaderboard")]
    [InlineData("/leaderboard?utm_source=chatgpt.com")]
    [InlineData("/league/bortz")]
    [InlineData("/league/pheno")]
    [InlineData("/league/improvement")]
    [InlineData("/league/bortz-improvement")]
    [InlineData("/league/crowd")]
    [InlineData("/league/amateur")]
    [InlineData("/league/womens")]
    [InlineData("/league/gen-x")]
    [InlineData("/flag/hungary")]
    [InlineData("/leaderboard?filters=women%27s,gen%2520x&view=pheno")]
    public async Task InitialHtml_MatchesInteractiveRanksScoresAndAnchors(string path)
    {
        await using var staticContext = await NewContextAsync(Browser, App, new() { JavaScriptEnabled = false });
        var staticPage = await staticContext.NewPageAsync();
        // Chromium cannot poll requestAnimationFrame with scripts disabled. Wait for
        // the load event, then report any local stylesheets that failed to load.
        await staticPage.GotoAsync(path, new() { WaitUntil = WaitUntilState.Load });
        Assert.Empty(await staticPage.Locator("link[rel=stylesheet]").EvaluateAllAsync<string[]>(
            "links => links.filter(link => new URL(link.href).origin === location.origin && !link.sheet).map(link => link.href)"));
        var initial = await ReadRows(staticPage);
        await Assertions.Expect(staticPage.Locator(".leaderboard table tbody")).ToHaveAttributeAsync("data-server-rendered", "true");
        if (!path.Contains("crowd")) Assert.NotEmpty(initial);

        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        await context.AddInitScriptAsync("localStorage.setItem('gmaSkipAll','true')");
        var page = await context.NewPageAsync();
        var response = await page.GotoAsync(path, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync("() => !document.querySelector('.leaderboard table tbody').hasAttribute('data-server-rendered') && document.getElementById('leaderboardStatus').textContent === 'Leaderboard loaded.'");
        await WaitForLocalStylesheetsAsync(page);
        Assert.Equal(initial, await ReadRows(page));
        if (path == "/leaderboard" || path.StartsWith("/league/") || path.StartsWith("/flag/"))
            await PageStructuredDataBrowserTests.AssertHydratedListAsync(page, response!);
        if (path == "/")
        {
            Assert.Equal(["", "2", "3"], await staticPage.Locator(".podium-rank").AllTextContentsAsync());
            await Assertions.Expect(staticPage.Locator(".podium-item.first .podium-rank")).ToHaveAccessibleNameAsync("1st Place");
            Assert.Equal(await staticPage.Locator(".podium .athlete-name").AllTextContentsAsync(), await page.Locator(".podium .athlete-name").AllTextContentsAsync());
            Assert.Equal(await staticPage.Locator(".podium .age-reduction").AllTextContentsAsync(), await page.Locator(".podium .age-reduction").AllTextContentsAsync());
            Assert.Equal(await ReadPodiumScoreStyles(staticPage), await ReadPodiumScoreStyles(page));
            Assert.Equal(await staticPage.Locator(".podium a.athlete-profile-link").EvaluateAllAsync<string[]>("links => links.map(link => link.getAttribute('href'))"),
                await page.Locator(".podium a.athlete-profile-link").EvaluateAllAsync<string[]>("links => links.map(link => link.getAttribute('href'))"));
            foreach (var view in new[] { staticPage, page })
                Assert.Equal(0, await view.Locator(".podium a[href^='/flag/']").CountAsync());
            Assert.Equal(7, initial.Length);
        }
    }

    [Theory]
    [InlineData("michael-lustgarten", 1280)]
    [InlineData("ron-lugbill", 390)]
    public async Task DirectProfile_IsReadableBeforeScripts_AndKeepsItsModal(string slug, int width)
    {
        await using var staticContext = await NewContextAsync(Browser, App, new() { JavaScriptEnabled = false, ViewportSize = new() { Width = width, Height = 844 } });
        var staticPage = await staticContext.NewPageAsync();
        await staticPage.GotoAsync($"/athlete/{slug}");
        await Assertions.Expect(staticPage.Locator("#detailsModal")).ToBeVisibleAsync();
        await Assertions.Expect(staticPage.Locator("#guessAgeContainer")).ToBeHiddenAsync();
        var initialPortrait = await staticPage.Locator("#modalProfilePic").GetAttributeAsync("src");
        const string groupRanks = ":is(#athleteDivision, #athleteGeneration, #athleteFlag) .standing-rank";
        var initialGroupRanks = await staticPage.Locator(groupRanks).AllTextContentsAsync();
        Assert.InRange(initialGroupRanks.Count, 2, 3);
        Assert.All(initialGroupRanks, rank => Assert.Matches(@"^#[1-9]\d*$", rank));
        foreach (var link in await staticPage.Locator("#athleteRankings a").AllAsync())
        {
            var rank = (await link.Locator("strong").InnerTextAsync()).TrimStart('#');
            Assert.EndsWith($"#rank-{rank}", await link.GetAttributeAsync("href"));
        }
        var initial = await ProfileFacts(staticPage);
        Assert.False(string.IsNullOrWhiteSpace(initial[0]));
        Assert.DoesNotContain("Loading", initial[0]);

        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = width, Height = 844 }, ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        var releaseDirectory = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync("**/api/data/athletes", async route =>
        {
            await releaseDirectory.Task;
            await route.ContinueAsync();
        });
        var card = page.Locator("#detailsModal .modal-content");
        try
        {
            await page.GotoAsync($"/athlete/{slug}", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await card.EvaluateAsync("card => card.scrollTo({ top: 400, behavior: 'instant' })");
            Assert.Equal(400, await card.EvaluateAsync<int>("card => card.scrollTop"));
        }
        finally { releaseDirectory.TrySetResult(); }
        await page.WaitForFunctionAsync("() => !document.querySelector('#detailsModal .modal-content').hasAttribute('data-server-rendered-profile') && document.querySelector('#modalProfilePic').hasAttribute('data-full-src')");
        // Additional facts can shift the native scroll anchor as they arrive.
        Assert.True(await card.EvaluateAsync<bool>("card => card.scrollTop >= 350"));
        Assert.Equal(initial, await ProfileFacts(page));
        Assert.Equal(initialGroupRanks, await page.Locator(groupRanks).AllTextContentsAsync());
        Assert.Equal(initialPortrait, await page.Locator("#modalProfilePic").GetAttributeAsync("src"));
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeVisibleAsync();
        Assert.False(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth > innerWidth"));
        await card.EvaluateAsync("card => card.scrollTo({ top: 0, behavior: 'instant' })");
        await page.Locator("#closeAthleteDetailsModal").ClickAsync();
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
        Assert.Equal("/", new Uri(page.Url).AbsolutePath);
    }

    [Fact]
    public async Task SlowDataRequest_PreservesContent_AndProfileCanCloseBeforeItFinishes()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/data/athletes", async route =>
        {
            requested.TrySetResult();
            await release.Task;
            await route.ContinueAsync();
        });
        var page = await context.NewPageAsync();
        try
        {
            await page.GotoAsync("/athlete/michael-lustgarten?utm_source=chatgpt.com#leaderboard", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await requested.Task.WaitAsync(TimeSpan.FromSeconds(20));
            await Assertions.Expect(page.Locator("#athleteName")).ToContainTextAsync("Michael Lustgarten");
            await Assertions.Expect(page.Locator(".podium [data-athlete-name]")).ToHaveCountAsync(3);
            await Assertions.Expect(page.Locator(".leaderboard tbody[data-server-rendered] tr[data-athlete-name]")).ToHaveCountAsync(7);
            await page.Locator("#closeAthleteDetailsModal").ClickAsync();
            await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
            Assert.Equal("/?utm_source=chatgpt.com#leaderboard", new Uri(page.Url).PathAndQuery + new Uri(page.Url).Fragment);
        }
        finally { release.TrySetResult(); }
        await page.WaitForFunctionAsync("() => document.getElementById('leaderboardStatus').textContent === 'Leaderboard loaded.'");
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
    }

    [Theory]
    [InlineData(1280)]
    [InlineData(390)]
    public async Task ProfileFailure_KeepsReadableDetails_AndRetryPreservesTheHomepage(int width)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ReducedMotion = ReducedMotion.Reduce, ViewportSize = new() { Width = width, Height = 844 }
        });
        await context.AddInitScriptAsync("""
            Object.defineProperty(navigator, 'share', { value: undefined, configurable: true });
            Object.defineProperty(navigator, 'clipboard', { value: {
                writeText: async text => { window.copiedProfileLink = text; }
            }, configurable: true });
            """);
        var offline = true;
        await context.RouteAsync("**/api/data/athletes", route => offline ? route.AbortAsync() : route.ContinueAsync());
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/michael-lustgarten");
        await Assertions.Expect(page.Locator("#athleteLoadError")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#athleteName")).ToContainTextAsync("Michael Lustgarten");
        await Assertions.Expect(page.Locator("#athleteBio")).Not.ToBeEmptyAsync();
        await Assertions.Expect(page.Locator("#shareAthleteProfile")).ToBeEnabledAsync();
        await page.Locator("#shareAthleteProfile").ClickAsync();
        await page.Locator("#copyAthleteProfileLink").ClickAsync();
        await page.WaitForFunctionAsync("() => window.copiedProfileLink === 'https://longevityworldcup.com/athlete/michael-lustgarten'");
        await Assertions.Expect(page.Locator("#athleteShareMenu")).ToBeHiddenAsync();
        offline = false;
        await page.Locator("#retryAthleteLoad").ClickAsync();
        await page.WaitForFunctionAsync("() => !document.querySelector('#detailsModal .modal-content').hasAttribute('data-server-rendered-profile') && document.querySelector('#modalProfilePic').hasAttribute('data-full-src')");
        await Assertions.Expect(page.Locator("#athleteLoadError")).ToBeHiddenAsync();
        await AssertReadableProfile(page, false);
        await Assertions.Expect(page.Locator("#shareAthleteProfile")).ToBeEnabledAsync();
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeVisibleAsync();
        await page.Locator("#closeAthleteDetailsModal").ClickAsync();
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
        Assert.Equal("/", new Uri(page.Url).AbsolutePath);
        await Assertions.Expect(page.Locator(".podium [data-athlete-name]:visible")).ToHaveCountAsync(3);
        Assert.True(await page.Locator(".podium").EvaluateAsync<bool>("""
            podium => podium.querySelector('.first img.podium-portrait').width >
                      podium.querySelector('.second img.podium-portrait').width
            """), "The winner should keep the larger portrait after closing a shared profile.");
        await Assertions.Expect(page.Locator("#eventsStatus")).ToHaveTextAsync("Events loaded.");
        await Assertions.Expect(page.Locator(".archive-face[data-champion] img").First).ToBeAttachedAsync();
        // The homepage board behind a profile that opened with the page keeps its
        // leaders, then shows that athlete between their nearest neighbours.
        // Closing lands on their row.
        var rows = page.Locator(".leaderboard table tbody tr[data-athlete-name]:visible");
        var own = rows.Filter(new() { Has = page.Locator("a.athlete-name[href='/athlete/michael-lustgarten']") });
        await Assertions.Expect(own).ToHaveAttributeAsync("aria-current", "location");
        await Assertions.Expect(own.Locator("a.athlete-name")).ToBeFocusedAsync();
        Assert.Equal("rank-10", await rows.Nth(6).GetAttributeAsync("id"));
        Assert.InRange(await own.EvaluateAsync<int>("""
            row => {
                const shown = [...row.parentElement.querySelectorAll('tr[data-athlete-name]')].filter(r => r.getClientRects().length);
                return shown.length - 1 - shown.indexOf(row);
            }
            """), 0, 3);
    }

    [Fact]
    public async Task DataFailure_DoesNotEraseThePublicLeaderboard()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var fail = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/data/athletes", async route =>
        {
            await fail.Task;
            await route.AbortAsync();
        });
        var page = await context.NewPageAsync();
        try
        {
            await page.GotoAsync("/league/pheno");
            await Assertions.Expect(page.Locator("tbody[data-server-rendered]")).ToHaveAttributeAsync("data-hydrating", "true");
            await page.Locator("label[for=group-flags]").ClickAsync();
            await page.WaitForFunctionAsync("() => new URL(location.href).searchParams.get('group') === 'flags'");
        }
        finally
        {
            fail.TrySetResult();
        }
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard could not load.");
        Assert.True(await page.Locator("tbody[data-server-rendered] tr[data-athlete-name]").CountAsync() > 10);
        var retry = page.Locator(".leaderboard-retry-button");
        await Assertions.Expect(retry).ToBeInViewportAsync();
        await context.UnrouteAsync("**/api/data/athletes");
        await retry.PressAsync("Enter");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await Assertions.Expect(page.Locator(".flag-team > summary").First).ToBeFocusedAsync();
    }

    [Theory]
    [InlineData("/athlete/michael-lustgarten?guessmyage=1", 390)]
    [InlineData("/?athlete=michael-lustgarten&guessmyage=1", 1280)]
    public async Task DirectGuessFailure_OffersRetryAndRecoversTheRequestedGame(string path, int width)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 }, ReducedMotion = ReducedMotion.Reduce
        });
        var offline = true;
        await context.RouteAsync("**/api/data/athletes", route => offline ? route.AbortAsync() : route.ContinueAsync());
        var page = await context.NewPageAsync();
        await page.GotoAsync(path);
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard could not load.");
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#athleteLoadError")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#retryAthleteLoad")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#guessAgeContainer")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#athleteBio")).ToBeEmptyAsync();

        offline = false;
        await page.Locator("#retryAthleteLoad").ClickAsync();
        await Assertions.Expect(page.Locator("#guessAgeContainer")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#athleteLoadError")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeVisibleAsync();
        Assert.Null(await page.Locator("#detailsModal .modal-content").GetAttributeAsync("data-server-rendered-loading"));
    }

    private static Task<string[]> ReadRows(IPage page) => page.Locator(".leaderboard table tbody tr[data-athlete-name]:visible").EvaluateAllAsync<string[]>(
        """
        rows => rows.map(row => [row.id, row.dataset.athleteName, row.querySelector('.rank').textContent,
            row.querySelector('.age-reduction').textContent, row.style.getPropertyValue('--lb-reach')].join('|'))
        """);

    private static Task WaitForLocalStylesheetsAsync(IPage page) => page.WaitForFunctionAsync(
        """
        () => [...document.querySelectorAll('link[rel="stylesheet"]')]
            .filter(link => new URL(link.href).origin === location.origin)
            .every(link => link.sheet !== null)
        """);

    private static Task<string[]> ReadPodiumScoreStyles(IPage page) => page.Locator(".podium .age-reduction").EvaluateAllAsync<string[]>(
        "scores => scores.map(score => { const value = getComputedStyle(score); const label = getComputedStyle(score.parentElement); return [value.fontSize, value.color, label.fontSize, label.color].join('|'); })");

    private static Task<string[]> ProfileFacts(IPage page) => page.EvaluateAsync<string[]>(
        "() => ['athleteName', 'athleteRankings', 'athleteBio', 'chronologicalAge', 'lowestPhenoAge', 'lowestBortzAge', 'ageReduction', 'ageReductionPercent', 'bortzAgeReduction', 'bortzAgeReductionPercent'].map(id => document.getElementById(id)?.textContent.trim() ?? '')");
}
