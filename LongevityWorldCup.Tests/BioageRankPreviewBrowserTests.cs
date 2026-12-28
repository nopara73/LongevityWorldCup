using LongevityWorldCup.Website.Business;
using Microsoft.Playwright;
using System.Text.Json.Nodes;
using System.Text.Json;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadA)]
public sealed class BioageRankPreviewBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData("pheno", "alpha", "Glucose", "Creatinine")]
    [InlineData("bortz", "bravo", "Creatinine", "Glucose")]
    public async Task BloodworkMatch_ScalesDifferencesWithinTheSelectedClock(
        string clock, string expected, string closest, string widest)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync($"/{clock}-age");
        await page.WaitForFunctionAsync("() => Boolean(window.LwcBioAgeRankPreview)");
        // Raw units would favor Bravo on both clocks. Alpha is closest after scaling
        // creatinine and glucose, until Bortz also considers the two liver enzymes.
        await page.EvaluateAsync("""
            clock => {
                fillFakeData();
                const {values} = window.LwcBioageFlow.readMeasuredPanel(clock, 60);
                const athlete = (name, creat, glucose, enzymes = 0) => ({
                    Name: name, AthleteSlug: name, DateOfBirth: {Year: 1966, Month: 2, Day: 2},
                    Biomarkers: [{ ...values, Date: '2026-02-02',
                        CreatUmolL: values.CreatUmolL + creat, GluMmolL: values.GluMmolL + glucose,
                        AltUL: (values.AltUL ?? 22) + enzymes, GgtUL: (values.GgtUL ?? 25) + enzymes }]
                });
                window.getSharedAthletes = async () => [
                    athlete('alpha', 20, 0.1, 30), athlete('bravo', 0, 1), athlete('charlie', 100, 0)
                ];
                for (const field of document.querySelectorAll('input,select'))
                    field.dispatchEvent(new Event('input', {bubbles:true}));
            }
            """, clock);
        await page.Locator("#lwcToStep2Btn").ClickAsync();
        var match = page.Locator(".bloodwork-match");
        await Assertions.Expect(match.Locator("a")).ToHaveAttributeAsync("href", $"/athlete/{expected}");
        var markers = match.Locator("tbody th");
        await Assertions.Expect(markers.First).ToContainTextAsync(closest);
        await Assertions.Expect(markers.Last).ToContainTextAsync(widest);

        // A returning athlete gets one preview position. Their published panel
        // still belongs to the comparison field, but cannot be their own match.
        await page.EvaluateAsync("""
            async clock => {
                const {values} = window.LwcBioageFlow.readMeasuredPanel(clock, 60);
                const field = await window.getSharedAthletes();
                const current = { ...field[0], Name: 'Returning', AthleteSlug: 'current_athlete',
                    Biomarkers: [{ ...values, Date: '2026-02-02' }] };
                window.getSharedAthletes = async () => [current, ...field];
                await window.LwcBioAgeRankPreview.render(clock + 'AgeRankPreview', {
                    clock, measurements: values, ageReduction: 1000, dateOfBirth: new Date(1966, 1, 2),
                    updating: { Name: 'Previous name', AthleteSlug: 'Current-Athlete' }
                });
            }
            """, clock);
        await Assertions.Expect(page.Locator(".bioage-rank-meta")).ToContainTextAsync("4 of 4");
        await Assertions.Expect(match.Locator("a")).ToHaveAttributeAsync("href", $"/athlete/{expected}");
        await Assertions.Expect(match.Locator("details")).ToContainTextAsync("all 4");
    }

    [Theory]
    [InlineData("pheno")]
    [InlineData("bortz")]
    public async Task FlagInvitation_CalculatorAndEditedApplicationMatchTheScoredTrio(string clock)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        using var client = App.CreateClient();
        var field = JsonNode.Parse(await client.GetStringAsync("/api/data/athletes"))!.AsArray();

        // Keep the real competitors and panels but guarantee a pair even as today's teams qualify.
        var pair = new PublicLeaderboardSnapshot(field, DateTime.UtcNow.Date).Athletes
            .Where(a => a.IsPro && a.Stats.LowestPhenoAgeDateUtc.HasValue).Take(2).ToArray();
        Assert.Equal(2, pair.Length);
        foreach (var athlete in pair) athlete.Source["Flag"] = "Test Pair";
        var before = field.ToJsonString();
        await page.RouteAsync("**/api/data/athletes*", route => route.FulfillAsync(new()
            { ContentType = "application/json", Body = before }));
        await page.RouteAsync("**/api/data/flags", route => route.FulfillAsync(new()
            { ContentType = "application/json", Body = """["Test Pair","Open Country"]""" }));

        await page.GotoAsync($"/league/{clock}?group=flags");
        var seat = page.Locator("#flag-team-test-pair .flag-seat");
        await Assertions.Expect(seat).ToHaveAttributeAsync("href", $"/{clock}-age?team=Test%20Pair");
        var search = page.Locator("#athleteSearch");
        await search.FillAsync("Open Country");
        await Assertions.Expect(page.Locator(".flag-first a")).ToHaveAttributeAsync("href", $"/{clock}-age?team=Open%20Country");
        await search.ClearAsync();
        await page.Locator("#flag-team-test-pair summary").ClickAsync();
        await seat.ClickAsync();
        await Assertions.Expect(page.Locator(".flag-invitation")).ToContainTextAsync("Test Pair");
        await page.EvaluateAsync("""
            () => {
                fillFakeData();
                for (const field of document.querySelectorAll('input,select'))
                    field.dispatchEvent(new Event('input', {bubbles:true}));
            }
            """);
        await page.Locator("#lwcToStep2Btn").ClickAsync();
        var preview = page.Locator($".bioage-rank-preview .flag-impact-row[data-clock='{clock}']");
        await Assertions.Expect(preview).ToBeVisibleAsync();
        var projected = await preview.GetAttributeAsync("data-rank");
        // A navigation that leaves the calculator open must still carry the invitation on retry.
        await page.RouteAsync("**/apply?team=*", route => route.FulfillAsync(new() { Status = 204 }), new() { Times = 1 });
        await page.RunAndWaitForResponseAsync(() => page.Locator("#continueButton").ClickAsync(),
            response => response.Request.IsNavigationRequest && response.Status == 204);
        await page.Locator("#continueButton").ClickAsync();
        var flag = page.Locator("#flag");
        await Assertions.Expect(flag).ToHaveValueAsync("Test Pair");

        var panel = JsonNode.Parse(await page.EvaluateAsync<string>("sessionStorage.getItem('biomarkerData')"))!.AsObject();
        panel["Name"] = "New entrant";
        panel["AthleteSlug"] = "new-entrant";
        panel["Flag"] = "Test Pair";
        field.Add(panel);
        var scored = new PublicLeaderboardSnapshot(field, DateTime.UtcNow.Date);
        var actual = FlagLeaderboard.Build(scored.Athletes, clock).Single(t => t.Flag.Name == "Test Pair");
        Assert.NotNull(actual.Rank);
        Assert.Equal(actual.Rank.ToString(), projected);
        await Assertions.Expect(page.Locator($"#flagImpact [data-clock='{clock}']"))
            .ToHaveAttributeAsync("data-rank", projected!);
        await flag.FillAsync("Open Country");
        await flag.PressAsync("Tab");
        await Assertions.Expect(page.Locator("#flagImpact")).ToContainTextAsync("1/3");
        await page.ReloadAsync();
        await Assertions.Expect(flag).ToHaveValueAsync("Open Country");
        await Assertions.Expect(page.Locator("#flagImpact .flag-impact-row")).ToHaveCountAsync(1);

        // Revisiting the calculator to correct a reading must not reapply the original invitation.
        await page.GoBackAsync();
        await page.Locator("#wbc").FillAsync("6.2");
        await page.Locator("#wbc").PressAsync("Tab");
        await page.Locator("#continueButton").ClickAsync();
        await Assertions.Expect(flag).ToHaveValueAsync("Open Country");
        await Assertions.Expect(page.Locator("#flagImpact")).ToContainTextAsync("1/3");
    }

    [Theory]
    [InlineData("/pheno-age", "phenoAgeRankPreview", "pheno", false)]
    [InlineData("/bortz-age", "bortzAgeRankPreview", "bortz", false)]
    [InlineData("/pheno-age", "phenoAgeRankPreview", "pheno", true)]
    [InlineData("/bortz-age", "bortzAgeRankPreview", "bortz", true)]
    public async Task RankPreview_ImmediateResultAndStaleRevealCannotChangeANewerState(
        string path, string target, string clock, bool clear)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            ReducedMotion = ReducedMotion.NoPreference
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await BioageFlowBrowserTests.OpenCalculatorForResultRevealAsync(page, path);
        await page.WaitForFunctionAsync("() => Boolean(window.LwcBioAgeRankPreview)");
        var observed = await page.EvaluateAsync<JsonElement>(
            """
            async ({target, clock, clear}) => {
                const athletes = await fetch('/api/data/athletes').then(response => response.json());
                window.getSharedAthletes = () => Promise.resolve(athletes);
                const nativeTimeout = window.setTimeout;
                const completions = [];
                window.setTimeout = (callback, delay, ...args) => {
                    if (delay === 1600) { completions.push(callback); return 0; }
                    return nativeTimeout.call(window, callback, delay, ...args);
                };
                try {
                    const options = {clock, ageReduction: -1000, dateOfBirth: new Date(1980, 0, 1)};
                    await window.LwcBioAgeRankPreview.render(target, options);
                    const element = document.getElementById(target);
                    const shownNumber = element.querySelector('.bioage-rank-number');
                    const immediate = {number: shownNumber.textContent,
                        busy: element.getAttribute('aria-busy')};
                    if (!completions.length) throw new Error('The first reveal must have a pending completion.');
                    let release;
                    window.getSharedAthletes = () => new Promise(resolve => release = resolve);
                    // A changed result updates the shown rows in place; a cleared one starts over.
                    if (clear) window.LwcBioAgeRankPreview.clear(target);
                    const pending = window.LwcBioAgeRankPreview.render(target, {...options, ageReduction: 4});
                    const finishOldReveal = completions.shift();
                    const result = {immediate, busy: element.getAttribute('aria-busy'), hidden: element.hidden,
                        loading: !!element.querySelector('.bioage-rank-loading')};
                    release([]);
                    await pending;
                    result.kept = element.querySelector('.bioage-rank-number') === shownNumber;
                    result.score = element.querySelector('.current .bioage-rank-row-score').textContent;
                    result.revealingBefore = element.classList.contains('bioage-rank-revealing');
                    finishOldReveal();
                    result.revealingAfter = element.classList.contains('bioage-rank-revealing');
                    return result;
                } finally { window.setTimeout = nativeTimeout; }
            }
            """, new { target, clock, clear });
        Assert.Equal("true", observed.GetProperty("busy").GetString());
        Assert.False(observed.GetProperty("hidden").GetBoolean());
        Assert.Equal(clear, observed.GetProperty("loading").GetBoolean());
        Assert.Equal("#1", observed.GetProperty("immediate").GetProperty("number").GetString());
        Assert.Equal("false", observed.GetProperty("immediate").GetProperty("busy").GetString());
        Assert.Equal(!clear, observed.GetProperty("kept").GetBoolean());
        Assert.Equal("+4.0y", observed.GetProperty("score").GetString());
        // Only a fresh preview plays the reveal, and the first reveal's end cannot cut it short.
        Assert.Equal(clear, observed.GetProperty("revealingBefore").GetBoolean());
        Assert.Equal(clear, observed.GetProperty("revealingAfter").GetBoolean());
    }

    [Theory]
    [InlineData("/pheno-age", "phenoAgeRankPreview", "pheno")]
    [InlineData("/bortz-age", "bortzAgeRankPreview", "bortz")]
    public async Task RankPreview_RetryRecoversWithoutNestedLiveRegionsOrStaleState(string path, string target, string clock)
    {
        var app = App;
        var browser = Browser;
        await using var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = app.BaseAddress.ToString(),
            Locale = "en-US",
            ViewportSize = new ViewportSize { Width = 390, Height = 844 }
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.PageError += (_, error) => errors.Add(error);
        await BioageFlowBrowserTests.OpenCalculatorForResultRevealAsync(page, path);
        await page.WaitForFunctionAsync("() => Boolean(window.LwcBioAgeRankPreview)");
        await page.Clock.InstallAsync();
        await page.EvaluateAsync(
            """
            ({target, clock}) => {
                document.documentElement.style.fontSize = '200%';
                document.body.classList.add('bioage-result-ready');
                document.querySelector('.bioageform[id$="AgeResult"]')?.classList.add('show');
                // Neither a stalled response body nor its automatic retry should
                // leave the rank preview busy. A manual retry gets fresh data.
                const original = window.fetch;
                window.__rankPreviewCalls = 0;
                window.fetch = (url, options) => {
                    if (url !== '/api/data/athletes') return original(url, options);
                    if (++window.__rankPreviewCalls <= 2) return Promise.resolve(new Response(new ReadableStream()));
                    return Promise.resolve(new Response('[]'));
                };
                void window.LwcBioAgeRankPreview.render(target, {
                    clock,
                    ageReduction: -5,
                    dateOfBirth: new Date(1990, 0, 1)
                });
            }
            """, new { target, clock });

        await page.Clock.FastForwardAsync(11_000);
        await page.Clock.FastForwardAsync(11_000);
        var preview = page.Locator($"#{target}");
        var error = preview.Locator(".bioage-rank-error");
        await error.WaitForAsync();

        Assert.Null(await preview.GetAttributeAsync("role"));
        Assert.Null(await preview.GetAttributeAsync("aria-atomic"));
        Assert.Null(await preview.GetAttributeAsync("aria-live"));
        Assert.Equal("false", await preview.GetAttributeAsync("aria-busy"));
        Assert.Equal("alert", await error.GetAttributeAsync("role"));
        var retry = error.GetByRole(AriaRole.Button, new LocatorGetByRoleOptions { Name = "Retry" });
        await Assertions.Expect(retry).ToBeVisibleAsync();
        await retry.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await preview.Locator(".bioage-rank-summary").WaitForAsync();

        Assert.Equal(3, await page.EvaluateAsync<int>("() => window.__rankPreviewCalls"));
        Assert.Equal("status", await preview.GetAttributeAsync("role"));
        Assert.Equal("true", await preview.GetAttributeAsync("aria-atomic"));
        Assert.Equal("polite", await preview.GetAttributeAsync("aria-live"));
        Assert.Equal("false", await preview.GetAttributeAsync("aria-busy"));
        Assert.Contains("#1", await preview.InnerTextAsync());
        Assert.Equal(0, await error.CountAsync());
        var placeholder = await page.Locator("meta[name='lwc-athlete-placeholder']").GetAttributeAsync("content");
        Assert.StartsWith("/assets/content-images/play-athlete-placeholder.webp?v=", placeholder);
        await PortraitSystemBrowserTests.AssertApprovedArtworkAsync(preview.Locator(".bioage-rank-row.current img"),
            (await page.Locator("meta[name='lwc-athlete-placeholder']").GetAttributeAsync("content"))!);
        await Assertions.Expect(preview.Locator(".bioage-rank-row.current img")).ToHaveAttributeAsync("alt", "");

        await page.EvaluateAsync("target => window.LwcBioAgeRankPreview.clear(target)", target);
        Assert.True(await preview.IsHiddenAsync());
        Assert.Null(await preview.GetAttributeAsync("role"));
        Assert.Null(await preview.GetAttributeAsync("aria-atomic"));
        Assert.Equal("polite", await preview.GetAttributeAsync("aria-live"));
        Assert.Null(await preview.GetAttributeAsync("aria-busy"));
        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("/pheno-age", "phenoAgeRankPreview", "pheno")]
    [InlineData("/bortz-age", "bortzAgeRankPreview", "bortz")]
    public async Task RankPreview_LateResponsesCannotReplaceRecalculationOrReopenClearedRank(string path, string target, string clock)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            ViewportSize = new() { Width = 320, Height = 844 }
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.AddInitScriptAsync(
            """
            window.__rankResolvers = [];
            window.getSharedAthletes = () => new Promise(resolve => window.__rankResolvers.push(resolve));
            """);
        var page = await context.NewPageAsync();
        await BioageFlowBrowserTests.OpenCalculatorForResultRevealAsync(page, path);
        await page.WaitForFunctionAsync("() => Boolean(window.LwcBioAgeRankPreview)");
        await page.EvaluateAsync(
            """
            ({target, clock}) => {
                document.querySelector('.bioageform[id$="AgeResult"]').classList.add('show');
                window.__rankOptions = {clock, ageReduction: -5, dateOfBirth: new Date(1980, 0, 1)};
                void window.LwcBioAgeRankPreview.render(target, window.__rankOptions);
            }
            """, new { target, clock });
        var preview = page.Locator($"#{target}");
        await Assertions.Expect(preview).ToHaveAttributeAsync("aria-busy", "true");
        await Assertions.Expect(preview.Locator(".bioage-rank-loading")).ToHaveTextAsync("Calculating rank...");
        await page.EvaluateAsync(
            """
            target => {
                void window.LwcBioAgeRankPreview.render(target, {...window.__rankOptions, ageReduction: 4});
                window.__rankResolvers[1]([]);
            }
            """, target);
        await Assertions.Expect(preview.Locator(".current .bioage-rank-row-score")).ToHaveTextAsync("+4.0y");
        await page.EvaluateAsync("window.__rankResolvers[0]([])");
        await Assertions.Expect(preview.Locator(".current .bioage-rank-row-score")).ToHaveTextAsync("+4.0y");
        await page.EvaluateAsync(
            """
            target => {
                void window.LwcBioAgeRankPreview.render(target, window.__rankOptions);
                window.LwcBioAgeRankPreview.clear(target);
                window.__rankResolvers[2]([]);
            }
            """, target);
        await Assertions.Expect(preview).ToBeHiddenAsync();
        await Assertions.Expect(preview).ToBeEmptyAsync();
        Assert.Null(await preview.GetAttributeAsync("aria-busy"));
    }

    // Pressing a name takes focus out of the field typed last. That commit must
    // not redraw the rows or move them, or the press never becomes a click.
    [Theory]
    [InlineData("/pheno-age", "phenoAgeRankPreview", "crp", "0.9", 1440, false)]
    [InlineData("/bortz-age", "bortzAgeRankPreview", "vitamin_d", "42", 390, true)]
    public async Task RankNeighbour_OnePressRightAfterTheLastValueOpensTheProfile(
        string path, string target, string lastField, string lastValue, int width, bool touch)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            ViewportSize = new() { Width = width, Height = 844 },
            HasTouch = touch,
            IsMobile = touch,
            ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync(path);
        await FlowActionDockBrowserTests.FillBioageStepOneAsync(page, DateTime.UtcNow.Date.AddDays(-9).ToString("yyyy-MM-dd"));
        if (path == "/bortz-age") await FlowActionDockBrowserTests.FillBortzBiomarkersAsync(page);
        else await FlowActionDockBrowserTests.FillPhenoBiomarkersAsync(page);

        // Type a new last value; leaving the field afterwards commits it.
        var field = page.Locator($"#{lastField}");
        await field.FillAsync(lastValue);
        var neighbour = page.Locator($"#{target}[aria-busy='false'] .bioage-rank-row:not(.current) .bioage-rank-row-name a").First;
        await Assertions.Expect(neighbour).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#continueButton")).ToBeEnabledAsync();
        await Assertions.Expect(field).ToBeFocusedAsync();
        var href = await neighbour.GetAttributeAsync("href");

        if (touch) await neighbour.TapAsync();
        else await neighbour.ClickAsync();

        await Assertions.Expect(page.Locator("#detailsModal")).ToBeVisibleAsync();
        // The address follows the dialog, so wait for it.
        await Assertions.Expect(page).ToHaveURLAsync(new Uri(App.BaseAddress, href!).ToString());
    }
}
