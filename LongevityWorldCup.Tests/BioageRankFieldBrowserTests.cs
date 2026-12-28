using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Tools;
using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadA)]
public sealed class BioageRankFieldBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture) : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData(195, 100)]
    [InlineData(390, 200)]
    public async Task RankPreview_OrdinaryRankUsesTheCardWidthBeforeWrapping(int width, int textPercent)
    {
        // 195 CSS pixels is a 390px browser window at native 200% zoom.
        // The independent delivery gallery also exercises chrome.tabs.setZoom(2).
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            ViewportSize = new() { Width = width, Height = 844 },
            ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await BioageFlowBrowserTests.OpenCalculatorForResultRevealAsync(page, "/pheno-age");
        await page.WaitForFunctionAsync("() => window.LwcBioAgeRankPreview");
        var fits = await page.EvaluateAsync<bool>("""
            async textPercent => {
                document.documentElement.style.fontSize = textPercent + '%';
                const result = document.querySelector('#phenoAgeResult');
                result.classList.add('show');
                result.dataset.bioageResultStage = 'rank';
                window.getSharedAthletes = () => Promise.resolve([]);
                await window.LwcBioAgeRankPreview.render('phenoAgeRankPreview', {
                    clock: 'pheno', ageReduction: -5, dateOfBirth: new Date(1980, 0, 1)
                });
                const number = document.querySelector('.bioage-rank-number');
                // A presentation fixture for an ordinary three-digit field rank.
                number.textContent = '#220';
                await document.fonts.ready;
                const range = document.createRange();
                range.selectNodeContents(number);
                const lines = [...range.getClientRects()].filter(r => r.width > 0);
                const card = result.getBoundingClientRect();
                return new Set(lines.map(r => Math.round(r.top))).size === 1
                    && lines.every(r => r.left >= card.left && r.right <= card.right);
            }
            """, textPercent);
        Assert.True(fits, "An ordinary rank must fit on one line using the card width, without reducing its font.");
    }

    [Theory]
    [InlineData("pheno", false, false)]
    [InlineData("pheno", true, false)]
    [InlineData("bortz", false, false)]
    [InlineData("bortz", true, false)]
    [InlineData("pheno", false, true)]
    [InlineData("bortz", true, true)]
    public async Task RankPreview_UsesBestReductionAcrossDatedPanels(string clock, bool reverse, bool historicalBirthYear)
    {
        var older = RedemptionArcTests.Panel("2026-01-01", 0);
        // The later draw can improve the reduction even with slightly worse biomarkers.
        var latest = RedemptionArcTests.Panel("2026-11-01", 0.001);
        var athlete = RedemptionArcTests.Athlete("backfill", older);
        if (historicalBirthYear)
        {
            athlete["DateOfBirth"]!["Year"] = 1592;
            older["CrpMgL"] = 1e-138;
            latest["CrpMgL"] = 1e-138;
        }
        var before = PhenoStatsCalculator.Compute(athlete, RedemptionArcTests.AsOf);
        athlete["Biomarkers"]!.AsArray().Add(latest);
        if (reverse)
            athlete["Biomarkers"] = new JsonArray(latest.DeepClone(), older.DeepClone());
        var expected = PhenoStatsCalculator.Compute(athlete, RedemptionArcTests.AsOf);
        var oldReduction = (clock == "pheno" ? before.AgeReduction : before.BortzAgeReduction)!.Value;
        var bestReduction = (clock == "pheno" ? expected.AgeReduction : expected.BortzAgeReduction)!.Value;
        Assert.True(bestReduction < oldReduction);
        Assert.True(clock == "pheno"
            ? expected.LowestPhenoAge < expected.PhenoRankResult!.BiologicalAge
            : expected.LowestBortzAge < expected.BortzRankResult!.BiologicalAge);

        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await BioageFlowBrowserTests.OpenCalculatorForResultRevealAsync(page, $"/{clock}-age");
        await page.WaitForFunctionAsync("() => window.LwcBioAgeRankPreview && window.PhenoAge && window.BortzAge");
        await page.EvaluateAsync("""
            async ({clock, athlete, reduction}) => {
                const row = JSON.parse(athlete);
                // An unreadable or pre-birth date cannot invalidate either valid result.
                const panel = row.Biomarkers[0];
                row.Biomarkers.push({ ...panel, Date: 'invalid' }, { ...panel, Date: '1500-01-01' });
                window.getSharedAthletes = () => Promise.resolve([row]);
                await window.LwcBioAgeRankPreview.render(clock + 'AgeRankPreview', {
                    clock, ageReduction: reduction, dateOfBirth: new Date(1980, 0, 1)
                });
            }
            """, new { clock, athlete = athlete.ToJsonString(), reduction = (bestReduction + oldReduction) / 2 });
        var preview = page.Locator($"#{clock}AgeRankPreview");
        await Assertions.Expect(preview.Locator(".bioage-rank-number")).ToHaveTextAsync("#2");
        await Assertions.Expect(preview.Locator(".bioage-rank-meta")).ToContainTextAsync("2 of 2");
        await Assertions.Expect(preview.Locator(".bioage-rank-row-name")).ToHaveTextAsync(new[] { "backfill", "You" });
        var score = await preview.Locator(".bioage-rank-row-score").First.InnerTextAsync();
        var displayed = double.Parse(score.TrimEnd('y'), System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(displayed, bestReduction - 0.05, bestReduction + 0.05);
    }
}
