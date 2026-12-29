using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;


[Collection(BrowserTestCollections.WorkloadC)]
public sealed class BioageFlowBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Fact]
    public async Task CalculatorSwitch_OnlyAnEditedDestinationKeepsItsOwnDraw()
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, IsMobile = true, HasTouch = true
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/bortz-age");
        await page.WaitForSelectorAsync(".bioage-biomarker-entry-ready");
        await page.GotoAsync("/pheno-age");
        await FlowActionDockBrowserTests.FillBioageStepOneAsync(page, "2026-06-01");
        await FlowActionDockBrowserTests.SetFormValuesAsync(page, new()
        {
            ["wbc"] = "5.5", ["lymphocyte"] = "32", ["mcv"] = "90", ["rcdw"] = "12.8",
            ["albumin"] = "4.6", ["ap"] = "60", ["creatinine"] = "0.9"
        });

        await page.GotoAsync("/bortz-age");
        await Assertions.Expect(page.Locator("#lwc-step-2")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#bortzBiomarkerProgress")).ToHaveTextAsync("7 of 22 biomarkers entered");
        await Assertions.Expect(page.Locator("#dob-year")).ToHaveValueAsync("1980");
        await Assertions.Expect(page.Locator("#blood-draw-date")).ToHaveValueAsync("2026-06-01");
        await Assertions.Expect(page.Locator("#lymphocyte_percentage")).ToHaveValueAsync("32");

        // Merely viewing the same panel must not leave a second copy after completion.
        await page.GotoAsync("/pheno-age");
        Assert.Null(await page.EvaluateAsync<string?>("sessionStorage.getItem('bioageDraft:bortz:v1')"));
        await page.GotoAsync("/bortz-age");
        await page.Locator("#albumin").FillAsync("3.9");
        await page.GotoAsync("/pheno-age");
        await Assertions.Expect(page.Locator("#albumin")).ToHaveValueAsync("4.6");
        await page.GotoAsync("/bortz-age");
        await Assertions.Expect(page.Locator("#albumin")).ToHaveValueAsync("3.9");
    }

    [Fact]
    public async Task CalculatorSwitch_PreservesDateOnlyEditsAndMapsCountAndLimitUnits()
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new());
        var page = await context.NewPageAsync();
        await page.GotoAsync("/pheno-age");
        await page.WaitForSelectorAsync(".bioage-biomarker-entry-ready");
        await page.Locator("#blood-draw-date").FillAsync("2025-10-11");
        await page.GotoAsync("/bortz-age");
        await Assertions.Expect(page.Locator("#blood-draw-date")).ToHaveValueAsync("2025-10-11");
        await FlowActionDockBrowserTests.FillBioageStepOneAsync(page, "2026-06-01");
        await FlowActionDockBrowserTests.FillBortzBiomarkersAsync(page);
        await page.Locator("#lymphocyte_percentageUnit").SelectOptionAsync(new SelectOptionValue { Index = 2 });
        await page.Locator("#lymphocyte_percentage").FillAsync("1.8");
        await page.Locator("#crpUnit").SelectOptionAsync("0.1");
        await page.Locator("#crp").FillAsync("<0.12");
        await page.GotoAsync("/pheno-age");
        await Assertions.Expect(page.Locator("#blood-draw-date")).ToHaveValueAsync("2025-10-11");
        await Assertions.Expect(page.Locator("#wbc")).ToHaveValueAsync("");

        await page.EvaluateAsync("window.LwcBioageFlow.clearBioageDraft('pheno')");
        await page.ReloadAsync();
        await Assertions.Expect(page.Locator("#continueButton")).ToBeEnabledAsync();
        await Assertions.Expect(page.Locator("#blood-draw-date")).ToHaveValueAsync("2026-06-01");
        await Assertions.Expect(page.Locator("#lymphocyte")).ToHaveValueAsync("1.8");
        await Assertions.Expect(page.Locator("#lymphocyteUnit option:checked")).ToHaveTextAsync("10³/µL");
        await Assertions.Expect(page.Locator("#crp")).ToHaveValueAsync("<0.12");
        await Assertions.Expect(page.Locator("#crpUnit")).ToHaveValueAsync("1");
        await Assertions.Expect(page.Locator("#crpUnit option:checked")).ToHaveTextAsync("mg/dL");
    }

    [Theory]
    [InlineData("pheno", 390)]
    [InlineData("bortz", 1440)]
    public async Task CalculatorLink_PreservesZeroPaddedBirthMonthAndDay(string clock, int width)
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 }
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync($"/{clock}-age?Year=1980&Month=02&Day=09&Date=2026-06-01");
        await page.WaitForSelectorAsync(".bioage-biomarker-entry-ready");

        await Assertions.Expect(page.Locator("#dob-month")).ToHaveValueAsync("2");
        await Assertions.Expect(page.Locator("#dob-day")).ToHaveValueAsync("9");
        await Assertions.Expect(page.Locator("#dob-day option[value='29']")).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator("#dob-day option[value='30']")).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator("#blood-draw-date")).ToHaveValueAsync("2026-06-01");
    }

    [Fact]
    public async Task BortzAgeCalculator_ConfiguredCapsPlateauInRawLaboratoryUnits()
    {
        var app = App;
        var browser = Browser;
        await using var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = app.BaseAddress.ToString(),
            Locale = "en-US"
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);

        var page = await context.NewPageAsync();
        await page.GotoAsync("/bortz-age", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync("() => typeof window.BortzAge?.calculateFeatureContribution === 'function'");

        var failures = await page.EvaluateAsync<string[]>(
            """
            () => window.BortzAge.features
                .filter(feature => feature.cap !== undefined && feature.capMode !== undefined)
                .flatMap(feature => {
                    const beyondCap = feature.capMode === 'floor' ? feature.cap / 2 : feature.cap * 2;
                    const atCap = window.BortzAge.calculateFeatureContribution(feature.cap, feature);
                    const beyond = window.BortzAge.calculateFeatureContribution(beyondCap, feature);
                    return Number.isFinite(atCap) && Math.abs(atCap - beyond) < 1e-12
                        ? []
                        : [feature.id];
                })
            """);

        Assert.Empty(failures);
    }

    [Theory]
    [InlineData("/pheno-age?update=1", "Glucose", "#glucose", "#glucoseUnit", "18.016", "e.g. 94", "1", "e.g. 5.2")]
    [InlineData("/bortz-age?update=1", "Hemoglobin A1c (HbA1c)", "#hba1c", "#hba1cUnit", "0.0915", "e.g. 5.4", "1", "e.g. 35")]
    public async Task UpdateBioageFlow_UsesSelectedAthleteAndKeepsUnitExamplesInSync(
        string path,
        string biomarkerHeader,
        string inputSelector,
        string unitSelector,
        string initialUnitValue,
        string initialPlaceholder,
        string changedUnitValue,
        string changedPlaceholder)
    {
        var app = App;
        var browser = Browser;
        await using var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = app.BaseAddress.ToString(),
            Locale = "en-US"
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);

        await context.AddInitScriptAsync(
            """
            window.sessionStorage.setItem('selectedAthlete', JSON.stringify({
                Name: 'Browser Test Athlete',
                DisplayName: 'Browser Test Athlete',
                DateOfBirth: { Year: 1980, Month: 5, Day: 20 },
                Biomarkers: []
            }));
            window.sessionStorage.setItem('pendingPaymentOffer', JSON.stringify({
                source: 'join-game',
                offerType: 'pro',
                currency: 'USD',
                amountUsd: 100
            }));
            """);

        await using var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
                errors.Add(message.Text);
        };
        page.PageError += (_, error) => errors.Add(error);

        await page.GotoAsync(path, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync(
            """
            () => document.querySelector('#lwc-step-2')?.classList.contains('lwc-step--visible')
                && window.scrollY <= 1
                && Math.abs(document.querySelector('header')?.getBoundingClientRect().top || 0) <= 1
            """);

        Assert.Equal("/" + path.TrimStart('/'), new Uri(page.Url).PathAndQuery);
        Assert.Equal("Browser Test Athlete", await page.Locator("#mainPageTitleH2").InnerTextAsync());
        Assert.Null(await page.EvaluateAsync<string?>("() => sessionStorage.getItem('pendingPaymentOffer')"));
        Assert.False(await page.Locator(".lwc-wizard-nav").IsVisibleAsync());
        Assert.InRange(await page.EvaluateAsync<double>("() => window.scrollY"), 0, 1);
        Assert.InRange(await page.Locator("header").EvaluateAsync<double>("header => header.getBoundingClientRect().top"), -1, 1);
        Assert.True(await page.Locator("#lwcToStep1Btn").IsVisibleAsync());
        Assert.False(await page.Locator("#dobFieldset").IsVisibleAsync());
        Assert.Equal(initialUnitValue, await page.Locator(unitSelector).InputValueAsync());
        Assert.Equal(initialPlaceholder, await page.Locator(inputSelector).GetAttributeAsync("placeholder"));

        Assert.Contains(biomarkerHeader, await ExpandBiomarkerCardAsync(page, inputSelector));
        await page.Locator(unitSelector).SelectOptionAsync(changedUnitValue);

        Assert.Equal(changedUnitValue, await page.Locator(unitSelector).InputValueAsync());
        Assert.Equal(changedPlaceholder, await page.Locator(inputSelector).GetAttributeAsync("placeholder"));

        await page.Locator("#lwcToStep1Btn").ClickAsync();
        await page.WaitForDomContentLoadedUrlAsync("**/dashboard");

        Assert.Equal("/dashboard", new Uri(page.Url).AbsolutePath);
        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("/pheno-age?update=1", "#glucose", "#glucoseUnit", "18.016", "Last 93.68", "1", "Last 5.2")]
    [InlineData("/bortz-age?update=1", "#hba1c", "#hba1cUnit", "0.0915", "Last 5.35", "1", "Last 35")]
    public async Task UpdateBioageFlow_UsesLastSubmittedResultsAsBiomarkerWatermarks(
        string path,
        string inputSelector,
        string unitSelector,
        string initialUnitValue,
        string initialPlaceholder,
        string changedUnitValue,
        string changedPlaceholder)
    {
        var app = App;
        var browser = Browser;
        await using var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = app.BaseAddress.ToString(),
            Locale = "en-US"
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);

        await context.AddInitScriptAsync(
            """
            window.sessionStorage.setItem('selectedAthlete', JSON.stringify({
                Name: 'Browser Test Athlete',
                DisplayName: 'Browser Test Athlete',
                DateOfBirth: { Year: 1980, Month: 5, Day: 20 },
                Biomarkers: [
                    {
                        Date: '2025-01-01',
                        GluMmolL: 4.8,
                        Hba1cMmolMol: 33
                    },
                    {
                        Date: '2026-02-02',
                        AlbGL: 45,
                        CreatUmolL: 80,
                        GluMmolL: 5.2,
                        CrpMgL: 0.8,
                        Wbc1000cellsuL: 5.5,
                        LymPc: 32,
                        McvFL: 90,
                        RdwPc: 13,
                        AlpUL: 70,
                        Hba1cMmolMol: 35
                    }
                ]
            }));
            window.sessionStorage.setItem('pendingPaymentOffer', JSON.stringify({
                source: 'join-game',
                offerType: 'pro',
                currency: 'USD',
                amountUsd: 100
            }));
            """);

        await using var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
                errors.Add(message.Text);
        };
        page.PageError += (_, error) => errors.Add(error);

        await page.GotoAsync(path, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync(
            "() => document.querySelector('#lwc-step-2')?.classList.contains('lwc-step--visible')");

        Assert.Equal(initialUnitValue, await page.Locator(unitSelector).InputValueAsync());
        Assert.Equal(initialPlaceholder, await page.Locator(inputSelector).GetAttributeAsync("placeholder"));

        await page.Locator(unitSelector).SelectOptionAsync(changedUnitValue);

        Assert.Equal(changedUnitValue, await page.Locator(unitSelector).InputValueAsync());
        Assert.Equal(changedPlaceholder, await page.Locator(inputSelector).GetAttributeAsync("placeholder"));
        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("/pheno-age?update=1", "#glucose", "#glucoseUnit", "18.016", "90", "3.68 lower", "is-improved")]
    [InlineData("/bortz-age?update=1", "#glucose", "#glucoseUnit", "18.016", "90", "3.68 lower", "is-improved")]
    [InlineData("/bortz-age?update=1", "#wbc", "#wbcUnit", "1", "5.9", "0.4 higher", "is-regressed")]
    [InlineData("/bortz-age?update=1", "#creatinine", "#creatinineUnit", "0.0113", "0.8", "0.1 lower", "is-neutral")]
    public async Task UpdateBioageFlow_ShowsSubtleComparisonChipForEditedSubmittedValues(
        string path,
        string inputSelector,
        string unitSelector,
        string expectedUnitValue,
        string inputValue,
        string expectedChipText,
        string expectedStateClass)
    {
        var app = App;
        var browser = Browser;
        await using var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = app.BaseAddress.ToString(),
            Locale = "en-US"
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);

        await context.AddInitScriptAsync(
            """
            window.sessionStorage.setItem('selectedAthlete', JSON.stringify({
                Name: 'Browser Test Athlete',
                DisplayName: 'Browser Test Athlete',
                DateOfBirth: { Year: 1980, Month: 5, Day: 20 },
                Biomarkers: [
                    {
                        Date: '2026-02-02',
                        AlbGL: 45,
                        CreatUmolL: 80,
                        GluMmolL: 5.2,
                        CrpMgL: 0.8,
                        Wbc1000cellsuL: 5.5,
                        LymPc: 32,
                        McvFL: 90,
                        RdwPc: 13,
                        AlpUL: 70,
                        NeutrophilPc: 55,
                        MonocytePc: 7,
                        Rbc10e12L: 4.8,
                        MchPg: 30,
                        UreaMmolL: 5.2,
                        CystatinCMgL: 0.9,
                        Hba1cMmolMol: 35,
                        CholesterolMmolL: 4.8,
                        ApoA1GL: 1.5,
                        AltUL: 22,
                        GgtUL: 24,
                        ShbgNmolL: 45,
                        VitaminDNmolL: 75
                    }
                ]
            }));
            window.sessionStorage.setItem('pendingPaymentOffer', JSON.stringify({
                source: 'join-game',
                offerType: 'pro',
                currency: 'USD',
                amountUsd: 100
            }));
            """);

        await using var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
                errors.Add(message.Text);
        };
        page.PageError += (_, error) => errors.Add(error);

        await page.GotoAsync(path, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync(
            "() => document.querySelector('#lwc-step-2')?.classList.contains('lwc-step--visible')");

        Assert.Equal(expectedUnitValue, await page.Locator(unitSelector).InputValueAsync());

        await ExpandBiomarkerCardAsync(page, inputSelector);
        await page.Locator(inputSelector).FillAsync(inputValue);

        var chipSelector = $".bioage-input-comparison-chip[data-bioage-comparison-for=\"{inputSelector.TrimStart('#')}\"]";
        var chip = page.Locator(chipSelector);
        await chip.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });

        Assert.Equal(expectedChipText, await chip.Locator(".bioage-input-comparison-chip__text").InnerTextAsync());
        var className = await chip.GetAttributeAsync("class") ?? "";
        Assert.Contains(expectedStateClass, className);
        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("pheno", false)]
    [InlineData("bortz", false)]
    [InlineData("pheno", true)]
    [InlineData("bortz", true)]
    public async Task Result_ShowsTheAnnouncedAgeAndItsContextOnTheFirstFrame(string clock, bool reduceMotion)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            Locale = "en-US",
            ReducedMotion = reduceMotion ? ReducedMotion.Reduce : ReducedMotion.NoPreference
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.AddInitScriptAsync("""
            sessionStorage.setItem('selectedAthlete', JSON.stringify({
                Name: 'Browser Test Athlete', DateOfBirth: { Year: 1980, Month: 5, Day: 20 }, Biomarkers: []
            }));
            """);
        var page = await context.NewPageAsync();
        await page.GotoAsync($"/{clock}-age?update=1");
        await Assertions.Expect(page.Locator("#lwc-step-2")).ToBeVisibleAsync();
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "2026-09-01");
        if (clock == "bortz") await FlowActionDockBrowserTests.FillBortzBiomarkersAsync(page);
        else await FlowActionDockBrowserTests.FillPhenoBiomarkersAsync(page);

        // Observe the actual calculation before a slow runner could miss a temporary number.
        var result = page.Locator($"#{clock}AgeResult");
        await result.EvaluateAsync("""
            result => {
                const observer = new MutationObserver(() => {
                    if (!result.classList.contains('show')) return;
                    observer.disconnect();
                    const age = result.querySelector('#animatedAge');
                    const label = result.querySelector('#validAgeInput > div:first-child');
                    const detail = result.querySelector('[data-bioage-result-context]');
                    const gap = result.querySelector('#yearsText');
                    const rank = result.querySelector('[data-bioage-result-rank]');
                    const visible = element => getComputedStyle(element).opacity === '1'
                        && element.checkVisibility({ checkOpacity: true, checkVisibilityCSS: true })
                        && !element.closest('[inert], [aria-hidden=true]');
                    window.firstResult = [age.textContent, label.textContent, detail.textContent, gap.textContent,
                        [result, age, label, detail, gap, rank].every(visible).toString()];
                });
                observer.observe(result, { attributes: true, attributeFilter: ['class'] });
            }
            """);
        await page.Locator("#calculateBioageButton").ClickAsync();
        await page.WaitForFunctionAsync("() => window.firstResult");
        var first = await page.EvaluateAsync<string[]>("window.firstResult");
        Assert.Matches(@"^-?\d+\.\d$", first[0]);
        Assert.Equal($"{clock} age:", first[1]);
        Assert.StartsWith("pheno age:", first[2], StringComparison.Ordinal);
        Assert.Contains("years", first[3]);
        Assert.Equal("true", first[4]);
        var status = result.Locator("[data-bioage-result-announcement]");
        var label = clock == "pheno" ? "biological age" : "Bortz Age";
        await Assertions.Expect(status).ToHaveAttributeAsync("role", "status");
        await Assertions.Expect(status).ToHaveAttributeAsync("aria-live", "polite");
        await Assertions.Expect(status).ToHaveTextAsync($"Your {label} is {first[0]} years.");
        await Assertions.Expect(result.Locator(".bioage-rank-number")).ToBeVisibleAsync();
        await Assertions.Expect(result.Locator("#animatedAge")).ToHaveTextAsync(first[0]);
        await Assertions.Expect(page.Locator("#continueButton")).ToBeEnabledAsync();
    }

    internal static async Task OpenCalculatorForResultRevealAsync(IPage page, string path)
    {
        // The live instrument clears incomplete results in a timer queued on pageshow.
        // Let that reset run before inserting the synthetic result or pausing the clock.
        await page.AddInitScriptAsync(
            "window.addEventListener('pageshow', () => { window.__bioagePageShown = true; }, { once: true })");
        await AestheticSystemBrowserTests.NavigateAndSettleAsync(page, path);
        await page.WaitForFunctionAsync(
            """
            () => window.__bioagePageShown && window.__lwcPlayFlowScrollInitialized === true
                && window.LwcBioageFlow?.isLiveInstrumentBound()
            """);
        await page.EvaluateAsync("() => new Promise(resolve => setTimeout(resolve, 0))");
    }

    private static async Task<string> ExpandBiomarkerCardAsync(IPage page, string inputSelector)
    {
        var input = page.Locator(inputSelector);
        var card = input.Locator("xpath=ancestor::*[contains(concat(' ', normalize-space(@class), ' '), ' biomarker-card ')]");
        if (!await card.EvaluateAsync<bool>("element => element.classList.contains('active')"))
            await input.FocusAsync();
        await page.WaitForFunctionAsync(
            "selector => document.querySelector(selector)?.closest('.biomarker-card')?.classList.contains('active') === true",
            inputSelector);
        return await input.EvaluateAsync<string>(
            "input => input.closest('.biomarker-card')?.querySelector('.biomarker-card-header')?.textContent?.trim() || ''");
    }
}
