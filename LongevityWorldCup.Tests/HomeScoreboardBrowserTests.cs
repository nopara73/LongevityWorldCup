using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadA)]
public sealed class HomeScoreboardBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture) : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData(false, ReducedMotion.NoPreference)]
    [InlineData(true, ReducedMotion.NoPreference)]
    [InlineData(true, ReducedMotion.Reduce)]
    public async Task Homepage_SectionsAndScoresAreReadableBeforeScrolling(bool javaScript, ReducedMotion motion)
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            JavaScriptEnabled = javaScript, ReducedMotion = motion, ViewportSize = new() { Width = 390, Height = 844 }
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        if (javaScript) await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");

        var rows = page.Locator("#athleteLeaderboard tbody tr[data-athlete-name]");
        Assert.True(await rows.CountAsync() > 0);
        Assert.Empty(await page.Locator(".section-container, #athleteLeaderboard tbody tr[data-athlete-name], .podium-score .age-reduction")
            .EvaluateAllAsync<string[]>("""
                elements => elements.filter(e => getComputedStyle(e).opacity !== '1' || getComputedStyle(e).color === 'rgba(0, 0, 0, 0)')
                    .map(e => e.id || e.className)
                """));
    }

    [Theory]
    [InlineData(1440, 900)]
    [InlineData(390, 844)]
    public async Task Press_KeepsScrolledPodiumLinkTargetsInPlace(int width, int height)
    {
        await using var context = await Browser.NewContextAsync(new() { ViewportSize = new() { Width=width, Height=height } });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync(App.BaseAddress.ToString());
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await page.EvaluateAsync("async () => { await document.fonts.ready; }");
        await page.Locator(".podium-item.first").EvaluateAsync("""
            async e => {
                scrollTo({top:scrollY + e.getBoundingClientRect().top + 40, behavior:'instant'});
                await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
            }
            """);
        await page.WaitForFunctionAsync("() => Math.abs(document.querySelector('.podium-item.first').getBoundingClientRect().top + 40) < 1");
        var links = page.Locator(".podium a.athlete-name");
        var scores = page.Locator(".podium-score");
        foreach (var text in await scores.AllInnerTextsAsync()) Assert.Contains("\nreduced", text.Replace("\r\n", "\n"));
        var before = await links.EvaluateAllAsync<double[]>("es=>es.map(e=>e.getBoundingClientRect().top)");
        await page.EvaluateAsync("() => window.dispatchEvent(new Event('pointerdown'))");
        var after = await links.EvaluateAllAsync<double[]>("es=>es.map(e=>e.getBoundingClientRect().top)");
        Assert.NotEmpty(before);
        Assert.Equal(before.Length, after.Length);
        for (var i = 0; i < before.Length; i++) Assert.InRange(Math.Abs(before[i] - after[i]), 0, 0.5);
        foreach (var text in await scores.AllInnerTextsAsync()) Assert.Contains("\nreduced", text.Replace("\r\n", "\n"));
    }

    [Theory]
    [InlineData(1440, 900, false)]
    [InlineData(390, 844, true)]
    public async Task HomeToBoard_TransitionsAndCleansNamesWithoutPageErrors(int width, int height, bool dark)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), ViewportSize = new() { Width=width, Height=height },
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.AddInitScriptAsync("""
            window.boardTransition=false;
            window.boardParsedAtReveal=false;
            window.addEventListener('pagereveal', e=>{
                if(e.viewTransition) window.boardParsedAtReveal=!!document.querySelector('#athleteLeaderboard')
                    && !!document.querySelector('#leaderboardBackAction');
                if(e.viewTransition) e.viewTransition.ready.then(()=>{
                    window.boardTransition=document.querySelector('#athleteLeaderboard')?.style.viewTransitionName==='lwc-board';
                },()=>{});
            });
            """);
        // Hold parsing after the shared header has run. Menu construction must
        // not release the receiving page's rel=expect render blocker early.
        await context.RouteAsync("**/leaderboard", async route =>
        {
            var response = await route.FetchAsync();
            var html = await response.TextAsync();
            await route.FulfillAsync(new()
            {
                Response = response,
                Body = html.Replace("<main data-leaderboard-page=\"full\">",
                    "<script src=\"/test-board-parser-pause.js\"></script><main data-leaderboard-page=\"full\">")
            });
        });
        await context.RouteAsync("**/test-board-parser-pause.js", async route =>
        {
            await Task.Delay(500);
            await route.FulfillAsync(new() { ContentType = "text/javascript", Body = "" });
        });
        var page=await context.NewPageAsync();
        var errors=new List<string>(); page.PageError+=(_,error)=>errors.Add(error);
        await page.GotoAsync("/");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await page.Locator(".rankings-btn").ClickAsync();
        await page.WaitForURLAsync("**/leaderboard");
        await page.WaitForFunctionAsync("() => window.boardTransition");
        Assert.True(await page.EvaluateAsync<bool>("() => window.boardParsedAtReveal"));
        await page.WaitForFunctionAsync("() => document.querySelector('#athleteLeaderboard').style.viewTransitionName===''");
        Assert.Empty(errors);
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
    }
}
