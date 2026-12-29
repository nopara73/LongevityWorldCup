using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.Playwright;
using System.Text.Json;
using Xunit;
using static LongevityWorldCup.Tests.BioageBrowserActions;
using static LongevityWorldCup.Tests.FlowActionDockBrowserTests;

namespace LongevityWorldCup.Tests;

// The discussion-photo paste tests use the real clipboard in WorkloadA too.
// Keep clipboard writers serialized while other browser collections run.
[Collection(BrowserTestCollections.WorkloadA)]
public sealed class BioageDecimalInputBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData("pheno", 390, "en-US")]
    [InlineData("bortz", 1280, "de-DE")]
    public async Task Commas_SurviveEditingReloadAndHandoff_WithTheSameScoreAndNumbersAsDots(string clock, int width, string locale)
    {
        JsonElement? expected = null;
        double? expectedScore = null;
        foreach (var commas in new[] { false, true })
        {
            await using var context = await NewContextAsync(width, locale);
            var page = await NewClipboardPageAsync(context);
            await page.GotoAsync($"/{clock}-age");
            await FillBioageStepOneAsync(page, "2026-09-01");
            if (clock == "pheno") await FillPhenoBiomarkersAsync(page);
            else await FillBortzBiomarkersAsync(page);
            await page.Locator("#crpUnit").SelectOptionAsync(clock == "pheno" ? "1" : "0.1");
            await page.Locator("#crp").FillAsync("0.015");
            await page.Locator("#glucoseUnit").SelectOptionAsync("18.016");
            await page.Locator("#glucose").FillAsync("90.08");
            if (commas)
            {
                var fields = await page.Locator(".biomarker-card input[type=text]")
                    .EvaluateAllAsync<Dictionary<string, string>>("inputs => Object.fromEntries(inputs.map(i => [i.id, i.value]))");
                foreach (var field in fields)
                    await page.Locator($"#{field.Key}").FillAsync(field.Value.Contains('.') ? field.Value.Replace('.', ',') : field.Value + ",0");
                // Real paste reproduces Chromium's native number-input sanitization.
                await PasteAsync(page, "#crp", "0,015");
                await Assertions.Expect(page.Locator("#crp")).ToHaveValueAsync("0,015");
                await page.Locator("#wbc").FillAsync("");
                await page.Locator("#wbc").PressSequentiallyAsync("6,54");
                await page.ReloadAsync();
                await WaitForEntryAsync(page);
                await Assertions.Expect(page.Locator("#crp")).ToHaveValueAsync("0,015");
                await Assertions.Expect(page.Locator("#wbc")).ToHaveValueAsync("6,54");
                await Assertions.Expect(page.Locator("#glucose")).ToHaveValueAsync("90,08");
            }
            await page.Locator("#crp").PressAsync("Tab");
            await Assertions.Expect(page.Locator("#continueButton")).ToBeEnabledAsync();
            await page.WaitForSelectorAsync($"#{clock}AgeResult.show");
            var score = await page.EvaluateAsync<double>(clock == "pheno" ? "lastCalculatedPhenoAge" : "lastCalculatedBortzAge");
            await page.Locator("#continueButton").ClickAsync();
            await page.WaitForDocumentLoadedAsync("/apply");
            await page.WaitForFunctionAsync("() => typeof collectApplicantData === 'function'");
            var panel = await page.EvaluateAsync<JsonElement>("() => collectApplicantData().biomarkers[0]");
            Assert.Equal(0.15, panel.GetProperty("CrpMgL").GetDouble(), 8);
            Assert.Equal(5, panel.GetProperty("GluMmolL").GetDouble(), 8);
            Assert.Equal("2026-09-01", panel.GetProperty("Date").GetString());
            if (expected is not null)
            {
                Assert.Equal(expectedScore!.Value, score, 8);
                foreach (var property in expected.Value.EnumerateObject())
                    Assert.Equal(property.Value.GetRawText(), panel.GetProperty(property.Name).GetRawText());
            }
            expected = panel;
            expectedScore = score;
        }
    }

    [Theory]
    [InlineData("pheno", 1440, false)]
    [InlineData("bortz", 390, false)]
    [InlineData("bortz", 1440, true)]
    public async Task CalculatorPreview_MatchesServerScoreFromTheApplicationPanel(string clock, int width, bool absoluteCounts)
    {
        await using var context = await NewContextAsync(width, "en-GB", hasTouch: width < 600);
        var page = await context.NewPageAsync();
        await page.GotoAsync($"/{clock}-age");
        await WaitForEntryAsync(page);
        await FillBioageStepOneAsync(page, "2026-09-01");

        if (clock == "pheno")
        {
            await FillPhenoBiomarkersAsync(page);
        }
        else
        {
            await FillBortzBiomarkersAsync(page);
            await page.Locator("#cystatin_c").FillAsync("0.904");
            if (absoluteCounts)
            {
                await page.Locator("#neutrophil_percentageUnit").SelectOptionAsync(new SelectOptionValue { Label = "10⁹/L" });
                await page.Locator("#neutrophil_percentage").FillAsync("4.198");
                await page.Locator("#monocyte_percentageUnit").SelectOptionAsync(new SelectOptionValue { Label = "10⁹/L" });
                await page.Locator("#monocyte_percentage").FillAsync("0.471");
            }
        }

        await page.Locator("#glucoseUnit").SelectOptionAsync("18.016");
        await page.Locator("#glucose").FillAsync("97");
        await page.Locator("#glucose").PressAsync("Tab");
        await RevealBioageResultAsync(page);
        var phenoAge = await page.EvaluateAsync<double>("lastCalculatedPhenoAge");
        var bortzAge = clock == "bortz" ? await page.EvaluateAsync<double>("lastCalculatedBortzAge") : (double?)null;

        await page.Locator("#continueButton").ClickAsync();
        await page.WaitForDocumentLoadedAsync("/apply");
        await page.WaitForFunctionAsync("() => typeof collectApplicantData === 'function'");
        var payload = await page.EvaluateAsync<JsonElement>("() => collectApplicantData()");
        var dateOfBirth = payload.GetProperty("dateOfBirth").Deserialize<DateOfBirthData>();
        var panel = payload.GetProperty("biomarkers").Deserialize<BiomarkerData[]>();
        var recalculated = SubmittedAgeDifferenceCalculator.Calculate(dateOfBirth, panel, includePheno: true, includeBortz: bortzAge.HasValue);
        var chronologicalAge = (new DateOnly(2026, 9, 1).DayNumber - new DateOnly(1980, 5, 20).DayNumber) / 365.2425;

        Assert.NotNull(recalculated.PhenoDifference);
        Assert.Equal(phenoAge - chronologicalAge, recalculated.PhenoDifference.Value, 8);
        if (bortzAge.HasValue)
        {
            Assert.NotNull(recalculated.BortzDifference);
            Assert.Equal(bortzAge.Value - chronologicalAge, recalculated.BortzDifference.Value, 8);
        }
        Assert.Equal(97 / 18.016, Assert.Single(panel!).GluMmolL!.Value, 12);
    }

    [Theory]
    [InlineData("pheno", 390)]
    [InlineData("bortz", 1280)]
    public async Task ReportedLimits_UseTheSameScoreAcrossUnits_AndKeepOnlyTheCurrentReport(string clock, int width)
    {
        await using var context = await NewContextAsync(width, "en-US");
        var page = await NewClipboardPageAsync(context);
        await page.GotoAsync($"/{clock}-age?fake=1");
        await WaitForEntryAsync(page);
        await page.Locator("#lwcToStep2Btn").ClickAsync();
        var field = page.Locator("#crp");
        var unit = page.Locator("#crpUnit");
        var note = page.Locator("#crp-score-note");
        await unit.SelectOptionAsync(new SelectOptionValue { Label = "mg/L" });
        double? firstScore = null;
        foreach (var (raw, expectedUnit, expectedNote) in new[] {
            ("1", "mg/L", ""), ("<1", "mg/L", "lab limit"), ("<0,1 mg/dL", "mg/dL", "lab limit"),
            ("negative", "mg/dL", "LWC default"), ("0.1", "mg/dL", "") })
        {
            await PasteAsync(page, "#crp", raw);
            await field.PressAsync("Tab");
            await Assertions.Expect(unit.Locator("option:checked")).ToHaveTextAsync(expectedUnit);
            if (expectedNote.Length > 0) await Assertions.Expect(note).ToContainTextAsync(expectedNote);
            else await Assertions.Expect(note).ToBeHiddenAsync();
            await Assertions.Expect(page.Locator("#continueButton")).ToBeEnabledAsync();
            var score = await page.EvaluateAsync<double>(clock == "pheno" ? "lastCalculatedPhenoAge" : "lastCalculatedBortzAge");
            firstScore ??= score;
            Assert.Equal(firstScore.Value, score, 8);
        }
        await page.Locator("#continueButton").ClickAsync();
        await page.WaitForDocumentLoadedAsync("/apply");
        await page.WaitForFunctionAsync("() => typeof collectApplicantData === 'function'");
        var application = await page.EvaluateAsync<JsonElement>("() => JSON.parse(JSON.stringify(collectApplicantData()))");
        Assert.Equal(1, application.GetProperty("biomarkers")[0].GetProperty("CrpMgL").GetDouble());
        Assert.False(application.TryGetProperty("crpReports", out _));
    }

    [Theory]
    [InlineData("pheno", 390, "dark")]
    [InlineData("bortz", 1280, "light")]
    public async Task UnclearPastes_StayIntactAndExplainTheProblem_WithoutBreakingNormalEditing(string clock, int width, string theme)
    {
        await using var context = await NewContextAsync(width, "en-US");
        var page = await NewClipboardPageAsync(context);
        await page.EmulateMediaAsync(new() { ColorScheme = theme == "dark" ? ColorScheme.Dark : ColorScheme.Light });
        await page.GotoAsync($"/{clock}-age?fake=1");
        await WaitForEntryAsync(page);
        await page.Locator("#lwcToStep2Btn").ClickAsync();
        var input = page.Locator("#crp");
        var error = page.Locator("#crp-entry-error");
        foreach (var raw in new[] { "1,234", ">0,15", "<0", "1,2,3", "12 mg" })
        {
            await PasteAsync(page, "#crp", raw);
            await Assertions.Expect(input).ToHaveValueAsync(raw);
            await Assertions.Expect(error).ToBeHiddenAsync();
            await input.PressAsync("Tab");
            await Assertions.Expect(error).ToBeVisibleAsync();
            await Assertions.Expect(page.Locator("#calculateBioageButton")).ToBeDisabledAsync();
            if (raw == "1,234")
            {
                await Assertions.Expect(error).ToHaveTextAsync("Use 1.234 for a decimal, or 1234 for a whole number.");
                await page.WaitForFunctionAsync("""
                    () => { const error=document.getElementById('crp-entry-error');
                        const dock=parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--flow-action-dock-height')) || 0;
                        return error.getBoundingClientRect().bottom <= innerHeight-dock-8; }
                    """);
                await CaptureAsync(page, $"{clock}-{width}-{theme}-ambiguous");
            }
        }
        await page.Locator("#crpUnit").SelectOptionAsync(new SelectOptionValue { Label = "mg/dL" });
        await PasteAsync(page, "#crp", "12 mg/L");
        await Assertions.Expect(input).ToHaveValueAsync("12");
        await Assertions.Expect(page.Locator("#crpUnit option:checked")).ToHaveTextAsync("mg/L");
        await PasteAsync(page, "#crp", "0,15");
        await Assertions.Expect(error).ToBeHiddenAsync();
        // Text edits must preserve the caret and native undo, not rewrite the field on input.
        await input.EvaluateAsync("i => i.setSelectionRange(2, 4)");
        await page.Keyboard.InsertTextAsync("25");
        await Assertions.Expect(input).ToHaveValueAsync("0,25");
        await input.PressAsync("Control+z");
        await Assertions.Expect(input).ToHaveValueAsync("0,15");
        await Assertions.Expect(page.Locator("#calculateBioageButton")).ToBeEnabledAsync();
        await CaptureAsync(page, $"{clock}-{width}-{theme}-valid");
    }

    [Fact]
    public async Task LabReadings_KeepTheExactUnitThroughUndoAndKeyboardNext_AndRefuseAmbiguousText()
    {
        await using var context = await NewContextAsync(390, "en-US", hasTouch: true);
        var page = await NewClipboardPageAsync(context);
        await page.GotoAsync("/bortz-age?fake=1");
        await WaitForEntryAsync(page);
        await page.Locator("#lwcToStep2Btn").ClickAsync();

        var glucose = page.Locator("#glucose");
        var unit = page.Locator("#glucoseUnit option:checked");
        await page.Locator("#glucoseUnit").SelectOptionAsync(new SelectOptionValue { Label = "mg/dL" });
        await glucose.FillAsync("92");
        await PasteAsync(page, "#glucose", "5.1 mmol/L");
        await Assertions.Expect(glucose).ToHaveValueAsync("5.1");
        await Assertions.Expect(unit).ToHaveTextAsync("mmol/L");
        await glucose.PressAsync("Control+z");
        await Assertions.Expect(glucose).ToHaveValueAsync("5.1 mmol/L");
        await glucose.PressAsync("Control+z");
        await Assertions.Expect(glucose).ToHaveValueAsync("92");
        await Assertions.Expect(unit).ToHaveTextAsync("mg/dL");
        await glucose.PressAsync("Control+y");
        await glucose.PressAsync("Control+y");
        await Assertions.Expect(glucose).ToHaveValueAsync("5.1");
        await Assertions.Expect(unit).ToHaveTextAsync("mmol/L");

        var mcv = page.Locator("#mcv");
        await mcv.FillAsync("");
        await mcv.PressSequentiallyAsync("92 fL");
        await Assertions.Expect(mcv).ToHaveValueAsync("92 fL");
        await mcv.PressAsync("Enter");
        await Assertions.Expect(mcv).ToHaveValueAsync("92");
        await Assertions.Expect(mcv).Not.ToBeFocusedAsync();

        await PasteAsync(page, "#wbc", "(H) 6.5 ×10^3/uL");
        await Assertions.Expect(page.Locator("#wbc")).ToHaveValueAsync("6.5");
        await Assertions.Expect(page.Locator("#wbcUnit option:checked")).ToHaveTextAsync("10³/µL");
        await PasteAsync(page, "#wbc", "5.1 109/L");
        await Assertions.Expect(page.Locator("#wbc")).ToHaveValueAsync("5.1 109/L");
        await Assertions.Expect(page.Locator("#wbcUnit option:checked")).ToHaveTextAsync("10³/µL");

        await page.Locator("#ureaUnit").SelectOptionAsync(new SelectOptionValue { Label = "BUN (mg/dL)" });
        await PasteAsync(page, "#urea", "30 mg/dL");
        await page.Locator("#urea").PressAsync("Tab");
        await Assertions.Expect(page.Locator("#urea")).ToHaveValueAsync("30 mg/dL");
        await Assertions.Expect(page.Locator("#ureaUnit option:checked")).ToHaveTextAsync("BUN (mg/dL)");
        await Assertions.Expect(page.Locator("#urea-entry-error")).ToBeVisibleAsync();
    }

    [Theory]
    [InlineData(390, "vitamin_d", true)]
    [InlineData(1280, "vitamin_d", true)]
    [InlineData(390, "albumin", false)]
    public async Task ResultUpdate_KeepsAllMeasurementsAndScoresOnlyCompleteClocks(int width, string missing, bool phenoComplete)
    {
        await using var context = await NewContextAsync(width, "en-US");
        var requestBody = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/application/application", async route =>
        {
            requestBody.TrySetResult(route.Request.PostData!);
            await route.FulfillAsync(new() { ContentType = "application/json", Body = """{"success":true,"paymentRequired":false}""" });
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/health");
        await page.EvaluateAsync("""
            () => {
                sessionStorage.setItem('selectedAthlete', JSON.stringify({ Name: 'Test Athlete', AccountEmail: 'test@example.test',
                    DateOfBirth: { Year: 1980, Month: 5, Day: 20 }, Biomarkers: [{ Date: '2026-06-01', VitaminDNmolL: 55, AlbGL: 44 }] }));
                sessionStorage.setItem('pendingPaymentOffer', JSON.stringify({ source: 'go-pro-upgrade', offerType: 'pro', currency: 'USD', amountUsd: 80 }));
            }
            """);
        await page.GotoAsync("/bortz-age?update=1&upgrade=1");
        await WaitForEntryAsync(page);
        await FillBloodDrawDateAsync(page, "2026-09-01");
        await FillBortzBiomarkersAsync(page);
        await RevealBioageResultAsync(page);
        await Assertions.Expect(page.Locator("#validAgeInput")).ToBeVisibleAsync();
        await EditBiomarkerAsync(page, page.Locator($"#{missing}"), "");
        await Assertions.Expect(page.Locator("#continueButton")).ToBeHiddenAsync();
        await RevealBioageResultAsync(page);
        await Assertions.Expect(page.Locator(".bioage-partial-review")).ToContainTextAsync("21 measurements");
        await Assertions.Expect(page.Locator("#validAgeInput")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator(".bioage-clock-coverage.is-scored")).ToHaveCountAsync(phenoComplete ? 1 : 0);
        await CaptureAsync(page, $"review-{width}-{missing}");
        await ContinueToProofsAsync(page);
        await page.WaitForFunctionAsync("() => document.querySelector('#uploadProofButton')?.dataset.listener === 'true'");
        Assert.Null(await page.EvaluateAsync<string?>("() => sessionStorage.getItem('pendingPaymentOffer')"));
        Assert.Null(await page.EvaluateAsync<string?>("() => sessionStorage.getItem('chronoBortzDifference')"));
        await page.EvaluateAsync("""
            () => {
                const canvas = document.createElement('canvas');
                proofPics.push(canvas.toDataURL('image/png'));
                document.querySelectorAll('.biomarker-checkbox').forEach(box => box.checked = true);
                document.getElementById('submitButton').disabled = false;
            }
            """);
        await page.Locator("#submitButton").ClickAsync();
        using var payload = JsonDocument.Parse(await requestBody.Task.WaitAsync(TimeSpan.FromSeconds(15)));
        var body = payload.RootElement;
        var panel = body.GetProperty("biomarkers")[0];
        Assert.Equal(22, panel.EnumerateObject().Count());
        Assert.False(panel.TryGetProperty(phenoComplete ? "VitaminDNmolL" : "AlbGL", out _));
        Assert.Equal(1.52, panel.GetProperty("ApoA1GL").GetDouble());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("paymentOffer").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("chronoBortzDifference").ValueKind);
        Assert.Equal(phenoComplete ? JsonValueKind.String : JsonValueKind.Null, body.GetProperty("chronoPhenoDifference").ValueKind);
    }

    [Theory]
    [InlineData("pheno")]
    [InlineData("bortz")]
    public async Task ResultUpdate_ConvertsCommaValuesAndOmitsUnmeasuredValues_InTheSubmittedRequest(string clock)
    {
        await using var context = await NewContextAsync(390, "en-US", hasTouch: true);
        var requestBody = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/application/application", async route =>
        {
            requestBody.TrySetResult(route.Request.PostData!);
            await route.FulfillAsync(new() { Status = 200, ContentType = "application/json", Body = "{\"success\":true,\"paymentRequired\":false}" });
        });
        var page = await NewClipboardPageAsync(context);
        await page.GotoAsync("/health");
        await page.EvaluateAsync("""
            () => sessionStorage.setItem('selectedAthlete', JSON.stringify({Name:'Decimal Test Athlete',AccountEmail:'decimal@example.test',
                DateOfBirth:{Year:1980,Month:5,Day:20},Biomarkers:[{Date:'2026-06-01',AlbGL:45,AlpUL:83,AltUL:22,ApoA1GL:1.52,
                CholesterolMmolL:5.6,CreatUmolL:72,CrpMgL:1.35,CystatinCMgL:0.9,GluMmolL:5.1,GgtUL:29,Hba1cMmolMol:35.5,
                LymPc:28.6,MchPg:31.8,McvFL:92,MonocytePc:7.2,NeutrophilPc:64.2,Rbc10e12L:4.5,RdwPc:13.4,
                ShbgNmolL:45.6,UreaMmolL:5.4,VitaminDNmolL:50,Wbc1000cellsuL:6.54}]}))
            """);
        await page.GotoAsync($"/{clock}-age?update=1");
        await WaitForEntryAsync(page);
        await FillBloodDrawDateAsync(page, "2026-09-01");
        await page.Locator("#crpUnit").SelectOptionAsync(clock == "pheno" ? "1" : "0.1");
        await PasteAsync(page, "#crp", "<0,015");
        await page.Locator("#glucoseUnit").SelectOptionAsync("18.016");
        await page.Locator("#glucose").FillAsync("90,08");
        // A valid partial update must not conceal another field's invalid value.
        await page.Locator("#albumin").FillAsync("<45");
        await Assertions.Expect(page.Locator("#calculateBioageButton")).ToBeDisabledAsync();
        await page.Locator("#albumin").FillAsync("");
        await page.ReloadAsync();
        await WaitForEntryAsync(page);
        await Assertions.Expect(page.Locator("#crp")).ToHaveValueAsync("<0,015");
        await Assertions.Expect(page.Locator("#albumin")).ToHaveValueAsync("");
        await page.Locator("#calculateBioageButton").ClickAsync();
        await Assertions.Expect(page.Locator($"#{clock}AgeResult.show")).ToBeVisibleAsync();
        // The mobile result dock puts Next under the user's finger without a preparatory scroll.
        await page.Locator("#continueButton").TapAsync(new() { Scroll = ScrollMode.None });
        await page.WaitForDocumentLoadedAsync("/proofs");
        await page.WaitForFunctionAsync("() => !document.documentElement.hasAttribute('data-initial-view')");
        // Only the unrelated proof-upload fixture is seeded; submission uses the actual button and HTTP serializer.
        await page.EvaluateAsync("""
            () => { const canvas=document.createElement('canvas');canvas.width=canvas.height=16;
                proofPics.push(canvas.toDataURL('image/png')); document.querySelectorAll('.biomarker-checkbox').forEach(box=>box.checked=true);
                document.getElementById('submitButton').disabled=false; }
            """);
        await page.Locator("#submitButton").ClickAsync();
        using var payload = JsonDocument.Parse(await requestBody.Task.WaitAsync(TimeSpan.FromSeconds(20)));
        var panel = payload.RootElement.GetProperty("biomarkers")[0];
        Assert.Equal("<0,015 mg/dL", payload.RootElement.GetProperty("crpReports").GetProperty("2026-09-01").GetString());
        Assert.Equal(0.15, panel.GetProperty("CrpMgL").GetDouble(), 8);
        Assert.Equal(5, panel.GetProperty("GluMmolL").GetDouble(), 8);
        Assert.Equal(3, panel.EnumerateObject().Count());
        Assert.Equal(JsonValueKind.Null, payload.RootElement.GetProperty("chronoPhenoDifference").ValueKind);
        Assert.Equal(JsonValueKind.Null, payload.RootElement.GetProperty("chronoBortzDifference").ValueKind);
        Assert.Equal("2026-09-01", panel.GetProperty("Date").GetString());
    }

    private async Task<IBrowserContext> NewContextAsync(int width, string locale, bool hasTouch = false)
    {
        var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), Locale = locale, ReducedMotion = ReducedMotion.Reduce, HasTouch = hasTouch,
            ViewportSize = new() { Width = width, Height = 844 }, Permissions = ["clipboard-read", "clipboard-write"]
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        return context;
    }

    private static async Task<IPage> NewClipboardPageAsync(IBrowserContext context)
    {
        var page = await context.NewPageAsync();
        var cdp = await context.NewCDPSessionAsync(page);
        await cdp.SendAsync("Emulation.setFocusEmulationEnabled", new() { ["enabled"] = true });
        return page;
    }

    private static async Task PasteAsync(IPage page, string selector, string text)
    {
        await page.EvaluateAsync("text => navigator.clipboard.writeText(text)", text);
        await page.Locator(selector).FocusAsync();
        await page.Locator(selector).PressAsync("Control+a");
        await page.Locator(selector).PressAsync("Control+v");
    }

    private static Task WaitForEntryAsync(IPage page) => page.WaitForFunctionAsync(
        "() => !document.documentElement.hasAttribute('data-initial-view') && document.querySelector('.bioageform')?.classList.contains('bioage-biomarker-entry-ready')");

    private static async Task CaptureAsync(IPage page, string name)
    {
        if (Environment.GetEnvironmentVariable("LWC_CAPTURE_DECIMAL_INPUT") != "1") return;
        var directory = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.artifacts/decimal-input"));
        Directory.CreateDirectory(directory);
        await page.ScreenshotAsync(new() { Path = Path.Combine(directory, name + ".png") });
    }
}
