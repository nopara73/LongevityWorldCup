using Microsoft.Playwright;
using System.Text.Json;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadC)]
public sealed class BioageUpdateDraftBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    private const string Athlete = """
        {
            "Name":"Draft Test Athlete", "AccountEmail":"draft@example.test", "DateOfBirth":{"Year":1980,"Month":5,"Day":20},
            "Biomarkers":[{
                "Date":"2026-06-01", "AlbGL":45, "AlpUL":83, "AltUL":22, "ApoA1GL":1.52,
                "CholesterolMmolL":5.6, "CreatUmolL":72, "CrpMgL":1.35, "CystatinCMgL":0.9,
                "GluMmolL":5.1, "GgtUL":29, "Hba1cMmolMol":35.5, "LymPc":28.6,
                "MchPg":31.8, "McvFL":92, "MonocytePc":7.2, "NeutrophilPc":64.2,
                "Rbc10e12L":4.5, "RdwPc":13.4, "ShbgNmolL":45.6, "UreaMmolL":5.4,
                "VitaminDNmolL":50, "Wbc1000cellsuL":6.54
            }]
        }
        """;

    [Theory]
    [InlineData(390)]
    [InlineData(1280)]
    public async Task ResultWait_StaysWithTheCanonicalAthleteWhenDisplayNamesMatch(int width)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ReducedMotion = ReducedMotion.Reduce,
            ViewportSize = new() { Width = width, Height = 844 }
        });
        var page = await context.NewPageAsync();
        await SelectAthleteAsync(page);
        await page.EvaluateAsync("""
            () => {
                const athlete = JSON.parse(sessionStorage.selectedAthlete);
                athlete.DisplayName = 'Shared Alias';
                sessionStorage.selectedAthlete = JSON.stringify(athlete);
            }
            """);
        await page.GotoAsync("/pheno-age?update=1");
        await WaitForEntryAsync(page);
        await page.EvaluateAsync("""
            () => {
                const selected = JSON.parse(sessionStorage.selectedAthlete);
                const other = { ...selected, Name: 'Another athlete' };
                window.LwcResultWait.remember(selected, ['pheno'], [{ Date: '2026-10-01', AlbGL: 42 }], 'mine');
                window.LwcResultWait.remember(other, ['pheno'], [{ Date: '2026-10-02', AlbGL: 43 }], 'theirs');
            }
            """);
        var mark = page.Locator(".bioage-update-head .result-wait-mark");
        await Assertions.Expect(mark).ToContainTextAsync("1 Oct 2026");
        await Assertions.Expect(page.Locator("#mainPageTitleH2")).ToHaveTextAsync("Shared Alias");
        await page.Locator("#blood-draw-date").FillAsync("2026-10-01");
        await Assertions.Expect(page.Locator(".blood-draw-date-control .result-wait-mark")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#blood-draw-date")).ToBeEditableAsync();
        if (width == 390)
        {
            // Keep the form below 13em even when Chromium uses overlay scrollbars.
            foreach (var (viewport, size) in new[] { (195, "100%"), (364, "150%") })
            {
                await page.SetViewportSizeAsync(viewport, 422);
                await page.EvaluateAsync("size => document.documentElement.style.fontSize = size", size);
                Assert.True(await page.Locator("#blood-draw-date").EvaluateAsync<bool>("""
                    input => {
                        const date = input.getBoundingClientRect();
                        const mark = input.parentElement.querySelector('.result-wait-mark').getBoundingClientRect();
                        return mark.bottom <= date.top + (date.height - parseFloat(getComputedStyle(input).fontSize)) / 2;
                    }
                    """));
            }
        }
        await page.Locator("#blood-draw-date").FillAsync("2026-10-02");
        await Assertions.Expect(page.Locator(".blood-draw-date-control .result-wait-mark")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task ResultWait_BortzCorrectionKeepsPreviousValuesReadable()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ReducedMotion = ReducedMotion.Reduce,
            ViewportSize = new() { Width = 320, Height = 844 }
        });
        var page = await context.NewPageAsync();
        await SelectAthleteAsync(page);
        await OpenCalculatorAsync(page, "bortz");
        await page.EvaluateAsync("""
            () => window.LwcResultWait.remember(JSON.parse(sessionStorage.selectedAthlete),
                ['bortz'], [{ Date: '2026-06-01', AlbGL: 42 }], 'correction')
            """);
        foreach (var (date, prefix) in new[] { ("2026-06-01", "Saved "), ("2026-06-02", "Last ") })
        {
            await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, date);
            await Assertions.Expect(page.Locator(".blood-draw-date-control .result-wait-mark"))
                .ToHaveCountAsync(prefix == "Saved " ? 1 : 0);
            await Assertions.Expect(page.Locator("#cholesterol")).ToHaveAttributeAsync("placeholder",
                new System.Text.RegularExpressions.Regex("^" + prefix + @"\d{3}\.\d{2}$"));
            var clipped = await page.EvaluateAsync<string[]>("""
                async () => {
                    await document.fonts.ready;
                    const ctx = document.createElement('canvas').getContext('2d');
                    return [...document.querySelectorAll('.biomarker-card input[data-bioage-submitted-placeholders]')]
                        .filter(input => {
                            const s = getComputedStyle(input);
                            ctx.font = s.fontWeight + ' ' + s.fontSize + ' ' + s.fontFamily;
                            const available = input.offsetWidth - parseFloat(s.paddingLeft) - parseFloat(s.paddingRight)
                                - parseFloat(s.borderLeftWidth) - parseFloat(s.borderRightWidth);
                            return ctx.measureText(input.placeholder).width > available + 1;
                        }).map(input => input.id + ' ' + input.placeholder);
                }
                """);
            Assert.Empty(clipped);
        }
    }

    [Fact]
    public async Task ResultWait_OnlyRetiresTheExactCorrectionAndNeverClaimsReviewApproval()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await context.NewPageAsync();
        await page.GotoAsync("/play");
        await page.WaitForFunctionAsync("() => !!window.LwcResultWait");
        var counts = await page.EvaluateAsync<int[]>("""
            () => {
                const api = window.LwcResultWait;
                const draw = { Date: '2026-06-01', AlbGL: 44, CrpMgL: 1.2 };
                const athlete = { Name: 'River', Biomarkers: [draw] };
                window.persistSelectedAthlete(athlete);
                const snapshot = (...panels) => {
                    api.reconcile([{ ...athlete, Biomarkers: panels }]);
                    return api.read().length;
                };
                api.remember(athlete, ['pheno'], [draw], 'first');
                const alreadyPublic = snapshot(draw);
                const corrected = { Date: draw.Date, AlbGL: 46 };
                api.remember(athlete, ['pheno'], [corrected, corrected], 'correction');
                api.remember(athlete, ['bortz'], [{ Date: '2026-06-02', CrpMgL: 1 }], 'second');
                const wrong = snapshot(draw, { ...draw, CrpMgL: 1.4 });
                const right = snapshot(draw, { ...draw, AlbGL: 46 });
                const [remaining] = api.read();
                if (remaining.date !== '2026-06-02') throw Error('Wrong draw removed');
                const expired = { ...remaining, sentAt: Date.now() - 45 * 86400000 };
                localStorage.resultsInReview = JSON.stringify([expired,
                    { ...remaining, date: '2026-02-30' }, { ...remaining, sentAt: Date.now() + 60000 }]);
                return [alreadyPublic, wrong, right, api.read().length, Number(!!localStorage.resultsArrived)];
            }
            """);
        Assert.Equal(new[] { 1, 2, 1, 0, 0 }, counts);
    }

    [Fact]
    public async Task ResultWait_LeavesUnrelatedEditsAndRankedRowsAloneAndClearsTheMobileSearchPortrait()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard");
        await page.WaitForSelectorAsync(".leaderboard tr[data-athlete-name]:not(.server-rendered-leaderboard-row)");
        var name = await page.EvaluateAsync<string>("""
            async () => {
                const row = document.querySelector('.leaderboard tr[data-athlete-name]');
                const athlete = { Name: row.dataset.athleteName, Biomarkers: [] };
                window.persistSelectedAthlete(athlete);
                window.LwcResultWait.remember(athlete, ['pheno'], [{ Date: '2026-06-01', AlbGL: 45 }], 'mine');
                const frame = () => new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)));
                await frame();
                const mark = row.querySelector('.result-wait-mark');
                const query = document.querySelectorAll;
                let scans = 0;
                document.querySelectorAll = function(selector) {
                    if (selector === 'tbody tr[data-athlete-name]') scans++;
                    return query.call(this, selector);
                };
                try {
                    document.body.append(document.createTextNode(' '));
                    await frame();
                } finally { document.querySelectorAll = query; }
                if (scans || !mark?.isConnected) throw Error('Unrelated edit rescanned the board or replaced its mark');
                return athlete.Name;
            }
            """);
        await page.Locator("#athleteSearch").FillAsync(name);
        await Assertions.Expect(page.Locator(".leaderboard tr .result-wait-mark:visible")).ToHaveCountAsync(1);
        await page.EvaluateAsync("() => window.persistSelectedAthlete({Name:'Another athlete'})");
        await Assertions.Expect(page.Locator(".leaderboard tr .result-wait-mark")).ToHaveCountAsync(0);
        await page.GotoAsync("/review?from=proof-upload");
        await page.WaitForFunctionAsync("() => !!window.LwcResultWait");
        await Assertions.Expect(page.Locator(".application-review-head .result-wait-mark")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task ResultWait_KeepsBothProfileDatesReadableInANarrowPicker()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 195, Height = 422 }
        });
        await context.AddInitScriptAsync("localStorage.gmaSkipAll='true'");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/andrew_mackintosh");
        await page.WaitForSelectorAsync("#ageResultPicker:not([hidden])");
        await page.EvaluateAsync("""
            () => {
                const athlete = { Name: 'Andrew Mackintosh' };
                window.persistSelectedAthlete(athlete);
                window.LwcResultWait.remember(athlete, ['pheno','bortz'], [{ Date: '2026-09-28', AlbGL: 43 }], 'mine');
            }
            """);
        var picker = page.Locator("#ageResultPicker");
        await Assertions.Expect(picker.Locator(".result-wait-mark")).ToHaveTextAsync("28 Sept 2026");
        Assert.True(await picker.EvaluateAsync<bool>("""
            picker => [picker, ...picker.querySelectorAll('time, .result-wait-mark, .age-result-current')]
                .every(e => e.clientWidth > 0 && e.scrollWidth <= e.clientWidth && e.scrollHeight <= e.clientHeight)
            """));
    }

    [Theory]
    [InlineData("pheno", 390, true)]
    [InlineData("bortz", 1280, true)]
    [InlineData("pheno", 1280, false)]
    [InlineData("bortz", 390, false)]
    public async Task InitialCalculator_RestoresTheTaskBeforeShowingDefaultContent(string clock, int width, bool update)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 }
        });
        var page = await context.NewPageAsync();
        if (update) await SelectAthleteAsync(page);
        else
        {
            await page.GotoAsync($"/{clock}-age?fake=1");
            await WaitForEntryAsync(page);
            await page.Locator("#lwcToStep2Btn").ClickAsync();
            await Assertions.Expect(page.Locator("#lwc-step-2")).ToBeVisibleAsync();
        }
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // A deferred script holds DOM-ready initialization while the full form
        // has been parsed, exposing any incorrect first-paint defaults.
        await context.RouteAsync("**/js/site-statistics-tracking.js*", async route =>
        {
            started.TrySetResult();
            await release.Task;
            await route.ContinueAsync();
        });
        try
        {
            await page.GotoAsync($"/{clock}-age" + (update ? "?update=1" : ""), new() { WaitUntil = WaitUntilState.Commit });
            await started.Task.WaitAsync(TimeSpan.FromSeconds(20));
            await page.WaitForSelectorAsync("#lwcStepsShell", new() { State = WaitForSelectorState.Attached });
            await Assertions.Expect(page.Locator("#lwcStepsShell")).ToBeHiddenAsync();
            await Assertions.Expect(page.Locator("#dobFieldset")).ToBeHiddenAsync();
            release.TrySetResult();
            await WaitForEntryAsync(page);
            await Assertions.Expect(page.Locator("#lwc-step-2")).ToBeVisibleAsync();
            await Assertions.Expect(page.Locator("#lwcStepsShell")).ToBeVisibleAsync();
            if (update) await Assertions.Expect(page.Locator("#mainPageTitleH2")).ToHaveTextAsync("Draft Test Athlete");
        }
        finally { release.TrySetResult(); }
    }

    [Theory]
    [InlineData("bortz", "urea", "6", "2.801", "UreaMmolL", 6 / 2.801)]
    [InlineData("pheno", "glucose", "31", "1", "GluMmolL", 31)]
    public async Task UpdateDraft_RespectsAnExplicitUnitThroughReviewAndProofHandoff(
        string clock, string marker, string value, string unit, string property, double expected)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await SelectAthleteAsync(page);
        await OpenCalculatorAsync(page, clock);
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "2026-09-01");
        await FillMarkerAsync(page, marker, value, clock == "bortz" ? "1" : "18.016");
        var select = page.Locator($"#{marker}Unit");
        await select.SelectOptionAsync(unit);
        await page.ReloadAsync();
        await WaitForEntryAsync(page);
        await Assertions.Expect(select).ToHaveValueAsync(unit);

        await page.Locator("#calculateBioageButton").ClickAsync();
        await Assertions.Expect(page.Locator(".bioage-partial-review")).ToBeVisibleAsync();
        Assert.Equal(unit, await select.InputValueAsync());
        await ContinueToProofsAsync(page);
        var panel = await page.EvaluateAsync<JsonElement>("() => JSON.parse(sessionStorage.biomarkerData).Biomarkers[0]");
        Assert.Equal(expected, panel.GetProperty(property).GetDouble(), 8);
    }

    [Fact]
    public async Task PrefilledCalculator_KeepsCanonicalUnitsAndOffersOtherUnitsForNewEntries()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await SelectAthleteAsync(page);
        await page.GotoAsync("/bortz-age?update=1&ShbgNmolL=4.5&Date=2026-09-01");
        await WaitForEntryAsync(page);
        await FillMarkerAsync(page, "albumin", "45");
        await Assertions.Expect(page.Locator("#shbg-unit-suggestion")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#albuminUnit option:checked")).ToHaveTextAsync("g/dL");
        await page.Locator("#albumin-unit-suggestion").ClickAsync();
        await page.Locator("#calculateBioageButton").ClickAsync();
        await Assertions.Expect(page.Locator(".bioage-partial-review")).ToBeVisibleAsync();
        await ContinueToProofsAsync(page);
        var panel = await page.EvaluateAsync<JsonElement>("() => JSON.parse(sessionStorage.biomarkerData).Biomarkers[0]");
        Assert.Equal(4.5, panel.GetProperty("ShbgNmolL").GetDouble());
        Assert.Equal(45, panel.GetProperty("AlbGL").GetDouble());
    }

    [Theory]
    [InlineData("pheno", 390)]
    [InlineData("pheno", 1280)]
    [InlineData("bortz", 390)]
    [InlineData("bortz", 1280)]
    public async Task UpdateDraft_RestoresRawValuesAndSubmitsOnlyThoseValuesAfterReloadAndProofReturn(string clock, int width)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = width, Height = 844 }, ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await SelectAthleteAsync(page);
        await OpenCalculatorAsync(page, clock);
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "2026-09-01");
        await FillMarkerAsync(page, "wbc", "5.2");
        await FillMarkerAsync(page, "glucose", "90.08", "18.016");
        await page.ReloadAsync();
        await WaitForEntryAsync(page);
        await AssertRawDraftAsync(page);
        await Assertions.Expect(page.Locator("#albumin")).ToHaveValueAsync("");

        await page.Locator("#calculateBioageButton").ClickAsync();
        await Assertions.Expect(page.Locator($"#{clock}AgeResult.show")).ToBeVisibleAsync();
        await ContinueToProofsAsync(page);
        using var handoff = JsonDocument.Parse(await page.EvaluateAsync<string>("() => sessionStorage.getItem('biomarkerData')"));
        var stored = handoff.RootElement.GetProperty("Biomarkers")[0];
        Assert.Equal("2026-09-01", stored.GetProperty("Date").GetString());
        Assert.Equal(5.2, stored.GetProperty("Wbc1000cellsuL").GetDouble(), 6);
        Assert.Equal(5, stored.GetProperty("GluMmolL").GetDouble(), 6);
        Assert.Equal(["Date", "GluMmolL", "Wbc1000cellsuL"], stored.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal($"bioageDraft:{clock}:update:Draft%20Test%20Athlete:v1", await page.EvaluateAsync<string>("() => sessionStorage.getItem('biomarkerDraftKey')"));

        await page.GoBackAsync();
        await WaitForEntryAsync(page);
        await AssertRawDraftAsync(page);
        await Assertions.Expect(page.Locator("#albumin")).ToHaveValueAsync("");
        // Cached-page lifecycle must not refill converted handoff values into raw inputs.
        await RunCachedReturnAsync(page, () => page.EvaluateAsync("() => window.dispatchEvent(new PageTransitionEvent('pageshow', { persisted: true }))"));
        await AssertRawDraftAsync(page);
        await FillMarkerAsync(page, "wbc", "");
        await page.ReloadAsync();
        await WaitForEntryAsync(page);
        await Assertions.Expect(page.Locator("#wbc")).ToHaveValueAsync("");
        await Assertions.Expect(page.Locator("#glucose")).ToHaveValueAsync("90.08");
    }

    [Theory]
    [InlineData("pheno")]
    [InlineData("bortz")]
    public async Task HistoryReturn_RawDraftWinsWhenModulesResolveBeforeDomReady(string clock)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 },
            ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await SelectAthleteAsync(page);
        await OpenCalculatorAsync(page, clock);
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "2026-09-01");
        await FillMarkerAsync(page, "wbc", "5.2");
        await FillMarkerAsync(page, "glucose", "90.08", "18.016");
        await page.Locator("#calculateBioageButton").ClickAsync();
        await Assertions.Expect(page.Locator($"#{clock}AgeResult.show")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#albumin")).ToHaveValueAsync("");
        await ContinueToProofsAsync(page);

        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync("**/js/site-statistics-tracking.js*", async route =>
        {
            requested.TrySetResult();
            await release.Task;
            await route.ContinueAsync();
        });
        try
        {
            // Resolve the real modules while a deferred script holds DOM ready.
            // Entry initialization then precedes native history form restoration.
            var returning = page.GoBackAsync(new() { WaitUntil = WaitUntilState.Commit });
            await requested.Task.WaitAsync(TimeSpan.FromSeconds(20));
            await returning;
            await page.WaitForFunctionAsync("() => !!window.LwcBioAgeRankPreview");
            await page.EvaluateAsync("() => window.modulesReady");
            release.TrySetResult();
            await page.WaitForDocumentLoadedAsync();
            await WaitForEntryAsync(page);
            await Assertions.Expect(page.Locator("#albumin")).ToHaveValueAsync("");
            await AssertRawDraftAsync(page);
            await Assertions.Expect(page.Locator("#dob-year")).ToHaveValueAsync("1980");
            var key = $"bioageDraft:{clock}:update:Draft%20Test%20Athlete:v1";
            Assert.Equal("", await page.EvaluateAsync<string>(
                "key => JSON.parse(sessionStorage.getItem(key)).fields.albumin.value", key));
        }
        finally { release.TrySetResult(); }
    }

    [Theory]
    [InlineData("pheno")]
    [InlineData("bortz")]
    public async Task CachedReturn_LateChangeKeepsUnmeasuredFieldsBlank(string clock)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1280, Height = 844 },
            ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await SelectAthleteAsync(page);
        await OpenCalculatorAsync(page, clock);
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "2026-09-01");
        await FillMarkerAsync(page, "wbc", "5.2");
        await page.Locator("#calculateBioageButton").ClickAsync();
        await Assertions.Expect(page.Locator("#albumin")).ToHaveValueAsync("");
        // A late native commit while the page is cached must keep the raw draft intact.
        await RunCachedReturnAsync(page, () => page.EvaluateAsync("""
            () => {
                window.dispatchEvent(new PageTransitionEvent('pagehide', {persisted:true}));
                document.getElementById('albumin').dispatchEvent(new Event('change', {bubbles:true}));
                window.dispatchEvent(new PageTransitionEvent('pageshow', {persisted:true}));
            }
            """));
        await Assertions.Expect(page.Locator("#albumin")).ToHaveValueAsync("");
        await Assertions.Expect(page.Locator("#wbc")).ToHaveValueAsync("5.2");
        await Assertions.Expect(page.Locator("#blood-draw-date")).ToHaveValueAsync("2026-09-01");
        var key = $"bioageDraft:{clock}:update:Draft%20Test%20Athlete:v1";
        Assert.Equal("", await page.EvaluateAsync<string>(
            "key => JSON.parse(sessionStorage.getItem(key)).fields.albumin.value", key));
        await FillMarkerAsync(page, "wbc", "6.1");
        await page.ReloadAsync();
        await WaitForEntryAsync(page);
        await Assertions.Expect(page.Locator("#wbc")).ToHaveValueAsync("6.1");
        await Assertions.Expect(page.Locator("#albumin")).ToHaveValueAsync("");
    }

    [Theory]
    [InlineData("pheno")]
    [InlineData("bortz")]
    public async Task ProofReturn_ReadyModulesPreserveTheRawDraft(string clock)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1280, Height = 844 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await SelectAthleteAsync(page);
        await OpenCalculatorAsync(page, clock);
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "2026-09-01");
        await FillMarkerAsync(page, "wbc", "5.2");
        await page.Locator("#calculateBioageButton").ClickAsync();
        await Assertions.Expect(page.Locator($"#{clock}AgeResult.show")).ToBeVisibleAsync();
        await ContinueToProofsAsync(page);
        await page.WaitForDocumentContentLoadedAsync();
        var readyGates = 0;

        // Resolve the form modules before DOM-ready initialization on the return.
        // This exposes native history restoration that follows a fast draft restore.
        await context.RouteAsync("**/js/site-statistics-tracking.js*", async route =>
        {
            Interlocked.Increment(ref readyGates);
            await page.WaitForFunctionAsync("() => !!window.LwcBioageFlow", options: new() { Timeout = 10000 });
            await page.EvaluateAsync("() => window.modulesReady");
            await route.ContinueAsync();
        });
        await page.GoBackAsync();
        await WaitForEntryAsync(page);
        await page.WaitForDocumentLoadedAsync();
        Assert.True(readyGates > 0, "The return must exercise the controlled module-loading order.");
        await Assertions.Expect(page.Locator("#wbc")).ToHaveValueAsync("5.2");
        await Assertions.Expect(page.Locator("#albumin")).ToHaveValueAsync("");
        Assert.True(await page.EvaluateAsync<bool>("() => !('AlbGL' in JSON.parse(sessionStorage.getItem('biomarkerData')).Biomarkers[0])"));
    }

    [Theory]
    [InlineData("pheno", "bortz", 390)]
    [InlineData("bortz", "pheno", 1440)]
    public async Task ProofReturn_SwitchingClocksDoesNotCountThePreviousPanelAsNewEntries(string clock, string otherClock, int width)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 },
            IsMobile = width < 600, HasTouch = width < 600, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await SelectAthleteAsync(page);
        await OpenCalculatorAsync(page, clock);
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "2026-09-01");
        await FillMarkerAsync(page, "wbc", "5.2");
        await page.Locator("#calculateBioageButton").ClickAsync();
        await Assertions.Expect(page.Locator($"#{clock}AgeResult.show")).ToBeVisibleAsync();
        await ContinueToProofsAsync(page);

        // Back from proofs returns to the result it left; the result's Back leads to the dashboard.
        await page.GetByRole(AriaRole.Button, new() { Name = "Back", Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator($"#{clock}AgeResult.show")).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Back", Exact = true }).ClickAsync();
        await page.Locator($"[data-dashboard-destination='/{otherClock}-age']").ClickAsync();
        await WaitForEntryAsync(page);
        await Assertions.Expect(page.Locator("#wbc")).ToHaveValueAsync("");
        await Assertions.Expect(page.Locator(".blood-draw-relative-label")).ToHaveTextAsync("Today");
        await Assertions.Expect(page.Locator("#calculateBioageButton")).ToBeDisabledAsync();

        // A new application for the original clock has its own dates, too.
        await page.GotoAsync($"/{clock}-age");
        await WaitForEntryAsync(page);
        await Assertions.Expect(page.Locator(".blood-draw-relative-label")).ToHaveTextAsync("Today");
        Assert.Equal(clock, await page.EvaluateAsync<string>("() => sessionStorage.getItem('bioageClock')"));

        await OpenCalculatorAsync(page, clock);
        await Assertions.Expect(page.Locator("#wbc")).ToHaveValueAsync("5.2");
        await Assertions.Expect(page.Locator("#albumin")).ToHaveValueAsync("");
        await Assertions.Expect(page.Locator("#blood-draw-date")).ToHaveValueAsync("2026-09-01");
    }

    [Fact]
    public async Task UpdateDrafts_StaySeparateByAthleteClockAndNewApplication()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = 390, Height = 844 } });
        var page = await context.NewPageAsync();
        await SelectAthleteAsync(page);
        await OpenCalculatorAsync(page, "pheno");
        await FillMarkerAsync(page, "wbc", "5.2");
        await page.GotoAsync("/dashboard");
        await page.EvaluateAsync("() => {const a=JSON.parse(sessionStorage.getItem('selectedAthlete')); a.Name='Other Athlete'; a.DateOfBirth.Year=1990; sessionStorage.setItem('selectedAthlete',JSON.stringify(a));}");
        await OpenCalculatorAsync(page, "pheno");
        await Assertions.Expect(page.Locator("#wbc")).ToHaveValueAsync("");
        await FillMarkerAsync(page, "wbc", "7.3");
        await OpenCalculatorAsync(page, "bortz");
        await Assertions.Expect(page.Locator("#wbc")).ToHaveValueAsync("");
        await FillMarkerAsync(page, "wbc", "6.1");
        await page.GotoAsync("/dashboard");
        await SelectAthleteAsync(page);
        await OpenCalculatorAsync(page, "pheno");
        await Assertions.Expect(page.Locator("#wbc")).ToHaveValueAsync("5.2");
        await Assertions.Expect(page.Locator("#dob-year")).ToHaveValueAsync("1980");
        await page.GotoAsync("/pheno-age");
        await WaitForEntryAsync(page);
        await Assertions.Expect(page.Locator("#wbc")).ToHaveValueAsync("");
    }

    [Theory]
    [InlineData("pheno")]
    [InlineData("bortz")]
    public async Task SuccessfulResultSubmission_ClearsOnlyItsOriginatingDraft(string clock)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = 1280, Height = 844 }, ReducedMotion = ReducedMotion.Reduce });
        var submissions = 0;
        await context.RouteAsync("**/api/application/application", async route =>
        {
            submissions++;
            await route.FulfillAsync(new() { ContentType = "application/json", Body = """{"success":true,"paymentRequired":false}""" });
        });
        var page = await context.NewPageAsync();
        await SelectAthleteAsync(page);
        await OpenCalculatorAsync(page, clock);
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "2026-09-01");
        await FillMarkerAsync(page, "wbc", "5.2");
        await page.Locator("#calculateBioageButton").ClickAsync();
        await Assertions.Expect(page.Locator($"#{clock}AgeResult.show")).ToBeVisibleAsync();
        await ContinueToProofsAsync(page);
        var draftKey = (await page.EvaluateAsync<string>("() => sessionStorage.getItem('biomarkerDraftKey')"))!;
        await page.WaitForFunctionAsync("key => sessionStorage.getItem(key) !== null", draftKey);
        var otherDraftKey = $"bioageDraft:{clock}:update:Other%20Athlete:v1";
        await page.EvaluateAsync("key => sessionStorage.setItem(key, 'unrelated draft')", otherDraftKey);
        await page.EvaluateAsync("() => sessionStorage.setItem('bioageDraft:pheno:v1', 'unfinished new application')");
        await page.WaitForFunctionAsync("() => document.querySelector('#uploadProofButton')?.dataset.listener === 'true'");
        var proof = await page.EvaluateAsync<string>("() => {const c=document.createElement('canvas'); c.width=600; c.height=400; const x=c.getContext('2d'); x.fillStyle='white'; x.fillRect(0,0,600,400); x.fillStyle='black'; x.font='24px sans-serif'; x.fillText('Synthetic test proof',20,50); return c.toDataURL('image/png').split(',')[1];}");
        await page.Locator("#proofPicInput").SetInputFilesAsync(new FilePayload { Name = "test-proof.png", MimeType = "image/png", Buffer = Convert.FromBase64String(proof) });
        await page.WaitForSelectorAsync("#proofImageContainer img");
        await page.EvaluateAsync("() => document.querySelectorAll('.biomarker-checkbox').forEach(box => {box.checked=true; box.dispatchEvent(new Event('change',{bubbles:true}));})");
        await page.Locator("#submitButton").ClickAsync();
        await page.WaitForFunctionAsync("key => sessionStorage.getItem(key) === null", draftKey);
        Assert.Equal(1, submissions);
        Assert.Null(await page.EvaluateAsync<string?>("() => sessionStorage.getItem('biomarkerDraftKey')"));
        Assert.Equal("unrelated draft", await page.EvaluateAsync<string>("key => sessionStorage.getItem(key)", otherDraftKey));
        Assert.Equal("unfinished new application", await page.EvaluateAsync<string>("() => sessionStorage.getItem('bioageDraft:pheno:v1')"));
    }

    [Theory]
    [InlineData("pheno", false)]
    [InlineData("bortz", false)]
    [InlineData("pheno", true)]
    [InlineData("bortz", true)]
    public async Task ExplicitUpdatePrefill_TakesPrecedenceOverAnUnfinishedDraft(string clock, bool calculated)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = 390, Height = 844 } });
        var page = await context.NewPageAsync();
        await SelectAthleteAsync(page);
        await OpenCalculatorAsync(page, clock);
        await FillMarkerAsync(page, "wbc", "5.2");
        await FillMarkerAsync(page, "albumin", "43");
        if (calculated)
        {
            await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "2026-09-01");
            await page.Locator("#calculateBioageButton").ClickAsync();
            await Assertions.Expect(page.Locator($"#{clock}AgeResult.show")).ToBeVisibleAsync();
            await ContinueToProofsAsync(page);
        }
        await page.GotoAsync($"/{clock}-age?update=1&Wbc1000cellsuL=7.3&Date=2026-09-02");
        await WaitForEntryAsync(page);
        await Assertions.Expect(page.Locator("#wbc")).ToHaveValueAsync("7.3");
        await Assertions.Expect(page.Locator("#albumin")).ToHaveValueAsync("");
        await Assertions.Expect(page.Locator("#blood-draw-date")).ToHaveValueAsync("2026-09-02");
    }

    [Theory]
    [InlineData("pheno", true, 390)]
    [InlineData("bortz", true, 1280)]
    [InlineData("pheno", false, 1280)]
    [InlineData("bortz", false, 390)]
    public async Task PrefilledCalculator_KeepsEditsOnReturnButHonorsANewLink(string clock, bool update, int width)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = width, Height = 844 }, ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        if (update) await SelectAthleteAsync(page);
        var mode = update ? "update=1" : "Year=1980&Month=5&Day=20";
        var link = $"/{clock}-age?{mode}&Wbc1000cellsuL=7.3&Date=2026-09-02";
        await page.GotoAsync(link);
        await WaitForEntryAsync(page);
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "2026-09-01");
        if (!update) await page.Locator("#lwcToStep2Btn").ClickAsync();
        await FillMarkerAsync(page, "wbc", "5.2");
        await FillMarkerAsync(page, "glucose", "90.08", "18.016");
        if (update)
        {
            await page.Locator("#calculateBioageButton").ClickAsync();
            await Assertions.Expect(page.Locator($"#{clock}AgeResult.show")).ToBeVisibleAsync();
            await ContinueToProofsAsync(page);
            await page.GoBackAsync();
        }
        else await page.ReloadAsync();

        await WaitForEntryAsync(page);
        await Assertions.Expect(page.Locator("#lwc-step-2")).ToBeVisibleAsync();
        await AssertRawDraftValuesAsync(page);

        await page.GotoAsync(link);
        await WaitForEntryAsync(page);
        await Assertions.Expect(page.Locator("#blood-draw-date")).ToHaveValueAsync("2026-09-02");
        await Assertions.Expect(page.Locator("#wbc")).ToHaveValueAsync("7.3");
        await Assertions.Expect(page.Locator("#glucose")).ToHaveValueAsync("");
    }

    [Theory]
    [InlineData("pheno")]
    [InlineData("bortz")]
    public async Task UpdateDraft_KeepsTheDrawDateBeforeItsChangeEvent(string clock)
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await context.NewPageAsync();
        await SelectAthleteAsync(page);
        await OpenCalculatorAsync(page, clock);
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "2026-09-01");
        await FillMarkerAsync(page, "wbc", "5.2");
        // A date input can emit input while the edit has not yet committed change.
        await page.EvaluateAsync("() => { const date = document.querySelector('#blood-draw-date'); date.value = '2026-09-02'; date.dispatchEvent(new Event('input', {bubbles:true})); }");
        await page.ReloadAsync();
        await WaitForEntryAsync(page);
        await Assertions.Expect(page.Locator("#blood-draw-date")).ToHaveValueAsync("2026-09-02");
        await Assertions.Expect(page.Locator("#wbc")).ToHaveValueAsync("5.2");
    }

    [Theory]
    [InlineData("pheno")]
    [InlineData("bortz")]
    public async Task CachedUpdateReturn_KeepsUnmeasuredValuesBlank(string clock)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = 390, Height = 844 }, ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await SelectAthleteAsync(page);
        await OpenCalculatorAsync(page, clock);
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "2026-09-01");
        await FillMarkerAsync(page, "wbc", "5.2");
        await page.Locator("#calculateBioageButton").ClickAsync();
        await Assertions.Expect(page.Locator($"#{clock}AgeResult.show")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#albumin")).ToHaveValueAsync("");

        // Keep the calculated DOM alive, as the browser back/forward cache does.
        await RunCachedReturnAsync(page, () => page.EvaluateAsync("() => { window.dispatchEvent(new PageTransitionEvent('pagehide', {persisted:true})); window.dispatchEvent(new PageTransitionEvent('pageshow', {persisted:true})); }"));
        await Assertions.Expect(page.Locator("#albumin")).ToHaveValueAsync("");
        await WaitForEntryAsync(page);
        await Assertions.Expect(page.Locator("#wbc")).ToHaveValueAsync("5.2");
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "2026-09-02");
        await page.ReloadAsync();
        await WaitForEntryAsync(page);
        await Assertions.Expect(page.Locator("#blood-draw-date")).ToHaveValueAsync("2026-09-02");
        await Assertions.Expect(page.Locator("#albumin")).ToHaveValueAsync("");
        await FillMarkerAsync(page, "wbc", "");
        await Assertions.Expect(page.Locator("#calculateBioageButton")).ToBeDisabledAsync();
    }

    [Theory]
    [InlineData("pheno")]
    [InlineData("bortz")]
    public async Task CachedReturn_DoesNotPaintTheOldResultWhileTheRestoredDocumentIsLoading(string clock)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = 390, Height = 844 }, ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await SelectAthleteAsync(page);
        await OpenCalculatorAsync(page, clock);
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "2026-09-01");
        await FillMarkerAsync(page, "wbc", "5.2");
        await page.Locator("#calculateBioageButton").ClickAsync();
        await Assertions.Expect(page.Locator($"#{clock}AgeResult.show")).ToBeVisibleAsync();
        await page.EvaluateAsync("() => window.LwcFlowActionDock.refreshNow()");
        await Assertions.Expect(page.Locator("#continueButton").Locator("xpath=..")).ToHaveClassAsync(new System.Text.RegularExpressions.Regex(@"\bflow-action-stack--docked\b"));
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync($"**/{clock}-age?update=1", async route =>
        {
            requested.TrySetResult();
            await release.Task;
            await route.ContinueAsync();
        });
        var capturedPaint = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        var returning = RunCachedReturnAsync(page, async () =>
        {
            // Reload freezes the cached document before its replacement arrives.
            // Capture its computed view in the same task as the return event;
            // locator assertions would wait for the held navigation to finish.
            capturedPaint.TrySetResult(await page.EvaluateAsync<JsonElement>("""
                clock => {
                    window.dispatchEvent(new PageTransitionEvent('pageshow', {persisted:true}));
                    const isPainted = element => {
                        const rect = element.getBoundingClientRect();
                        const style = getComputedStyle(element);
                        return rect.width > 0 && rect.height > 0 && style.display !== 'none' && style.visibility !== 'hidden';
                    };
                    return {
                        state: document.documentElement.dataset.initialView || null,
                        resultPainted: isPainted(document.getElementById(`${clock}AgeResult`)),
                        inputPainted: isPainted(document.getElementById('blood-draw-date')),
                        titlePainted: isPainted(document.getElementById('mainPageTitleH2')),
                        nextPainted: isPainted(document.getElementById('continueButton'))
                    };
                }
                """, clock));
        });
        try
        {
            await requested.Task.WaitAsync(TimeSpan.FromSeconds(20));
            var paint = await capturedPaint.Task.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.False(paint.GetProperty("resultPainted").GetBoolean(), paint.ToString());
            Assert.False(paint.GetProperty("inputPainted").GetBoolean(), paint.ToString());
            Assert.False(paint.GetProperty("titlePainted").GetBoolean(), paint.ToString());
            Assert.False(paint.GetProperty("nextPainted").GetBoolean(), paint.ToString());
            Assert.Equal("pending", paint.GetProperty("state").GetString());
        }
        finally
        {
            release.TrySetResult();
            await returning;
        }
        await Assertions.Expect(page.Locator("#wbc")).ToHaveValueAsync("5.2");
        await Assertions.Expect(page.Locator("#albumin")).ToHaveValueAsync("");
    }

    [Theory]
    [InlineData("pheno")]
    [InlineData("bortz")]
    public async Task CachedUpdateReturn_DropsACompletedDraft(string clock)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = 390, Height = 844 }, ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await SelectAthleteAsync(page);
        await OpenCalculatorAsync(page, clock);
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "2026-09-01");
        await FillMarkerAsync(page, "wbc", "5.2");
        var key = $"bioageDraft:{clock}:update:Draft%20Test%20Athlete:v1";
        await page.WaitForFunctionAsync("key => sessionStorage.getItem(key)?.includes('5.2')", key);
        // A successful proof submission removes this key while the calculator is cached.
        // Exercise the actual return lifecycle, including resetting the visible form.
        await RunCachedReturnAsync(page, () => page.EvaluateAsync("key => {sessionStorage.removeItem(key); window.dispatchEvent(new PageTransitionEvent('pageshow', {persisted:true}));}", key));
        await Assertions.Expect(page.Locator("#wbc")).ToHaveValueAsync("");
        await Assertions.Expect(page.Locator(".blood-draw-relative-label")).ToHaveTextAsync("Today");
        await WaitForEntryAsync(page);
        await Assertions.Expect(page.Locator("#calculateBioageButton")).ToBeDisabledAsync();
        await FillMarkerAsync(page, "wbc", "7.3");
        await page.ReloadAsync();
        await WaitForEntryAsync(page);
        await Assertions.Expect(page.Locator("#wbc")).ToHaveValueAsync("7.3");
    }

    [Theory]
    [InlineData("pheno", 390)]
    [InlineData("bortz", 1280)]
    public async Task CachedProofReturn_ResumesTheResultAcrossTheRequiredReload(string clock, int width)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await SelectAthleteAsync(page);
        await OpenCalculatorAsync(page, clock);
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "2026-09-01");
        await FillMarkerAsync(page, "wbc", "5.2");
        await page.Locator("#calculateBioageButton").ClickAsync();
        await Assertions.Expect(page.Locator($"#{clock}AgeResult.show")).ToBeVisibleAsync();
        // Let Next write its real handoff while retaining the calculated
        // document, as a browser returning from the back/forward cache does.
        await page.RouteAsync("**/proofs", route => route.FulfillAsync(new() { Status = 204 }));
        await page.RunAndWaitForResponseAsync(
            () => page.Locator("#continueButton").ClickAsync(new() { Scroll = ScrollMode.None }),
            response => new Uri(response.Url).AbsolutePath == "/proofs");
        await RunCachedReturnAsync(page, () => page.EvaluateAsync("""
            () => {
                window.dispatchEvent(new PageTransitionEvent('pagehide', {persisted: true}));
                window.dispatchEvent(new PageTransitionEvent('pageshow', {persisted: true}));
            }
            """));
        await WaitForEntryAsync(page);
        await Assertions.Expect(page.Locator($"#{clock}AgeResult.show")).ToBeVisibleAsync();
        Assert.Null(await page.EvaluateAsync<string?>("() => sessionStorage.getItem('bioageResumeResult')"));
    }

    [Theory]
    [InlineData("pheno", "lymphocyte", 390)]
    [InlineData("bortz", "lymphocyte_percentage", 1280)]
    public async Task SameDraw_UsesApprovedValuesForScoresButOnlyNewOnesForProofs(string clock, string id, int width)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = width, Height = 844 }, ReducedMotion = ReducedMotion.Reduce });
        await context.RouteAsync("**/api/application/application", route => route.FulfillAsync(new()
        {
            ContentType = "application/json", Body = """{"success":true,"paymentRequired":false}"""
        }));
        var page = await context.NewPageAsync();
        await SelectAthleteAsync(page);
        await page.EvaluateAsync("""
            clock => {
                const athlete = JSON.parse(sessionStorage.selectedAthlete);
                const draw = athlete.Biomarkers[0];
                delete draw.LymPc;
                draw.Wbc1000cellsuL = 5;
                draw.NeutrophilPc = 55;
                draw.MonocytePc = 5;
                if (clock === 'pheno') delete draw.VitaminDNmolL;
                athlete.Biomarkers.push({ Date: '2026-06-02', Wbc1000cellsuL: 10, LymPc: 20 });
                sessionStorage.selectedAthlete = JSON.stringify(athlete);
            }
            """, clock);
        await OpenCalculatorAsync(page, clock);
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "2026-06-01");
        var calculate = page.Locator("#calculateBioageButton");
        await Assertions.Expect(page.Locator("#wbc")).ToHaveAttributeAsync("placeholder", "Saved 5");
        await Assertions.Expect(page.Locator("#wbc")).ToHaveValueAsync("");
        await Assertions.Expect(calculate).ToBeDisabledAsync();
        await FillMarkerAsync(page, id, "2.1", "10⁹/L");
        await Assertions.Expect(calculate).ToBeDisabledAsync();
        await Assertions.Expect(page.Locator("#differential-total-error")).ToBeVisibleAsync();
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "2026-06-02");
        await Assertions.Expect(page.Locator("#wbc")).ToHaveAttributeAsync("placeholder", "Saved 10");
        await Assertions.Expect(calculate).ToBeEnabledAsync();
        await calculate.ClickAsync();
        await Assertions.Expect(page.Locator(".bioage-partial-review")).ToContainTextAsync("2 / 9 markers");
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "2026-06-01");
        await Assertions.Expect(calculate).ToBeDisabledAsync();
        await Assertions.Expect(page.Locator("#continueButton")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#" + id)).ToHaveValueAsync("2.1");
        await FillMarkerAsync(page, id, "2");
        await Assertions.Expect(page.Locator("#" + id + "Unit option:checked")).ToHaveTextAsync("10⁹/L");
        await calculate.ClickAsync();
        await Assertions.Expect(page.Locator("#animatedAge")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator(".bioage-partial-review")).ToHaveCountAsync(0);
        await ContinueToProofsAsync(page);
        await Assertions.Expect(page.Locator(".biomarker-checkbox")).ToHaveCountAsync(3);
        Assert.True(await page.EvaluateAsync<bool>("""
            clock => {
                const [entry] = JSON.parse(sessionStorage.biomarkerData).Biomarkers;
                return Object.keys(entry).length === 2 && entry.Date === '2026-06-01' && entry.LymPc === 40
                    && !!sessionStorage.chronoPhenoDifference && !!sessionStorage.chronoBortzDifference === (clock === 'bortz');
            }
            """, clock));
        await ProofReviewWorkspaceBrowserTests.UploadAsync(page, ProofReviewWorkspaceBrowserTests.CreatePages(1));
        foreach (var box in await page.Locator(".biomarker-checkbox").AllAsync()) await box.CheckAsync();
        var request = await page.RunAndWaitForRequestAsync(
            () => page.Locator("#submitButton").ClickAsync(), "**/api/application/application");
        using var payload = JsonDocument.Parse(request.PostData!);
        var entry = Assert.Single(payload.RootElement.GetProperty("biomarkers").EnumerateArray());
        Assert.Equal(2, entry.EnumerateObject().Count());
        Assert.Equal(40, entry.GetProperty("LymPc").GetDouble());
        Assert.Equal("2026-06-01", entry.GetProperty("Date").GetString());
        Assert.NotNull(payload.RootElement.GetProperty("chronoPhenoDifference").GetString());
        Assert.Equal(clock == "bortz", payload.RootElement.GetProperty("chronoBortzDifference").GetString() is not null);
    }

    [Fact]
    public async Task CombinedDifferentials_BlockReviewUntilCorrectedAndKeepTheDraft()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await SelectAthleteAsync(page);
        await OpenCalculatorAsync(page, "bortz");
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "2026-09-01");
        var calculate = page.Locator("#calculateBioageButton");
        var error = page.Locator("#differential-total-error");
        // Partial updates can contain percentages without WBC or the third differential.
        await FillMarkerAsync(page, "lymphocyte_percentage", "40");
        await FillMarkerAsync(page, "neutrophil_percentage", "61");
        await Assertions.Expect(calculate).ToBeDisabledAsync();
        await Assertions.Expect(error).ToBeVisibleAsync();
        await FillMarkerAsync(page, "neutrophil_percentage", "55");
        await FillMarkerAsync(page, "monocyte_percentage", "5");
        await Assertions.Expect(calculate).ToBeEnabledAsync();

        await FillMarkerAsync(page, "wbc", "5");
        await FillMarkerAsync(page, "lymphocyte_percentage", "2");
        await page.Locator("#lymphocyte_percentage-unit-suggestion").ClickAsync();
        await calculate.ClickAsync();
        await Assertions.Expect(page.Locator("#continueButton")).ToBeVisibleAsync();
        await FillMarkerAsync(page, "wbc", "4");
        await Assertions.Expect(calculate).ToBeDisabledAsync();
        await Assertions.Expect(page.Locator("#continueButton")).ToBeHiddenAsync();
        await page.EvaluateAsync("() => { calculateResult(); proceedToNextPage(); }");
        Assert.Null(await page.EvaluateAsync<string?>("sessionStorage.getItem('biomarkerData')"));

        await page.ReloadAsync();
        await WaitForEntryAsync(page);
        await Assertions.Expect(error).ToBeVisibleAsync();
        await Assertions.Expect(calculate).ToBeDisabledAsync();
        await Assertions.Expect(page.Locator("#lymphocyte_percentage")).ToHaveValueAsync("2");
        await Assertions.Expect(page.Locator("#lymphocyte_percentageUnit option:checked")).ToHaveTextAsync("10⁹/L");
        await Assertions.Expect(page.Locator("#neutrophil_percentageUnit option:checked")).ToHaveTextAsync("%");
        await FillMarkerAsync(page, "wbc", "5");
        await Assertions.Expect(error).ToBeHiddenAsync();
        await calculate.ClickAsync();
        await ContinueToProofsAsync(page);
        Assert.Equal(new[] { 40d, 55d, 5d }, await page.EvaluateAsync<double[]>("""
            () => {
                const panel = JSON.parse(sessionStorage.biomarkerData).Biomarkers[0];
                return [panel.LymPc, panel.NeutrophilPc, panel.MonocytePc];
            }
            """));
    }

    [Theory]
    [InlineData("pheno", "lymphocyte", "LymPc", "3.5", "3")]
    [InlineData("bortz", "lymphocyte_percentage", "LymPc", "3.5", "3")]
    [InlineData("bortz", "neutrophil_percentage", "NeutrophilPc", "3.2", "3")]
    [InlineData("bortz", "monocyte_percentage", "MonocytePc", "0.4", "0.3")]
    public async Task DifferentialAboveWbc_BlocksReviewAndProofsWithoutChangingTheDraft(
        string clock, string id, string key, string value, string lowerTotal)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await SelectAthleteAsync(page);
        await OpenCalculatorAsync(page, clock);
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "2026-09-01");
        await FillMarkerAsync(page, "wbc", "6.1");
        await FillMarkerAsync(page, id, value);
        await page.Locator($"#{id}-unit-suggestion").ClickAsync();
        var calculate = page.Locator("#calculateBioageButton");
        await calculate.ClickAsync();
        await Assertions.Expect(page.Locator("#continueButton")).ToBeVisibleAsync();

        var wbc = page.Locator("#wbc");
        await wbc.FillAsync(lowerTotal);
        await Assertions.Expect(calculate).ToBeDisabledAsync();
        await Assertions.Expect(page.Locator("#continueButton")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator($"#{id}-entry-error")).ToContainTextAsync("WBC");
        await page.EvaluateAsync("() => { calculateResult(); proceedToNextPage(); }");
        Assert.Null(await page.EvaluateAsync<string?>("sessionStorage.getItem('biomarkerData')"));
        await Assertions.Expect(page.Locator("#continueButton")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator($"#{id}")).ToHaveValueAsync(value);
        await Assertions.Expect(page.Locator($"#{id}Unit option:checked")).ToHaveTextAsync("10⁹/L");
        await Assertions.Expect(wbc).ToHaveValueAsync(lowerTotal);

        await wbc.FillAsync(value);
        await Assertions.Expect(page.Locator($"#{id}-entry-error")).ToBeHiddenAsync();
        await calculate.ClickAsync();
        await ContinueToProofsAsync(page);
        Assert.Equal(100, await page.EvaluateAsync<double>("key => JSON.parse(sessionStorage.biomarkerData).Biomarkers[0][key]", key));
    }

    [Theory]
    [InlineData("pheno", "lymphocyte")]
    [InlineData("bortz", "lymphocyte_percentage")]
    public async Task ProofReturn_UsesTheSelectedDifferentialUntilItsSuggestionIsAccepted(string clock, string id)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await SelectAthleteAsync(page);
        await OpenCalculatorAsync(page, clock);
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "2026-09-01");
        await FillMarkerAsync(page, "wbc", "6.1");
        await FillMarkerAsync(page, id, "3.5");
        var suggestion = page.Locator($"#{id}-unit-suggestion");
        await Assertions.Expect(suggestion).ToHaveTextAsync("Use 10⁹/L");

        foreach (var unit in new[] { "%", "10⁹/L" })
        {
            if (unit != "%") await suggestion.ClickAsync();
            await page.Locator("#calculateBioageButton").ClickAsync();
            await ContinueToProofsAsync(page);
            var panel = await page.EvaluateAsync<JsonElement>("() => JSON.parse(sessionStorage.biomarkerData).Biomarkers[0]");
            Assert.Equal(unit == "%" ? 3.5 : 3.5 / 6.1 * 100, panel.GetProperty("LymPc").GetDouble(), 10);
            if (unit == "%") await ProofReviewWorkspaceBrowserTests.UploadAsync(page, ProofReviewWorkspaceBrowserTests.CreatePages(1));
            await Assertions.Expect(page.Locator(".biomarker-item").Filter(new() { HasText = "Lymphocytes" })
                .Locator(".proof-tracker-value")).ToHaveTextAsync($"3.5 {unit}");
            await Assertions.Expect(page.Locator(".biomarker-checkbox:checked")).ToHaveCountAsync(0);
            await page.Locator(".biomarker-checkbox").First.CheckAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = "Back", Exact = true }).ClickAsync();
            await Assertions.Expect(page.Locator(".bioage-partial-review")).ToBeInViewportAsync();
            await Assertions.Expect(page.Locator($"#{id}Unit option:checked")).ToHaveTextAsync(unit);
        }
    }

    [Fact]
    public async Task ProofReturn_UsesConfirmedUnitsAndKeepsPagesOnlyForTheReturningTab()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, IsMobile = true, HasTouch = true,
            Locale = "en-US", TimezoneId = "America/Los_Angeles", ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await SelectAthleteAsync(page);
        await OpenCalculatorAsync(page, "bortz");
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "2026-09-01");
        await Assertions.Expect(page.Locator("#hba1cUnit")).ToHaveValueAsync("0.0915");
        await FillMarkerAsync(page, "hba1c", "36");
        await FillMarkerAsync(page, "crp", "<0.3 mg/dL");
        await Assertions.Expect(page.Locator("#hba1cUnit option:checked")).ToHaveTextAsync("%");
        await page.Locator("#hba1c-unit-suggestion").TapAsync();
        await Assertions.Expect(page.Locator("#hba1cUnit option:checked")).ToHaveTextAsync("mmol/mol (IFCC)");
        await page.Locator("#calculateBioageButton").ClickAsync();
        await Assertions.Expect(page.Locator("#hba1cUnit")).ToHaveValueAsync("1");
        await ContinueToProofsAsync(page);
        var panel = await page.EvaluateAsync<JsonElement>("() => JSON.parse(sessionStorage.biomarkerData).Biomarkers[0]");
        Assert.Equal(36, panel.GetProperty("Hba1cMmolMol").GetDouble());
        Assert.Equal(3, panel.GetProperty("CrpMgL").GetDouble());
        await ProofReviewWorkspaceBrowserTests.UploadAsync(page, ProofReviewWorkspaceBrowserTests.CreatePages(2));
        await Assertions.Expect(page.Locator(".proof-tracker-value")).ToHaveTextAsync(["Sep 1, 2026", "36 mmol/mol (IFCC)", "<0.3 mg/dL"]);
        await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
        Assert.True(await page.EvaluateAsync<bool>("() => [...document.querySelectorAll('.biomarker-item')].every(row => row.scrollWidth <= row.clientWidth + 1)"));
        await page.EvaluateAsync("document.documentElement.style.fontSize = ''");
        var boxes = page.Locator(".biomarker-checkbox");
        await boxes.First.CheckAsync();
        await boxes.Nth(2).CheckAsync();
        var sources = await page.EvaluateAsync<string[]>("() => proofPics");
        page.Dialog += async (_, dialog) => await dialog.AcceptAsync();
        var entries = await page.EvaluateAsync<int>("history.length");
        for (var refresh = 0; refresh < 2; refresh++)
        {
            await page.ReloadAsync();
            await Assertions.Expect(page.Locator(".proof-page-card")).ToHaveCountAsync(2);
            await Assertions.Expect(page.Locator(".biomarker-checkbox:checked")).ToHaveCountAsync(2);
            Assert.Equal(sources, await page.EvaluateAsync<string[]>("() => proofPics"));
            Assert.Equal(entries, await page.EvaluateAsync<int>("history.length"));
        }
        var duplicate = await page.RunAndWaitForPopupAsync(() => page.EvaluateAsync("() => void window.open('/proofs', '_blank')"));
        await duplicate.WaitForLoadStateAsync();
        await duplicate.ReloadAsync();
        await duplicate.Locator("#proofPicInput[data-listener]").WaitForAsync(new() { State = WaitForSelectorState.Attached });
        await Assertions.Expect(duplicate.Locator(".proof-page-card")).ToHaveCountAsync(0);
        await duplicate.CloseAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Back", Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator(".bioage-partial-review")).ToBeInViewportAsync();
        await Assertions.Expect(page.Locator("#hba1cUnit")).ToHaveValueAsync("1");

        await page.ReloadAsync();
        await Assertions.Expect(page.Locator(".bioage-partial-review")).ToBeInViewportAsync();
        // Opening from this document copies sessionStorage, unlike context.NewPageAsync.
        var copy = await page.RunAndWaitForPopupAsync(() => page.EvaluateAsync("() => void window.open('/proofs', '_blank')"));
        await copy.Locator("#proofPicInput[data-listener]").WaitForAsync(new() { State = WaitForSelectorState.Attached });
        await Assertions.Expect(copy.Locator(".proof-page-card")).ToHaveCountAsync(0);
        await copy.CloseAsync();
        await ContinueToProofsAsync(page);
        await Assertions.Expect(page.Locator(".biomarker-checkbox:checked")).ToHaveCountAsync(2);
        Assert.Equal(sources, await page.EvaluateAsync<string[]>("() => proofPics"));

        // A second, immediate history return must not depend on a delayed save.
        await page.GoBackAsync();
        await Assertions.Expect(page.Locator(".bioage-partial-review")).ToBeInViewportAsync();
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "2026-09-02");
        await page.ReloadAsync();
        await WaitForEntryAsync(page);
        await Assertions.Expect(page.Locator("#blood-draw-date")).ToHaveValueAsync("2026-09-02");
        await page.Locator("#calculateBioageButton").ClickAsync();
        await ContinueToProofsAsync(page);
        await Assertions.Expect(page.Locator(".proof-tracker-value").First).ToHaveTextAsync("Sep 2, 2026");
        await Assertions.Expect(page.Locator(".biomarker-checkbox:checked")).ToHaveCountAsync(0);
        Assert.Equal(sources, await page.EvaluateAsync<string[]>("() => proofPics"));
    }

    [Theory]
    [InlineData(740, 360, 100)]
    [InlineData(320, 640, 150)]
    public async Task Play_DropsLegacyProofOffersAndKeepsBothActionsUsable(int width, int height, int fontPercent)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = width, Height = height } });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/health");
        await page.EvaluateAsync("""
            () => {
                localStorage.proofCleanupAfter = String(Date.now() + 3600000);
                for (const prefix of ['proofResume:', 'proofClosing:'])
                    localStorage.setItem(prefix + Date.now() + ':' + crypto.randomUUID(), 'fixture');
                localStorage.setItem('unrelated', 'keep');
            }
            """);
        await page.GotoAsync("/play");
        await page.AddStyleTagAsync(new() { Content = $"html {{ font-size: {fontPercent}% !important; }}" });
        await Assertions.Expect(page.Locator("#newGameBtn")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#continueGameBtn")).ToBeVisibleAsync();
        await AssertNoSharedProofAsync(page);
        Assert.True(await page.EvaluateAsync<bool>("() => localStorage.unrelated === 'keep' && Number(localStorage.proofCleanupAfter) > Date.now()"));
        await page.Locator("#newGameBtn").FocusAsync();
        await page.EvaluateAsync("async () => { await document.fonts.ready; window.LwcFlowActionDock?.refreshNow?.(); }");
        Assert.True(await page.EvaluateAsync<bool>("""
            () => [...document.querySelectorAll('.play-menu-actions button')].every(button => {
                const rect = button.getBoundingClientRect();
                return rect.height >= 44 && rect.top >= 0 && rect.bottom <= innerHeight
                    && rect.left >= 0 && rect.right <= innerWidth
                    && button.scrollWidth <= button.clientWidth && button.scrollHeight <= button.clientHeight;
            })
            """));
    }

    [Fact]
    public async Task ProofReturn_RepeatedRefreshesKeepTheEditedDateAndClearOldChecks()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await context.NewPageAsync();
        await SelectAthleteAsync(page);
        await OpenCalculatorAsync(page, "pheno");
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "2026-09-01");
        await FillMarkerAsync(page, "wbc", "6.1");
        await page.Locator("#calculateBioageButton").ClickAsync();
        await ContinueToProofsAsync(page);
        await ProofReviewWorkspaceBrowserTests.UploadAsync(page, ProofReviewWorkspaceBrowserTests.CreatePages(2));
        await page.Locator(".biomarker-checkbox").First.CheckAsync();
        var pages = await page.EvaluateAsync<string[]>("() => proofPics");
        await page.GoBackAsync();
        await Assertions.Expect(page.Locator(".bioage-partial-review")).ToBeInViewportAsync();
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "2026-09-02");
        await page.Locator("#blood-draw-date").BlurAsync();
        await page.WaitForFunctionAsync("""
            () => !sessionStorage.biomarkerData && Object.entries(sessionStorage)
                .some(([key, value]) => key.startsWith('bioageDraft:pheno:update:') && value.includes('2026-09-02'))
            """);
        for (var visit = 0; visit < 2; visit++)
        {
            await page.ReloadAsync();
            await WaitForEntryAsync(page);
            await Assertions.Expect(page.Locator("#blood-draw-date")).ToHaveValueAsync("2026-09-02");
        }
        await page.Locator("#calculateBioageButton").ClickAsync();
        await ContinueToProofsAsync(page);
        await Assertions.Expect(page.Locator(".proof-page-card")).ToHaveCountAsync(2);
        await Assertions.Expect(page.Locator(".biomarker-checkbox:checked")).ToHaveCountAsync(0);
        Assert.Equal(pages, await page.EvaluateAsync<string[]>("() => proofPics"));
    }

    [Fact]
    public async Task ProofReturn_OnlyTheOriginalTabCanRecoverAfterNavigatingAway()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await context.NewPageAsync();
        await SelectAthleteAsync(page);
        await OpenCalculatorAsync(page, "pheno");
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "2026-09-01");
        await FillMarkerAsync(page, "wbc", "6.1");
        await page.Locator("#calculateBioageButton").ClickAsync();
        await ContinueToProofsAsync(page);
        await ProofReviewWorkspaceBrowserTests.UploadAsync(page, ProofReviewWorkspaceBrowserTests.CreatePages(2));
        await page.Locator(".biomarker-checkbox").First.CheckAsync();
        var pages = await page.EvaluateAsync<string[]>("() => proofPics");
        var result = await page.EvaluateAsync<string>("() => sessionStorage.biomarkerData");
        var fresh = await context.NewPageAsync();
        await fresh.GotoAsync("/play");
        await Assertions.Expect(fresh.Locator("#newGameBtn")).ToBeVisibleAsync();
        await AssertNoSharedProofAsync(fresh);

        await page.GotoAsync("/dashboard");
        await page.WaitForFunctionAsync("() => !!window.proofRecovery");
        await AssertNoSharedProofAsync(fresh);
        Assert.True(await fresh.EvaluateAsync<bool>("""
            () => !sessionStorage.selectedAthlete && !sessionStorage.biomarkerData &&
                !/Draft Test Athlete|draft@example|data:image|biomarkerData|secret|resumeKey/.test(JSON.stringify(localStorage))
            """));

        await page.GoBackAsync();
        await Assertions.Expect(page.Locator(".proof-page-card")).ToHaveCountAsync(2);
        await Assertions.Expect(page.Locator(".biomarker-checkbox:checked")).ToHaveCountAsync(1);
        Assert.Equal(pages, await page.EvaluateAsync<string[]>("() => proofPics"));
        Assert.Equal(result, await page.EvaluateAsync<string>("() => sessionStorage.biomarkerData"));
        Assert.Equal(1, await fresh.EvaluateAsync<int>(ProofRecordCount));
    }

    private static async Task AssertNoSharedProofAsync(IPage page)
    {
        await Assertions.Expect(page.Locator(".proof-resume")).ToHaveCountAsync(0);
        Assert.True(await page.EvaluateAsync<bool>("""
            () => !window.resumeProofUpload && !window.proofRecovery.claimResume &&
                !Object.keys(localStorage).some(key => key.startsWith('proofResume:') || key.startsWith('proofClosing:'))
            """));
    }

    [Fact]
    public async Task LeavingResult_BackRestoresPagesAfterTemporaryStorageFailure()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await context.NewPageAsync();
        await SelectAthleteAsync(page);
        await OpenCalculatorAsync(page, "pheno");
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "2026-09-01");
        await FillMarkerAsync(page, "wbc", "6.1");
        await page.Locator("#calculateBioageButton").ClickAsync();
        await ContinueToProofsAsync(page);
        await ProofReviewWorkspaceBrowserTests.UploadAsync(page, ProofReviewWorkspaceBrowserTests.CreatePages(1));
        await page.AddInitScriptAsync("""
            if (location.pathname === '/pheno-age' && sessionStorage.proofReturn) {
                const open = indexedDB.open.bind(indexedDB);
                indexedDB.open = (...args) => {
                    if (args[0] === 'lwc-proof-keep') throw new Error('Storage is temporarily unavailable');
                    return open(...args);
                };
            }
            """);
        await page.GoBackAsync();
        await Assertions.Expect(page.Locator(".bioage-partial-review")).ToBeInViewportAsync();
        await page.GotoAsync("/dashboard");
        await page.WaitForFunctionAsync("() => !!window.proofRecovery");
        Assert.True(await page.EvaluateAsync<bool>("() => !sessionStorage.proofReload && !sessionStorage.proofReloadPath"));
        Assert.Equal(1, await page.EvaluateAsync<int>(ProofRecordCount));
        await page.GoBackAsync();
        await Assertions.Expect(page.Locator(".bioage-partial-review")).ToBeInViewportAsync();
        await ContinueToProofsAsync(page);
        await Assertions.Expect(page.Locator(".proof-page-card")).ToHaveCountAsync(1);
        await page.Locator(".proof-page-remove").ClickAsync();
        await page.WaitForFunctionAsync("async () => (await (" + ProofRecordCount + ")()) === 0");
    }

    [Fact]
    public async Task ClosingProofs_NoHandoffEvenIfPageHideIsSkipped()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await context.NewPageAsync();
        await SelectAthleteAsync(page);
        // WebKit can close after beforeunload without delivering pagehide.
        await page.AddInitScriptAsync("window.addEventListener('pagehide', e => e.stopImmediatePropagation(), true)");
        await page.GotoAsync("/proofs");
        await page.Locator("#proofPicInput[data-listener]").WaitForAsync(new() { State = WaitForSelectorState.Attached });
        await ProofReviewWorkspaceBrowserTests.UploadAsync(page, ProofReviewWorkspaceBrowserTests.CreatePages(2));
        var observer = await context.NewPageAsync();
        await observer.GotoAsync("/play");
        await Assertions.Expect(observer.Locator("#newGameBtn")).ToBeVisibleAsync();
        await page.EvaluateAsync("() => window.dispatchEvent(new Event('beforeunload', { cancelable: true }))");
        await AssertNoSharedProofAsync(observer);
        // An older tab can still publish its outgoing draft during deployment.
        await page.EvaluateAsync("() => localStorage.setItem('proofClosing:' + Date.now() + ':' + crypto.randomUUID(), 'fixture')");
        await observer.WaitForFunctionAsync("() => !Object.keys(localStorage).some(key => key.startsWith('proofClosing:'))");

        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        page.Close += (_, _) => closed.TrySetResult();
        await page.CloseAsync(new() { RunBeforeUnload = true });
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await AssertNoSharedProofAsync(observer);
    }

    [Fact]
    public async Task ClosingRefreshedProofs_KeepsOnePrivateRecordUntilExpiry()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var observer = await context.NewPageAsync();
        await observer.GotoAsync("/health");
        var page = await context.NewPageAsync();
        await SelectAthleteAsync(page);
        await page.GotoAsync("/proofs");
        await page.Locator("#proofPicInput[data-listener]").WaitForAsync(new() { State = WaitForSelectorState.Attached });
        await ProofReviewWorkspaceBrowserTests.UploadAsync(page, ProofReviewWorkspaceBrowserTests.CreatePages(2));
        page.Dialog += async (_, dialog) => await dialog.AcceptAsync();
        await page.ReloadAsync();
        await Assertions.Expect(page.Locator(".proof-page-card")).ToHaveCountAsync(2);
        Assert.Equal(1, await observer.EvaluateAsync<int>(ProofRecordCount));
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        page.Close += (_, _) => closed.TrySetResult();
        await page.CloseAsync(new() { RunBeforeUnload = true });
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, await observer.EvaluateAsync<int>(ProofRecordCount));

        // No new visit may reopen this draft, even if the same athlete is selected.
        await observer.GotoAsync("/play");
        await Assertions.Expect(observer.Locator("#newGameBtn")).ToBeVisibleAsync();
        await AssertNoSharedProofAsync(observer);
        Assert.True(await observer.EvaluateAsync<bool>("""
            () => new Promise((resolve, reject) => {
                const open = indexedDB.open('lwc-proof-keep');
                open.onsuccess = () => {
                    const read = open.result.transaction('pages').objectStore('pages').getAll();
                    read.onsuccess = () => resolve(read.result.length === 1 && !('unlock' in read.result[0]));
                    read.onerror = () => reject(read.error);
                    open.result.close();
                };
                open.onerror = () => reject(open.error);
            })
            """));
        await SelectAthleteAsync(observer);
        await observer.GotoAsync("/proofs");
        await observer.Locator("#proofPicInput[data-listener]").WaitForAsync(new() { State = WaitForSelectorState.Attached });
        await Assertions.Expect(observer.Locator(".proof-page-card")).ToHaveCountAsync(0);

        // Cleanup must not require reopening proofs or starting another upload.
        await observer.AddInitScriptAsync("{ const now = Date.now(); Date.now = () => now + 3600001; }");
        await observer.GotoAsync("/play");
        await observer.WaitForFunctionAsync("async () => (await (" + ProofRecordCount + ")()) === 0");
        await AssertNoSharedProofAsync(observer);
    }

    private const string ProofRecordCount = """
        () => new Promise((resolve, reject) => {
            const open = indexedDB.open('lwc-proof-keep');
            open.onsuccess = () => {
                const count = open.result.transaction('pages').objectStore('pages').count();
                count.onsuccess = () => resolve(count.result);
                count.onerror = () => reject(count.error);
                open.result.close();
            };
            open.onerror = () => reject(open.error);
        })
        """;

    [Fact]
    public async Task KeptProofPages_AreConsumedOnlyByTheirTabAndScope()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var first = await context.NewPageAsync();
        var second = await context.NewPageAsync();
        foreach (var tab in new[] { first, second })
        {
            await SelectAthleteAsync(tab);
            await tab.GotoAsync("/proofs");
            await tab.WaitForFunctionAsync("() => typeof window.keepProofPages === 'function'");
        }
        const string put = "image => window.keepProofPages('result:one', [image])";
        const string take = "() => window.takeKeptProofPages('result:one')";
        Assert.True(await first.EvaluateAsync<bool>(put, "data:image/png;base64,AAAA"));
        Assert.True(await second.EvaluateAsync<bool>(put, "data:image/png;base64,BBBB"));
        Assert.Empty(await first.EvaluateAsync<string[]>("() => window.takeKeptProofPages('result:other')"));
        Assert.Equal("data:image/png;base64,AAAA", Assert.Single(await first.EvaluateAsync<string[]>(take)));
        Assert.Empty(await first.EvaluateAsync<string[]>(take));
        Assert.Equal("data:image/png;base64,BBBB", Assert.Single(await second.EvaluateAsync<string[]>(take)));
    }

    private static async Task SelectAthleteAsync(IPage page)
    {
        // Only establish the storage origin here. An anonymous dashboard redirects
        // to athlete selection while loading, racing the fixture's athlete seed.
        if (page.Url == "about:blank") await page.GotoAsync("/health");
        await page.EvaluateAsync("athlete => sessionStorage.setItem('selectedAthlete', athlete)", Athlete);
    }

    private static async Task OpenCalculatorAsync(IPage page, string clock)
    {
        await page.GotoAsync($"/{clock}-age?update=1");
        await WaitForEntryAsync(page);
        await Assertions.Expect(page.Locator("#lwc-step-2")).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("lwc-step--visible"));
    }

    private static Task WaitForEntryAsync(IPage page) => page.WaitForFunctionAsync("() => !document.documentElement.hasAttribute('data-initial-view') && document.querySelector('.bioageform')?.classList.contains('bioage-biomarker-entry-ready')");

    private static async Task ContinueToProofsAsync(IPage page)
    {
        // Next must already be reachable from the result on both phone and desktop.
        await page.Locator("#continueButton").ClickAsync(new() { Scroll = ScrollMode.None });
        await page.WaitForDocumentLoadedAsync("/proofs");
    }

    private static async Task RunCachedReturnAsync(IPage page, Func<Task> returnToCachedPage)
    {
        var reloadReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        EventHandler<IPage> onReloadReady = (_, _) => reloadReady.TrySetResult();
        page.DOMContentLoaded += onReloadReady;
        try
        {
            await returnToCachedPage();
            await reloadReady.Task.WaitAsync(TimeSpan.FromSeconds(20));
            await WaitForEntryAsync(page);
        }
        finally { page.DOMContentLoaded -= onReloadReady; }
    }

    private static async Task FillMarkerAsync(IPage page, string id, string value, string? unit = null)
    {
        // Restored documents can be parsed before their intended view is ready.
        await Assertions.Expect(page.Locator("#lwcStepsShell")).ToBeVisibleAsync();
        var input = page.Locator($"#{id}");
        // Cards stay expanded and their headers are deliberately not buttons.
        // Wait for restoration instead of attempting to toggle them.
        await Assertions.Expect(input).ToBeVisibleAsync();
        if (unit is not null) await page.Locator($"#{id}Unit").SelectOptionAsync(unit);
        await input.FillAsync(value);
        if (value.Length > 0)
        {
            await page.EvaluateAsync("() => document.fonts.ready");
            Assert.True(await input.EvaluateAsync<bool>(
                """
                input => {
                    const style = getComputedStyle(input);
                    const ctx = document.createElement('canvas').getContext('2d');
                    ctx.font = `${style.fontWeight} ${style.fontSize} ${style.fontFamily}`;
                    const available = input.offsetWidth - parseFloat(style.borderLeftWidth) - parseFloat(style.borderRightWidth)
                        - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight);
                    return ctx.measureText(input.value).width <= available + 1;
                }
                """), $"{id}: the edited value is clipped beside its comparison chip.");
        }
    }

    private static async Task AssertRawDraftValuesAsync(IPage page)
    {
        await Assertions.Expect(page.Locator("#blood-draw-date")).ToHaveValueAsync("2026-09-01");
        await Assertions.Expect(page.Locator("#wbc")).ToHaveValueAsync("5.2");
        await Assertions.Expect(page.Locator("#glucose")).ToHaveValueAsync("90.08");
        await Assertions.Expect(page.Locator("#glucoseUnit")).ToHaveValueAsync("18.016");
    }

    private static async Task AssertRawDraftAsync(IPage page)
    {
        await AssertRawDraftValuesAsync(page);
        await Assertions.Expect(page.Locator("#glucose").Locator("xpath=ancestor::*[contains(concat(' ',normalize-space(@class),' '),' biomarker-card ')]"))
            .ToHaveClassAsync(new System.Text.RegularExpressions.Regex(@"\bactive\b"));
    }
}
