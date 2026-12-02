using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadC)]
public sealed class InitialViewRouteCoverageBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    // One route per document template. The ranking and Play suites exercise the
    // route-specific modes, and StandaloneRecoveryBrowserTests exercises the outage pages.
    public static TheoryData<string> Documents => new()
    {
        "/", "/leaderboard", "/events", "/longevitymaxxing",
        "/media", "/about", "/history", "/rejuvenation-olympics", "/ruleset", "/privacy",
        "/play", "/apply", "/review", "/proofs", "/edit-profile", "/unsubscribe", "/pheno-age", "/bortz-age",
        "/athlete/michael-lustgarten",
        "/event-board-embed.html?embed=1&athlete=michael_lustgarten&theme=dark&rows=all&linkNames=0",
        "/internal/site-statistics.html", "/internal/custom-event-designer.html",
        "/missing-public-page", "/error/503.html", "/swagger/index.html"
    };

    [Theory]
    [MemberData(nameof(Documents))]
    public async Task EveryDocument_ResolvesItsViewWithoutStrandingLoadingOrThrowing(string path)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, ReducedMotion = ReducedMotion.Reduce
        });
        await context.AddInitScriptAsync("""
            sessionStorage.setItem('selectedAthlete', JSON.stringify({
                Name: 'Michael Lustgarten', DisplayName: 'Michael Lustgarten',
                AccountEmail: 'firstpaint@example.test', ProfilePic: '/assets/content-images/play-athlete-placeholder.jpg',
                Division: "Men's", Flag: 'United States', Why: 'More healthy years.',
                DateOfBirth: { Year: 1980, Month: 5, Day: 20 }, Biomarkers: []
            }));
            sessionStorage.setItem('contactEmail', 'firstpaint@example.test');
            """);
        var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.PageError += (_, error) => errors.Add(error);
        var response = await page.GotoAsync(path, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        Assert.Equal(path == "/missing-public-page" ? 404 : 200, response?.Status);
        await page.WaitForFunctionAsync("() => !document.documentElement.hasAttribute('data-initial-view')");
        await Assertions.Expect(page.Locator(".initial-view-recovery")).ToHaveCountAsync(0);
        if (path == "/longevitymaxxing")
            await Assertions.Expect(page.Locator("main")).ToHaveAttributeAsync("aria-busy", "false");
        if (path.StartsWith("/athlete"))
            await Assertions.Expect(page.Locator("#detailsModal")).ToBeVisibleAsync();
        Assert.Empty(errors);
    }
}
