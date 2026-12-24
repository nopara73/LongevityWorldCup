using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadC)]
public sealed class LeaderboardInteractionContinuityBrowserTests(
    PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData("/", 2, false)]
    [InlineData("/", 3, false)]
    [InlineData("/", 3, true)]
    [InlineData("/leaderboard", 0, false)]
    public async Task BrowserBack_RestoresTheReadingPositionAndTheSameHomepageLayout(string path, int visits, bool search)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1440, Height = 900 },
            ReducedMotion = search ? ReducedMotion.NoPreference : ReducedMotion.Reduce
        });
        await context.AddInitScriptAsync($"if (!localStorage.getItem('lwcHomepageVisitCount:v1')) localStorage.setItem('lwcHomepageVisitCount:v1', '{visits}');");
        var page = await context.NewPageAsync();
        await page.GotoAsync(path);
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await page.EvaluateAsync("() => document.fonts.ready");
        if (search)
        {
            await page.Locator("#athleteSearch").FillAsync("michael");
            await page.WaitForFunctionAsync("() => new URL(location.href).searchParams.get('search') === 'michael'");
        }
        var target = path == "/" ? page.Locator("#events-root-index") : page.Locator(".leaderboard tbody tr[data-athlete-name]:visible").Nth(20);
        if (path == "/") await Assertions.Expect(page.Locator("#eventsStatus")).ToHaveTextAsync("Events loaded.");
        await page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
        await target.ScrollIntoViewIfNeededAsync();
        var position = await page.EvaluateAsync<double>("scrollY");
        var layout = await page.Locator("main").GetAttributeAsync("data-homepage-visit-layout");
        await page.GotoAsync("/about");
        await page.GoBackAsync();
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        Assert.Equal(layout, await page.Locator("main").GetAttributeAsync("data-homepage-visit-layout"));
        await page.WaitForFunctionAsync("y => Math.abs(scrollY - y) < 3", position);
        if (search)
        {
            // Intentional wait: Check native restoration past the old one-second opening scroll.
            await page.WaitForTimeoutAsync(1300);
            Assert.InRange(Math.Abs(await page.EvaluateAsync<double>("scrollY") - position), 0, 2);
        }
    }

    [Theory]
    [InlineData(390, "/leaderboard?filters=women%27s,gen%2520x&view=pheno")]
    [InlineData(1440, "/league/pheno")]
    public async Task SharedBoard_KeepsTheFirstStandingsInPlaceWhileControlsBecomeInteractive(int width, string path)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 }, ReducedMotion = ReducedMotion.NoPreference
        });
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/data/athletes", async route =>
        {
            await release.Task;
            await route.ContinueAsync();
        });
        var page = await context.NewPageAsync();
        var chip = page.GetByRole(AriaRole.Button, new() { Name = "Remove Pheno age filter" });
        var rows = page.Locator("#athleteLeaderboard tbody tr[data-athlete-name]:visible");
        const string positions = "rows => rows.slice(0, 4).map(row => row.getBoundingClientRect().top)";
        double[] before;
        try
        {
            await page.GotoAsync(path, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.EvaluateAsync("() => document.fonts.ready");
            await Assertions.Expect(chip).ToBeDisabledAsync();
            before = await rows.EvaluateAllAsync<double[]>(positions);
            Assert.Equal(4, before.Length);
        }
        finally { release.TrySetResult(); }
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await Assertions.Expect(chip).ToBeEnabledAsync();
        // Intentional wait: The old one-second scroll started after the board reported ready.
        await page.WaitForTimeoutAsync(1300);
        Assert.Equal(0, await page.EvaluateAsync<double>("scrollY"));
        var after = await rows.EvaluateAllAsync<double[]>(positions);
        Assert.Equal(before.Length, after.Length);
        for (var i = 0; i < before.Length; i++) Assert.InRange(Math.Abs(after[i] - before[i]), 0, 1);
        await chip.ClickAsync();
        await Assertions.Expect(page.Locator("#view-ultimate")).ToBeCheckedAsync();
        await Assertions.Expect(chip).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task SearchingWhileTheDirectoryLoads_PreservesTheFlagAndItsStandings()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1440, Height = 900 }, ReducedMotion = ReducedMotion.Reduce
        });
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/data/athletes", async route =>
        {
            await release.Task;
            await route.ContinueAsync();
        });
        var page = await context.NewPageAsync();
        var rows = page.Locator("#athleteLeaderboard tbody tr[data-athlete-name]:visible");
        try
        {
            await page.GotoAsync("/flag/sweden", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var standingCount = await rows.CountAsync();
            Assert.True(standingCount > 0);
            await page.Locator("#athleteSearch").FillAsync("markus");
            await page.WaitForFunctionAsync("() => new URL(location.href).searchParams.get('search') === 'markus'");
            Assert.Equal("/flag/sweden", new Uri(page.Url).AbsolutePath);
            Assert.Equal(standingCount, await rows.CountAsync());
        }
        finally { release.TrySetResult(); }
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await Assertions.Expect(page.Locator("input[name='flag'][value='Sweden']")).ToBeCheckedAsync();
        await Assertions.Expect(rows).ToHaveCountAsync(1);
        await Assertions.Expect(rows).ToHaveAttributeAsync("data-athlete-name", "Markus Mattiasson");
        await Assertions.Expect(rows.Locator(".rank")).ToHaveTextAsync("1");
    }

    [Fact]
    public async Task MobileSearch_ReadsGuessHistoryOnceAndLeavesSortingControlsAlone()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, HasTouch = true, IsMobile = true,
            ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        var counts = await page.EvaluateAsync<int[]>("""
            async () => {
                const input = document.getElementById('athleteSearch');
                const root = document.getElementById('athleteDialogRuntime');
                const label = document.querySelector('#leaderboardOrderPanel .order-selected-value');
                const selected = label.firstChild;
                const getItem = Storage.prototype.getItem;
                const query = root.querySelectorAll;
                let reads = 0, scans = 0;
                Storage.prototype.getItem = function (key) {
                    if (key === 'gmaAllGuesses') reads++;
                    return getItem.call(this, key);
                };
                root.querySelectorAll = function (selector) {
                    if (selector.includes(':checked')) scans++;
                    return query.call(this, selector);
                };
                try {
                    input.value = 'zzzz-no-athlete';
                    input.dispatchEvent(new Event('input', { bubbles: true }));
                    await new Promise(requestAnimationFrame);
                    return [reads, scans, Number(selected && selected === label.firstChild)];
                } finally {
                    Storage.prototype.getItem = getItem;
                    delete root.querySelectorAll;
                }
            }
            """);
        await Assertions.Expect(page.Locator(".no-results")).ToBeVisibleAsync();
        Assert.Equal([1, 0, 1], counts);
    }

    [Theory]
    [InlineData("/", 390)]
    [InlineData("/leaderboard", 1440)]
    public async Task Search_UpdatesOnTheNextFrame_AndClearCancelsPendingInput(string path, int width)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 900 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync(path);
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        var result = await page.EvaluateAsync<bool>("""
            async () => {
                const input = document.getElementById('athleteSearch');
                input.value = 'zzzz-no-athlete';
                input.dispatchEvent(new Event('input', { bubbles: true }));
                await new Promise(requestAnimationFrame);
                return [...document.querySelectorAll('.leaderboard tbody tr[data-athlete-name]')]
                    .every(row => row.style.display === 'none')
                    && document.querySelector('.no-results')?.textContent.includes('No athletes');
            }
            """);
        Assert.True(result, "Search retained the old athletes after the next rendering opportunity.");
        await page.EvaluateAsync("""
            () => {
                const input = document.getElementById('athleteSearch');
                for (const value of ['michael', '']) {
                    input.value = value;
                    input.dispatchEvent(new Event('input', { bubbles: true }));
                }
            }
            """);
        await Assertions.Expect(page.Locator(".no-results")).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator("#athleteSearch")).ToHaveValueAsync("");
        Assert.DoesNotContain("search=", new Uri(page.Url).Query);
    }

    [Theory]
    [InlineData(1440, false)]
    [InlineData(390, true)]
    public async Task RankingChanges_KeepNamesReadableDuringReordering_AndRespectMountedReducedMotion(int width, bool dark)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 900 },
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light,
            ReducedMotion = ReducedMotion.NoPreference
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await page.Mouse.ClickAsync(5, 100);
        var problems = await page.EvaluateAsync<string[]>("""
            () => {
                document.querySelector('label[for=view-pheno]').click();
                const rows = [...document.querySelectorAll('.leaderboard tbody tr[data-athlete-name]')]
                    .filter(row => row.style.display !== 'none' && row.getBoundingClientRect().top < innerHeight);
                const problems = [];
                for (const progress of [0, .25, .5, .75]) {
                    rows.flatMap(row => row.getAnimations()).forEach(animation => {
                        animation.pause();
                        animation.currentTime = animation.effect.getTiming().duration * progress;
                    });
                    const names = rows.map(row => row.querySelector('.athlete-name').getBoundingClientRect());
                    if (rows.some(row => Number(getComputedStyle(row).opacity) < .75))
                        problems.push('New results become unreadable before their delayed arrival.');
                    for (let i = 0; i < names.length; i++) for (let j = i + 1; j < names.length; j++) {
                        const a = names[i], b = names[j];
                        if (a.top < b.bottom && a.bottom > b.top && a.left < b.right && a.right > b.left)
                            problems.push('Athlete names cross and overlap during a ranking change.');
                    }
                }
                return problems;
            }
            """);
        Assert.Empty(problems);
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
        await Assertions.Expect(page.Locator(".lb-ghost")).ToHaveCountAsync(0);
        await page.WaitForFunctionAsync("() => [...document.querySelectorAll('.leaderboard tbody tr')].every(row => !row.getAnimations().length)");
    }

    [Theory]
    [InlineData("/", 390)]
    [InlineData("/leaderboard", 1440)]
    public async Task SearchWithTheSameResultCount_DoesNotRepeatTheLiveAnnouncement(string path, int width)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 900 }
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync(path);
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await page.Locator("#athleteSearch").FillAsync("zzzz-no-athlete");
        await Assertions.Expect(page.Locator("#leaderboardResultCount")).ToHaveTextAsync("0 athletes");
        await page.EvaluateAsync("""
            () => {
                window.countAnnouncements = [];
                const count = document.getElementById('leaderboardResultCount');
                new MutationObserver(() => countAnnouncements.push(count.textContent))
                    .observe(count, { childList: true, characterData: true, subtree: true });
            }
            """);
        await page.Locator("#athleteSearch").FillAsync("zzzz-no-athlete-again");
        await page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
        Assert.Empty(await page.EvaluateAsync<string[]>("countAnnouncements"));

        await page.Locator("#athleteSearch").FillAsync("");
        await Assertions.Expect(page.Locator("#leaderboardResultCount")).Not.ToHaveTextAsync("0 athletes");
        var announcements = await page.EvaluateAsync<string[]>("countAnnouncements");
        Assert.Equal(await page.Locator("#leaderboardResultCount").TextContentAsync(), Assert.Single(announcements));
    }

    [Fact]
    public async Task ByFlag_AppliesImmediately_AndTheNextRankingInputIsNotReplayed()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1440, Height = 900 }, ReducedMotion = ReducedMotion.NoPreference
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await page.Mouse.ClickAsync(5, 100);
        Assert.True(await page.EvaluateAsync<bool>("""
            () => {
                document.getElementById('group-flags').click();
                return document.getElementById('group-flags').checked
                    && document.querySelector('.leaderboard').classList.contains('leaderboard--flags');
            }
            """), "By Flag deferred its native selection until a document snapshot completed.");
        await page.Locator("label[for=view-pheno]").ClickAsync();
        await page.Locator("label[for=group-flags]").ClickAsync();
        await Assertions.Expect(page.Locator("#group-flags")).Not.ToBeCheckedAsync();
        await Assertions.Expect(page.Locator("#view-pheno")).ToBeCheckedAsync();
        await page.EvaluateAsync("() => Promise.allSettled(document.getElementById('athleteLeaderboard').getAnimations().map(animation => animation.finished))");
        await Assertions.Expect(page.Locator("#group-flags")).Not.ToBeCheckedAsync();
        await Assertions.Expect(page.Locator("#view-pheno")).ToBeCheckedAsync();
    }
}
