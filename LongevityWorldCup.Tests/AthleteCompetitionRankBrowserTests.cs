using Microsoft.Playwright;
using System.Text.Json.Nodes;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadC)]
public sealed class AthleteCompetitionRankBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData("Michael Lustgarten", false, 320)]
    [InlineData("Michael Lustgarten", false, 1280)]
    [InlineData("Benjamin Garden", true, 320)]
    [InlineData("Valerie Orsoni", true, 1280)]
    public async Task ProfileRanks_UseTheNameForUltimateOnlyAndLinksForBetterViews(
        string name, bool isPro, int width)
    {
        await using var context = await NewContextAsync(width);
        var page = await context.NewPageAsync();

        var ultimateRank = await ReadLeaderboardRankAsync(page, name, "ultimate");
        var bortzRank = isPro ? await ReadLeaderboardRankAsync(page, name, "bortz") : null;
        var phenoRank = await ReadLeaderboardRankAsync(page, name, "pheno");
        var callingUrl = page.Url;
        await Row(page, name).Locator(".athlete-name").ClickAsync();
        await WaitForProfileAsync(page);
        var profileUrl = page.Url;

        await Assertions.Expect(page.Locator("#athleteName")).ToContainTextAsync(name);
        Assert.Contains($"ranked #{ultimateRank}", await page.Locator("#shareAthleteProfile").GetAttributeAsync("data-share-text"));
        Assert.DoesNotContain("rank:", await page.Locator("#lowestPhenoAgeContainer").InnerTextAsync());
        if (isPro)
        {
            Assert.Equal(ultimateRank, bortzRank);
            Assert.True(int.Parse(ultimateRank) <= int.Parse(phenoRank));
            await AssertTitleRankAsync(page, ultimateRank);
        }
        else
        {
            Assert.True(int.Parse(phenoRank) < int.Parse(ultimateRank));
            await Assertions.Expect(page.Locator("#athleteName")).Not.ToContainTextAsync("#");
            await Assertions.Expect(CompetitionLink(page, "ultimate").Locator("span")).ToHaveTextAsync("Ultimate League");
            await Assertions.Expect(CompetitionLink(page, "ultimate")).ToHaveAttributeAsync("aria-label", $"Ultimate League rank {ultimateRank}");
            await Assertions.Expect(CompetitionLink(page, "ultimate").Locator("strong")).ToHaveTextAsync($"#{ultimateRank}");
            await AssertClockRankLinkAsync(page, "pheno", "Pheno", phenoRank);
            await Assertions.Expect(page.Locator("#athleteRankings a")).ToHaveCountAsync(2);
            await Assertions.Expect(page.Locator("#athleteRankings a").First).ToHaveAttributeAsync("data-competition", "ultimate");
        }
        await Assertions.Expect(CompetitionLink(page, "bortz")).ToHaveCountAsync(0);
        if (isPro)
            await Assertions.Expect(CompetitionLink(page, "pheno")).ToHaveCountAsync(0);

        Assert.True(await page.EvaluateAsync<bool>("""
            () => {
                const rankRow = document.querySelector('#athleteRankings');
                const nameElement = document.querySelector('#athleteName');
                const name = nameElement.getBoundingClientRect();
                const rankings = rankRow.hidden ? name : rankRow.getBoundingClientRect();
                const bio = document.querySelector('#athleteBio').getBoundingClientRect();
                return (rankRow.hidden || rankings.top >= name.bottom) && rankings.bottom <= bio.top
                    && rankings.bottom <= innerHeight
                    && nameElement.scrollWidth <= nameElement.clientWidth
                    && [...document.querySelectorAll('#athleteRankings a')].every(link => {
                        const box = link.getBoundingClientRect();
                        return box.width >= 44 && box.height >= 44 && box.left >= rankings.left && box.right <= rankings.right + 1;
                    });
            }
            """), "The name and rank must fit the profile header, with usable links when two views are shown.");
        if (!isPro)
        {
            var bestLink = CompetitionLink(page, "pheno");
            await bestLink.FocusAsync();
            await Assertions.Expect(bestLink).ToBeFocusedAsync();
            await bestLink.PressAsync("Enter");
            await AssertRankDestinationAsync(page, name, "pheno", phenoRank);
            await page.ReloadAsync();
            await AssertRankDestinationAsync(page, name, "pheno", phenoRank);

            await page.GoBackAsync();
            await page.WaitForURLAsync(profileUrl);
            await WaitForProfileAsync(page);
            await Assertions.Expect(page.Locator("#athleteName")).Not.ToContainTextAsync("#");

            await CompetitionLink(page, "ultimate").ClickAsync();
            await AssertRankDestinationAsync(page, name, "ultimate", ultimateRank);
            await page.GoBackAsync();
            await page.WaitForURLAsync(profileUrl);
            await WaitForProfileAsync(page);
        }

        await page.Locator("#closeAthleteDetailsModal").ClickAsync();
        await page.WaitForURLAsync(callingUrl);
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
        await Assertions.Expect(Row(page, name).Locator(".rank")).ToHaveTextAsync(phenoRank);
    }

    [Theory]
    [InlineData("improvement", "pheno-improvement", "Pheno Improvement", 320)]
    [InlineData("bortz-improvement", "bortz-improvement", "Bortz Improvement", 320)]
    [InlineData("crowd", "crowd", "Crowd Age", 1280)]
    [InlineData("unqualified-crowd", "bortz", "Bortz Age", 390)]
    public async Task ProfileRanks_IncludeImprovementAndQualifiedCrowdViews(
        string scenario, string competition, string label, int width)
    {
        var name = scenario == "improvement" ? "nopara73" : "Valerie Orsoni";
        var view = scenario == "unqualified-crowd" ? "bortz" : scenario;
        await using var context = await NewContextAsync(width);
        await context.RouteAsync("**/api/data/athletes*", async route =>
        {
            var isImageRefresh = new Uri(route.Request.Url).Query.Contains("profileImageRefresh=", StringComparison.Ordinal);
            var response = await route.FetchAsync();
            var athletes = JsonNode.Parse(await response.TextAsync())!.AsArray();
            var target = athletes.OfType<JsonObject>().Single(athlete => athlete["Name"]?.GetValue<string>() == name);
            foreach (var athlete in athletes.OfType<JsonObject>())
            {
                var isTarget = ReferenceEquals(athlete, target);
                // Keep the other improvement views behind the target's clock ranks.
                athlete["PhenoAgeImprovementFromWorst"] = isTarget
                    ? scenario == "improvement" ? -1000 : 0
                    : -1;
                if (scenario == "improvement" && athlete["Name"]?.GetValue<string>() == "Michael Lustgarten")
                    athlete["PhenoAgeImprovementFromWorst"] = -2000;
                athlete["BortzAgeImprovementFromWorst"] = isTarget
                    ? scenario == "bortz-improvement" ? -1000 : 0
                    : -1;
                athlete["CrowdAge"] = 20;
                athlete["CrowdCount"] = isTarget && scenario == "crowd" && !isImageRefresh ? 100
                    : isTarget && scenario == "unqualified-crowd" ? 99 : 0;
                if (isTarget && isImageRefresh)
                    athlete["ProfileImageId"] = new string('f', 64);
            }
            await route.FulfillAsync(new() { ContentType = "application/json", Body = athletes.ToJsonString() });
        });
        var page = await context.NewPageAsync();
        var ultimateRank = await ReadLeaderboardRankAsync(page, name, "ultimate");
        var fallbackView = "ultimate";
        var fallbackRank = ultimateRank;
        if (scenario is "unqualified-crowd" or "crowd")
        {
            var bortzRank = await ReadLeaderboardRankAsync(page, name, "bortz");
            var phenoRank = await ReadLeaderboardRankAsync(page, name, "pheno");
            if (int.Parse(bortzRank) < int.Parse(fallbackRank))
                (fallbackView, fallbackRank) = ("bortz", bortzRank);
            if (int.Parse(phenoRank) < int.Parse(fallbackRank))
                (fallbackView, fallbackRank) = ("pheno", phenoRank);
        }
        if (scenario == "unqualified-crowd")
        {
            view = competition = fallbackView;
            label = view == "ultimate" ? "Ultimate League" : view == "bortz" ? "Bortz Age" : "Pheno Age";
        }
        var bestRank = await ReadLeaderboardRankAsync(page, name, view);
        if (scenario != "unqualified-crowd")
            Assert.Equal(scenario == "improvement" ? "2" : "1", bestRank);
        await Row(page, name).Locator(".athlete-name").ClickAsync();
        await WaitForProfileAsync(page);

        if (view == "ultimate")
        {
            await AssertTitleRankAsync(page, ultimateRank);
            return;
        }
        await Assertions.Expect(page.Locator("#athleteName")).Not.ToContainTextAsync("#");
        await Assertions.Expect(page.Locator("#athleteRankings a")).ToHaveCountAsync(2);
        await Assertions.Expect(CompetitionLink(page, "ultimate").Locator("strong")).ToHaveTextAsync($"#{ultimateRank}");
        var bestLink = CompetitionLink(page, competition);
        await Assertions.Expect(bestLink.Locator("span")).ToHaveTextAsync(label);
        await Assertions.Expect(bestLink.Locator("strong")).ToHaveTextAsync($"#{bestRank}");
        await Assertions.Expect(bestLink).ToHaveAttributeAsync("href", $"/league/{view}#rank-{bestRank}");
        Assert.True(await page.Locator("#athleteRankings").EvaluateAsync<bool>("""
            rankings => {
                const links = [...rankings.querySelectorAll('a')];
                const ranks = links.map(link => link.querySelector('strong').getBoundingClientRect());
                return links.every(link => link.scrollWidth <= link.clientWidth)
                    && ranks.every(rank => Math.abs(ranks[0].bottom - rank.bottom) <= 1);
            }
            """), "Complete ranking view labels must fit and their rank values must align on mobile and desktop.");
        await bestLink.ClickAsync();
        await AssertRankDestinationAsync(page, name, view, bestRank);
        await page.ReloadAsync();
        await AssertRankDestinationAsync(page, name, view, bestRank);

        if (scenario == "crowd")
        {
            await page.GoBackAsync();
            await WaitForProfileAsync(page);
            Assert.True(await page.EvaluateAsync<bool>("() => window.refreshAthleteAfterStaleGuess('valerie-orsoni')"));
            await Assertions.Expect(CompetitionLink(page, "crowd")).ToHaveCountAsync(0);
            if (fallbackView == "ultimate")
                await AssertTitleRankAsync(page, ultimateRank);
            else
            {
                await Assertions.Expect(page.Locator("#athleteRankings a")).ToHaveCountAsync(2);
                await Assertions.Expect(page.Locator("#athleteName")).Not.ToContainTextAsync("#");
                await Assertions.Expect(CompetitionLink(page, fallbackView).Locator("strong")).ToHaveTextAsync($"#{fallbackRank}");
                await Assertions.Expect(CompetitionLink(page, "ultimate").Locator("strong")).ToHaveTextAsync($"#{ultimateRank}");
            }
        }
    }

    [Theory]
    [InlineData("pageshow")]
    [InlineData("popstate")]
    public async Task HistoryRestoration_ReconcilesNativeSelectionWithoutWaitingForPrizes(string eventType)
    {
        const string name = "Michael Lustgarten";
        await using var context = await NewContextAsync(390);
        var page = await context.NewPageAsync();
        var phenoRank = await ReadLeaderboardRankAsync(page, name, "pheno");
        var ultimateRank = await ReadLeaderboardRankAsync(page, name, "ultimate");
        Assert.NotEqual(ultimateRank, phenoRank);

        var prizeRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releasePrize = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/bitcoin/btcusd", async route =>
        {
            prizeRequested.TrySetResult();
            await releasePrize.Task;
            await route.FulfillAsync(new() { ContentType = "application/json", Body = "{\"btcToUsdRate\":100000}" });
        });
        try
        {
            await page.GotoAsync($"/?search={Uri.EscapeDataString(name)}");
            await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
            await Assertions.Expect(Row(page, name).Locator(".rank")).ToHaveTextAsync(ultimateRank);
            await prizeRequested.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var restoredUrl = $"/league/pheno?search={Uri.EscapeDataString(name)}&utm_source=history-test#rank-{phenoRank}";
            await page.EvaluateAsync("""
                ({ EventType, Url }) => {
                    history.replaceState(history.state, '', Url);
                    // Native history restoration happens after the event, without
                    // input/change events. Force that order while prizes are held.
                    window.dispatchEvent(EventType === 'pageshow'
                        ? new PageTransitionEvent('pageshow', { persisted: true })
                        : new PopStateEvent('popstate', { state: history.state }));
                    document.getElementById('view-pheno').checked = true;
                }
                """, new { EventType = eventType, Url = restoredUrl });

            await Assertions.Expect(Row(page, name).Locator(".rank")).ToHaveTextAsync(phenoRank);
            await Assertions.Expect(page.Locator($"#rank-{phenoRank}")).ToHaveAttributeAsync("data-athlete-name", name);
            await Assertions.Expect(page.Locator(".leaderboard-selection-chip")).ToHaveCountAsync(2);
            Assert.Equal(restoredUrl, new Uri(page.Url).PathAndQuery + new Uri(page.Url).Fragment);

            await using var retainedRow = await Row(page, name).ElementHandleAsync();
            await page.EvaluateAsync("""
                eventType => new Promise(resolve => {
                    window.dispatchEvent(eventType === 'pageshow'
                        ? new PageTransitionEvent('pageshow', { persisted: true })
                        : new PopStateEvent('popstate', { state: history.state }));
                    // Run after the reconciliation task, without a timed sleep.
                    setTimeout(resolve, 0);
                })
                """, eventType);
            Assert.True(await retainedRow!.EvaluateAsync<bool>("row => row.isConnected"),
                "Restoring an unchanged selection must preserve the athlete row and its return-focus target.");
        }
        finally
        {
            releasePrize.TrySetResult();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LatePodiumHydration_PreservesTheIncomingRankOrOpenProfileUrl(bool openProfile)
    {
        await using var context = await NewContextAsync(1280);
        var releasePodium = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/bitcoin/btcusd", async route =>
        {
            await releasePodium.Task;
            await route.FulfillAsync(new() { ContentType = "application/json", Body = "{\"btcToUsdRate\":100000}" });
        });
        var page = await context.NewPageAsync();
        try
        {
            await page.GotoAsync("/?view=pheno&utm_source=rank-link#rank-37");
            await Assertions.Expect(page.Locator(".leaderboard-selection-chip")).ToHaveCountAsync(1);
            if (openProfile)
            {
                await Row(page, "Michael Lustgarten").Locator(".athlete-name").ClickAsync();
                await WaitForProfileAsync(page);
            }
            var expectedUrl = page.Url;
            releasePodium.TrySetResult();
            await Assertions.Expect(page.Locator(".podium-item:not(.podium-skeleton-item)")).ToHaveCountAsync(3);
            Assert.Equal(expectedUrl, page.Url);
            if (!openProfile)
                Assert.Equal("#rank-37", new Uri(page.Url).Fragment);
        }
        finally
        {
            releasePodium.TrySetResult();
        }
    }

    [Theory]
    [InlineData(390)]
    [InlineData(1280)]
    public async Task ImprovementRankFragments_LandWithOneAthleteOfContext(int width)
    {
        await using var context = await NewContextAsync(width);
        // Exercise a warm standings response arriving before the first dock
        // frame. Other animation and input work follows the browser's clock.
        if (width == 1280)
            await context.AddInitScriptAsync("""
                (() => {
                    const frame = window.requestAnimationFrame.bind(window);
                    let hydrated = false;
                    document.addEventListener('lwc:standings-ready', () => { hydrated = true; }, { once: true });
                    window.requestAnimationFrame = callback => {
                        if (hydrated || callback.name !== 'measure' || !new Error().stack.includes('/js/leaderboard-dock.js'))
                            return frame(callback);
                        const afterHydration = time => hydrated ? callback(time) : frame(afterHydration);
                        return frame(afterHydration);
                    };
                })()
                """);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/league/improvement#rank-37");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");

        foreach (var rank in new[] { 37, 2, 1 })
        {
            if (rank != 37) await page.EvaluateAsync("rank => location.hash = 'rank-' + rank", rank);
            await Assertions.Expect(page.Locator("tr[aria-current='location'] .rank")).ToHaveTextAsync(rank.ToString());
            const string inContext = """
                rank => {
                    const context = document.getElementById('rank-' + Math.max(1, rank - 1));
                    const target = document.getElementById('rank-' + rank);
                    const headings = [...target.closest('table').tHead.querySelectorAll('th')]
                        .filter(th => th.getClientRects().length);
                    const top = Math.max(...headings.map(th => th.getBoundingClientRect().bottom));
                    const gap = context.getBoundingClientRect().top - top;
                    return gap >= -1 && gap <= 8 && target.getBoundingClientRect().bottom <= innerHeight;
                }
                """;
            await page.WaitForFunctionAsync(inContext, rank);
            if (rank == 37)
            {
                // Rotate within the compact layout and across the tablet breakpoint.
                await page.SetViewportSizeAsync(width == 390 ? 844 : 768, width);
                await page.WaitForFunctionAsync(inContext, rank);
                await page.SetViewportSizeAsync(width, 844);
                await page.WaitForFunctionAsync(inContext, rank);
            }
        }

        if (width <= 768)
        {
            await page.Locator(".sidebar-toggle").ClickAsync();
            var improvement = page.Locator("input[name='agingClockView'][value='improvement']");
            await Assertions.Expect(improvement).ToBeCheckedAsync();
            await improvement.UncheckAsync();
            await page.Locator("#showLeaderboardResults").ClickAsync();
        }
        else
        {
            await page.Locator("label[for='view-ultimate']").ClickAsync();
        }
        await Assertions.Expect(page.Locator("#view-ultimate")).ToBeCheckedAsync();
        await Assertions.Expect(page.Locator("tr[aria-current='location']")).ToHaveIdAsync("rank-1");
        await Assertions.Expect(page.Locator("#rank-1 .rank")).ToHaveTextAsync("1");
    }

    [Theory]
    [InlineData("/athlete/michael-lustgarten")]
    [InlineData("/about")]
    public async Task DirectAndSharedProfiles_UseTheSameCompetitionContext(string entry)
    {
        await using var context = await NewContextAsync(390);
        var page = await context.NewPageAsync();
        const string name = "Michael Lustgarten";
        var phenoRank = await ReadLeaderboardRankAsync(page, name, "pheno");
        await page.GotoAsync(entry);
        if (entry == "/about")
            await page.Locator("main.documentation-page a[href='/athlete/michael-lustgarten']").First.ClickAsync();
        await WaitForProfileAsync(page);
        await Assertions.Expect(page.Locator("#athleteName")).Not.ToContainTextAsync("#");
        await AssertClockRankLinkAsync(page, "pheno", "Pheno", phenoRank);
        await CompetitionLink(page, "pheno").ClickAsync();
        await AssertRankDestinationAsync(page, name, "pheno", phenoRank);
    }

    [Fact]
    public async Task ReusingTheProfile_RemovesThePreviousAthletesBetterRankingView()
    {
        await using var context = await NewContextAsync(390);
        var page = await context.NewPageAsync();
        await ReadLeaderboardRankAsync(page, "Michael Lustgarten", "ultimate");
        await Row(page, "Michael Lustgarten").Locator(".athlete-name").ClickAsync();
        await WaitForProfileAsync(page);
        await Assertions.Expect(CompetitionLink(page, "pheno")).ToBeVisibleAsync();
        await page.Locator("#closeAthleteDetailsModal").ClickAsync();
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();

        await page.Locator("#athleteSearch").FillAsync("Benjamin Garden");
        var ultimateRank = (await Row(page, "Benjamin Garden").Locator(".rank").InnerTextAsync()).Trim();
        await Row(page, "Benjamin Garden").Locator(".athlete-name").ClickAsync();
        await WaitForProfileAsync(page);
        await AssertTitleRankAsync(page, ultimateRank);
        await Assertions.Expect(CompetitionLink(page, "bortz")).ToHaveCountAsync(0);
        await Assertions.Expect(CompetitionLink(page, "pheno")).ToHaveCountAsync(0);
    }

    [Theory]
    [InlineData(99)]
    [InlineData(100)]
    public async Task AcceptedCrowdGuess_RefreshesTheBestViewAndSurvivesReopening(int initialGuessCount)
    {
        const string name = "Valerie Orsoni";
        await using var context = await NewContextAsync(390, skipGuess: false);
        await context.RouteAsync("**/api/data/athletes", async route =>
        {
            var response = await route.FetchAsync();
            var athletes = JsonNode.Parse(await response.TextAsync())!.AsArray();
            foreach (var athlete in athletes.OfType<JsonObject>())
            {
                var isTarget = athlete["Name"]?.GetValue<string>() == name;
                // Give every rival a near-zero age reduction and the target a worse starting score.
                var birthYear = athlete["DateOfBirth"]!["Year"]!.GetValue<int>();
                athlete["CrowdAge"] = DateTime.UtcNow.Year - birthYear + (isTarget ? 10 : 0);
                athlete["CrowdCount"] = isTarget ? initialGuessCount : 100;
                athlete["PhenoAgeImprovementFromWorst"] = isTarget ? 0 : -1;
                athlete["BortzAgeImprovementFromWorst"] = isTarget ? 0 : -1;
            }
            await route.FulfillAsync(new() { ContentType = "application/json", Body = athletes.ToJsonString() });
        });
        var submissions = 0;
        await context.RouteAsync("**/api/Guess/athlete-age**", async route =>
        {
            submissions++;
            await route.FulfillAsync(new()
            {
                ContentType = "application/json",
                Body = new JsonObject
                {
                    ["crowdAge"] = 1, ["crowdCount"] = initialGuessCount + 1,
                    ["actualAge"] = 40, ["guessAccepted"] = true
                }.ToJsonString()
            });
        });
        var page = await context.NewPageAsync();
        var ultimateRank = await ReadLeaderboardRankAsync(page, name, "ultimate");
        await Row(page, name).Locator(".athlete-name").ClickAsync();
        await WaitForProfileAsync(page);
        await AssertTitleRankAsync(page, ultimateRank);
        await Assertions.Expect(CompetitionLink(page, "crowd")).ToHaveCountAsync(0);
        await page.Locator("#gmaRange").EvaluateAsync("range => { range.value = '40'; range.dispatchEvent(new Event('input', { bubbles: true })); }");
        await page.Locator("#guessAgeContainer .gma-btn--primary").ClickAsync();

        await Assertions.Expect(CompetitionLink(page, "crowd").Locator("strong")).ToHaveTextAsync("#1");
        await Assertions.Expect(page.Locator("#crowdCount")).ToHaveTextAsync((initialGuessCount + 1).ToString());
        await Assertions.Expect(page.Locator("#athleteRankings a")).ToHaveCountAsync(2);
        await Assertions.Expect(page.Locator("#athleteName")).ToHaveTextAsync(name);
        await Assertions.Expect(CompetitionLink(page, "ultimate").Locator("strong")).ToHaveTextAsync($"#{ultimateRank}");
        await page.Locator("#closeAthleteDetailsModal").ClickAsync();
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
        await Row(page, name).Locator(".athlete-name").ClickAsync();
        await WaitForProfileAsync(page);
        await Assertions.Expect(page.Locator("#athleteName")).ToHaveTextAsync(name);
        await Assertions.Expect(CompetitionLink(page, "crowd").Locator("strong")).ToHaveTextAsync("#1");
        await Assertions.Expect(CompetitionLink(page, "crowd")).ToHaveAttributeAsync("href", "/league/crowd#rank-1");
        await Assertions.Expect(page.Locator("#crowdCount")).ToHaveTextAsync((initialGuessCount + 1).ToString());
        Assert.Equal(1, submissions);
    }

    [Theory]
    [InlineData("/", 1440)]
    [InlineData("/leaderboard", 390)]
    public async Task SearchFindsDisqualifiedProfilesWithoutRestoringTheirResults(string path, int width)
    {
        await using var context = await NewContextAsync(width, skipGuess: false);
        var page = await context.NewPageAsync();
        await page.GotoAsync(path);
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        var search = page.Locator("#athleteSearch");
        var matches = page.Locator(".archive-profile:visible");
        var summary = page.Locator("#leaderboardResultCount");
        var initial = await summary.InnerTextAsync();
        await Assertions.Expect(matches).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator("label[data-generation='16th Century'] .filter-count")).ToHaveTextAsync("2");
        await Assertions.Expect(page.Locator("label[data-flag='Scotland'] input")).ToBeEnabledAsync();
        await search.FillAsync("maclx");
        await Assertions.Expect(page.Locator(".leaderboard .no-results")).ToBeVisibleAsync();
        await search.FillAsync("macl");
        await Assertions.Expect(summary).ToHaveTextAsync("2 disqualified");
        await Assertions.Expect(page.Locator("#leaderboardColumns")).ToBeHiddenAsync();
        await Assertions.Expect(matches).ToHaveCountAsync(2);
        await Assertions.Expect(page.Locator(".leaderboard .no-results, .leaderboard [id^='rank-']:visible")).ToHaveCountAsync(0);
        if (path == "/")
            await Assertions.Expect(page.Locator("#viewAllAthletesBtn")).ToHaveAttributeAsync("href", "/leaderboard?search=macl");
        else
            Assert.DoesNotContain("macleod", await page.Locator("#pageStructuredData").TextContentAsync(), StringComparison.OrdinalIgnoreCase);

        Assert.False(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth > innerWidth"));
        var connor = page.Locator(".archive-profile[href='/athlete/connor-macleod']");
        await connor.ClickAsync();
        await Assertions.Expect(page.Locator("#athleteRuling")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#athleteGeneration a")).ToHaveAttributeAsync("href", "/league/16th-century");
        await Assertions.Expect(page.Locator("#athleteFlag a")).ToHaveAttributeAsync("href", "/flag/scotland");
        await Assertions.Expect(page.Locator("#detailsModal .standing-rank")).ToHaveCountAsync(0);
        await page.Locator("#detailsModal .athlete-step[data-step='next']:visible").First.ClickAsync();
        await Assertions.Expect(page.Locator("#athleteName")).ToHaveTextAsync("Duncan MacLeod");
        await page.Locator("#detailsModal .athlete-step[data-step='previous']:visible").First.ClickAsync();
        await Assertions.Expect(page.Locator("#athleteName")).ToContainTextAsync("Connor MacLeod");
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(connor).ToBeFocusedAsync();
        await search.FillAsync("Duncan Highlander");
        await Assertions.Expect(matches).ToHaveCountAsync(1);
        await Assertions.Expect(matches).ToContainTextAsync("Duncan MacLeod");
        await search.FillAsync("macloed");
        await Assertions.Expect(matches).ToHaveCountAsync(2);
        await Assertions.Expect(summary).ToHaveTextAsync("2 disqualified");
        await Assertions.Expect(page.Locator(".leaderboard [id^='rank-']:visible")).ToHaveCountAsync(0);
        await search.FillAsync("");
        await Assertions.Expect(summary).ToHaveTextAsync(initial);
        await Assertions.Expect(page.Locator("#leaderboardColumns")).ToBeVisibleAsync();
        await Assertions.Expect(matches).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task ChangingOrder_KeepsSimilarNameMatchesInTheArchive()
    {
        await using var context = await NewContextAsync(390);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard?search=macloed&sort=age");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        var matches = page.Locator(".archive-profile:visible");
        await Assertions.Expect(matches).ToHaveCountAsync(2);

        await page.Locator("#leaderboardOrderToggle").ClickAsync();
        await page.Locator("#leaderboardOrderDirection").ClickAsync();
        Assert.Contains("dir=desc", page.Url);
        await Assertions.Expect(matches).ToHaveCountAsync(2);
        await Assertions.Expect(page.Locator("#leaderboardResultCount")).ToHaveTextAsync("2 disqualified");
        await Assertions.Expect(page.Locator(".leaderboard .no-results, .leaderboard [id^='rank-']:visible")).ToHaveCountAsync(0);
    }

    [Theory]
    [InlineData("/league/16th-century", 390)]
    [InlineData("/flag/scotland", 1280)]
    public async Task ArchivedCohortLinksWorkBeforeAndAfterHydration(string path, int width)
    {
        await using var context = await NewContextAsync(width);
        var page = await context.NewPageAsync();
        var release = new TaskCompletionSource();
        await page.RouteAsync("**/api/data/athletes", async route =>
        {
            await release.Task;
            await route.ContinueAsync();
        });
        await page.GotoAsync(path, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        async Task CheckBoard()
        {
            await Assertions.Expect(page.Locator(".archive-profile:visible")).ToHaveCountAsync(2);
            await Assertions.Expect(page.Locator(".leaderboard .no-results, .leaderboard-archives .rank")).ToHaveCountAsync(0);
            var ranked = await page.Locator(".leaderboard tbody tr[data-athlete-name]:visible").CountAsync();
            Assert.Equal(ranked > 0, await page.Locator("#leaderboardColumns").IsVisibleAsync());
            var count = ranked > 0 ? $"{ranked} ranked · 2 disqualified" : "2 disqualified";
            await Assertions.Expect(page.Locator("#leaderboardResultCount")).ToHaveTextAsync(count);
            Assert.False(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth > innerWidth"));
        }
        try { await CheckBoard(); }
        finally { release.SetResult(); }
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await CheckBoard();
        await Assertions.Expect(page.Locator(".archive-ruling:visible").First).ToHaveAttributeAsync("href", "/history#2026-december---the-macleod-ruling");
        await page.Locator("#athleteSearch").FillAsync("MacLoads 1518");
        await Assertions.Expect(page.Locator(".archive-profile:visible")).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator(".archive-profile:visible")).ToContainTextAsync("Connor MacLeod");
    }

    [Theory]
    [InlineData("connor-macleod", true, 390)]
    [InlineData("duncan-macleod", false, 1280)]
    public async Task DisqualifiedProfileLinksToEvidenceAndRulingWithoutEnteringTheField(string slug, bool deceased, int width)
    {
        await using var context = await NewContextAsync(width, skipGuess: false);
        var page = await context.NewPageAsync();
        await page.GotoAsync($"/athlete/{slug}?guessmyage=1");
        await Assertions.Expect(page.Locator("#shareAthleteProfile")).ToBeEnabledAsync();
        var profile = page.Locator("#detailsModal");
        await Assertions.Expect(profile.Locator("#athleteName .profile-deceased")).ToHaveCountAsync(deceased ? 1 : 0);
        await Assertions.Expect(profile.Locator("#athleteName")).Not.ToContainTextAsync("#");
        await Assertions.Expect(profile.Locator("#athleteRankContainer")).ToBeHiddenAsync();
        await Assertions.Expect(profile.Locator("#modalBadgeStrip")).ToBeEmptyAsync();
        await Assertions.Expect(profile.Locator(".guess-mode")).ToHaveCountAsync(0);
        Assert.DoesNotContain("(rank:", await profile.InnerTextAsync());
        var stamp = profile.Locator(".ruling-stamp");
        var href = await stamp.GetAttributeAsync("href");
        var evidence = await profile.Locator(".ruling-evidence").GetAttributeAsync("href");
        Assert.StartsWith("/history#", href);
        var rulingLink = profile.GetByRole(AriaRole.Link, new() { Name = "Official ruling", Exact = true });
        await Assertions.Expect(rulingLink).ToBeVisibleAsync();
        Assert.Equal(href, await rulingLink.GetAttributeAsync("href"));
        Assert.StartsWith("https://www.youtube.com/watch?", evidence);
        await (deceased ? stamp : rulingLink).PressAsync("Enter");
        await page.WaitForURLAsync("**" + href);
        var ruling = page.Locator("h3:target").Locator("..");
        await Assertions.Expect(ruling.Locator($"a[href='{evidence}']")).ToBeVisibleAsync();
        await ruling.Locator("a[href^='/ruleset#']").ClickAsync();
        await Assertions.Expect(page.Locator(".ruleset-rule:has(h2:target) a[href='" + href + "']")).ToBeVisibleAsync();
    }

    private async Task<IBrowserContext> NewContextAsync(int width, bool skipGuess = true)
    {
        var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            ViewportSize = new() { Width = width, Height = 844 },
            ReducedMotion = ReducedMotion.Reduce,
            Locale = "en-US"
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        if (skipGuess)
            await context.AddInitScriptAsync("localStorage.setItem('gmaSkipAll','true')");
        return context;
    }

    private static async Task<string> ReadLeaderboardRankAsync(IPage page, string name, string view)
    {
        var route = view == "ultimate" ? "/leaderboard" : $"/league/{view}";
        await page.GotoAsync($"{route}?search={Uri.EscapeDataString(name)}");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        if (view != "ultimate")
            await Assertions.Expect(page.Locator($"#view-{view}")).ToBeCheckedAsync();
        await Assertions.Expect(page.Locator("#athleteSearch")).ToHaveValueAsync(name);
        await Assertions.Expect(page.Locator(".leaderboard-selection-chip")).ToHaveCountAsync(view == "ultimate" ? 1 : 2);
        await Assertions.Expect(Row(page, name)).ToBeVisibleAsync();
        return (await Row(page, name).Locator(".rank").InnerTextAsync()).Trim();
    }

    private static async Task AssertTitleRankAsync(IPage page, string rank)
    {
        await Assertions.Expect(page.Locator("#athleteName .modal-rank-text")).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator("#athleteName .modal-rank-text")).ToHaveTextAsync($"(#{rank})");
        await Assertions.Expect(page.Locator("#athleteName")).Not.ToContainTextAsync("Ultimate League");
        await Assertions.Expect(page.Locator("#athleteRankings")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#athleteRankings a")).ToHaveCountAsync(0);
    }

    private static async Task AssertClockRankLinkAsync(IPage page, string view, string clock, string rank)
    {
        var link = CompetitionLink(page, view);
        await Assertions.Expect(link.Locator("span")).ToHaveTextAsync($"{clock} Age");
        await Assertions.Expect(link.Locator("strong")).ToHaveTextAsync($"#{rank}");
        await Assertions.Expect(link).ToHaveAttributeAsync("aria-label", $"{clock} Age League rank {rank}");
        await Assertions.Expect(link).ToHaveAttributeAsync("href", $"/league/{view}#rank-{rank}");
    }

    private static async Task AssertRankDestinationAsync(IPage page, string name, string view, string rank)
    {
        var path = view == "ultimate" ? "/leaderboard" : $"/league/{view}";
        await page.WaitForURLAsync(url => new Uri(url).AbsolutePath == path && new Uri(url).Fragment == $"#rank-{rank}");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await Assertions.Expect(page.Locator($"#view-{view}")).ToBeCheckedAsync();
        await Assertions.Expect(page.Locator(".leaderboard-selection-chip")).ToHaveCountAsync(view == "ultimate" ? 0 : 1);
        await Assertions.Expect(Row(page, name).Locator(".rank")).ToHaveTextAsync(rank);
        await Assertions.Expect(page.Locator($"#rank-{rank}")).ToHaveAttributeAsync("data-athlete-name", name);
        await Assertions.Expect(Row(page, name)).ToHaveAttributeAsync("aria-current", "location");
        await Assertions.Expect(Row(page, name)).ToBeInViewportAsync();
    }

    private static Task WaitForProfileAsync(IPage page) => page.WaitForSelectorAsync(
        "#detailsModal[style*='display: block'] .modal-content[data-athlete-slug]:not(.is-loading):not(.has-load-error)");

    private static ILocator Row(IPage page, string name) => page.Locator($".leaderboard tbody tr[data-athlete-name=\"{name}\"]");
    private static ILocator CompetitionLink(IPage page, string view) => page.Locator($"#athleteRankings a[data-competition='{view}']");
}
