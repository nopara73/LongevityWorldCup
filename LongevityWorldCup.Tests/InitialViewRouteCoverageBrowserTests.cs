using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadC)]
public sealed class InitialViewRouteCoverageBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    // One route per template using the initial-view loading state.
    [Theory]
    [InlineData("/play")]
    [InlineData("/apply")]
    [InlineData("/review")]
    [InlineData("/proofs")]
    [InlineData("/edit-profile")]
    [InlineData("/pheno-age")]
    [InlineData("/bortz-age")]
    [InlineData("/internal/site-statistics.html")]
    [InlineData("/internal/custom-event-designer.html")]
    public async Task TaskPage_FinishesLoadingWithoutRecoveryOrErrors(string path)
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
        Assert.Equal(200, response?.Status);
        await page.WaitForFunctionAsync("() => !document.documentElement.hasAttribute('data-initial-view')");
        await Assertions.Expect(page.Locator(".initial-view-recovery")).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator(".initial-view-main")).ToHaveAttributeAsync("aria-busy", "false");
        Assert.Empty(errors);
    }
}
