using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;


[Collection(BrowserTestCollections.WorkloadC)]
public sealed class BioageFlowBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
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
    [InlineData("/pheno-age", "#phenoAgeResult", "Your biological age is 42.7 years.", "pheno age:", "pheno age:", false)]
    [InlineData("/pheno-age", "#phenoAgeResult", "Your biological age is 42.7 years.", "pheno age:", "pheno age:", true)]
    [InlineData("/bortz-age", "#bortzAgeResult", "Your Bortz Age is 42.7 years.", "bortz age:", "pheno age:", false)]
    [InlineData("/bortz-age", "#bortzAgeResult", "Your Bortz Age is 42.7 years.", "bortz age:", "pheno age:", true)]
    public async Task BioageResultReveal_KeepsTheSemanticResultImmediateAndHonorsReducedMotion(
        string path,
        string resultSelector,
        string expectedAnnouncement,
        string expectedTitle,
        string expectedContextPrefix,
        bool reduceMotion)
    {
        var app = App;
        var browser = Browser;
        var contextOptions = new BrowserNewContextOptions
        {
            BaseURL = app.BaseAddress.ToString(),
            Locale = "en-US"
        };
        if (reduceMotion) contextOptions.ReducedMotion = ReducedMotion.Reduce;

        await using var context = await browser.NewContextAsync(contextOptions);
        await BrowserTestApp.RouteExternalResourcesAsync(context);

        await using var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.PageError += (_, error) => errors.Add(error);
        await page.Clock.InstallAsync();
        await OpenCalculatorForResultRevealAsync(page, path);
        await page.WaitForFunctionAsync(
            """
            () => Array.from(document.styleSheets).some(sheet => {
                try {
                    return Array.from(sheet.cssRules).some(rule =>
                        rule.cssText.includes('[data-bioage-result-rank]'));
                } catch {
                    return false;
                }
            })
            """);
        await page.EvaluateAsync(
            "() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
        await GuessMyAgeBrowserTests.PauseClockAsync(page);

        var initial = await page.EvaluateAsync<BioageResultRevealDiagnostics>(
            """
            ({ resultSelector, announcementText }) => {
                const result = document.querySelector(resultSelector);
                const semanticValue = result.querySelector('#animatedAge');
                const visualValue = result.querySelector('[data-bioage-result-visual]');
                const halo = result.querySelector('.bioage-result-halo');
                const announcement = result.querySelector('[data-bioage-result-announcement]');
                const container = result.querySelector('.bio-age-number-container');
                const valueStack = result.querySelector('.bioage-result-value-stack');
                const difference = result.querySelector('[data-bioage-result-difference]');
                const title = result.querySelector('#validAgeInput > div:first-child');
                const contextDetail = result.querySelector('[data-bioage-result-context]');
                const rank = result.querySelector('[data-bioage-result-rank]');
                const continueButton = document.getElementById('continueButton');
                const spacer = document.createElement('div');
                spacer.style.height = '1600px';
                result.before(spacer);
                const tailSpacer = document.createElement('div');
                tailSpacer.style.height = '1000px';
                document.body.append(tailSpacer);
                window.scrollTo({ top: 0, behavior: 'auto' });

                const timeline = {
                    CalledAt: performance.now(),
                    CountingAt: null,
                    SettlingAt: null,
                    CompleteAt: null,
                    AgeStageAt: null,
                    DifferenceStageAt: null,
                    ContextStageAt: null,
                    RankStageAt: null,
                    ValueVisibleWhenCounting: null,
                    ValueTopWhenCounting: null,
                    ValueBottomWhenCounting: null,
                    ViewportHeightWhenCounting: null,
                    VisualMutationCount: 0,
                    CountingVisualValues: [],
                    DifferenceStageDifferenceOpacity: null,
                    DifferenceStageContextOpacity: null,
                    DifferenceStageRankOpacity: null,
                    ContextStageDifferenceOpacity: null,
                    ContextStageContextOpacity: null,
                    ContextStageRankOpacity: null,
                    RankStageContextOpacity: null,
                    RankStageRankOpacity: null,
                    DifferenceOpacityTransitionRuns: 0,
                    DifferenceOpacityTransitionDurationMs: null,
                    ContextOpacityTransitionRuns: 0,
                    ContextOpacityTransitionDurationMs: null,
                    RankOpacityTransitionRuns: 0,
                    RankOpacityTransitionDurationMs: null,
                    CountAnimationName: '',
                    CountAnimationDurationMs: null,
                    CountTrackAnimationName: '',
                    CountTrackAnimationDurationMs: null,
                    CountToneColor: '',
                    SettleAnimationName: '',
                    SettleAnimationDurationMs: null,
                    SettleTrackAnimationName: '',
                    SettleTrackAnimationDurationMs: null,
                    SettleToneColor: ''
                };
                const motionDurationMs = value => value.endsWith('ms')
                    ? Number.parseFloat(value)
                    : Number.parseFloat(value) * 1000;
                window.__bioageRevealTimeline = timeline;
                new MutationObserver(records => {
                    timeline.VisualMutationCount += records.length;
                    const value = Number.parseFloat(visualValue.textContent || '');
                    if (container.dataset.bioageRevealState === 'counting' && Number.isFinite(value)) {
                        timeline.CountingVisualValues.push(value);
                    }
                }).observe(visualValue, { childList: true });
                new MutationObserver(() => {
                    const state = container.dataset.bioageRevealState;
                    if (state === 'counting' && timeline.CountingAt === null) {
                        timeline.CountingAt = performance.now();
                        const valueRect = container.getBoundingClientRect();
                        timeline.ValueVisibleWhenCounting = valueRect.top >= 0
                            && valueRect.bottom <= window.innerHeight;
                        timeline.ValueTopWhenCounting = valueRect.top;
                        timeline.ValueBottomWhenCounting = valueRect.bottom;
                        timeline.ViewportHeightWhenCounting = window.innerHeight;
                        const visualStyle = getComputedStyle(visualValue);
                        const trackStyle = getComputedStyle(valueStack, '::after');
                        timeline.CountAnimationName = visualStyle.animationName;
                        timeline.CountAnimationDurationMs = motionDurationMs(visualStyle.animationDuration);
                        timeline.CountTrackAnimationName = trackStyle.animationName;
                        timeline.CountTrackAnimationDurationMs = motionDurationMs(trackStyle.animationDuration);
                        timeline.CountToneColor = visualStyle.color;
                    } else if (state === 'settling' && timeline.SettlingAt === null) {
                        timeline.SettlingAt = performance.now();
                        const visualStyle = getComputedStyle(visualValue);
                        const trackStyle = getComputedStyle(valueStack, '::after');
                        timeline.SettleAnimationName = visualStyle.animationName;
                        timeline.SettleAnimationDurationMs = motionDurationMs(visualStyle.animationDuration);
                        timeline.SettleTrackAnimationName = trackStyle.animationName;
                        timeline.SettleTrackAnimationDurationMs = motionDurationMs(trackStyle.animationDuration);
                        timeline.SettleToneColor = visualStyle.color;
                    } else if (state === 'complete') {
                        timeline.CompleteAt ??= performance.now();
                    }
                }).observe(container, {
                    attributes: true,
                    attributeFilter: ['data-bioage-reveal-state']
                });
                const captureAfterAnimations = (element, callback) => {
                    const animations = element.getAnimations();
                    if (animations.length === 0) {
                        callback();
                        return;
                    }
                    Promise.all(animations.map(animation => animation.finished.catch(() => undefined)))
                        .then(callback);
                };
                new MutationObserver(() => {
                    const stage = result.dataset.bioageResultStage;
                    if (stage === 'age') timeline.AgeStageAt ??= performance.now();
                    else if (stage === 'difference') {
                        timeline.DifferenceStageAt ??= performance.now();
                        timeline.DifferenceStageDifferenceOpacity ??= Number.parseFloat(getComputedStyle(difference).opacity);
                        timeline.DifferenceStageContextOpacity ??= Number.parseFloat(getComputedStyle(contextDetail).opacity);
                        timeline.DifferenceStageRankOpacity ??= Number.parseFloat(getComputedStyle(rank).opacity);
                    } else if (stage === 'context') {
                        timeline.ContextStageAt ??= performance.now();
                        captureAfterAnimations(difference, () => {
                            timeline.ContextStageDifferenceOpacity ??=
                                Number.parseFloat(getComputedStyle(difference).opacity);
                        });
                        timeline.ContextStageContextOpacity ??= Number.parseFloat(getComputedStyle(contextDetail).opacity);
                        timeline.ContextStageRankOpacity ??= Number.parseFloat(getComputedStyle(rank).opacity);
                    } else if (stage === 'rank') {
                        timeline.RankStageAt ??= performance.now();
                        captureAfterAnimations(contextDetail, () => {
                            timeline.RankStageContextOpacity ??=
                                Number.parseFloat(getComputedStyle(contextDetail).opacity);
                        });
                        timeline.RankStageRankOpacity ??= Number.parseFloat(getComputedStyle(rank).opacity);
                    }
                }).observe(result, {
                    attributes: true,
                    attributeFilter: ['data-bioage-result-stage']
                });
                const observeOpacityTransition = (element, prefix) => {
                    element.addEventListener('transitionrun', event => {
                        if (event.propertyName !== 'opacity') return;
                        timeline[`${prefix}OpacityTransitionRuns`] += 1;
                    });
                    element.addEventListener('transitionend', event => {
                        if (event.propertyName !== 'opacity') return;
                        timeline[`${prefix}OpacityTransitionDurationMs`] ??= event.elapsedTime * 1000;
                    });
                };
                observeOpacityTransition(difference, 'Difference');
                observeOpacityTransition(contextDetail, 'Context');
                observeOpacityTransition(rank, 'Rank');

                rank.hidden = false;
                rank.textContent = 'Simulated leaderboard rank: #7.';
                if (contextDetail.id === 'phenoAgeRow') contextDetail.style.display = 'block';
                result.classList.add('show');
                window.LwcBioageFlow.announceBioageResult(result, announcementText);
                semanticValue.textContent = '42.7';
                semanticValue.classList.add('age-excellent');
                continueButton.classList.add('show');
                window.LwcBioageFlow.syncBioageResultActions();
                const earlyDetailOpacityTransitions = [difference, contextDetail, rank]
                    .flatMap(element => element.getAnimations())
                    .filter(animation => animation instanceof CSSTransition && animation.transitionProperty === 'opacity')
                    .length;
                window.LwcBioageFlow.animateBioageResult(result, 42.7);

                return {
                    SemanticText: semanticValue.textContent,
                    SemanticAriaHidden: semanticValue.getAttribute('aria-hidden'),
                    ResultAriaHidden: result.getAttribute('aria-hidden'),
                    ResultInert: result.hasAttribute('inert'),
                    AnnouncementText: announcement.textContent,
                    AnnouncementRole: announcement.getAttribute('role'),
                    AnnouncementLive: announcement.getAttribute('aria-live'),
                    VisualText: visualValue.textContent,
                    VisualAriaHidden: visualValue.getAttribute('aria-hidden'),
                    HaloAriaHidden: halo.getAttribute('aria-hidden'),
                    DifferenceText: difference.textContent.trim(),
                    DifferenceAriaHidden: difference.getAttribute('aria-hidden'),
                    DifferenceOpacity: getComputedStyle(difference).opacity,
                    TitleText: title.textContent.trim(),
                    TitleAriaHidden: title.getAttribute('aria-hidden'),
                    TitleOpacity: getComputedStyle(title).opacity,
                    ContextText: contextDetail.textContent.trim(),
                    ContextAriaHidden: contextDetail.getAttribute('aria-hidden'),
                    ContextOpacity: getComputedStyle(contextDetail).opacity,
                    RankText: rank.textContent.trim(),
                    RankAriaHidden: rank.getAttribute('aria-hidden'),
                    RankHidden: rank.hidden,
                    RankOpacity: getComputedStyle(rank).opacity,
                    EarlyDetailOpacityTransitions: earlyDetailOpacityTransitions,
                    ResultStage: result.dataset.bioageResultStage,
                    RevealState: container.dataset.bioageRevealState,
                    IsCounting: container.classList.contains('bioage-result-reveal--counting'),
                    IsSettling: container.classList.contains('bioage-result-reveal--settling'),
                    ContinueShown: continueButton.classList.contains('show'),
                    SemanticOpacity: getComputedStyle(semanticValue).opacity,
                    VisualOpacity: getComputedStyle(visualValue).opacity
                };
            }
            """,
            new { resultSelector, announcementText = expectedAnnouncement });

        Assert.Equal("42.7", initial.SemanticText);
        Assert.Null(initial.SemanticAriaHidden);
        Assert.Null(initial.ResultAriaHidden);
        Assert.False(initial.ResultInert);
        Assert.Equal(expectedAnnouncement, initial.AnnouncementText);
        Assert.Equal("status", initial.AnnouncementRole);
        Assert.Equal("polite", initial.AnnouncementLive);
        Assert.Equal("true", initial.VisualAriaHidden);
        Assert.Equal("true", initial.HaloAriaHidden);
        Assert.NotEmpty(initial.DifferenceText);
        Assert.Null(initial.DifferenceAriaHidden);
        Assert.Equal(expectedTitle, initial.TitleText);
        Assert.Null(initial.TitleAriaHidden);
        Assert.StartsWith(expectedContextPrefix, initial.ContextText, StringComparison.Ordinal);
        Assert.Null(initial.ContextAriaHidden);
        Assert.Equal("Simulated leaderboard rank: #7.", initial.RankText);
        Assert.Null(initial.RankAriaHidden);
        Assert.False(initial.RankHidden);
        Assert.Equal(0, initial.EarlyDetailOpacityTransitions);
        Assert.True(initial.ContinueShown);

        if (reduceMotion)
        {
            Assert.Equal("rank", initial.ResultStage);
            Assert.Equal("complete", initial.RevealState);
            Assert.Equal("42.7", initial.VisualText);
            Assert.False(initial.IsCounting);
            Assert.False(initial.IsSettling);
            Assert.Equal("1", initial.SemanticOpacity);
            Assert.Equal("0", initial.VisualOpacity);
            Assert.Equal("1", initial.DifferenceOpacity);
            Assert.Equal("1", initial.TitleOpacity);
            Assert.Equal("1", initial.ContextOpacity);
            Assert.Equal("1", initial.RankOpacity);
        }
        else
        {
            Assert.Equal("age", initial.ResultStage);
            Assert.Equal("waiting", initial.RevealState);
            Assert.Equal("0.0", initial.VisualText);
            Assert.False(initial.IsCounting);
            Assert.False(initial.IsSettling);
            Assert.Equal("0", initial.SemanticOpacity);
            Assert.Equal("1", initial.VisualOpacity);
            Assert.Equal("0", initial.DifferenceOpacity);
            Assert.Equal("0", initial.TitleOpacity);
            Assert.Equal("0", initial.ContextOpacity);
            Assert.Equal("0", initial.RankOpacity);

            await page.Clock.RunForAsync(700);
            await page.WaitForFunctionAsync(
                """
                ({ resultSelector }) =>
                    document.querySelector(resultSelector)
                        ?.querySelector('.bio-age-number-container')
                        ?.dataset.bioageRevealState === 'counting'
                """,
                new { resultSelector });
            if (path == "/bortz-age")
            {
                var titleTransitionDuration = await page.Locator(
                        $"{resultSelector} #validAgeInput > div:first-child")
                    .EvaluateAsync<double>(
                        """
                        element => {
                            const style = getComputedStyle(element);
                            const properties = style.transitionProperty.split(',').map(value => value.trim());
                            const durations = style.transitionDuration.split(',').map(value => {
                                const trimmed = value.trim();
                                return Number.parseFloat(trimmed) * (trimmed.endsWith('ms') ? 1 : 1000);
                            });
                            const opacityIndex = properties.indexOf('opacity');
                            for (const animation of element.getAnimations()) {
                                if (Number.isFinite(animation.effect?.getComputedTiming().endTime))
                                    animation.finish();
                            }
                            return durations[opacityIndex < 0 ? 0 : opacityIndex] || 0;
                        }
                        """);
                Assert.InRange(titleTransitionDuration, 180, 260);
            }
            var countStageOpacities = await page.EvaluateAsync<double[]>(
                """
                ({ resultSelector }) => {
                    const result = document.querySelector(resultSelector);
                    return [
                        Number.parseFloat(getComputedStyle(result.querySelector('#validAgeInput > div:first-child')).opacity),
                        Number.parseFloat(getComputedStyle(result.querySelector('[data-bioage-result-difference]')).opacity),
                        Number.parseFloat(getComputedStyle(result.querySelector('[data-bioage-result-context]')).opacity),
                        Number.parseFloat(getComputedStyle(result.querySelector('[data-bioage-result-rank]')).opacity)
                    ];
                }
                """,
                new { resultSelector });
            if (path == "/bortz-age")
                Assert.InRange(countStageOpacities[0], 0.85, 1);
            else
                Assert.Equal(0, countStageOpacities[0]);
            Assert.Equal(0, countStageOpacities[1]);
            Assert.Equal(0, countStageOpacities[2]);
            Assert.Equal(0, countStageOpacities[3]);
            await page.Clock.RunForAsync(1000);
            await page.WaitForFunctionAsync("() => window.__bioageRevealTimeline?.SettlingAt !== null");

            await page.Clock.RunForAsync(1800);
            await page.WaitForFunctionAsync(
                """
                () => {
                    const timeline = window.__bioageRevealTimeline;
                    return timeline?.DifferenceStageAt !== null
                        && timeline?.ContextStageAt !== null
                        && timeline?.RankStageAt !== null
                        && timeline?.ContextStageDifferenceOpacity !== null
                        && timeline?.RankStageContextOpacity !== null
                        && timeline?.DifferenceOpacityTransitionDurationMs !== null
                        && timeline?.ContextOpacityTransitionDurationMs !== null
                        && timeline?.RankOpacityTransitionDurationMs !== null;
                }
                """);
        }

        await page.WaitForFunctionAsync(
            """
            ({ resultSelector }) =>
                document.querySelector(resultSelector)
                    ?.querySelector('.bio-age-number-container')
                    ?.dataset.bioageRevealState === 'complete'
            """,
            new { resultSelector });

        // The state changes to complete when the staged detail reveal begins;
        // synchronize on the observable, fully settled presentation before
        // sampling computed styles. This avoids racing the final CSS frame.
        await page.WaitForFunctionAsync(
            """
            ({ resultSelector }) => {
                const result = document.querySelector(resultSelector);
                const opacity = selector => getComputedStyle(result.querySelector(selector)).opacity;
                return result?.dataset.bioageResultStage === 'rank'
                    && opacity('#animatedAge') === '1'
                    && opacity('[data-bioage-result-visual]') === '0'
                    && opacity('[data-bioage-result-difference]') === '1'
                    && opacity('#validAgeInput > div:first-child') === '1'
                    && opacity('[data-bioage-result-context]') === '1'
                    && opacity('[data-bioage-result-rank]') === '1';
            }
            """,
            new { resultSelector });

        var completed = await page.EvaluateAsync<BioageResultRevealDiagnostics>(
            """
            ({ resultSelector }) => {
                const result = document.querySelector(resultSelector);
                const semanticValue = result.querySelector('#animatedAge');
                const visualValue = result.querySelector('[data-bioage-result-visual]');
                const container = result.querySelector('.bio-age-number-container');
                const difference = result.querySelector('[data-bioage-result-difference]');
                const title = result.querySelector('#validAgeInput > div:first-child');
                const contextDetail = result.querySelector('[data-bioage-result-context]');
                const rank = result.querySelector('[data-bioage-result-rank]');
                const timeline = window.__bioageRevealTimeline;
                return {
                    SemanticText: semanticValue.textContent,
                    VisualText: visualValue.textContent,
                    RevealState: container.dataset.bioageRevealState,
                    IsCounting: container.classList.contains('bioage-result-reveal--counting'),
                    IsSettling: container.classList.contains('bioage-result-reveal--settling'),
                    SemanticOpacity: getComputedStyle(semanticValue).opacity,
                    VisualOpacity: getComputedStyle(visualValue).opacity,
                    DifferenceOpacity: getComputedStyle(difference).opacity,
                    TitleOpacity: getComputedStyle(title).opacity,
                    ContextOpacity: getComputedStyle(contextDetail).opacity,
                    RankOpacity: getComputedStyle(rank).opacity,
                    ResultStage: result.dataset.bioageResultStage,
                    CalledAt: timeline.CalledAt,
                    CountingAt: timeline.CountingAt,
                    SettlingAt: timeline.SettlingAt,
                    CompleteAt: timeline.CompleteAt,
                    AgeStageAt: timeline.AgeStageAt,
                    DifferenceStageAt: timeline.DifferenceStageAt,
                    ContextStageAt: timeline.ContextStageAt,
                    RankStageAt: timeline.RankStageAt,
                    ValueVisibleWhenCounting: timeline.ValueVisibleWhenCounting === true,
                    ValueTopWhenCounting: timeline.ValueTopWhenCounting,
                    ValueBottomWhenCounting: timeline.ValueBottomWhenCounting,
                    ViewportHeightWhenCounting: timeline.ViewportHeightWhenCounting,
                    VisualMutationCount: timeline.VisualMutationCount,
                    CountingVisualValues: timeline.CountingVisualValues,
                    DifferenceStageDifferenceOpacity: timeline.DifferenceStageDifferenceOpacity,
                    DifferenceStageContextOpacity: timeline.DifferenceStageContextOpacity,
                    DifferenceStageRankOpacity: timeline.DifferenceStageRankOpacity,
                    ContextStageDifferenceOpacity: timeline.ContextStageDifferenceOpacity,
                    ContextStageContextOpacity: timeline.ContextStageContextOpacity,
                    ContextStageRankOpacity: timeline.ContextStageRankOpacity,
                    RankStageContextOpacity: timeline.RankStageContextOpacity,
                    RankStageRankOpacity: timeline.RankStageRankOpacity,
                    DifferenceOpacityTransitionRuns: timeline.DifferenceOpacityTransitionRuns,
                    DifferenceOpacityTransitionDurationMs: timeline.DifferenceOpacityTransitionDurationMs,
                    ContextOpacityTransitionRuns: timeline.ContextOpacityTransitionRuns,
                    ContextOpacityTransitionDurationMs: timeline.ContextOpacityTransitionDurationMs,
                    RankOpacityTransitionRuns: timeline.RankOpacityTransitionRuns,
                    RankOpacityTransitionDurationMs: timeline.RankOpacityTransitionDurationMs,
                    CountAnimationName: timeline.CountAnimationName,
                    CountAnimationDurationMs: timeline.CountAnimationDurationMs,
                    CountTrackAnimationName: timeline.CountTrackAnimationName,
                    CountTrackAnimationDurationMs: timeline.CountTrackAnimationDurationMs,
                    CountToneColor: timeline.CountToneColor,
                    SettleAnimationName: timeline.SettleAnimationName,
                    SettleAnimationDurationMs: timeline.SettleAnimationDurationMs,
                    SettleTrackAnimationName: timeline.SettleTrackAnimationName,
                    SettleTrackAnimationDurationMs: timeline.SettleTrackAnimationDurationMs,
                    SettleToneColor: timeline.SettleToneColor
                };
            }
            """,
            new { resultSelector });

        Assert.Equal("42.7", completed.SemanticText);
        Assert.Equal("42.7", completed.VisualText);
        Assert.Equal("complete", completed.RevealState);
        Assert.False(completed.IsCounting);
        Assert.False(completed.IsSettling);
        Assert.Equal("1", completed.SemanticOpacity);
        Assert.Equal("0", completed.VisualOpacity);
        Assert.Equal("rank", completed.ResultStage);
        Assert.Equal("1", completed.DifferenceOpacity);
        Assert.Equal("1", completed.TitleOpacity);
        Assert.Equal("1", completed.ContextOpacity);
        Assert.Equal("1", completed.RankOpacity);

        if (reduceMotion)
        {
            Assert.Null(completed.CountingAt);
            Assert.Null(completed.SettlingAt);
            Assert.Null(completed.DifferenceStageAt);
            Assert.Null(completed.ContextStageAt);
            Assert.NotNull(completed.RankStageAt);
            Assert.NotNull(completed.CompleteAt);
            Assert.InRange(completed.CompleteAt!.Value - completed.CalledAt, 0, 100);
            Assert.InRange(completed.RankStageAt!.Value - completed.CalledAt, 0, 100);
        }
        else
        {
            Assert.NotNull(completed.CountingAt);
            Assert.NotNull(completed.SettlingAt);
            Assert.True(
                completed.ValueVisibleWhenCounting,
                $"Age value bounds {completed.ValueTopWhenCounting:F1}..{completed.ValueBottomWhenCounting:F1} outside viewport 0..{completed.ViewportHeightWhenCounting:F1}.");
            Assert.InRange(completed.CountingAt!.Value - completed.CalledAt, 300, 1000);
            Assert.InRange(completed.SettlingAt!.Value - completed.CountingAt.Value, 800, 1300);
            Assert.InRange(completed.CompleteAt!.Value - completed.SettlingAt.Value, 580, 950);
            Assert.NotNull(completed.AgeStageAt);
            Assert.NotNull(completed.DifferenceStageAt);
            Assert.NotNull(completed.ContextStageAt);
            Assert.NotNull(completed.RankStageAt);
            Assert.InRange(completed.DifferenceStageAt!.Value - completed.CompleteAt.Value, 80, 300);
            Assert.InRange(completed.ContextStageAt!.Value - completed.DifferenceStageAt.Value, 160, 350);
            Assert.InRange(completed.RankStageAt!.Value - completed.ContextStageAt.Value, 160, 350);
            Assert.Contains(completed.CountingVisualValues, value => value is >= 10 and <= 30);
            Assert.All(
                completed.CountingVisualValues.Zip(completed.CountingVisualValues.Skip(1)),
                pair => Assert.True(pair.Second >= pair.First, $"Count regressed from {pair.First:F1} to {pair.Second:F1}."));
            Assert.InRange(completed.DifferenceStageDifferenceOpacity!.Value, 0, 0.1);
            Assert.Equal(0, completed.DifferenceStageContextOpacity);
            Assert.Equal(0, completed.DifferenceStageRankOpacity);
            Assert.InRange(completed.ContextStageDifferenceOpacity!.Value, 0.95, 1);
            Assert.InRange(completed.ContextStageContextOpacity!.Value, 0, 0.1);
            Assert.Equal(0, completed.ContextStageRankOpacity);
            Assert.InRange(completed.RankStageContextOpacity!.Value, 0.95, 1);
            Assert.InRange(completed.RankStageRankOpacity!.Value, 0, 0.1);
            Assert.True(completed.DifferenceOpacityTransitionRuns >= 1);
            Assert.True(completed.ContextOpacityTransitionRuns >= 1);
            Assert.True(completed.RankOpacityTransitionRuns >= 1);
            Assert.InRange(completed.DifferenceOpacityTransitionDurationMs!.Value, 210, 230);
            Assert.InRange(completed.ContextOpacityTransitionDurationMs!.Value, 210, 230);
            Assert.InRange(completed.RankOpacityTransitionDurationMs!.Value, 210, 230);
            Assert.InRange(completed.VisualMutationCount, 2, 43);
            Assert.Equal("bioage-result-count", completed.CountAnimationName);
            Assert.InRange(completed.CountAnimationDurationMs, 870, 890);
            Assert.Equal("bioage-result-track", completed.CountTrackAnimationName);
            Assert.InRange(completed.CountTrackAnimationDurationMs, 870, 890);
            Assert.Equal("bioage-result-settle", completed.SettleAnimationName);
            Assert.InRange(completed.SettleAnimationDurationMs, 650, 670);
            Assert.Equal("bioage-result-track-lock", completed.SettleTrackAnimationName);
            Assert.InRange(completed.SettleTrackAnimationDurationMs, 650, 670);
            Assert.NotEqual(completed.CountToneColor, completed.SettleToneColor);
        }

        Assert.Empty(errors);
    }

    [Fact]
    public async Task BioageResultReveal_ReentryCancelsThePreviousCount()
    {
        var app = App;
        var browser = Browser;
        await using var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = app.BaseAddress.ToString(),
            Locale = "en-US",
            ReducedMotion = ReducedMotion.NoPreference
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);

        var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.PageError += (_, error) => errors.Add(error);
        await OpenCalculatorForResultRevealAsync(page, "/pheno-age");
        await page.EvaluateAsync(
            "() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
        await page.EvaluateAsync(
            """
            () => {
                const result = document.getElementById('phenoAgeResult');
                const semanticValue = result.querySelector('#animatedAge');
                const container = result.querySelector('.bio-age-number-container');
                result.classList.add('show');
                window.LwcBioageFlow.announceBioageResult(result, 'Your biological age is 81.1 years.');
                semanticValue.textContent = '81.1';
                result.scrollIntoView({ block: 'center', behavior: 'auto' });
                window.__bioageRevealStates = [];
                window.__bioageReplacementStarted = false;
                new MutationObserver(() => {
                    const state = container.dataset.bioageRevealState;
                    window.__bioageRevealStates.push(state);
                    if (state !== 'counting' || window.__bioageReplacementStarted) return;

                    window.__bioageReplacementStarted = true;
                    semanticValue.textContent = '37.4';
                    window.LwcBioageFlow.announceBioageResult(result, 'Your biological age is 37.4 years.');
                    window.LwcBioageFlow.animateBioageResult(result, 37.4);
                }).observe(container, {
                    attributes: true,
                    attributeFilter: ['data-bioage-reveal-state']
                });
                window.LwcBioageFlow.animateBioageResult(result, 81.1);
            }
            """);
        await page.WaitForFunctionAsync(
            """
            () => window.__bioageReplacementStarted
                && document.querySelector('.bio-age-number-container')?.dataset.bioageRevealState === 'complete'
            """);

        var diagnostics = await page.EvaluateAsync<BioageReentryDiagnostics>(
            """
            () => {
                const result = document.getElementById('phenoAgeResult');
                const container = result.querySelector('.bio-age-number-container');
                return {
                    VisualText: result.querySelector('[data-bioage-result-visual]').textContent,
                    AnnouncementText: result.querySelector('[data-bioage-result-announcement]').textContent,
                    IsWaiting: container.classList.contains('bioage-result-reveal--waiting'),
                    IsCounting: container.classList.contains('bioage-result-reveal--counting'),
                    IsSettling: container.classList.contains('bioage-result-reveal--settling'),
                    SettlingTransitions: window.__bioageRevealStates.filter(state => state === 'settling').length
                };
            }
            """);

        Assert.Equal("37.4", diagnostics.VisualText);
        Assert.Equal("Your biological age is 37.4 years.", diagnostics.AnnouncementText);
        Assert.False(diagnostics.IsWaiting);
        Assert.False(diagnostics.IsCounting);
        Assert.False(diagnostics.IsSettling);
        Assert.Equal(1, diagnostics.SettlingTransitions);
        Assert.Empty(errors);
    }

    [Fact]
    public async Task BioageResultReveal_ReentryCancelsPendingDetailStages()
    {
        var app = App;
        var browser = Browser;
        await using var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = app.BaseAddress.ToString(),
            Locale = "en-US",
            ReducedMotion = ReducedMotion.NoPreference
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);

        var page = await context.NewPageAsync();
        await page.BringToFrontAsync();
        var errors = new List<string>();
        page.PageError += (_, error) => errors.Add(error);
        await OpenCalculatorForResultRevealAsync(page, "/pheno-age");
        await page.EvaluateAsync("() => document.fonts.ready");
        await page.EvaluateAsync(
            """
            async () => {
                const result = document.getElementById('phenoAgeResult');
                result.classList.add('show');
                window.LwcBioageFlow.syncBioageResultVisibility();
                // Settle the dock and explicitly place the result before testing
                // reentry. CSS 'auto' can start a smooth scroll; an offscreen
                // result legitimately completes without staged animation.
                await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                window.LwcBioageFlow.revealBioageResult(result, { instant: true });
            }
            """);
        Assert.True(await page.Locator("#phenoAgeResult .bio-age-number-container").EvaluateAsync<bool>(
            "e => { const r=e.getBoundingClientRect(); return r.top >= 0 && r.bottom <= innerHeight; }"),
            "The reentry test must begin with the animated value visible.");
        await page.EvaluateAsync(
            """
            () => {
                const result = document.getElementById('phenoAgeResult');
                result.querySelector('#animatedAge').textContent = '81.1';
                window.LwcBioageFlow.announceBioageResult(result, 'Your biological age is 81.1 years.');
                const container = result.querySelector('.bio-age-number-container');
                window.__bioageReplacementStarted = false;
                window.__bioageUnexpectedReplacementStages = [];
                new MutationObserver(() => {
                    const stage = result.dataset.bioageResultStage;
                    if (!window.__bioageReplacementStarted && stage === 'difference') {
                        window.__bioageReplacementStarted = true;
                        result.querySelector('#animatedAge').textContent = '37.4';
                        window.LwcBioageFlow.announceBioageResult(result, 'Your biological age is 37.4 years.');
                        window.LwcBioageFlow.animateBioageResult(result, 37.4);
                        return;
                    }

                    if (window.__bioageReplacementStarted
                        && stage !== 'age'
                        && container.dataset.bioageRevealState !== 'complete') {
                        window.__bioageUnexpectedReplacementStages.push(stage);
                    }
                }).observe(result, {
                    attributes: true,
                    attributeFilter: ['data-bioage-result-stage']
                });
                window.LwcBioageFlow.animateBioageResult(result, 81.1);
            }
            """);
        await page.WaitForFunctionAsync(
            """
            () => {
                const result = document.getElementById('phenoAgeResult');
                const container = result?.querySelector('.bio-age-number-container');
                return window.__bioageReplacementStarted
                    && result?.dataset.bioageResultStage === 'rank'
                    && container?.dataset.bioageRevealState === 'complete';
            }
            """);
        var finalValues = await page.EvaluateAsync<string[]>(
            """
            () => {
                const result = document.getElementById('phenoAgeResult');
                return [
                    result.querySelector('[data-bioage-result-visual]').textContent,
                    result.querySelector('[data-bioage-result-announcement]').textContent,
                    ...window.__bioageUnexpectedReplacementStages
                ];
            }
            """);

        Assert.Equal(2, finalValues.Length);
        Assert.Equal("37.4", finalValues[0]);
        Assert.Equal("Your biological age is 37.4 years.", finalValues[1]);
        Assert.Empty(errors);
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
                && typeof window.LwcBioageFlow.animateBioageResult === 'function'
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

    private sealed class BioageResultRevealDiagnostics
    {
        public string SemanticText { get; set; } = "";
        public string? SemanticAriaHidden { get; set; }
        public string? ResultAriaHidden { get; set; }
        public bool ResultInert { get; set; }
        public string AnnouncementText { get; set; } = "";
        public string? AnnouncementRole { get; set; }
        public string? AnnouncementLive { get; set; }
        public string VisualText { get; set; } = "";
        public string? VisualAriaHidden { get; set; }
        public string? HaloAriaHidden { get; set; }
        public string DifferenceText { get; set; } = "";
        public string? DifferenceAriaHidden { get; set; }
        public string DifferenceOpacity { get; set; } = "";
        public string TitleText { get; set; } = "";
        public string? TitleAriaHidden { get; set; }
        public string TitleOpacity { get; set; } = "";
        public string ContextText { get; set; } = "";
        public string? ContextAriaHidden { get; set; }
        public string ContextOpacity { get; set; } = "";
        public string RankText { get; set; } = "";
        public string? RankAriaHidden { get; set; }
        public bool RankHidden { get; set; }
        public string RankOpacity { get; set; } = "";
        public string ResultStage { get; set; } = "";
        public string RevealState { get; set; } = "";
        public bool IsCounting { get; set; }
        public bool IsSettling { get; set; }
        public bool ContinueShown { get; set; }
        public string SemanticOpacity { get; set; } = "";
        public string VisualOpacity { get; set; } = "";
        public double CalledAt { get; set; }
        public double? CountingAt { get; set; }
        public double? SettlingAt { get; set; }
        public double? CompleteAt { get; set; }
        public double? AgeStageAt { get; set; }
        public double? DifferenceStageAt { get; set; }
        public double? ContextStageAt { get; set; }
        public double? RankStageAt { get; set; }
        public bool ValueVisibleWhenCounting { get; set; }
        public double ValueTopWhenCounting { get; set; }
        public double ValueBottomWhenCounting { get; set; }
        public double ViewportHeightWhenCounting { get; set; }
        public int VisualMutationCount { get; set; }
        public double[] CountingVisualValues { get; set; } = [];
        public double? DifferenceStageDifferenceOpacity { get; set; }
        public double? DifferenceStageContextOpacity { get; set; }
        public double? DifferenceStageRankOpacity { get; set; }
        public double? ContextStageDifferenceOpacity { get; set; }
        public double? ContextStageContextOpacity { get; set; }
        public double? ContextStageRankOpacity { get; set; }
        public double? RankStageContextOpacity { get; set; }
        public double? RankStageRankOpacity { get; set; }
        public int EarlyDetailOpacityTransitions { get; set; }
        public int DifferenceOpacityTransitionRuns { get; set; }
        public double? DifferenceOpacityTransitionDurationMs { get; set; }
        public int ContextOpacityTransitionRuns { get; set; }
        public double? ContextOpacityTransitionDurationMs { get; set; }
        public int RankOpacityTransitionRuns { get; set; }
        public double? RankOpacityTransitionDurationMs { get; set; }
        public string CountAnimationName { get; set; } = "";
        public double CountAnimationDurationMs { get; set; }
        public string CountTrackAnimationName { get; set; } = "";
        public double CountTrackAnimationDurationMs { get; set; }
        public string CountToneColor { get; set; } = "";
        public string SettleAnimationName { get; set; } = "";
        public double SettleAnimationDurationMs { get; set; }
        public string SettleTrackAnimationName { get; set; } = "";
        public double SettleTrackAnimationDurationMs { get; set; }
        public string SettleToneColor { get; set; } = "";
    }

    private sealed class BioageReentryDiagnostics
    {
        public string VisualText { get; set; } = "";
        public string AnnouncementText { get; set; } = "";
        public bool IsWaiting { get; set; }
        public bool IsCounting { get; set; }
        public bool IsSettling { get; set; }
        public int SettlingTransitions { get; set; }
    }
}
