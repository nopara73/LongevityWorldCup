using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Tools;
using Microsoft.Playwright;
using Xunit;
using static Microsoft.Playwright.Assertions;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadA)]
public sealed class BiomarkerHistoryBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData(1280, false, 100)]
    [InlineData(390, true, 100)]
    [InlineData(320, true, 100)]
    [InlineData(320, true, 200)]
    public async Task UnifiedResults_PutBothClocksFirstAndPreserveRawDatedMeasurements(int width, bool dark, int textPercent)
    {
        await using var context = await NewContextAsync(width, dark);
        var athlete = await HistoryAthleteAsync("Benjamin Garden", 66, partial: true);
        await context.AddInitScriptAsync($"window.getSharedAthletes = async () => ([{athlete.ToJsonString()}]);");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/benjamin-garden", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Expect(Row(page, "bortz").GetByRole(AriaRole.Button)).ToBeEnabledAsync();
        var section = page.Locator("#athlete-biomarkers");
        await Expect(section.GetByRole(AriaRole.Heading)).ToHaveTextAsync("Results over time");
        Assert.Equal(0, await section.GetByRole(AriaRole.Tab).CountAsync());
        await Expect(section.Locator(".biomarker-overview-table > thead th")).ToHaveTextAsync(["Result", "History", "Latest"]);
        Assert.Equal(0, await section.Locator("select").CountAsync());
        var rows = section.Locator(".result-summary");
        await Expect(rows.Nth(0)).ToHaveAttributeAsync("data-measure", "bortz");
        await Expect(rows.Nth(1)).ToHaveAttributeAsync("data-measure", "pheno");
        var pheno = PhenoAgeHelper.CalculatePhenoAge(AlbuminCapTestData.PhenoValues(66));
        var bortz = BortzAgeHelper.CalculateBortzAgeFromRaw(AlbuminCapTestData.Age, AlbuminCapTestData.BortzValues(66));
        await Expect(Row(page, "pheno").Locator(".biomarker-overview-current")).ToHaveTextAsync(pheno.ToString("F1", CultureInfo.InvariantCulture));
        await Expect(Row(page, "bortz").Locator(".biomarker-overview-current")).ToHaveTextAsync(bortz.ToString("F1", CultureInfo.InvariantCulture));
        await Expect(Row(page, "bortz").Locator("time")).ToHaveAttributeAsync("datetime", "2026-01-01");
        if (textPercent != 100)
            await page.AddStyleTagAsync(new() { Content = $"html {{ font-size:{textPercent}% !important; }}" });
        if (textPercent == 100)
            Assert.True(await page.Locator("#biomarkerResultList").EvaluateAsync<bool>("el => el.scrollWidth <= el.clientWidth + 1"));
        foreach (var (name, unit, value, clickTarget) in new[]
        {
            ("Albumin", "g/L", "66", ".biomarker-overview-current"),
            ("Creatinine", "µmol/L", "88.4", ".biomarker-overview-result"),
            ("Glucose", "mmol/L", "5.05", ".biomarker-overview-current"),
            ("CRP", "mg/L", "0.8", ".biomarker-overview-history"),
            ("RBC", "10¹²/L", "4.7", ".biomarker-overview-history svg"),
            ("Vitamin D", "nmol/L", "85", ".biomarker-overview-arrow"),
            ("HbA1c", "mmol/mol", "34", "th")
        })
        {
            var row = Row(page, $"{name} ({unit})");
            var button = row.GetByRole(AriaRole.Button);
            await row.Locator(clickTarget).ClickAsync(clickTarget == "th" ? new() { Position = new() { X = 2, Y = 2 } } : null);
            await Expect(button).ToHaveAttributeAsync("aria-expanded", "true");
            await Expect(section.Locator(".result-detail-row:not([hidden])")).ToHaveCountAsync(1);
            var table = section.Locator(".result-detail-row:not([hidden]) .biomarker-history-table");
            await Expect(table.GetByRole(AriaRole.Columnheader).Last).ToHaveTextAsync($"{name} ({unit})");
            await Expect(table.Locator("tbody tr")).ToHaveCountAsync(2);
            await Expect(table.Locator("time").First).ToHaveAttributeAsync("datetime", "2026-01-01");
            await Expect(table.Locator("tbody td").First).ToHaveTextAsync(value);
            await Expect(table.Locator("tbody td").Last).ToHaveTextAsync(name == "CRP" ? "0" : "—");
            Assert.True(await table.Locator("tbody td").First.EvaluateAsync<bool>("""
                el => { const range = document.createRange(); range.selectNodeContents(el.querySelector('.result-history-reading > :last-child') ?? el); return range.getClientRects().length === 1; }
                """));
        }
        if (textPercent == 100)
            Assert.True(await page.Locator("#biomarkerResultList").EvaluateAsync<bool>("el => el.scrollWidth <= el.clientWidth + 1"));
        Assert.True(await page.Locator("#detailsModal .modal-content").EvaluateAsync<bool>("el => el.scrollWidth <= el.clientWidth + 1"));
        await Row(page, "HbA1c (mmol/mol)").GetByRole(AriaRole.Button).PressAsync("Escape");
        await Expect(Row(page, "HbA1c (mmol/mol)").GetByRole(AriaRole.Button)).ToBeFocusedAsync();
        await Expect(section.Locator(".result-detail-row:not([hidden])")).ToHaveCountAsync(0);
        var focusedButton = Row(page, "HbA1c (mmol/mol)").GetByRole(AriaRole.Button);
        await focusedButton.PressAsync("Space");
        await Expect(focusedButton).ToHaveAttributeAsync("aria-expanded", "true");
        await focusedButton.PressAsync("Enter");
        await Expect(focusedButton).ToHaveAttributeAsync("aria-expanded", "false");
        await Expect(focusedButton).ToBeFocusedAsync();
        await Expect(page.Locator("#detailsModal")).ToBeVisibleAsync();
        Assert.True(await focusedButton.EvaluateAsync<bool>("el => getComputedStyle(el).outlineStyle === 'none' && getComputedStyle(el).boxShadow === 'none'"));
        await Expect(Row(page, "HbA1c (mmol/mol)")).Not.ToHaveCSSAsync("background-color", "rgba(0, 0, 0, 0)");
    }

    [Theory]
    [InlineData("pheno", "UTC")]
    [InlineData("pheno", "America/Los_Angeles")]
    [InlineData("pheno", "Asia/Singapore")]
    [InlineData("bortz", "UTC")]
    [InlineData("bortz", "America/Los_Angeles")]
    [InlineData("bortz", "Asia/Singapore")]
    public async Task ClockComparison_UsesCompleteSameClockPanelsAndHighlightsThisAthlete(string clock, string timezone)
    {
        await using var context = await NewContextAsync(1280, true, timezone);
        var first = await HistoryAthleteAsync("Benjamin Garden", 66, partial: true);
        var second = await HistoryAthleteAsync("Valerie Orsoni", 43, partial: false);
        await context.AddInitScriptAsync($"window.getSharedAthletes = async () => ({new JsonArray(first, second).ToJsonString()});");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/benjamin-garden", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Row(page, clock).GetByRole(AriaRole.Button).ClickAsync();
        await WaitForChartAsync(page);
        var canvas = page.Locator($".result-plot canvas[data-clock='{clock}']");
        await Expect(canvas).ToBeVisibleAsync();
        Assert.Null(await canvas.GetAttributeAsync("tabindex"));
        var chart = await page.EvaluateAsync<JsonElement>("""
            () => { const c = Chart.getChart(document.querySelector('.result-detail-row:not([hidden]) canvas'));
                return { count: c.data.datasets.slice(0,2).flatMap(d => d.data).length,
                    own: c.data.datasets[0].data, reference: c.data.datasets[2].data, axis: c.options.scales.x.title.text,
                    minY: c.scales.y.min }; }
            """);
        Assert.Equal(2, chart.GetProperty("count").GetInt32());
        Assert.True(chart.GetProperty("minY").GetDouble() >= 0);
        Assert.Equal(1, chart.GetProperty("own").GetArrayLength());
        var point = chart.GetProperty("own")[0];
        Assert.Equal(AlbuminCapTestData.Age, point.GetProperty("x").GetDouble(), 8);
        var expected = clock == "pheno" ? PhenoAgeHelper.CalculatePhenoAge(AlbuminCapTestData.PhenoValues(66))
            : BortzAgeHelper.CalculateBortzAgeFromRaw(AlbuminCapTestData.Age, AlbuminCapTestData.BortzValues(66));
        Assert.Equal(expected, point.GetProperty("y").GetDouble(), 6);
        await Expect(page.Locator(clock == "pheno" ? "#lowestPhenoAge" : "#lowestBortzAge"))
            .ToHaveTextAsync(expected.ToString("F1", CultureInfo.InvariantCulture));
        Assert.Equal("2026-01-01", point.GetProperty("date").GetString());
        Assert.Equal("Chronological age (years)", chart.GetProperty("axis").GetString());
        Assert.All(chart.GetProperty("reference").EnumerateArray(), p => Assert.Equal(p.GetProperty("x").GetDouble(), p.GetProperty("y").GetDouble()));
        await Expect(page.Locator(".result-field-count")).ToHaveTextAsync("2 results · 2 athletes");
        await HoverPointAsync(page, 1, 0);
        await page.WaitForFunctionAsync("""
            () => { const c = Chart.getChart(document.querySelector('.result-detail-row:not([hidden]) canvas'));
                return c.tooltip.opacity > 0 && c.tooltip.title.join(' ').includes('Valerie Orsoni') && c.tooltip.beforeBody.includes('1 Jan 2026'); }
            """);
        Assert.False(await canvas.EvaluateAsync<bool>("el => el === document.activeElement"));
        await page.SetViewportSizeAsync(390, 844);
        await page.WaitForFunctionAsync("""
            () => { const canvas = document.querySelector('.result-detail-row:not([hidden]) canvas');
                const pane = document.querySelector('#biomarkerResultList');
                const modal = document.querySelector('#detailsModal .modal-content');
                return Math.abs(Chart.getChart(canvas).width - canvas.parentElement.clientWidth) < 1
                    && pane.scrollWidth <= pane.clientWidth + 1 && modal.scrollWidth <= modal.clientWidth + 1; }
            """);
        Assert.True(await page.Locator("#biomarkerResultList").EvaluateAsync<bool>("el => el.scrollWidth <= el.clientWidth + 1"));
        Assert.True(await page.Locator("#detailsModal .modal-content").EvaluateAsync<bool>("el => el.scrollWidth <= el.clientWidth + 1"));
        var table = page.Locator(".result-detail-row:not([hidden]) .biomarker-history-table");
        await Expect(table.Locator("tbody td").Last).ToHaveAttributeAsync("aria-label", "Not available");
    }

    [Theory]
    [InlineData("Neutrophils (%)")]
    [InlineData("Monocytes (%)")]
    [InlineData("CRP (mg/L)")]
    [InlineData("GGT (U/L)")]
    public async Task History_OnlyHighlightsKnownScoredImprovements(string key)
    {
        await using var context = await NewContextAsync(390, true);
        var athlete = await HistoryAthleteAsync("Benjamin Garden", 40, partial: false);
        var first = athlete["Biomarkers"]![0]!;
        first["NeutrophilPc"] = 55.4;
        first["MonocytePc"] = 6;
        first["Wbc1000cellsuL"] = 3.77;
        first["CrpMgL"] = 60;
        first["GgtUL"] = 12;
        athlete["CrpReports"] = new JsonObject { ["2026-01-01"] = "<60 mg/L" };
        // All four readings fall. Neutrophil count rises, both monocyte counts hit
        // the floor, the first CRP is a limit and log GGT is undefined at zero.
        athlete["Biomarkers"]!.AsArray().Add(new JsonObject
        {
            ["Date"] = "2026-02-01", ["NeutrophilPc"] = 48.1, ["MonocytePc"] = 5,
            ["Wbc1000cellsuL"] = 4.55, ["CrpMgL"] = 0.2, ["GgtUL"] = 0
        });
        await context.AddInitScriptAsync($"window.getSharedAthletes = async () => ([{athlete.ToJsonString()}]);");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/benjamin-garden", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var row = Row(page, key);
        await row.GetByRole(AriaRole.Button).ClickAsync();
        await WaitForChartAsync(page);
        await Expect(row.Locator(".biomarker-overview-change[data-better]")).ToHaveCountAsync(0);
        var step = page.Locator(".result-detail-row:not([hidden]) .result-history-step");
        await Expect(step).ToHaveCountAsync(1);
        Assert.Null(await step.GetAttributeAsync("data-better"));
    }

    [Theory]
    [InlineData(390, true)]
    [InlineData(1280, false)]
    public async Task EscapeAfterReadingHistory_RevealsTheFocusedMarker(int width, bool fromChart)
    {
        await using var context = await NewContextAsync(width, false);
        var page = await context.NewPageAsync();
        // Let the Highlights below the results arrive after Escape restores focus.
        var highlights = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        page.Close += (_, _) => highlights.TrySetResult();
        await page.RouteAsync("**/css/athlete-dialog/athlete-highlights.css**", async route =>
        {
            await highlights.Task;
            await route.ContinueAsync();
        });
        await page.GotoAsync("/athlete/michael-lustgarten", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var marker = Row(page, "Albumin (g/L)").GetByRole(AriaRole.Button);
        await marker.PressAsync("Enter");
        await WaitForChartAsync(page);
        if (fromChart)
            await page.GetByRole(AriaRole.Button, new() { Name = "Next Albumin reading" }).PressAsync("Enter");

        // Read the last dated value without moving keyboard focus.
        await page.Locator(".result-detail-row:not([hidden]) .biomarker-history-table tbody tr").Last
            .EvaluateAsync("row => row.scrollIntoView({ block: 'center', behavior: 'instant' })");
        await page.Keyboard.PressAsync("Escape");
        await Expect(marker).ToHaveAttributeAsync("aria-expanded", "false");
        await AssertMarkerVisibleAsync();

        highlights.SetResult();
        await Expect(page.Locator("#athleteHighlights")).ToBeVisibleAsync();
        await AssertMarkerVisibleAsync();

        async Task AssertMarkerVisibleAsync()
        {
            await Expect(marker).ToBeFocusedAsync();
            Assert.True(await marker.EvaluateAsync<bool>("""
                button => {
                    const bounds = button.getBoundingClientRect();
                    const panel = button.closest('.modal-content');
                    return bounds.top >= panel.querySelector('.modal-sticky-header').getBoundingClientRect().bottom
                        && bounds.bottom <= panel.getBoundingClientRect().bottom;
                }
                """), "The focused marker should be visible below the pinned athlete name.");
        }
    }

    [Fact]
    public async Task History_KeepsGapsAfterTheFirstReadingAndExplainsScoringOnlyInTheDetail()
    {
        await using var context = await NewContextAsync(390, true);
        var athlete = await HistoryAthleteAsync("Benjamin Garden", 40, partial: false);
        athlete["Biomarkers"] = JsonNode.Parse("""
            [
                {"Date":"2026-01-01","AlbGL":40},
                {"Date":"2026-02-01","CholesterolMmolL":4.1},
                {"Date":"2026-03-01","AlbGL":53},
                {"Date":"2026-04-01","CholesterolMmolL":4.88},
                {"Date":"2026-05-01","CholesterolMmolL":7.625},
                {"Date":"2026-06-01","CholesterolMmolL":8},
                {"Date":"2026-07-01","AlbGL":51}
            ]
            """);
        await context.AddInitScriptAsync($"window.getSharedAthletes = async () => ([{athlete.ToJsonString()}]);");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/benjamin-garden", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var row = Row(page, "Cholesterol (mmol/L)");
        var change = row.Locator(".biomarker-overview-change");
        await Expect(change).ToHaveTextAsync("+3.9");
        Assert.Null(await change.GetAttributeAsync("data-better"));
        await row.GetByRole(AriaRole.Button).PressAsync("Enter");
        await WaitForChartAsync(page);
        var table = page.Locator(".result-detail-row:not([hidden]) .biomarker-history-table");
        await Expect(table.Locator("time").First).ToHaveAttributeAsync("datetime", "2026-02-01");
        await Expect(table.Locator("tbody td")).ToHaveTextAsync(["4.1", "—", "4.88", "7.625", "8", "—"]);
        await Expect(table.Locator(".is-latest td")).ToHaveTextAsync("8");
        await Expect(table.Locator(".result-history-step[data-better=bortz]")).ToHaveCountAsync(2);
        await Expect(table.Locator(".is-latest .result-history-step[data-better]")).ToHaveCountAsync(0);
        var ticks = await table.Locator(".result-history-cap").EvaluateAllAsync<double[]>(
            "els => els.map(e => e.getBoundingClientRect().left)");
        Assert.Equal(4, ticks.Length);
        Assert.True(ticks.Min() > 0 && ticks.Max() - ticks.Min() < 1, "The same cap must line up for every figure.");
        await Row(page, "Albumin (g/L)").GetByRole(AriaRole.Button).ClickAsync();
        await WaitForChartAsync(page);
        await Expect(table.Locator(".result-history-step[data-better=both]")).ToHaveCountAsync(1);
        // The 54 g/L cap is outside the actual range, even though it fits in the drawing's padding.
        await Expect(table.Locator(".result-history-cap")).ToHaveCountAsync(0);
    }

    [Theory]
    [InlineData(390, 200)]
    [InlineData(320, 200)]
    [InlineData(160, 100)]
    public async Task History_KeepsDatesAndFiguresInsideTheDialog(int width, int textPercent)
    {
        await using var context = await NewContextAsync(width, false);
        var athlete = await HistoryAthleteAsync("Benjamin Garden", 40, partial: false);
        athlete["Biomarkers"]!.AsArray().Add(new JsonObject { ["Date"] = "2026-09-15", ["NeutrophilPc"] = 48.15 });
        await context.AddInitScriptAsync($"window.getSharedAthletes = async () => ([{athlete.ToJsonString()}]);");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/benjamin-garden", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.AddStyleTagAsync(new() { Content = $"html {{ font-size:{textPercent}% !important; }}" });
        await Row(page, "Neutrophils (%)").GetByRole(AriaRole.Button).ClickAsync();
        await WaitForChartAsync(page);
        await page.EvaluateAsync("() => document.fonts.ready");
        var table = page.Locator(".result-detail-row:not([hidden]) .biomarker-history-table");
        await Expect(table.Locator("tbody td").Last).ToHaveTextAsync("48.15");
        Assert.True(await table.EvaluateAsync<bool>("""
            table => {
                const bounds = table.closest('.result-detail').getBoundingClientRect();
                return [...table.querySelectorAll('th, td')].every(cell => {
                    const r = cell.getBoundingClientRect();
                    return r.left >= bounds.left && r.right <= bounds.right + 1 && r.right <= innerWidth
                        && cell.scrollWidth <= cell.clientWidth + 1 && cell.scrollHeight <= cell.clientHeight + 1;
                });
            }
            """), $"{width}px, {textPercent}% text: the history must fit inside the detail.");
    }

    [Fact]
    public async Task LatestRecordedValues_KeepTheirDatesAndLeaveMissingMeasurementsAsGaps()
    {
        await using var context = await NewContextAsync(390, true);
        var athlete = await HistoryAthleteAsync("Benjamin Garden", 66, partial: true);
        athlete["Biomarkers"]!.AsArray().Add(new JsonObject
        {
            ["Date"] = "2026-03-01", ["AlbGL"] = 63, ["CreatUmolL"] = 94.66, ["CrpMgL"] = 0.2, ["Wbc1000cellsuL"] = 0
        });
        await context.AddInitScriptAsync($"window.getSharedAthletes = async () => ([{athlete.ToJsonString()}]);");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/benjamin-garden", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var albumin = Row(page, "Albumin (g/L)");
        await Expect(albumin.Locator(".biomarker-overview-current")).ToHaveTextAsync("63");
        await Expect(Row(page, "WBC (10^3 cells/µL)").Locator(".biomarker-overview-current")).ToHaveTextAsync("0");
        await Expect(Row(page, "Glucose (mmol/L)").Locator("time")).ToHaveAttributeAsync("datetime", "2026-01-01");
        Assert.Equal(0, await albumin.Locator("svg line:not(.sparkline-track):not(.sparkline-tick)").CountAsync());
        await albumin.GetByRole(AriaRole.Button).ClickAsync();
        await WaitForChartAsync(page);
        Assert.True(await page.EvaluateAsync<bool>("""
            () => { const c = Chart.getChart(document.querySelector('.result-detail-row:not([hidden]) canvas'));
                return c.config.type === 'scatter' && c.data.datasets[0].data.map(p => p.y).join(',') === '66,63'
                    && c.data.datasets[0].data.every(p => Number.isFinite(p.x) && Number.isFinite(p.y)); }
            """));
        await Expect(page.Locator(".result-detail-row:not([hidden]) .biomarker-history-table tbody td").Nth(1)).ToHaveTextAsync("—");
    }

    [Theory]
    [InlineData(true, 1280)]
    [InlineData(true, 390)]
    [InlineData(false, 390)]
    public async Task IncompleteClockPanels_OmitUnavailableClocksAndKeepMeasuredResults(bool hasPheno, int width)
    {
        await using var context = await NewContextAsync(width, true);
        var athlete = await HistoryAthleteAsync("Benjamin Garden", 66, partial: false);
        athlete["Biomarkers"]![0]!.AsObject().Remove("CystatinCMgL");
        if (!hasPheno) athlete["Biomarkers"]![0]!.AsObject().Remove("GluMmolL");
        await context.AddInitScriptAsync($"window.getSharedAthletes = async () => ([{athlete.ToJsonString()}]);");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/benjamin-garden", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var section = page.Locator("#athlete-biomarkers");
        await Expect(Row(page, "bortz")).ToHaveCountAsync(0);
        await Expect(Row(page, "pheno")).ToHaveCountAsync(hasPheno ? 1 : 0);
        // Biomarkers follow the radar's domains, so the immune panel's white cells lead.
        await Expect(section.Locator(".result-summary").First).ToHaveAttributeAsync("data-measure", hasPheno ? "pheno" : "WBC (10^3 cells/µL)");
        await Expect(Row(page, "Albumin (g/L)").Locator(".biomarker-overview-current")).ToHaveTextAsync("66");
        await Expect(section.Locator(".result-first-biomarker")).ToHaveCountAsync(hasPheno ? 1 : 0);
        if (hasPheno)
            await Expect(section.Locator(".result-first-biomarker")).ToHaveAttributeAsync("data-measure", "WBC (10^3 cells/µL)");
        await Row(page, hasPheno ? "pheno" : "Albumin (g/L)").GetByRole(AriaRole.Button).ClickAsync();
        await WaitForChartAsync(page);
        Assert.Equal(1, await page.EvaluateAsync<int>("Chart.getChart(document.querySelector('.result-detail-row:not([hidden]) canvas')).data.datasets[0].data.length"));
        if (hasPheno) await Expect(page.Locator(".result-field-count")).ToHaveTextAsync("1 result · 1 athlete");
    }

    [Fact]
    public async Task SingleMeasurement_PlotsOneDatedValue()
    {
        await using var context = await NewContextAsync(390, false);
        var athlete = await HistoryAthleteAsync("Benjamin Garden", 66, partial: false);
        await context.AddInitScriptAsync($"window.getSharedAthletes = async () => ([{athlete.ToJsonString()}]);");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/benjamin-garden", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var row = Row(page, "Albumin (g/L)");
        await Expect(row.Locator(".biomarker-overview-current")).ToHaveTextAsync("66");
        await row.GetByRole(AriaRole.Button).ClickAsync();
        await WaitForChartAsync(page);
        await Expect(page.Locator(".biomarker-history-table tbody td")).ToHaveTextAsync("66");
        await Expect(page.Locator(".result-history-lane")).ToHaveCountAsync(0);
        Assert.Equal(1, await page.EvaluateAsync<int>("Chart.getChart(document.querySelector('.result-detail-row:not([hidden]) canvas')).data.datasets[0].data.length"));
        Assert.True(await page.EvaluateAsync<bool>("""
            () => { const point = Chart.getChart(document.querySelector('.result-detail-row:not([hidden]) canvas')).getDatasetMeta(0).data[0];
                return Number.isFinite(point.x) && Number.isFinite(point.y); }
            """));
    }

    [Theory]
    [InlineData(1280, false, false)]
    [InlineData(768, true, true)]
    [InlineData(390, true, true)]
    public async Task OneTest_ReadsAsOneSheetWithoutAnEmptyHistoryColumn(int width, bool dark, bool touch)
    {
        await using var context = await NewContextAsync(width, dark, touch: touch);
        var athlete = await HistoryAthleteAsync("Benjamin Garden", 66, partial: false);
        await context.AddInitScriptAsync($"window.getSharedAthletes = async () => ([{athlete.ToJsonString()}]);");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/benjamin-garden", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Expect(Row(page, "pheno").GetByRole(AriaRole.Button)).ToBeEnabledAsync();
        var table = page.Locator("#athlete-biomarkers .biomarker-overview-table");
        // Screen readers keep the column heads; nobody gets a History column of lone dots.
        await Expect(table.GetByRole(AriaRole.Columnheader)).ToHaveTextAsync(["Result", "Latest"]);

        await Expect(table.Locator(".biomarker-overview-history svg, .clock-history-scroll")).ToHaveCountAsync(0);
        await Expect(table.GetByRole(AriaRole.Rowheader)).ToHaveCountAsync(24);
        var sheet = await MeasureOneTestSheetAsync(page);
        Assert.Equal(0, sheet.VisibleHistory);
        Assert.True(sheet.HeadHeight <= 1, $"The column heads still take {sheet.HeadHeight}px at {width}px.");
        Assert.Equal(2, sheet.ClockWidths.Length);
        Assert.All(sheet.ClockWidths, clock => Assert.InRange(clock, sheet.Width - 1, sheet.Width + 1));
        var columns = sheet.PerRow[0];
        if (width < 600) Assert.Equal(1, columns);
        else Assert.True(columns >= 2, $"The biomarkers should share rows at {width}px.");
        Assert.All(sheet.PerRow[..^1], count => Assert.Equal(columns, count));
        Assert.InRange(sheet.PerRow[^1], 1, columns);
        Assert.True(sheet.Overflow <= 1, $"The sheet overflowed by {sheet.Overflow}px at {width}px.");
        Assert.True(await table.Locator(".result-domain-start").EvaluateAllAsync<bool>("""
            rows => rows.length > 0 && rows.every(row =>
                getComputedStyle(row).boxShadow.includes('inset') &&
                [...row.cells].every(cell => getComputedStyle(cell).boxShadow === 'none'))
            """), $"Each group divider should span the label and value in one line at {width}px.");

        // The second biomarker opens below its whole row, across the sheet, and its
        // one dated reading stays in the accessible ledger without repeating on screen.
        var second = table.Locator(".result-summary:not(.result-clock)").Nth(1);
        var value = await second.Locator(".biomarker-overview-current").TextContentAsync();
        await second.GetByRole(AriaRole.Button).ClickAsync();
        await WaitForChartAsync(page);
        var opened = await page.EvaluateAsync<double[]>("""
            () => {
                const table = document.querySelector('#athlete-biomarkers .biomarker-overview-table');
                const ledger = table.querySelector('.result-detail-row:not([hidden]) .biomarker-history-table');
                const reading = ledger.querySelector('tbody td');
                reading.scrollIntoView({ block: 'center' });
                const spot = reading.getBoundingClientRect();
                const painted = ledger.contains(document.elementFromPoint(spot.left + spot.width / 2, spot.top + spot.height / 2)) ? 1 : 0;
                const items = [...table.querySelectorAll('.result-summary:not(.result-clock)')].map(item => item.getBoundingClientRect());
                const detail = table.querySelector('.result-detail-row:not([hidden])').getBoundingClientRect();
                const sheet = table.getBoundingClientRect();
                const row = items.filter(item => Math.abs(item.top - items[1].top) < 1);
                const next = items.find(item => item.top > items[1].top + 1);
                return [detail.top - Math.max(...row.map(item => item.bottom)), detail.left - sheet.left, detail.width - sheet.width,
                    next.top - detail.bottom, painted];
            }
            """);
        Assert.InRange(opened[0], -1, 1);
        Assert.InRange(opened[1], -1, 1);
        Assert.InRange(opened[2], -1, 1);
        Assert.True(opened[3] >= -1, "The next row of biomarkers should wait below the opened panel.");
        Assert.True(opened[4] == 0, "A drawn chart should not repeat the one dated reading on screen.");
        await Expect(page.Locator(".result-detail-row:not([hidden]) .biomarker-history-table tbody td")).ToHaveTextAsync(value!);
    }

    private static async Task<OneTestSheet> MeasureOneTestSheetAsync(IPage page) => await page.EvaluateAsync<OneTestSheet>("""
        () => {
            const table = document.querySelector('#athlete-biomarkers .biomarker-overview-table');
            const list = document.getElementById('biomarkerResultList');
            const shown = element => { const box = element.getBoundingClientRect(); return box.width > 1 && box.height > 1; };
            const items = [...table.querySelectorAll('.result-summary:not(.result-clock)')].map(item => item.getBoundingClientRect());
            const tops = [...new Set(items.map(item => Math.round(item.top)))];
            return {
                Width: table.getBoundingClientRect().width,
                HeadHeight: table.tHead.getBoundingClientRect().height,
                VisibleHistory: [...table.querySelectorAll('.biomarker-overview-history')].filter(shown).length,
                ClockWidths: [...table.querySelectorAll('.result-clock')].map(clock => clock.getBoundingClientRect().width),
                PerRow: tops.map(top => items.filter(item => Math.round(item.top) === top).length),
                Overflow: Math.max(0, list.scrollWidth - list.clientWidth)
            };
        }
        """);

    private sealed class OneTestSheet
    {
        public double Width { get; set; }
        public double HeadHeight { get; set; }
        public int VisibleHistory { get; set; }
        public double[] ClockWidths { get; set; } = [];
        public int[] PerRow { get; set; } = [];
        public double Overflow { get; set; }
    }

    [Theory]
    [InlineData(768, 100)]
    [InlineData(320, 200)]
    [InlineData(195, 100)]
    public async Task OneTest_LongReadingsFitBesideOrBelowTheLabelAndKeepTheChartInBounds(int width, int textPercent)
    {
        await using var context = await NewContextAsync(width, dark: true);
        var athlete = await HistoryAthleteAsync("Benjamin Garden", 44, partial: false);
        athlete["Biomarkers"]![0]!["Hba1cMmolMol"] = 30.054750000000006;
        await context.AddInitScriptAsync($"window.getSharedAthletes = async () => ([{athlete.ToJsonString()}]);");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/benjamin-garden", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var row = Row(page, "HbA1c (mmol/mol)");
        await Expect(row.Locator(".biomarker-overview-current")).ToHaveTextAsync("30.054750000000006");
        if (textPercent != 100)
            await page.AddStyleTagAsync(new() { Content = $"html {{ font-size:{textPercent}% !important; }}" });
        var button = row.GetByRole(AriaRole.Button);
        await button.PressAsync("Enter");
        await WaitForChartAsync(page);
        var issues = await row.EvaluateAsync<string[]>("""
            row => {
                const list = document.getElementById('biomarkerResultList');
                const detail = row.nextElementSibling;
                const failures = [];
                if (list.scrollWidth > list.clientWidth + 1) failures.push('the dated ledger widened the sheet');
                const button = row.querySelector('button');
                const value = row.querySelector('.biomarker-overview-current').getBoundingClientRect();
                const label = button.getBoundingClientRect();
                if (label.right > value.left + 1 && label.bottom > value.top + 1) failures.push('the reading covers its button');
                if (button.scrollWidth > button.clientWidth + 1) failures.push('the unit exceeds the label');
                if (Math.abs(detail.getBoundingClientRect().width - list.clientWidth) > 1) failures.push('chart width');
                return failures;
            }
            """);
        Assert.Empty(issues);
        await Expect(page.Locator(".result-detail-row:not([hidden])").GetByRole(AriaRole.Cell, new() { Name = "30.054750000000006", Exact = true })).ToHaveCountAsync(1);
        await button.ClickAsync();
        await Expect(button).ToHaveAttributeAsync("aria-expanded", "false");
    }

    [Fact]
    public async Task PrintingAgain_UsesCurrentUnitsAndEveryDateWithoutOpeningRows()
    {
        await using var context = await NewContextAsync(390, true);
        var athlete = await HistoryAthleteAsync("Benjamin Garden", 66, partial: true);
        for (var month = 3; month <= 8; month++)
            athlete["Biomarkers"]!.AsArray().Add(new JsonObject { ["Date"] = $"2026-{month:00}-01", ["CrpMgL"] = month / 10.0 });
        await context.AddInitScriptAsync($"window.getSharedAthletes = async () => ([{athlete.ToJsonString()}]);");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/benjamin-garden", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var toggle = page.Locator(".result-summary[data-measure='Albumin (g/L)'] .result-unit-switch");
        await Expect(toggle).ToBeEnabledAsync();
        // A previous print preview closed without firing afterprint.
        await page.EvaluateAsync("dispatchEvent(new Event('beforeprint'))");
        await toggle.PressAsync("Space");
        await Expect(page.Locator("#modalStickyHeader.visible")).ToBeVisibleAsync();
        var profile = page.Locator("#detailsModal .modal-content");
        var top = await profile.EvaluateAsync<double>("el => el.scrollTop");
        Assert.True(top > 0);
        await page.EvaluateAsync("dispatchEvent(new Event('beforeprint'))");
        await page.EmulateMediaAsync(new() { Media = Media.Print });
        var tables = page.Locator("table.result-paper");
        await Expect(tables).ToHaveCountAsync(2);
        await Expect(tables.First).ToBeVisibleAsync();
        await Expect(tables.Locator("time")).ToHaveCountAsync(8);
        await Expect(tables.Locator("tbody tr")).ToHaveCountAsync(2 * await page.Locator(".result-summary").CountAsync());
        var albumin = tables.Locator("tr[data-measure='Albumin (g/L)']");
        await Expect(albumin.Locator(".biomarker-history-unit")).ToHaveTextAsync(["g/dL", "g/dL"]);
        await Expect(albumin.Locator(".is-latest")).ToHaveTextAsync("6.6");
        await Expect(albumin.Locator(".is-missing")).ToHaveCountAsync(7);
        await Expect(tables.Locator("tr[data-measure='CRP (mg/L)'] td")).ToHaveTextAsync(["0.8", "0", "0.3", "0.4", "0.5", "0.6", "0.7", "0.8"]);
        // WebKit can lose the dialog's scroll position when it becomes a scroll container again.
        await profile.EvaluateAsync("el => matchMedia('print').addEventListener('change', () => { el.scrollTop = 0; }, { once: true })");
        await page.EmulateMediaAsync(new() { Media = Media.Screen });
        await Expect(tables).ToHaveCountAsync(0);
        await Expect(toggle).ToBeFocusedAsync();
        await Expect(profile).ToHaveJSPropertyAsync("scrollTop", top);
        await Expect(toggle).ToHaveAttributeAsync("aria-checked", "true");
        await Expect(page.Locator(".result-detail-row:not([hidden])")).ToHaveCountAsync(0);

        // A print-only container reset used to leave the wide layout on a narrow screen.
        await page.AddStyleTagAsync(new() { Content = "html { font-size:200% !important; }" });
        var list = page.Locator("#biomarkerResultList");
        const string dimensions = "el => [el.clientWidth, el.scrollWidth, el.querySelector('.result-summary').offsetHeight]";
        var before = await list.EvaluateAsync<int[]>(dimensions);
        await page.PdfAsync(new() { Format = "Letter" });
        Assert.Equal(before, await list.EvaluateAsync<int[]>(dimensions));
        await Expect(toggle).ToBeFocusedAsync();
    }

    [Fact]
    public async Task ProfilePdf_PrintsOnlyTheViewedAthleteEvenWithTheFinderOpen()
    {
        await using var context = await NewContextAsync(1440, true);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.Locator("#athleteLeaderboard a.athlete-name[href='/athlete/tibor-konkoly']").ClickAsync();
        await Expect(Row(page, "Albumin (g/L)")).ToBeVisibleAsync();
        await page.Locator(".athlete-find:visible").ClickAsync();
        var search = page.Locator("#athleteFinderSearch");
        await search.FillAsync("Benjamin");
        await Expect(page.Locator(".athlete-finder-row").First).ToContainTextAsync("Benjamin");
        var pdf = await page.PdfAsync(new() { Format = "A4" });
        var sheets = await page.EvaluateAsync<string[]>("""
            async encoded => {
                const pdf = await import('/js/pdf.min.js');
                pdf.GlobalWorkerOptions.workerSrc = '/js/pdf.worker.min.js';
                const task = pdf.getDocument({ data: Uint8Array.fromBase64(encoded) });
                try {
                    const doc = await task.promise;
                    const pages = [];
                    for (let i = 1; i <= doc.numPages; i++) {
                        const content = await (await doc.getPage(i)).getTextContent();
                        pages.push(content.items.map(item => item.str).join(''));
                    }
                    return pages;
                } finally {
                    await task.destroy();
                }
            }
            """, Convert.ToBase64String(pdf));
        Assert.Equal(2, sheets.Length);
        Assert.Contains("Tibor Konkoly", sheets[0]);
        // Paper follows the radar order, from the first immune result to the final vitamin.
        Assert.Contains("WBC", sheets[0]);
        Assert.Contains("Vitamin D", sheets[1]);
        Assert.DoesNotContain("Benjamin", string.Concat(sheets));
        await Expect(search).ToBeFocusedAsync();
        await Expect(search).ToHaveValueAsync("Benjamin");
        await Expect(page.Locator(".result-paper")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task SwitchingAthletes_ClearsExpandedHistoryAndReplacesValues()
    {
        await using var context = await NewContextAsync(390, true);
        var first = await HistoryAthleteAsync("Benjamin Garden", 66, partial: true);
        var second = await HistoryAthleteAsync("Valerie Orsoni", 43, partial: false);
        await context.AddInitScriptAsync($"window.getSharedAthletes = async () => ({new JsonArray(first, second).ToJsonString()});");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.GetByRole(AriaRole.Link, new() { Name = "View stats of Benjamin Garden", Exact = true }).First.ClickAsync();
        await Row(page, "Albumin (g/L)").GetByRole(AriaRole.Button).ClickAsync();
        await Expect(page.Locator(".result-detail-row:not([hidden]) .biomarker-history-table tbody tr")).ToHaveCountAsync(2);
        await page.Locator("#closeAthleteDetailsModal").ClickAsync();
        await Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "View stats of Valerie Orsoni", Exact = true }).First.ClickAsync();
        await Expect(page.Locator(".biomarker-overview-table caption")).ToContainTextAsync("Valerie Orsoni");
        await Expect(page.Locator("#athlete-biomarkers [aria-expanded=true]")).ToHaveCountAsync(0);
        await Row(page, "Albumin (g/L)").GetByRole(AriaRole.Button).ClickAsync();
        var table = page.Locator(".result-detail-row:not([hidden]) .biomarker-history-table");
        await Expect(table.Locator("caption")).ToContainTextAsync("Valerie Orsoni");
        await Expect(table.Locator("tbody tr")).ToHaveCountAsync(1);
        await Expect(table.Locator("tbody td")).ToHaveTextAsync("43");
    }

    [Theory]
    [InlineData(1280, false)]
    [InlineData(390, false)]
    [InlineData(320, true)]
    [InlineData(195, false)]
    [InlineData(160, true)]
    public async Task RawComparison_HoverAndTouchReadingsShowExactValuesAboveTheChart(int width, bool touch)
    {
        await using var context = await NewContextAsync(width, true, touch: touch);
        var athlete = await HistoryAthleteAsync("Benjamin Garden", 44, partial: false);
        var marker = athlete["Biomarkers"]![0]!.DeepClone();
        var dates = new[] { "2005-12-05", "2020-05-13", "2023-08-27", "2024-03-13", "2026-07-06" };
        var values = new[] { 20, 60, 46, 60, 26 };
        athlete["Biomarkers"] = new JsonArray(dates.Select((date, index) =>
        {
            var entry = marker!.DeepClone().AsObject();
            entry["Date"] = date;
            entry["AltUL"] = values[index];
            return (JsonNode)entry;
        }).ToArray());
        athlete["Biomarkers"]!.AsArray().Insert(0, new JsonObject { ["Date"] = "1997-10-31", ["CrpMgL"] = 0.2 });
        await context.AddInitScriptAsync($"window.getSharedAthletes = async () => ([{athlete.ToJsonString()}]);");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/benjamin-garden", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Row(page, "ALT (U/L)").Locator(".biomarker-overview-current").ClickAsync();
        await WaitForChartAsync(page);
        Assert.Equal("scatter", await page.EvaluateAsync<string>("Chart.getChart(document.querySelector('.result-detail-row:not([hidden]) canvas')).config.type"));
        Assert.Equal(5, await page.EvaluateAsync<int>("Chart.getChart(document.querySelector('.result-detail-row:not([hidden]) canvas')).data.datasets[0].data.length"));
        Assert.Equal("Chronological age (years)", await page.EvaluateAsync<string>("() => { const text = Chart.getChart(document.querySelector('.result-detail-row:not([hidden]) canvas')).options.scales.x.title.text; return Array.isArray(text) ? text.join(' ') : text; }"));
        foreach (var index in new[] { 0, 4 })
        {
            await HoverPointAsync(page, 0, index, touch);
            await page.WaitForFunctionAsync("""
                expected => { const c = Chart.getChart(document.querySelector('.result-detail-row:not([hidden]) canvas'));
                    const head = c.canvas.closest('.result-detail').querySelector('.result-plot-head');
                    return c.tooltip.opacity > 0 && c.tooltip.dataPoints[0]?.raw.date === expected
                        && head.querySelector('.lwc-readout-meta')?.textContent === c.tooltip.beforeBody.join(' '); }
                """, dates[index]);
            // The reading docks over the legend line: inside the panel, never over the plotted data.
            var reading = await page.EvaluateAsync<JsonElement>("""
                () => { const c = Chart.getChart(document.querySelector('.result-detail-row:not([hidden]) canvas'));
                    const head = document.querySelector('.result-detail-row:not([hidden]) .result-plot-head');
                    const panel = head.querySelector('.lwc-chart-readout').getBoundingClientRect();
                    const box = head.getBoundingClientRect(), plot = c.canvas.getBoundingClientRect();
                    return { reading: 'lwcReading' in head.dataset, value: head.querySelector('.lwc-chart-readout').textContent,
                        fits: panel.left >= box.left - 1 && panel.right <= box.right + 1 && panel.bottom <= plot.top + 1,
                        focused: document.activeElement === c.canvas }; }
                """);
            Assert.True(reading.GetProperty("reading").GetBoolean());
            Assert.Contains($"ALT: {values[index]} U/L", reading.GetProperty("value").GetString());
            Assert.True(reading.GetProperty("fits").GetBoolean(), reading.ToString());
            Assert.False(reading.GetProperty("focused").GetBoolean());
            if (touch && index == 0)
            {
                // After a docked reading wraps, compatibility mouse events can
                // land on a different point. Only a new pointer gesture selects it.
                var dateAfterMouseEvents = await page.EvaluateAsync<string>("""
                    async () => {
                        const canvas = document.querySelector('.result-detail-row:not([hidden]) canvas');
                        const chart = Chart.getChart(canvas), next = chart.getDatasetMeta(0).data.at(-1);
                        const box = canvas.getBoundingClientRect();
                        for (const type of ['mousemove', 'click'])
                            canvas.dispatchEvent(new MouseEvent(type, { bubbles: true, clientX: box.left + next.x, clientY: box.top + next.y }));
                        await new Promise(done => requestAnimationFrame(() => requestAnimationFrame(done)));
                        return chart.tooltip.dataPoints[0].raw.date;
                    }
                    """);
                Assert.Equal(dates[index], dateAfterMouseEvents);
            }
            // Moving to another reading updates the text in place.
            Assert.True(await page.EvaluateAsync<bool>("""
                () => {
                    const lines = [...document.querySelector('.lwc-chart-readout').children];
                    window.originalReadingLines ??= lines;
                    return lines.length === 4 && lines.every((node, i) => node === window.originalReadingLines[i]);
                }
                """));
        }
        await SaveReviewScreenshotAsync(page.Locator(".result-detail-row:not([hidden]) .result-detail"), $"alt-scatter-{width}.png", Row(page, "ALT (U/L)"));
        // A mouse reading ends when the pointer leaves; a touch reading when the visitor touches elsewhere.
        if (touch) await page.Locator(".result-detail-row:not([hidden]) .biomarker-history-table td").First.TapAsync();
        else await page.Mouse.MoveAsync(0, 0);
        await page.WaitForFunctionAsync("""
            () => Chart.getChart(document.querySelector('.result-detail-row:not([hidden]) canvas')).tooltip.opacity === 0
                && !('lwcReading' in document.querySelector('.result-detail-row:not([hidden]) .result-plot-head').dataset)
            """);
        Assert.True(await page.Locator("#biomarkerResultList").EvaluateAsync<bool>("el => el.scrollWidth <= el.clientWidth + 1"));
    }

    [Fact]
    public async Task CrpScale_RaisesOnlyAFarFieldOutlier_AndItsReadingKeepsTheValue()
    {
        await using var context = await NewContextAsync(1280, true);
        var athlete = await HistoryAthleteAsync("Benjamin Garden", 44, partial: false);
        // 24 field readings within 0-4.5 mg/L and one of 60 mg/L, which would flatten them.
        var field = Enumerable.Range(0, 25).Select(index =>
        {
            var other = athlete.DeepClone().AsObject();
            other["Name"] = $"Field Athlete {index}";
            other.Remove("AthleteSlug");
            other.Remove("DisplayName");
            other["Biomarkers"] = new JsonArray(new JsonObject { ["Date"] = "2026-02-01", ["CrpMgL"] = index == 24 ? 60 : index % 10 / 2.0 });
            // The outlier is older, so its marker stands apart from the viewed athlete's readings.
            if (index == 24) other["DateOfBirth"] = new JsonObject { ["Year"] = 1950, ["Month"] = 1, ["Day"] = 1 };
            return (JsonNode)other;
        }).ToArray();
        foreach (var (own, max, step) in new[] { (1.4, 5.0, 1.0), (30.0, 30.0, 10.0) })
        {
            var viewed = athlete.DeepClone().AsObject();
            viewed["Biomarkers"]!.AsArray().Add(new JsonObject { ["Date"] = "2026-02-01", ["CrpMgL"] = own });
            var page = await context.NewPageAsync();
            await page.AddInitScriptAsync($"window.getSharedAthletes = async () => ({new JsonArray([viewed, .. field.Select(item => item.DeepClone())]).ToJsonString()});");
            await page.GotoAsync("/athlete/benjamin-garden", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Row(page, "CRP (mg/L)").GetByRole(AriaRole.Button).ClickAsync();
            await WaitForChartAsync(page);
            var chart = await page.EvaluateAsync<JsonElement>("""
                () => { const c = Chart.getChart(document.querySelector('.result-detail-row:not([hidden]) canvas'));
                    return { min: c.scales.y.min, max: c.scales.y.max, step: c.options.scales.y.ticks.stepSize,
                        own: Math.max(...c.data.datasets[0].data.map(point => point.y)),
                        raised: c.data.datasets[2].data.map(point => [point.y, point.value]) }; }
                """);
            Assert.Equal(0, chart.GetProperty("min").GetDouble());
            Assert.Equal(max, chart.GetProperty("max").GetDouble());
            Assert.Equal(step, chart.GetProperty("step").GetDouble());
            // The viewed athlete's own reading is never raised; the field's outlier stands on the top edge.
            Assert.Equal(own, chart.GetProperty("own").GetDouble());
            Assert.Equal($"[[{max},60]]", chart.GetProperty("raised").GetRawText());
            await HoverPointAsync(page, 2, 0);
            await Expect(page.Locator(".result-detail-row:not([hidden]) .lwc-chart-readout")).ToContainTextAsync("CRP: 60 mg/L");
            await page.CloseAsync();
        }
    }

    [Fact]
    public async Task CrpEdgeReadings_KeepTheirIdentityLimitAndKeyboardSelection()
    {
        await using var context = await NewContextAsync(390, true, touch: true);
        var athlete = await HistoryAthleteAsync("Benjamin Garden", 44, partial: false);
        var field = new JsonArray(athlete);
        // Two different athletes at exactly the same age, above 200 ordinary results.
        foreach (var (name, value) in new[] { ("High Reading", 21), ("Long Athlete Name With A Reported Limit", 60) })
        {
            var peer = athlete.DeepClone().AsObject();
            peer["Name"] = name;
            peer.Remove("AthleteSlug");
            peer.Remove("DisplayName");
            peer["Biomarkers"] = new JsonArray(Enumerable.Range(0, 101).Select(i => (JsonNode)new JsonObject {
                ["Date"] = new DateOnly(2025, 1, 1).AddDays(i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["CrpMgL"] = i == 100 ? value : i % 5
            }).ToArray());
            if (value == 60) peer["CrpReports"] = new JsonObject { ["2025-04-11"] = "<6.00 mg/dL" };
            field.Add(peer);
        }
        var page = await context.NewPageAsync();
        await page.AddInitScriptAsync($"window.getSharedAthletes = async () => ({field.ToJsonString()});");
        await page.GotoAsync("/athlete/benjamin-garden", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.AddStyleTagAsync(new() { Content = "html { font-size:200% !important; }" });
        await Row(page, "CRP (mg/L)").GetByRole(AriaRole.Button).ClickAsync();
        await WaitForChartAsync(page);
        var next = page.GetByRole(AriaRole.Button, new() { Name = "Next CRP reading" });
        var reading = page.Locator(".result-detail-row:not([hidden]) .lwc-chart-readout");
        // Adjacent edge markers name different people even on a narrow plot.
        var markers = await page.EvaluateAsync<JsonElement>("""
            () => { const chart = Chart.getChart(document.querySelector('.result-detail-row:not([hidden]) canvas'));
                const dataset = chart.data.datasets.findIndex(d => d.pointStyle === 'triangle');
                return chart.data.datasets[dataset].data.map((raw, i) => ({ name: raw.name, value: raw.value,
                    dataset, i, x: chart.getDatasetMeta(dataset).data[i].x })); }
            """);
        var entries = markers.EnumerateArray().ToArray();
        Assert.Equal(2, entries.Length);
        foreach (var pair in entries.Zip(entries.Skip(1)))
            Assert.True(pair.Second.GetProperty("x").GetDouble() - pair.First.GetProperty("x").GetDouble() >= 12, markers.ToString());
        foreach (var point in entries)
        {
            await HoverPointAsync(page, point.GetProperty("dataset").GetInt32(), point.GetProperty("i").GetInt32(), touch: true);
            await Expect(reading.Locator("strong")).ToHaveTextAsync(point.GetProperty("name").GetString()!);
            var value = point.GetProperty("value").GetRawText();
            await Expect(reading).ToContainTextAsync($"CRP: {(value == "60" ? "<" : "")}{value} mg/L");
            Assert.True(await reading.EvaluateAsync<bool>("""
                e => { const r = e.getBoundingClientRect(), detail = e.closest('.result-detail');
                    return r.top >= detail.querySelector('h4').getBoundingClientRect().bottom
                        && r.bottom <= detail.querySelector('canvas').getBoundingClientRect().top + 1
                        && e.scrollHeight <= e.clientHeight + 1 && e.scrollWidth <= e.clientWidth + 1; }
                """));
        }
        await next.FocusAsync();
        await next.PressAsync("Enter");
        await Expect(next).ToBeFocusedAsync();
        await Expect(reading).ToHaveAttributeAsync("aria-live", "polite");
        await page.GetByRole(AriaRole.Button, new() { Name = "Previous CRP reading" }).PressAsync("Space");
        await Expect(reading.Locator("strong")).ToHaveTextAsync(entries[^1].GetProperty("name").GetString()!);
        await page.Keyboard.PressAsync("Escape");
        await Expect(Row(page, "CRP (mg/L)").GetByRole(AriaRole.Button)).ToBeFocusedAsync();
    }

    [Fact]
    public async Task MarkerGuides_ShowClockSpecificScoringAndOnlyDrawCapsInThePlottedUnit()
    {
        await using var context = await NewContextAsync(390, true, touch: true);
        var athlete = await HistoryAthleteAsync("Benjamin Garden", 66, partial: false);
        await context.AddInitScriptAsync($"window.getSharedAthletes = async () => ([{athlete.ToJsonString()}]);");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/benjamin-garden", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var detail = page.Locator(".result-detail-row:not([hidden])");
        foreach (var (key, cap) in new (string, double?)[]
        {
            ("ALT (U/L)", 29), ("Creatinine (µmol/L)", 44), ("WBC (10^3 cells/µL)", 3.5),
            ("Albumin (g/L)", 54), ("Monocytes (%)", null), ("Neutrophils (%)", null), ("ALP (U/L)", null)
        })
        {
            await Row(page, key).GetByRole(AriaRole.Button).ClickAsync();
            await WaitForChartAsync(page);
            var rules = detail.Locator(".result-score-rule");
            await Expect(rules).ToHaveCountAsync(key.StartsWith("Creatinine", StringComparison.Ordinal) ? 2 : 1);
            if (key == "Creatinine (µmol/L)")
            {
                await Expect(rules.First).ToContainTextAsync("Higher for a better bortz score");
                await Expect(rules.Last).ToContainTextAsync("Lower for a better pheno score");
                await Expect(rules.Last).ToContainTextAsync("pheno cap 44 µmol/L");
                Assert.Contains("µmol/L", await detail.Locator("thead th").Last.InnerTextAsync());
            }
            if (key is "Monocytes (%)" or "Neutrophils (%)")
                await Expect(rules).ToContainTextAsync(key == "Monocytes (%)" ? "Count cap 0.3 × 10⁹/L" : "Count cap 2 × 10⁹/L");

            // A one-result field puts the cap outside the measured range. The
            // line must remain in view without introducing a selectable point.
            var plot = await detail.Locator("canvas").EvaluateAsync<JsonElement>("""
                canvas => {
                    const c = Chart.getChart(canvas);
                    return { caps: c.options.plugins.resultScoreCaps.caps, min: c.scales.y.min, max: c.scales.y.max,
                        readings: c.data.datasets.flatMap(d => d.data).length };
                }
                """);
            Assert.Equal(1, plot.GetProperty("readings").GetInt32());
            var caps = plot.GetProperty("caps").EnumerateArray().ToArray();
            if (cap is not double value)
            {
                Assert.Empty(caps);
                continue;
            }
            Assert.Equal(value, Assert.Single(caps).GetDouble());
            Assert.True(plot.GetProperty("min").GetDouble() < value && value < plot.GetProperty("max").GetDouble(), key);
        }
    }

    [Fact]
    public async Task SwitchingLabUnits_KeepsTheChartAndHistoryInPlaceFromTheFirstPress()
    {
        await using var context = await NewContextAsync(390, true);
        var athlete = await HistoryAthleteAsync("Benjamin Garden", 45, partial: true);
        var first = athlete["Biomarkers"]![0]!;
        first["Hba1cMmolMol"] = 31.15;
        first["GluMmolL"] = 5.68;
        first["CreatUmolL"] = 89;
        first["VitaminDNmolL"] = 132.2;
        athlete["Biomarkers"]!.AsArray().Add(new JsonObject
        {
            ["Date"] = "2026-03-01", ["Hba1cMmolMol"] = 10.929 * (5.1 - 2.15), ["GluMmolL"] = 83 / 18.016
        });
        await context.AddInitScriptAsync($"window.getSharedAthletes = async () => ([{athlete.ToJsonString()}]);");
        var page = await context.NewPageAsync();
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.NoPreference });
        await page.GotoAsync("/athlete/benjamin-garden", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var row = Row(page, "HbA1c (mmol/mol)");
        await row.GetByRole(AriaRole.Button).PressAsync("Enter");
        await WaitForChartAsync(page);
        var toggle = row.GetByRole(AriaRole.Switch);
        await page.Keyboard.PressAsync("Tab");
        await Expect(toggle).ToBeFocusedAsync();
        await WaitForFiniteAnimationsAsync(page, "#athlete-biomarkers *");
        var table = page.Locator(".result-detail-row:not([hidden]) .biomarker-history-table");
        var stored = await table.Locator("tbody td").AllTextContentsAsync();
        const string positions = """
            el => {
                const canvas = document.querySelector('.result-plot canvas');
                const chart = Chart.getChart(canvas);
                const { x, y } = canvas.getBoundingClientRect();
                return [chart.id, el.closest('.modal-content').scrollTop, x, y,
                    ...chart.getDatasetMeta(0).data.flatMap(point => [point.x, point.y])];
            }
            """;
        // Restarting a fade with offsetWidth used to force a layout per reading.
        await page.EvaluateAsync("""
            () => {
                window.resultWidthReads = 0;
                const width = Object.getOwnPropertyDescriptor(HTMLElement.prototype, 'offsetWidth');
                Object.defineProperty(HTMLElement.prototype, 'offsetWidth', { ...width, get() {
                    if (this.closest('.biomarker-history-table, .result-summary')) window.resultWidthReads++;
                    return width.get.call(this);
                }});
            }
            """);
        var before = await toggle.EvaluateAsync<double[]>(positions);
        await toggle.PressAsync("Space");
        await Expect(toggle).ToBeFocusedAsync();
        await Expect(toggle).ToHaveAttributeAsync("aria-checked", "true");
        // The open keyboard tip must still describe both choices after a switch.
        await Expect(page.Locator("#lwc-tip")).ToHaveTextAsync("mmol/mol ↔ %");
        Assert.Equal(0, await page.EvaluateAsync<int>("() => window.resultWidthReads"));
        await Expect(table.Locator("tbody td")).ToHaveTextAsync(["5.0", "—", "5.1"]);
        await Expect(row.Locator(".biomarker-overview-change")).ToHaveTextAsync("+0.1");
        await Expect(page.Locator(".result-score-cap")).ToHaveTextAsync("Cap 4.5 %");
        await Expect(Row(page, "Glucose (mmol/L)").Locator(".biomarker-overview-current")).ToHaveTextAsync("83");
        await Expect(Row(page, "Creatinine (µmol/L)").Locator(".biomarker-overview-current")).ToHaveTextAsync("1.01");
        await Expect(Row(page, "Vitamin D (nmol/L)").Locator(".biomarker-overview-current")).ToHaveTextAsync("52.88");
        Assert.Equal("0", await page.EvaluateAsync<string>("() => LwcResultUnits.ticks('VitaminDNmolL', 0, 400, 100)[0].label"));
        Assert.Equal(before, await toggle.EvaluateAsync<double[]>(positions));
        await toggle.PressAsync("Enter");
        await Expect(table.Locator("tbody td")).ToHaveTextAsync(stored);
        Assert.Equal(before, await toggle.EvaluateAsync<double[]>(positions));
    }

    [Fact]
    public async Task EveryResult_UsesMeasuredCohortValuesAndHighlightsOnlyTheViewedAthlete()
    {
        await using var context = await NewContextAsync(390, true);
        var first = await HistoryAthleteAsync("Benjamin Garden", 66, partial: true);
        var second = await HistoryAthleteAsync("Valerie Orsoni", 43, partial: false);
        second["Biomarkers"]![0]!.AsObject().Remove("CystatinCMgL");
        await context.AddInitScriptAsync($"window.getSharedAthletes = async () => ({new JsonArray(first, second).ToJsonString()});");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/benjamin-garden", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Expect(Row(page, "Albumin (g/L)")).ToBeVisibleAsync();
        var keys = await page.Locator("#athlete-biomarkers .result-summary").EvaluateAllAsync<string[]>("rows => rows.map(row => row.dataset.measure)");
        Assert.Equal(24, keys.Length);
        foreach (var key in keys)
        {
            await Row(page, key).GetByRole(AriaRole.Button).ClickAsync();
            await WaitForChartAsync(page);
            var chart = await page.EvaluateAsync<JsonElement>("""
                () => { const c = Chart.getChart(document.querySelector('.result-detail-row:not([hidden]) canvas'));
                    return { type: c.config.type, own: c.data.datasets[0].data, others: c.data.datasets[1].data,
                        axis: c.options.scales.x.title.text, datasets: c.data.datasets.length }; }
                """);
            Assert.Equal("scatter", chart.GetProperty("type").GetString());
            Assert.Equal("Chronological age (years)", chart.GetProperty("axis").GetString());
            Assert.Equal(key == "CRP (mg/L)" ? 2 : 1, chart.GetProperty("own").GetArrayLength());
            Assert.Equal(key is "bortz" or "Cystatin C (mg/L)" ? 0 : 1, chart.GetProperty("others").GetArrayLength());
            Assert.Equal(key is "bortz" or "pheno" ? 3 : 2, chart.GetProperty("datasets").GetInt32());
            Assert.All(chart.GetProperty("own").EnumerateArray(), point =>
            {
                Assert.Equal("Benjamin Garden", point.GetProperty("name").GetString());
                Assert.True(point.GetProperty("isAthlete").GetBoolean());
                Assert.True(double.IsFinite(point.GetProperty("x").GetDouble()));
            });
            Assert.All(chart.GetProperty("others").EnumerateArray(), point =>
            {
                Assert.Equal("Valerie Orsoni", point.GetProperty("name").GetString());
                Assert.False(point.GetProperty("isAthlete").GetBoolean());
                Assert.Equal(AlbuminCapTestData.Age, point.GetProperty("x").GetDouble(), 8);
            });
            if (key == "Albumin (g/L)")
            {
                Assert.Equal(66, chart.GetProperty("own")[0].GetProperty("y").GetDouble());
                Assert.Equal(43, chart.GetProperty("others")[0].GetProperty("y").GetDouble());
            }
            if (key == "CRP (mg/L)")
                Assert.Equal(0, chart.GetProperty("own")[1].GetProperty("y").GetDouble());
        }
    }

    [Theory]
    [InlineData(1280, 2, true)]
    [InlineData(390, 2, true)]
    [InlineData(320, 2, true)]
    [InlineData(1280, 16, true)]
    [InlineData(390, 16, true)]
    [InlineData(320, 16, true)]
    [InlineData(390, 16, false)]
    public async Task ClockHistory_ShowsEveryRecordedAgeWithoutWideningTheTable(int width, int count, bool direct)
    {
        await using var context = await NewContextAsync(width, true);
        var athlete = await HistoryAthleteAsync("Benjamin Garden", 43, partial: false);
        var marker = athlete["Biomarkers"]![0]!.DeepClone();
        athlete["Biomarkers"] = new JsonArray(Enumerable.Range(0, count).Select(index =>
        {
            var entry = marker.DeepClone().AsObject();
            entry["Date"] = $"{2010 + index}-01-01";
            entry["AlbGL"] = 43 + index / 10.0;
            return (JsonNode)entry;
        }).ToArray());
        athlete["Biomarkers"]!.AsArray().Add(new JsonObject { ["Date"] = "2026-02-01", ["CrpMgL"] = 0 });
        await context.AddInitScriptAsync($"window.getSharedAthletes = async () => ([{athlete.ToJsonString()}]);");
        var page = await context.NewPageAsync();
        await page.GotoAsync(direct ? "/athlete/benjamin-garden" : "/leaderboard", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        if (!direct) await page.GetByRole(AriaRole.Link, new() { Name = "View stats of Benjamin Garden", Exact = true }).First.ClickAsync();
        foreach (var clock in new[] { "bortz", "pheno" })
        {
            var row = Row(page, clock);
            var readings = row.Locator(".clock-history-reading");
            await Expect(readings).ToHaveCountAsync(count);
            await Expect(readings.First).ToHaveAttributeAsync("data-date", "2010-01-01");
            await Expect(readings.Last).ToHaveAttributeAsync("data-date", $"{2009 + count}-01-01");
            await Expect(row.Locator(".clock-history-reading.is-latest")).ToHaveTextAsync(await row.Locator(".biomarker-overview-current").InnerTextAsync());
            Assert.True(await row.Locator(".clock-history-scroll").EvaluateAsync<bool>("el => { const bounds = el.getBoundingClientRect(); return bounds.height >= 44 && bounds.width >= 44; }"));
            Assert.True(await row.Locator(".clock-history-scroll").EvaluateAsync<bool>("""
                el => { const viewport = el.getBoundingClientRect(); const last = el.querySelector('.is-latest').getBoundingClientRect();
                    return last.left >= viewport.left - 1 && last.right <= viewport.right + 1; }
                """));
            if (count == 2)
                Assert.True(await row.Locator(".clock-history-scroll").EvaluateAsync<bool>("el => el.scrollWidth <= el.clientWidth + 1"));
        }
        Assert.True(await page.Locator("#biomarkerResultList").EvaluateAsync<bool>("el => el.scrollWidth <= el.clientWidth + 1"));
        await SaveReviewScreenshotAsync(page.Locator("#athlete-biomarkers"), $"clock-history-{width}-{count}-{direct}.png");
    }

    [Theory]
    [InlineData(1440, false, false, 100)]
    [InlineData(768, true, false, 100)]
    [InlineData(390, true, true, 100)]
    [InlineData(320, false, false, 100)]
    [InlineData(1440, true, false, 200)]
    [InlineData(768, false, false, 200)]
    [InlineData(390, false, true, 200)]
    [InlineData(320, true, true, 200)]
    public async Task RadarCard_OpensWithTheSameHeaderBandAsItsSiblingCards(int width, bool dark, bool touch, int textPercent)
    {
        await using var context = await NewContextAsync(width, dark, touch: touch);
        var athlete = await HistoryAthleteAsync("Benjamin Garden", 44, partial: false);
        var peer = await HistoryAthleteAsync("Valerie Orsoni", 44, partial: false);
        await context.AddInitScriptAsync($"window.getSharedAthletes = async () => ({new JsonArray(athlete, peer).ToJsonString()});");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/benjamin-garden", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync("() => window.Chart?.getChart(document.getElementById('ageRadarChart')) && document.querySelector('#detailsModal .biomarkers-heading')");
        await page.EvaluateAsync("() => document.fonts.ready");
        var normalTabFontSize = await page.Locator("#ageTabBortz").EvaluateAsync<double>("el => parseFloat(getComputedStyle(el).fontSize)");
        if (textPercent != 100)
            await page.AddStyleTagAsync(new() { Content = $"html {{ font-size:{textPercent}% !important; }}" });

        var layout = await page.EvaluateAsync<double[]>(
            """
            () => {
                const card = document.getElementById('ageVisualization').getBoundingClientRect();
                const band = document.getElementById('ageClockSwitch');
                const bandBox = band.getBoundingClientRect();
                const sibling = document.querySelector('#detailsModal .biomarkers-heading');
                const siblingStyle = getComputedStyle(sibling);
                const bandStyle = getComputedStyle(band);
                const tabs = [...band.querySelectorAll('[role="tab"]:not([hidden])')];
                const tablist = getComputedStyle(band.querySelector('[role="tablist"]'));
                const title = getComputedStyle(sibling.querySelector('h3'));
                return [card.left, card.right, card.top, bandBox.left, bandBox.right, bandBox.top, bandBox.height,
                    sibling.getBoundingClientRect().height,
                    bandStyle.borderBottomWidth === siblingStyle.borderBottomWidth && bandStyle.backgroundColor === siblingStyle.backgroundColor ? 1 : 0,
                    tablist.borderTopWidth === '0px' && tablist.backgroundColor === 'rgba(0, 0, 0, 0)' ? 1 : 0,
                    tabs.length, tabs.every(tab => getComputedStyle(tab).textTransform === title.textTransform
                        && getComputedStyle(tab).fontWeight === title.fontWeight) ? 1 : 0];
            }
            """);
        Assert.True(Math.Abs(layout[3] - layout[0]) <= 2 && Math.Abs(layout[4] - layout[1]) <= 2 && Math.Abs(layout[5] - layout[2]) <= 2,
            $"{width}px: the clock tabs should be the card's full-width header band, not a switch inset in it.");
        if (textPercent == 100)
            Assert.True(Math.Abs(layout[6] - layout[7]) <= 2, $"{width}px: the radar band ({layout[6]:F0}px) should match the sibling cards' bands ({layout[7]:F0}px).");
        Assert.True(layout[8] == 1, $"{width}px: the radar band should share the sibling bands' surface and hairline.");
        Assert.True(layout[9] == 1, $"{width}px: the clock tabs should not sit in their own bordered box.");
        Assert.True(layout[10] == 2 && layout[11] == 1, $"{width}px: both clock tabs should read as card titles.");
        var tabFontSize = await page.Locator("#ageTabBortz").EvaluateAsync<double>("el => parseFloat(getComputedStyle(el).fontSize)");
        Assert.True(tabFontSize >= normalTabFontSize * textPercent / 100 - .1, "The rendered tab text must actually enlarge.");
        var problems = await page.Locator("#ageClockSwitch [role='tab']:not([hidden])").EvaluateAllAsync<string[]>(
            """
            tabs => tabs.flatMap(tab => {
                const bounds = tab.getBoundingClientRect();
                const band = tab.closest('.age-clock-switch').getBoundingClientRect();
                const range = document.createRange(); range.selectNodeContents(tab);
                const problems = [];
                if (bounds.width < 44 || bounds.height < 44) problems.push('target below 44px');
                if (bounds.left < band.left || bounds.right > band.right || bounds.top < band.top || bounds.bottom > band.bottom)
                    problems.push('target escapes header band');
                if ([...range.getClientRects()].some(rect => rect.width > 0 &&
                    (rect.left < bounds.left - 1 || rect.right > bounds.right + 1 || rect.top < bounds.top - 1 || rect.bottom > bounds.bottom + 1)))
                    problems.push('label escapes target');
                return problems.map(problem => `${tab.textContent}: ${problem}`);
            })
            """);
        Assert.True(problems.Length == 0, $"{width}px at {textPercent}%: {string.Join("; ", problems)}");
        Assert.True(await page.Locator("#detailsModal .modal-content").EvaluateAsync<bool>("el => el.scrollWidth <= el.clientWidth + 1"));
        await page.Locator("#ageTabBortz").PressAsync("ArrowRight");
        await Expect(page.Locator("#ageTabPheno")).ToBeFocusedAsync();
        await Expect(page.Locator("#ageTabPheno")).ToHaveAttributeAsync("aria-selected", "true");
        Assert.True(await page.Locator("#ageTabPheno").EvaluateAsync<bool>("el => getComputedStyle(el).outlineStyle !== 'none' && parseFloat(getComputedStyle(el).outlineWidth) >= 2"));
    }

    [Theory]
    [InlineData(1280, true, 100, "UTC")]
    [InlineData(390, false, 100, "America/Los_Angeles")]
    [InlineData(320, true, 200, "America/Los_Angeles")]
    public async Task RadarHistory_SelectsOneCompleteBloodDrawAndRemembersEachClock(int width, bool direct, int textPercent, string timezone)
    {
        await using var context = await NewContextAsync(width, true, timezone);
        var athlete = await HistoryAthleteAsync("Benjamin Garden", 44, partial: false);
        (string Date, double Albumin)[] panels = [("2025-01-01", 50), ("2025-06-01", 38), ("2026-01-01", 44), ("2026-02-01", 45)];
        var markers = new JsonArray(panels.Select(panel =>
        {
            var marker = JsonSerializer.SerializeToNode(AlbuminCapTestData.Marker(panel.Albumin))!.AsObject();
            marker["Date"] = panel.Date;
            return (JsonNode)marker;
        }).ToArray());
        // This panel supports Pheno only; the later partial panel supports neither clock.
        markers[3]!.AsObject().Remove("CystatinCMgL");
        markers.Add(new JsonObject { ["Date"] = "2026-03-01", ["CreatUmolL"] = 80 });
        athlete["Biomarkers"] = markers;
        var peer = await HistoryAthleteAsync("Valerie Orsoni", 44, partial: false);
        await context.AddInitScriptAsync($"window.getSharedAthletes = async () => ({new JsonArray(athlete, peer).ToJsonString()});");
        var page = await context.NewPageAsync();
        await page.GotoAsync(direct ? "/athlete/benjamin-garden" : "/leaderboard", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        if (!direct) await page.GetByRole(AriaRole.Link, new() { Name = "View stats of Benjamin Garden", Exact = true }).First.ClickAsync();
        await page.WaitForFunctionAsync("() => window.Chart?.getChart(document.getElementById('ageRadarChart'))");
        if (textPercent != 100) await page.AddStyleTagAsync(new() { Content = $"html {{ font-size:{textPercent}% !important; }}" });
        var select = page.Locator("#ageResultSelect");
        var chartId = await page.EvaluateAsync<int>("() => Chart.getChart(document.getElementById('ageRadarChart')).id");
        foreach (var clock in new[] { "bortz", "pheno" })
        {
            await page.Locator(clock == "bortz" ? "#ageTabBortz" : "#ageTabPheno").ClickAsync();
            var count = clock == "bortz" ? 3 : 4;
            await Expect(select.Locator("option")).ToHaveCountAsync(count);
            var expected = panels.Take(count).Select(panel =>
            {
                var date = DateTime.ParseExact(panel.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                var age = (date - new DateTime(1980, 1, 1)).TotalDays / 365.2425;
                var values = clock == "bortz" ? AlbuminCapTestData.BortzValues(panel.Albumin) : AlbuminCapTestData.PhenoValues(panel.Albumin);
                values[0] = age;
                return clock == "bortz" ? BortzAgeHelper.CalculateBortzAgeFromRaw(age, values) : PhenoAgeHelper.CalculatePhenoAge(values);
            }).ToArray();
            // Only the third full panel is eligible for the 2026 Bortz ranking.
            // The earlier reports still participate in the all-time Pheno ranking.
            var initialIndex = clock == "bortz" ? 2 : Array.IndexOf(expected, expected.Min());
            await Expect(select).ToHaveValueAsync(initialIndex.ToString(CultureInfo.InvariantCulture));
            string? firstShape = null;
            for (var i = 0; i < count; i++)
            {
                await select.SelectOptionAsync(i.ToString(CultureInfo.InvariantCulture));
                await AssertRadarDrawingBoundsAsync(page);
                await Expect(page.Locator("#ageRadarChart")).ToHaveAttributeAsync("data-result-date", panels[i].Date);
                await Expect(page.Locator("#ageResultDate")).ToHaveAttributeAsync("datetime", panels[i].Date);
                await Expect(page.Locator("#ageRadarCenterBio")).ToHaveTextAsync($"biological age: {expected[i].ToString("F1", CultureInfo.InvariantCulture)}");
                var dateLabel = DateTime.ParseExact(panels[i].Date, "yyyy-MM-dd", CultureInfo.InvariantCulture).ToString("d MMM yyyy", CultureInfo.InvariantCulture);
                await Expect(page.Locator("#ageResultCurrent")).ToHaveTextAsync(dateLabel);
                await Expect(select.Locator("option").Nth(i)).ToHaveTextAsync($"{dateLabel} · {expected[i].ToString("F1", CultureInfo.InvariantCulture)} years");
                var chart = await page.EvaluateAsync<JsonElement>("""
                    () => { const chart = Chart.getChart(document.getElementById('ageRadarChart'));
                        return { id: chart.id, shape: chart.data.datasets[0].data, contributors: chart._radarTooltipContributors.flat() }; }
                    """);
                Assert.Equal(chartId, chart.GetProperty("id").GetInt32());
                Assert.Contains($"Albumin: {panels[i].Albumin} g/L", chart.GetProperty("contributors").EnumerateArray().Select(item => item.GetString()));
                if (i == 0) firstShape = chart.GetProperty("shape").GetRawText();
                if (i == 1) Assert.NotEqual(firstShape, chart.GetProperty("shape").GetRawText());
            }
            await select.SelectOptionAsync("1");
        }
        await page.Locator("#ageTabPheno").PressAsync("ArrowLeft");
        await Expect(page.Locator("#ageTabBortz")).ToBeFocusedAsync();
        await Expect(select).ToHaveValueAsync("1");
        Assert.True(await select.EvaluateAsync<bool>("""
            select => {
                const option = select.selectedOptions[0];
                document.getElementById('ageTabBortz').click();
                return select.selectedOptions[0] === option;
            }
            """), "Reactivating the selected clock must retain the current date option.");
        if (width > 480)
        {
            await page.Locator("#ageResultEarlier").PressAsync("Enter");
            await Expect(select).ToHaveValueAsync("0");
            await Expect(page.Locator("#ageResultEarlier")).ToBeDisabledAsync();
            await Expect(select).ToBeFocusedAsync();
            await page.Locator("#ageResultLater").ClickAsync();
            await Expect(select).ToHaveValueAsync("1");
        }
        await page.Locator("#ageTabBortz").PressAsync("ArrowRight");
        await Expect(page.Locator("#ageTabPheno")).ToBeFocusedAsync();
        await Expect(select).ToHaveValueAsync("1");
        Assert.True(await page.Locator("#ageResultCurrent").EvaluateAsync<bool>("""
            el => { const bounds = el.getBoundingClientRect(); const range = document.createRange(); range.selectNodeContents(el);
                return el.scrollWidth <= el.clientWidth + 1 && [...range.getClientRects()].every(rect => rect.left >= bounds.left - 1 && rect.right <= bounds.right + 1); }
            """));
        Assert.True(await page.Locator("#detailsModal .modal-content").EvaluateAsync<bool>("el => el.scrollWidth <= el.clientWidth + 1"));
        Assert.True(await page.Locator("#ageClockSwitch [role='tab']").EvaluateAllAsync<bool>("""
            tabs => tabs.every(tab => { const range = document.createRange(); range.selectNodeContents(tab);
                return [...range.getClientRects()].length <= 2; })
            """));
        var directory = Environment.GetEnvironmentVariable("LWC_UI_ARTIFACT_DIR");
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
            await page.Locator("#ageTabPheno").EvaluateAsync("el => el.blur()");
            var radar = page.Locator("#ageVisualization");
            await radar.EvaluateAsync("""
                el => { const scroller = el.closest('.modal-content'); scroller.scrollTo({
                    top: scroller.scrollTop + el.getBoundingClientRect().top - scroller.getBoundingClientRect().top - 80,
                    behavior: 'instant' }); }
                """);
            await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
            var bounds = (await radar.BoundingBoxAsync())!;
            var top = Math.Max(0, bounds.Y);
            await page.ScreenshotAsync(new() { Path = Path.Combine(directory, $"radar-history-{width}-{textPercent}.png"),
                Clip = new() { X = Math.Max(0, bounds.X), Y = top, Width = bounds.Width, Height = Math.Min(bounds.Height, page.ViewportSize!.Height - top) } });
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RadarHistory_DoesNotOfferMissingClocksOrSingleResultControls(bool noClock)
    {
        await using var context = await NewContextAsync(390, true);
        var athlete = await HistoryAthleteAsync("Benjamin Garden", 44, partial: false);
        var marker = athlete["Biomarkers"]![0]!.AsObject();
        marker.Remove("CystatinCMgL");
        if (noClock) marker.Remove("GluMmolL");
        await context.AddInitScriptAsync($"window.getSharedAthletes = async () => ([{athlete.ToJsonString()}]);");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/benjamin-garden", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Expect(Row(page, "Albumin (g/L)").GetByRole(AriaRole.Button)).ToBeEnabledAsync();
        if (noClock) await Expect(page.Locator("#ageVisualization")).ToBeHiddenAsync();
        else
        {
            await page.WaitForFunctionAsync("() => window.Chart?.getChart(document.getElementById('ageRadarChart'))");
            await Expect(page.Locator("#ageRadarChart")).ToHaveAttributeAsync("data-clock", "pheno");
            await Expect(page.Locator("#ageResultDate")).ToHaveTextAsync("1 Jan 2026");
            await Expect(page.Locator("#ageResultSelect")).ToBeHiddenAsync();
            await Expect(page.Locator("#ageResultEarlier")).ToBeHiddenAsync();
            await Expect(page.Locator("#ageResultLater")).ToBeHiddenAsync();
        }
        if (noClock) await Expect(page.Locator("#ageClockSwitch")).ToBeHiddenAsync();
        else
        {
            await Expect(page.Locator("#ageTabBortz")).ToBeHiddenAsync();
            await Expect(page.Locator("#ageTabPheno")).ToBeVisibleAsync();
            Assert.Equal("none", await page.Locator("#ageTabPheno").EvaluateAsync<string>("el => getComputedStyle(el).boxShadow"));
        }
        Assert.True(await page.Locator("#ageClockSwitch [role='tab']").EvaluateAllAsync<bool>(
            """
            tabs => tabs.filter(tab => !tab.checkVisibility()).every(tab => {
                tab.focus();
                return document.activeElement !== tab;
            })
            """));
    }

    [Fact]
    public async Task RadarHistory_DateSelectionStillWorksWithoutTheChartLibrary()
    {
        await using var context = await NewContextAsync(390, true);
        await context.RouteAsync("**/js/chart.umd.js*", route => route.FulfillAsync(new() { ContentType = "application/javascript", Body = "" }));
        var athlete = await HistoryAthleteAsync("Benjamin Garden", 44, partial: false);
        var earlier = JsonSerializer.SerializeToNode(AlbuminCapTestData.Marker(50))!.AsObject();
        earlier["Date"] = "2025-01-01";
        athlete["Biomarkers"]!.AsArray().Insert(0, earlier);
        await context.AddInitScriptAsync($"window.getSharedAthletes = async () => ([{athlete.ToJsonString()}]);");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/benjamin-garden", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Expect(page.Locator("#ageRadarFallback")).ToBeVisibleAsync();
        Assert.True(await page.Locator("#ageRadarFallback").EvaluateAsync<bool>("""
            summary => {
                const box = summary.getBoundingClientRect();
                return box.top >= document.getElementById('ageClockSwitch').getBoundingClientRect().bottom
                    && box.bottom <= document.getElementById('ageResultPicker').getBoundingClientRect().top;
            }
            """), "The result should stay between the clocks and date when the chart is unavailable.");
        await Expect(page.Locator("#ageRadarChart")).ToBeHiddenAsync();
        await page.Locator("#ageResultSelect").SelectOptionAsync("1");
        await Expect(page.Locator("#ageResultDate")).ToHaveTextAsync("1 Jan 2026");
        await Expect(page.Locator("#ageRadarFallbackBio")).ToHaveTextAsync($"biological age: {BortzAgeHelper.CalculateBortzAgeFromRaw(AlbuminCapTestData.Age, AlbuminCapTestData.BortzValues(44)).ToString("F1", CultureInfo.InvariantCulture)}");
        await page.Locator("#ageTabPheno").ClickAsync();
        await page.Locator("#ageResultSelect").SelectOptionAsync("1");
        await Expect(page.Locator("#ageRadarFallbackBio")).ToHaveTextAsync($"biological age: {PhenoAgeHelper.CalculatePhenoAge(AlbuminCapTestData.PhenoValues(44)).ToString("F1", CultureInfo.InvariantCulture)}");
    }

    private static async Task SaveReviewScreenshotAsync(ILocator section, string name, ILocator? summaryRow = null)
    {
        var directory = Environment.GetEnvironmentVariable("LWC_UI_ARTIFACT_DIR");
        if (string.IsNullOrWhiteSpace(directory)) return;
        Directory.CreateDirectory(directory);
        if (summaryRow is null) await section.GetByRole(AriaRole.Heading).First.ScrollIntoViewIfNeededAsync();
        else await summaryRow.GetByRole(AriaRole.Button).ScrollIntoViewIfNeededAsync();
        var bounds = (await (summaryRow ?? section).BoundingBoxAsync())!;
        var viewport = section.Page.ViewportSize!;
        var left = Math.Max(0, bounds.X);
        var top = Math.Max(0, bounds.Y);
        await section.Page.ScreenshotAsync(new()
        {
            Path = Path.Combine(directory, name),
            Clip = new() { X = left, Y = top, Width = Math.Min(bounds.Width, viewport.Width - left), Height = Math.Min(500, viewport.Height - top) }
        });
    }

    [Fact]
    public async Task UnavailableChartLibrary_KeepsDatedReadingsAndOffersWorkingRetry()
    {
        await using var context = await NewContextAsync(390, true);
        var allowChart = false;
        await context.RouteAsync("**/js/chart.umd.js*", route => allowChart
            ? route.ContinueAsync()
            : route.AbortAsync());
        var athlete = await HistoryAthleteAsync("Benjamin Garden", 44, partial: false);
        await context.AddInitScriptAsync($"window.getSharedAthletes = async () => ([{athlete.ToJsonString()}]);");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/benjamin-garden", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var marker = Row(page, "Albumin (g/L)").GetByRole(AriaRole.Button);
        await marker.ClickAsync();
        var retry = page.GetByRole(AriaRole.Button, new() { Name = "Retry chart", Exact = true });
        await Expect(retry).ToBeVisibleAsync();
        await Expect(page.Locator(".result-detail-row:not([hidden]) .biomarker-history-table tbody td")).ToHaveTextAsync("44");
        await retry.PressAsync("Enter");
        await Expect(retry).ToBeEnabledAsync();
        await Expect(retry).ToBeFocusedAsync();
        allowChart = true;
        await page.Keyboard.PressAsync("Enter");
        await WaitForChartAsync(page);
        await Expect(retry).ToHaveCountAsync(0);
        await page.Keyboard.PressAsync("Escape");
        await Expect(marker).ToBeFocusedAsync();
        await Expect(marker).ToHaveAttributeAsync("aria-expanded", "false");
    }

    private static async Task WaitForChartAsync(IPage page) => await page.WaitForFunctionAsync("""
        () => { const canvas = document.querySelector('.result-detail-row:not([hidden]) canvas'); return canvas && window.Chart?.getChart(canvas); }
        """);

    private static async Task HoverPointAsync(IPage page, int dataset, int point, bool touch = false)
    {
        var canvas = page.Locator(".result-detail-row:not([hidden]) canvas");
        await canvas.ScrollIntoViewIfNeededAsync();
        var position = await canvas.EvaluateAsync<double[]>("""
            (canvas, indexes) => { const c = Chart.getChart(canvas); const point = c.getDatasetMeta(indexes[0]).data[indexes[1]];
                const r = canvas.getBoundingClientRect(); return [r.left + point.x + 3, r.top + point.y + 2]; }
            """, new[] { dataset, point });
        if (touch) await page.Touchscreen.TapAsync((float)position[0], (float)position[1]);
        else await page.Mouse.MoveAsync((float)position[0], (float)position[1]);
    }

    [Theory]
    [InlineData(1440, false)]
    [InlineData(768, false)]
    [InlineData(390, true)]
    [InlineData(320, true)]
    public async Task ResultsOverTime_KeepsShortBiomarkersCompactAndLetsLongLabelsWrap(int width, bool touch)
    {
        await using var context = await NewContextAsync(width, dark: true, touch: touch);
        var athlete = await HistoryAthleteAsync("Benjamin Garden", 66, partial: true);
        await context.AddInitScriptAsync($"window.getSharedAthletes = async () => ([{athlete.ToJsonString()}]);");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/benjamin-garden", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Expect(Row(page, "bortz").GetByRole(AriaRole.Button)).ToBeEnabledAsync();
        await page.EvaluateAsync("() => document.fonts.ready");
        await page.Locator("#athlete-biomarkers .result-summary:not(.result-clock)").First.ScrollIntoViewIfNeededAsync();

        var problems = await page.EvaluateAsync<string[]>(
            """
            () => {
                const problems = [];
                const biomarkers = [...document.querySelectorAll('#athlete-biomarkers .result-summary:not(.result-clock)')];
                const clock = document.querySelector('#athlete-biomarkers .result-summary.result-clock');
                if (!biomarkers.length) return ['no biomarker rows'];
                for (const row of biomarkers) {
                    const button = row.querySelector('button');
                    const range = document.createRange();
                    range.selectNodeContents(button.firstChild);
                    const name = range.getBoundingClientRect();
                    const unit = row.querySelector('.biomarker-history-unit').getBoundingClientRect();
                    const label = button.firstChild.textContent.trim();
                    const bounds = button.getBoundingClientRect();
                    if (bounds.height < 44 || bounds.width < 44) problems.push(`${label}: target below 44px`);
                    range.selectNodeContents(button);
                    const cell = button.closest('th').getBoundingClientRect();
                    if ([...range.getClientRects()].some(rect => rect.width > 0 && (rect.left < cell.left - 1 || rect.right > cell.right + 1 || rect.top < bounds.top - 1 || rect.bottom > bounds.bottom + 1)))
                        problems.push(`${label}: label escapes its target or cell`);
                    // These short labels fit even at 320px. Character count alone cannot predict the width of other labels.
                    if (['ALP', 'ALT', 'CRP'].includes(label)) {
                        if (row.getBoundingClientRect().height > 56) problems.push(`${label}: short row lost its compact layout`);
                        if (Math.abs(unit.bottom - name.bottom) > 4 || unit.left < name.right) problems.push(`${label}: unit is not beside its name`);
                    }
                }
                const size = row => parseFloat(getComputedStyle(row.querySelector('.biomarker-overview-current')).fontSize);
                if (size(clock) <= size(biomarkers[0])) problems.push('clocks no longer lead the biomarkers');
                if (clock.getBoundingClientRect().height <= biomarkers[0].getBoundingClientRect().height) problems.push('clock rows lost their room');
                return problems;
            }
            """);
        Assert.True(problems.Length == 0, $"{width}px: {string.Join("; ", problems)}");
    }

    [Theory]
    [InlineData(1440, true, true)]
    [InlineData(768, false, false)]
    [InlineData(390, true, false)]
    [InlineData(390, false, true)]
    [InlineData(320, true, true)]
    [InlineData(320, false, false)]
    public async Task ResultsOverTime_EnlargesRealTextAndKeepsEachRowsContentAssociated(int width, bool direct, bool dark)
    {
        await using var context = await NewContextAsync(width, dark, touch: width <= 390);
        var athlete = await HistoryAthleteAsync("Benjamin Garden", 66, partial: true);
        await context.AddInitScriptAsync($"window.getSharedAthletes = async () => ([{athlete.ToJsonString()}]);");
        var page = await context.NewPageAsync();
        await page.GotoAsync(direct ? "/athlete/benjamin-garden" : "/about", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        if (!direct)
        {
            await page.WaitForFunctionAsync("() => typeof window.openAthleteModalBySlug === 'function'");
            await page.EvaluateAsync("() => window.openAthleteModalBySlug('benjamin-garden')");
        }
        await Expect(Row(page, "bortz").GetByRole(AriaRole.Button)).ToBeEnabledAsync();
        await page.EvaluateAsync("() => document.fonts.ready");

        var normal = await ResultTextMetricsAsync(page);
        await page.AddStyleTagAsync(new() { Content = "html { font-size:200% !important; }" });
        // Wait for actual layout and font growth, not merely a matching declaration.
        await page.WaitForFunctionAsync("() => parseFloat(getComputedStyle(document.querySelector('#athlete-biomarkers .biomarker-overview-current')).fontSize) > 30");
        var enlarged = await ResultTextMetricsAsync(page);
        Assert.Equal(normal.Length, enlarged.Length);
        for (var index = 0; index < normal.Length; index++)
        {
            Assert.Equal(normal[index].Key, enlarged[index].Key);
            Assert.Equal(normal[index].Content, enlarged[index].Content);
            Assert.True(enlarged[index].NameSize >= normal[index].NameSize * 1.9, enlarged[index].Key);
            Assert.True(enlarged[index].UnitSize >= normal[index].UnitSize * 1.9, enlarged[index].Key);
            Assert.True(enlarged[index].ValueSize >= normal[index].ValueSize * 1.9, enlarged[index].Key);
        }
        Assert.Contains(enlarged, row => row.Height > normal.Single(previous => previous.Key == row.Key).Height + 20);

        var problems = await page.Locator("#athlete-biomarkers .result-summary").EvaluateAllAsync<string[]>("""
            rows => rows.flatMap(row => {
                const problems = [];
                const button = row.querySelector('button');
                const bounds = button.getBoundingClientRect();
                if (bounds.width < 44 || bounds.height < 44) problems.push('target below 44px');
                for (const element of [button, row.querySelector('.biomarker-overview-current'), row.querySelector('.biomarker-overview-history svg')].filter(Boolean)) {
                    const cell = element.closest('th,td').getBoundingClientRect();
                    const range = document.createRange();
                    range.selectNodeContents(element);
                    const rects = element.tagName.toLowerCase() === 'svg' ? [element.getBoundingClientRect()] : [...range.getClientRects()];
                    if (rects.some(rect => rect.width > 0 && (rect.left < cell.left - 1 || rect.right > cell.right + 1 || rect.top < cell.top - 1 || rect.bottom > cell.bottom + 1)))
                        problems.push('content escapes its own cell');
                    if (element === button && rects.some(rect => rect.width > 0 && (rect.top < bounds.top - 1 || rect.bottom > bounds.bottom + 1)))
                        problems.push('label clipped by its button');
                }
                return problems.map(problem => `${row.dataset.measure}: ${problem}`);
            })
            """);
        Assert.True(problems.Length == 0, $"{width}px: {string.Join("; ", problems)}");
        // The narrow enlarged table may pan horizontally, while the dialog itself stays within its viewport.
        Assert.True(await page.Locator("#detailsModal .modal-content").EvaluateAsync<bool>("el => el.scrollWidth <= el.clientWidth + 1"));
        var albumin = Row(page, "Albumin (g/L)").GetByRole(AriaRole.Button);
        await albumin.PressAsync("Enter");
        await Expect(albumin).ToHaveAttributeAsync("aria-expanded", "true");
        await Expect(page.Locator(".result-detail-row:not([hidden]) .biomarker-history-table tbody td")).ToHaveTextAsync(["66", "—"]);
        await albumin.PressAsync("Escape");
        await Expect(albumin).ToBeFocusedAsync();
        await Expect(albumin).ToHaveAttributeAsync("aria-expanded", "false");
    }

    private sealed class ResultTextMetrics
    {
        public string Key { get; set; } = "";
        public string Content { get; set; } = "";
        public double NameSize { get; set; }
        public double UnitSize { get; set; }
        public double ValueSize { get; set; }
        public double Height { get; set; }
    }

    private static Task<ResultTextMetrics[]> ResultTextMetricsAsync(IPage page) =>
        page.Locator("#athlete-biomarkers .result-summary").EvaluateAllAsync<ResultTextMetrics[]>("""
            rows => rows.map(row => ({
                Key: row.dataset.measure,
                Content: row.textContent,
                NameSize: parseFloat(getComputedStyle(row.querySelector('button')).fontSize),
                UnitSize: parseFloat(getComputedStyle(row.querySelector('.biomarker-history-unit')).fontSize),
                ValueSize: parseFloat(getComputedStyle(row.querySelector('.biomarker-overview-current')).fontSize),
                Height: row.getBoundingClientRect().height
            }))
            """);

    private static ILocator Row(IPage page, string key) => page.Locator($"#athlete-biomarkers tr[data-measure='{key}']");

    [Theory]
    [InlineData(1440, false, 140)]
    [InlineData(1024, true, 140)]
    [InlineData(390, true, 88)]
    public async Task ProfileRadar_FillsItsCardInsteadOfFloatingInASquare(int width, bool dark, double minimumRadius)
    {
        await using var context = await NewContextAsync(width, dark, touch: width < 600);
        var athlete = await HistoryAthleteAsync("Benjamin Garden", 44, partial: false);
        var peer = await HistoryAthleteAsync("Valerie Orsoni", 44, partial: false);
        await context.AddInitScriptAsync($"window.getSharedAthletes = async () => ({new JsonArray(athlete, peer).ToJsonString()});");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/benjamin-garden", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync("() => window.Chart?.getChart(document.getElementById('ageRadarChart'))?.scales?.r?.drawingArea > 0");
        await page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");

        var layout = await page.EvaluateAsync<double[]>(
            """
            () => {
                const chart = Chart.getChart(document.getElementById('ageRadarChart'));
                const wrapper = document.getElementById('ageRadarWrapper').getBoundingClientRect();
                const card = document.getElementById('ageVisualization').getBoundingClientRect();
                return [chart.scales.r.drawingArea, wrapper.width, wrapper.height, wrapper.left, wrapper.right, card.left, card.right,
                    document.documentElement.scrollWidth, innerWidth];
            }
            """);
        Assert.True(layout[0] >= minimumRadius, $"{width}px: the radar web is only {layout[0]:F0}px in radius; it should be at least {minimumRadius}px.");
        if (width >= 769)
            Assert.True(layout[2] <= layout[1] * 0.75, $"{width}px: the radar well should be landscape, not a {layout[1]:F0}x{layout[2]:F0} square.");
        Assert.True(layout[3] >= layout[5] && layout[4] <= layout[6], $"{width}px: the radar should stay inside its card.");
        Assert.True(layout[7] <= layout[8], $"{width}px: the page scrolls sideways ({layout[7]} > {layout[8]}).");
        await AssertRadarDrawingBoundsAsync(page);
    }

    [Theory]
    [InlineData(320, 640, true, 100)]
    [InlineData(390, 844, false, 100)]
    [InlineData(768, 1024, true, 100)]
    [InlineData(768, 1024, true, 200)]
    [InlineData(1440, 900, false, 100)]
    public async Task ProfileRadar_SitsOnTheCardsCentreLineAtOneSizeFromTabletUp(int width, int height, bool dark, int textPercent)
    {
        await using var context = await NewContextAsync(width, dark, touch: width < 600);
        var athlete = await HistoryAthleteAsync("Benjamin Garden", 44, partial: false);
        var peer = await HistoryAthleteAsync("Valerie Orsoni", 44, partial: false);
        await context.AddInitScriptAsync($"window.getSharedAthletes = async () => ({new JsonArray(athlete, peer).ToJsonString()});");
        var page = await context.NewPageAsync();
        await page.SetViewportSizeAsync(width, height);
        await page.GotoAsync("/athlete/benjamin-garden", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        if (textPercent != 100)
        {
            await page.EvaluateAsync("size => document.documentElement.style.fontSize = size", $"{textPercent}%");
            await Expect(page.Locator("html")).ToHaveCSSAsync("font-size", "32px");
        }
        await page.WaitForFunctionAsync("() => window.Chart?.getChart(document.getElementById('ageRadarChart'))?.scales?.r?.drawingArea > 0");
        await page.EvaluateAsync("() => document.fonts.ready");

        foreach (var clock in new[] { "Pheno", "Bortz" })
        {
            await page.Locator($"#ageTab{clock}").ClickAsync();
            var problems = await page.EvaluateAsync<string[]>(
                """
                () => {
                    const chart = Chart.getChart(document.getElementById('ageRadarChart'));
                    const scale = chart.scales.r;
                    const card = document.getElementById('ageVisualization').getBoundingClientRect();
                    const canvas = chart.canvas.getBoundingClientRect();
                    const problems = [];
                    // The long side names ("Inflammation") must not push the web off the line the date and figure share.
                    const offset = canvas.left + scale.xCenter - (card.left + card.width / 2);
                    if (Math.abs(offset) > 1.5) problems.push(`the web sits ${offset.toFixed(1)}px off the card's centre line`);
                    // A tablet card is wider than a desktop one; the dial must not balloon past the desktop size.
                    if (innerWidth > 480 && scale.drawingArea > 160) problems.push(`the web's radius grows to ${scale.drawingArea}px`);
                    // Each axis paints its own name and the real percentile after fitting.
                    chart.data.labels.forEach((name, index) => {
                        const lines = scale._pointLabels[index];
                        const painted = lines.slice(0, -1).join(' ');
                        if (painted.replace(/\s+/g, '') !== name.replace(/\s+/g, '')) problems.push(`${name} paints as ${JSON.stringify(lines)}`);
                        if (lines.at(-1) !== String(chart.data.datasets[0].data[index])) problems.push(`${name} shows ${lines.at(-1)}`);
                    });
                    return problems;
                }
                """);
            Assert.True(problems.Length == 0, $"{width}px {clock}: {string.Join("; ", problems)}");
            await AssertRadarDrawingBoundsAsync(page);
        }
    }

    [Theory]
    [InlineData(700, 400, false)]
    [InlineData(760, 480, true)]
    [InlineData(844, 390, false)]
    public async Task ProfileRadar_ShortLandscapeKeepsTheChartWithinOneScreen(int width, int height, bool dark)
    {
        await using var context = await NewContextAsync(width, dark, touch: true);
        var athlete = await HistoryAthleteAsync("Benjamin Garden", 44, partial: false);
        var peer = await HistoryAthleteAsync("Valerie Orsoni", 44, partial: false);
        await context.AddInitScriptAsync($"window.getSharedAthletes = async () => ({new JsonArray(athlete, peer).ToJsonString()});");
        var page = await context.NewPageAsync();
        await page.SetViewportSizeAsync(width, height);
        await page.GotoAsync("/athlete/benjamin-garden", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync("() => window.Chart?.getChart(document.getElementById('ageRadarChart'))?.scales?.r?.drawingArea > 0");
        var layout = await page.EvaluateAsync<double[]>(
            """
            () => {
                const wrapper = document.getElementById('ageRadarWrapper').getBoundingClientRect();
                const card = document.getElementById('ageVisualization').getBoundingClientRect();
                const chart = Chart.getChart(document.getElementById('ageRadarChart'));
                return [wrapper.height, wrapper.left, wrapper.right, card.left, card.right,
                    chart.scales.r.drawingArea, document.documentElement.scrollWidth, innerWidth, innerHeight];
            }
            """);
        Assert.True(layout[0] <= Math.Min(280, layout[8] * 0.7) + 1,
            $"{width}x{height}: the radar is {layout[0]}px tall and takes over the short dialog.");
        Assert.True(layout[1] >= layout[3] && layout[2] <= layout[4], "The radar must remain inside its card.");
        Assert.True(layout[5] >= 50, "The bounded chart must still render a readable radar.");
        Assert.True(layout[6] <= layout[7], "The profile must not scroll sideways.");
        await AssertRadarDrawingBoundsAsync(page);
    }

    [Fact]
    public async Task ProfileRadar_HiddenOpenResizeClockSwitchAndReopenKeepFreshGeometry()
    {
        await using var context = await NewContextAsync(390, dark: true, touch: true);
        var athlete = await HistoryAthleteAsync("Benjamin Garden", 44, partial: false);
        var peer = await HistoryAthleteAsync("Valerie Orsoni", 44, partial: false);
        await context.AddInitScriptAsync($"window.getSharedAthletes = async () => ({new JsonArray(athlete, peer).ToJsonString()});");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
        var opener = page.GetByRole(AriaRole.Link, new() { Name = "View stats of Benjamin Garden", Exact = true }).First;
        await opener.ClickAsync();
        await AssertRadarDrawingBoundsAsync(page);
        // Hold the presentation transform at an intermediate clock fold while the layout narrows.
        var wrapper = page.Locator("#ageRadarWrapper");
        await wrapper.EvaluateAsync("el => el.style.transform = 'scale(.85)'");
        await page.SetViewportSizeAsync(320, 844);
        await page.WaitForFunctionAsync("() => Chart.getChart(document.getElementById('ageRadarChart')).width < 300");
        await wrapper.EvaluateAsync("""
            async el => {
                await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                el.style.removeProperty('transform');
            }
            """);
        Assert.True(await wrapper.EvaluateAsync<bool>("""
            el => Math.abs(Chart.getChart(el.querySelector('canvas')).width - el.clientWidth) <= 1
            """), "After a clock fold the web must match the resized canvas's layout width.");
        foreach (var (width, height) in new[] { (390, 844), (700, 400), (1440, 600), (320, 720) })
        {
            await page.SetViewportSizeAsync(width, height);
            foreach (var clock in new[] { "#ageTabPheno", "#ageTabBortz" })
            {
                await page.Locator(clock).ClickAsync();
                await AssertRadarDrawingBoundsAsync(page);
            }
        }
        await page.Locator("#closeAthleteDetailsModal").ClickAsync();
        await Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
        await opener.ClickAsync();
        await AssertRadarDrawingBoundsAsync(page);
    }

    private static async Task AssertRadarDrawingBoundsAsync(IPage page)
    {
        await page.EvaluateAsync("() => document.fonts.ready");
        await page.WaitForFunctionAsync("""
            () => {
                const chart = window.Chart?.getChart(document.getElementById('ageRadarChart'));
                if (!chart?.scales?.r?.drawingArea) return false;
                const rect = chart.canvas.getBoundingClientRect();
                return Math.abs(chart.width - rect.width) <= 1 && Math.abs(chart.height - rect.height) <= 1;
            }
            """);
        var problems = await page.EvaluateAsync<string[]>("""
            () => {
                const chart = Chart.getChart(document.getElementById('ageRadarChart'));
                const scale = chart.scales.r;
                const problems = [];
                const inside = (left, top, right, bottom) =>
                    left >= -1 && top >= -1 && right <= chart.width + 1 && bottom <= chart.height + 1;
                chart.data.labels.forEach((label, index) => {
                    const box = scale.getPointLabelPosition(index);
                    if (!inside(box.left, box.top, box.right, box.bottom)) problems.push(`${label}: label box clipped`);
                    // Measure the current font's painted glyphs, not just the chart's fitting rectangle.
                    const item = scale._pointLabelItems[index];
                    const font = Chart.helpers.toFont(scale.options.pointLabels.setContext(scale.getPointLabelContext(index)).font);
                    const ctx = chart.ctx;
                    ctx.save();
                    ctx.font = font.string;
                    ctx.textAlign = item.textAlign;
                    ctx.textBaseline = 'middle';
                    const glyph = ctx.measureText(label);
                    const baseline = item.y + font.lineHeight / 2;
                    if (!inside(item.x - glyph.actualBoundingBoxLeft, baseline - glyph.actualBoundingBoxAscent,
                        item.x + glyph.actualBoundingBoxRight, baseline + glyph.actualBoundingBoxDescent))
                        problems.push(`${label}: painted glyphs clipped`);
                    ctx.restore();
                });
                const ratio = chart.currentDevicePixelRatio;
                if (Math.abs(chart.canvas.width - chart.width * ratio) > 1 ||
                    Math.abs(chart.canvas.height - chart.height * ratio) > 1) problems.push('canvas backing resolution is stale');
                if (scale.min !== 0 || scale.max !== 100 || scale.options.ticks.stepSize !== 20)
                    problems.push('percentile scale changed');
                return problems;
            }
            """);
        Assert.True(problems.Length == 0, string.Join("; ", problems));
    }

    private async Task<IBrowserContext> NewContextAsync(int width, bool dark, string timezone = "UTC", bool touch = false)
    {
        var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), ViewportSize = new() { Width = width, Height = 900 },
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light, Locale = "en-GB", TimezoneId = timezone, ReducedMotion = ReducedMotion.Reduce,
            HasTouch = touch, IsMobile = touch
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.AddInitScriptAsync("localStorage.setItem('gmaSkipAll', 'true');");
        return context;
    }

    private async Task<JsonObject> HistoryAthleteAsync(string name, double albumin, bool partial)
    {
        using var client = App.CreateClient();
        var athletes = (await client.GetFromJsonAsync<JsonArray>("/api/data/athletes"))!;
        var athlete = athletes.Single(item => item?["Name"]?.GetValue<string>() == name)!.DeepClone().AsObject();
        athlete["DateOfBirth"] = JsonSerializer.SerializeToNode(AlbuminCapTestData.DateOfBirth);
        athlete["Biomarkers"] = new JsonArray(JsonSerializer.SerializeToNode(AlbuminCapTestData.Marker(albumin)));
        if (partial) athlete["Biomarkers"]!.AsArray().Add(new JsonObject { ["Date"] = "2026-02-01", ["CrpMgL"] = 0 });
        return athlete;
    }
}
