using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.FlowActionDockBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadC)]
public sealed class BioageLiveInstrumentBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData("pheno", 390)]
    [InlineData("pheno", 1280)]
    [InlineData("bortz", 390)]
    [InlineData("bortz", 1280)]
    public async Task EditingACompletedField_DoesNotRewriteOtherFieldsOrFlashCalculateReadiness(string clock, int width)
    {
        await using var context = await NewContextAsync(width: width);
        var page = await context.NewPageAsync();
        await page.GotoAsync($"/{clock}-age");
        await FillBioageStepOneAsync(page, "2026-09-01");
        var input = page.Locator("#albumin");
        await input.FillAsync("4");
        await WaitForFiniteAnimationsAsync(page);
        await page.EvaluateAsync("""
            () => {
                window.biomarkerWrites = [];
                const observer = new MutationObserver(records => biomarkerWrites.push(...records.map(r => `${r.target.id}:${r.attributeName}`)));
                document.querySelectorAll('.biomarker-card input:not(#albumin)').forEach(input => observer.observe(input, { attributes: true }));
                const calculate = document.querySelector('.bioage-calculate-button');
                observer.observe(calculate, { attributes: true, attributeFilter: ['class', 'disabled'] });
                window.immediateDockRefreshes = 0;
                const refresh = window.LwcFlowActionDock.refreshNow;
                window.LwcFlowActionDock.refreshNow = (...args) => { immediateDockRefreshes++; return refresh(...args); };
            }
            """);
        await input.PressSequentiallyAsync(".12345");
        Assert.Empty(await page.EvaluateAsync<string[]>("biomarkerWrites"));
        Assert.Equal(0, await page.EvaluateAsync<int>("immediateDockRefreshes"));
        await Assertions.Expect(input).ToHaveValueAsync("4.12345");
        await Assertions.Expect(input).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator(".bioage-calculate-button")).ToBeDisabledAsync();
        await Assertions.Expect(page.Locator(".bioage-live-progress span")).ToHaveTextAsync(clock == "pheno" ? "1 / 9" : "1 / 22");
    }

    [Theory]
    [InlineData("pheno", 1440, 900, "light")]
    [InlineData("bortz", 1280, 720, "dark")]
    [InlineData("pheno", 768, 1024, "dark")]
    [InlineData("bortz", 900, 1080, "light")]
    public async Task CalculatorFoot_BackLeadsAndTheBandKeepsToTheCardColumn(string clock, int width, int height, string theme)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), Locale = "en-US",
            ViewportSize = new() { Width = width, Height = height },
            ColorScheme = theme == "dark" ? ColorScheme.Dark : ColorScheme.Light,
            ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.RouteAsync("**/api/site-statistics/event", route => route.FulfillAsync(new() { Status = 204 }));
        var page = await context.NewPageAsync();
        await page.GotoAsync($"/{clock}-age");
        await page.Locator("#dob-year").SelectOptionAsync("1980");
        await FillBloodDrawDateAsync(page, "2026-09-01");

        // [band spans the card column, Back leads, Back sits on the card's inset, the way forward ends on it].
        const string foot = """
            ([stackSelector, cardSelector]) => {
                const stack = document.querySelector(stackSelector);
                const card = document.querySelector(cardSelector);
                const back = stack.querySelector('.back-button');
                const forward = [...stack.querySelectorAll(':scope > :is(#lwcToStep2Btn, #continueButton, .bioage-live-progress)')].find(e => !e.hidden && e.getClientRects().length);
                const inset = parseFloat(getComputedStyle(card).paddingLeft) + parseFloat(getComputedStyle(card).borderLeftWidth);
                const [s, c, b, f] = [stack, card, back, forward].map(e => e.getBoundingClientRect());
                const near = (a, z) => Math.abs(a - z) <= 1.5;
                return [
                    near(s.left, c.left + (stack.classList.contains('flow-action-stack--docked') ? 0 : 1)) && near(s.right, c.right - (stack.classList.contains('flow-action-stack--docked') ? 0 : 1)) ? 1 : 0,
                    b.right <= f.left ? 1 : 0,
                    near(b.left - c.left, inset) ? 1 : 0,
                    near(c.right - f.right, inset) ? 1 : 0
                ];
            }
            """;
        var form = clock == "bortz" ? "#bortzAgeForm" : "#phenoAgeForm";
        await WaitForManagedActionStacksSettledAsync(page);
        Assert.Equal(new[] { 1, 1, 1, 1 }, await page.EvaluateAsync<int[]>(foot, new[] { "#lwcStepOneActions", form }));
        await page.Locator("#lwcStepOneActions .back-button").FocusAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.Locator("#lwcToStep2Btn")).ToBeFocusedAsync();

        await page.Locator("#lwcToStep2Btn").ClickAsync();
        var entry = page.Locator("body > #lwcStepTwoActions.bioage-live-actions.flow-action-stack--docked");
        await Assertions.Expect(entry).ToBeVisibleAsync();
        Assert.Equal(new[] { 1, 1, 1, 1 }, await page.EvaluateAsync<int[]>(foot, new[] { "#lwcStepTwoActions", form }));

        if (clock == "bortz") await FillBortzBiomarkersAsync(page);
        else await FillPhenoBiomarkersAsync(page);
        await RevealBioageResultAsync(page);
        await Assertions.Expect(page.Locator("#continueButton")).ToBeVisibleAsync();
        var result = clock == "bortz" ? "#bortzAgeResult" : "#phenoAgeResult";
        await Assertions.Expect(page.Locator($"{result}.show")).ToBeVisibleAsync();
        var resultActions = clock == "bortz" ? ".bioage-result-actions" : ".phenoage-result-actions";
        await Assertions.Expect(page.Locator($"body > {resultActions}.flow-action-stack--docked")).ToBeVisibleAsync();
        Assert.Equal(new[] { 1, 1, 1, 1 }, await page.EvaluateAsync<int[]>(foot, new[] { resultActions, result }));

        if (width == 900)
        {
            await page.SetViewportSizeAsync(width, 5000);
            await Assertions.Expect(page.Locator($"main > {resultActions}")).ToBeVisibleAsync();
            Assert.Equal(new[] { 1, 1, 1, 1 }, await page.EvaluateAsync<int[]>(foot, new[] { resultActions, result }));
        }
    }

    [Theory]
    [InlineData("pheno", 1440, 900, 200)]
    [InlineData("bortz", 1366, 560, 140)]
    [InlineData("pheno", 1366, 560, 175)]
    [InlineData("bortz", 960, 540, 200)]
    public async Task DockedDates_KeepContinueWholeAtLargeText(string clock, int width, int height, int textPercent)
    {
        await using var context = await NewContextAsync(width: width, height: height);
        var page = await context.NewPageAsync();
        await page.GotoAsync($"/{clock}-age");
        await page.EvaluateAsync("percent => document.documentElement.style.fontSize = percent + '%'", textPercent);
        await page.EvaluateAsync("() => document.fonts.ready");
        await WaitForManagedActionStacksSettledAsync(page);
        var actions = page.Locator("body > #lwcStepOneActions.flow-action-stack--docked");
        await Assertions.Expect(actions).ToBeVisibleAsync();
        Assert.True(await actions.EvaluateAsync<bool>("""
            stack => {
                const button = stack.querySelector('#lwcToStep2Btn');
                const back = stack.querySelector('.back-button').getBoundingClientRect();
                const box = button.getBoundingClientRect();
                const icon = button.querySelector('i').getBoundingClientRect();
                const range = document.createRange();
                range.selectNodeContents(button.querySelector('.flow-action__label'));
                const lines = range.getClientRects();
                return lines.length === 1 && lines[0].left >= box.left && lines[0].right <= icon.left - 4
                    && icon.right <= box.right && box.bottom <= innerHeight
                    && (back.right < box.left || back.bottom < box.top);
            }
            """), "Continue must stay on one line, clear of its arrow and Back.");
    }

    private async Task<IBrowserContext> NewContextAsync(bool reduce = true, int width = 1440, int height = 900)
    {
        var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), Locale = "en-US",
            ViewportSize = new() { Width = width, Height = height },
            ReducedMotion = reduce ? ReducedMotion.Reduce : ReducedMotion.NoPreference
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.RouteAsync("**/api/site-statistics/event", route => route.FulfillAsync(new() { Status = 204 }));
        return context;
    }

    private static async Task OpenPanelAsync(IPage page, string clock)
    {
        await page.GotoAsync($"/{clock}-age");
        await FillBioageStepOneAsync(page, "2026-09-01");
        if (clock == "bortz") await FillBortzBiomarkersAsync(page);
        else await FillPhenoBiomarkersAsync(page);
        await Assertions.Expect(page.Locator("#continueButton")).ToBeVisibleAsync();
        await page.WaitForFunctionAsync("() => document.querySelector('.bioageform.show')?.dataset.bioageResultStage === 'rank'");
    }

    [Theory]
    [InlineData("pheno", 390)]
    [InlineData("bortz", 390)]
    [InlineData("pheno", 820)]
    [InlineData("bortz", 820)]
    [InlineData("pheno", 1280)]
    [InlineData("bortz", 1280)]
    public async Task JoinCaption_StaysClearOfItsArrowAtNormalAndLargeText(string clock, int width)
    {
        await using var context = await NewContextAsync(width: width);
        var page = await context.NewPageAsync();
        await OpenPanelAsync(page, clock);
        foreach (var scale in new[] { 1, 2 })
        {
            if (scale == 2) await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
            await page.EvaluateAsync("async () => { await document.fonts.ready; window.LwcFlowActionDock.refreshNow(); }");
            await WaitForManagedActionStacksSettledAsync(page);
            var problems = await page.Locator("#continueButton").EvaluateAsync<string[]>("""
                button => {
                    const label = button.querySelector('.flow-action__label');
                    const range = document.createRange();
                    range.selectNodeContents(label);
                    const bounds = button.getBoundingClientRect(), arrow = button.querySelector('i').getBoundingClientRect();
                    const errors = [];
                    if (arrow.left < bounds.left || arrow.right > bounds.right) errors.push('Arrow escapes button');
                    for (const text of range.getClientRects()) {
                        if (text.left < bounds.left || text.right > bounds.right || text.top < bounds.top || text.bottom > bounds.bottom)
                            errors.push('Caption escapes button');
                        if (Math.min(text.bottom, arrow.bottom) > Math.max(text.top, arrow.top) && arrow.left - text.right < 4)
                            errors.push(`Caption crowds arrow: ${arrow.left - text.right}px`);
                    }
                    return errors;
                }
                """);
            Assert.Empty(problems);
            if (Environment.GetEnvironmentVariable("LWC_CAPTURE_BIOAGE_DESIGN") == "1")
            {
                var directory = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.artifacts/bioage-live"));
                Directory.CreateDirectory(directory);
                await page.ScreenshotAsync(new() { Path = Path.Combine(directory, $"join-{clock}-{width}-{scale}x.png") });
            }
        }
    }

    [Theory]
    [InlineData("pheno", 1280)]
    [InlineData("bortz", 390)]
    [InlineData("pheno", 390)]
    [InlineData("bortz", 1280)]
    public async Task BrowserBack_RecomputesRestoredFieldsAndKeepsJoinAvailable(string clock, int width)
    {
        await using var context = await NewContextAsync(width: width);
        var page = await context.NewPageAsync();
        await OpenPanelAsync(page, clock);
        var reading = await page.Locator(".bioage-live-readout__value").InnerTextAsync();
        var fields = await page.Locator("form input, form select").EvaluateAllAsync<string[]>("inputs => inputs.map(e => `${e.id}:${e.value}:${e.selectedIndex ?? e.checked}`)");
        await page.Locator("#continueButton").ClickAsync();
        await Assertions.Expect(page.Locator("#name")).ToBeVisibleAsync();
        await page.GoBackAsync();
        await Assertions.Expect(page.Locator(".bioage-live-readout__value")).ToHaveTextAsync(reading);
        Assert.Equal(fields, await page.Locator("form input, form select").EvaluateAllAsync<string[]>("inputs => inputs.map(e => `${e.id}:${e.value}:${e.selectedIndex ?? e.checked}`)"));
        await Assertions.Expect(page.Locator("#continueButton")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#continueButton")).ToBeEnabledAsync();
        await page.Locator("#continueButton").ClickAsync();
        await Assertions.Expect(page.Locator("#name")).ToBeVisibleAsync();
    }

    [Theory]
    [InlineData("pheno", false)]
    [InlineData("pheno", true)]
    [InlineData("bortz", false)]
    [InlineData("bortz", true)]
    public async Task HistoryRestoration_RecalculatesValuesRestoredWithoutInputEvents(string clock, bool cached)
    {
        await using var context = await NewContextAsync();
        var page = await context.NewPageAsync();
        await OpenPanelAsync(page, clock);
        var reading = await page.Locator(".bioage-live-readout__value").InnerTextAsync();
        await page.EvaluateAsync("""
            ({clock, cached}) => {
                hideCalculatedResult();
                sessionStorage.removeItem(`bioageDraft:${clock}:v1`);
                document.getElementById('glucose').value = '8';
                window.dispatchEvent(new PageTransitionEvent('pageshow', { persisted: cached }));
            }
            """, new { clock, cached });
        await Assertions.Expect(page.Locator("#continueButton")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#continueButton")).ToBeEnabledAsync();
        await Assertions.Expect(page.Locator(".bioage-live-readout__value")).Not.ToHaveTextAsync(reading);
        await Assertions.Expect(page.Locator(".bioage-live-readout__value")).ToHaveTextAsync(new System.Text.RegularExpressions.Regex(@"^\d+\.\d$"));
    }

    [Theory]
    [InlineData("pheno")]
    [InlineData("bortz")]
    public async Task ClearedApplicationDraft_BackDoesNotMixNativeFieldsWithDefaultDates(string clock)
    {
        await using var context = await NewContextAsync();
        var page = await context.NewPageAsync();
        await OpenPanelAsync(page, clock);
        await page.Locator("#continueButton").ClickAsync();
        await Assertions.Expect(page.Locator("#name")).ToBeVisibleAsync();
        await page.EvaluateAsync("clock => { sessionStorage.removeItem(`bioageDraft:${clock}:v1`); sessionStorage.removeItem('biomarkerData'); }", clock);
        await page.GoBackAsync();
        await Assertions.Expect(page.Locator("#lwc-step-1")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#dob-year")).ToHaveValueAsync("");
        Assert.All(await page.Locator(".biomarker-card input[type='text']").EvaluateAllAsync<string[]>("inputs => inputs.map(e => e.value)"), value => Assert.Equal("", value));
        await Assertions.Expect(page.Locator("#continueButton")).ToBeHiddenAsync();
    }

    [Theory]
    [InlineData("pheno")]
    [InlineData("bortz")]
    public async Task RestoredInvalidDates_ShowTheDateStepAndPreserveTheLabPanel(string clock)
    {
        await using var context = await NewContextAsync();
        var page = await context.NewPageAsync();
        await OpenPanelAsync(page, clock);
        var panel = await page.Locator(".biomarker-card input[type='text']").EvaluateAllAsync<string[]>("inputs => inputs.map(e => e.value)");
        await page.EvaluateAsync("""
            () => {
                document.getElementById('dob-year').value = String(new Date().getFullYear());
                document.getElementById('dob-month').value = '12';
                document.getElementById('dob-day').value = '31';
                window.dispatchEvent(new PageTransitionEvent('pageshow', {persisted:true}));
            }
            """);
        await Assertions.Expect(page.Locator("#lwc-step-1")).ToBeVisibleAsync();
        Assert.Equal(panel, await page.Locator(".biomarker-card input[type='text']").EvaluateAllAsync<string[]>("inputs => inputs.map(e => e.value)"));
        Assert.False(await page.EvaluateAsync<bool>("lwcValidateStep1(true)"));
        await page.Locator("#dob-year").SelectOptionAsync("1980");
        await page.Locator("#lwcToStep2Btn").ClickAsync();
        await Assertions.Expect(page.Locator("#continueButton")).ToBeVisibleAsync();
    }

    [Theory]
    [InlineData("pheno", 1280)]
    [InlineData("bortz", 390)]
    public async Task Join_StartsTheCurrentApplicationInsteadOfRecoveringAnOlderCheckout(string clock, int width)
    {
        await using var context = await NewContextAsync(width: width);
        var recoveries = 0;
        await context.RouteAsync("**/api/application/submission-status", route =>
        {
            Interlocked.Increment(ref recoveries);
            return route.FulfillAsync(new()
            {
                ContentType = "application/json",
                Body = """{"success":true,"paymentRequired":true,"checkoutLink":"/api/payments/stripe/checkout/old-order","invoiceId":"old-invoice"}"""
            });
        });
        await context.RouteAsync("**/api/payments/stripe/checkout/old-order", route => route.FulfillAsync(new() { Status = 404, Body = "Retired checkout" }));
        var page = await context.NewPageAsync();
        await OpenPanelAsync(page, clock);
        await page.EvaluateAsync("""
            () => localStorage.setItem('pendingApplicationSubmission', JSON.stringify({
                submissionId:'older-submission', payloadFingerprint:'older-payload', submissionKind:'full-application',
                createdAt:Date.now() - 3 * 24 * 60 * 60 * 1000
            }))
            """);
        await page.Locator("#continueButton").ClickAsync();
        await Assertions.Expect(page.Locator("#name")).ToBeVisibleAsync();
        Assert.EndsWith("/apply", page.Url);
        Assert.Equal(0, recoveries);
        Assert.True(await page.EvaluateAsync<bool>("sessionStorage.getItem('biomarkerData') !== null"));
        Assert.True(await page.EvaluateAsync<bool>("clock => sessionStorage.getItem(`bioageDraft:${clock}:v1`) !== null", clock));
        await page.ReloadAsync();
        await Assertions.Expect(page.Locator("#name")).ToBeVisibleAsync();
        Assert.Equal(0, recoveries);
        Assert.NotEqual("older-submission", await page.EvaluateAsync<string>("window.createApplicationSubmissionId('older-payload')"));
    }

    [Fact]
    public async Task ApplicationReload_StillRecoversTheSubmissionFromItsOwnEntry()
    {
        await using var context = await NewContextAsync();
        await context.RouteAsync("**/api/application/submission-status", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = """{"success":true,"paymentRequired":true,"checkoutLink":"/test-checkout","invoiceId":"current-invoice"}"""
        }));
        await context.RouteAsync("**/test-checkout", route => route.FulfillAsync(new() { Body = "Current checkout" }));
        var page = await context.NewPageAsync();
        await OpenPanelAsync(page, "pheno");
        await page.Locator("#continueButton").ClickAsync();
        await Assertions.Expect(page.Locator("#name")).ToBeVisibleAsync();
        await page.EvaluateAsync("""
            () => window.rememberPendingApplicationSubmission({
                submissionId:'current-submission', payloadFingerprint:'current-payload', submissionKind:'full-application'
            })
            """);
        await page.ReloadAsync();
        await page.WaitForURLAsync("**/test-checkout");
        Assert.Null(await page.EvaluateAsync<string?>("sessionStorage.getItem('biomarkerData')"));
    }

    [Fact]
    public async Task RetiredCheckoutReview_ShowsUnavailableWithoutPollingTheWrongProvider()
    {
        await using var context = await NewContextAsync(width: 390);
        var checks = 0;
        await context.RouteAsync("**/api/application/payment-status", route =>
        {
            Interlocked.Increment(ref checks);
            return route.FulfillAsync(new() { Status = 503 });
        });
        await context.AddInitScriptAsync("sessionStorage.setItem('pendingPaymentInvoice', JSON.stringify({invoiceId:'stripe_old-order'}))");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/review?checkout=unavailable");
        await Assertions.Expect(page.Locator("#review-payment-status")).ToHaveTextAsync("This checkout is no longer available. Check your confirmation email.");
        await Assertions.Expect(page.Locator("[data-step='payment']")).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-failed"));
        Assert.Equal(0, checks);
    }

    [Theory]
    [InlineData("pheno", 390, ColorScheme.Light)]
    [InlineData("bortz", 390, ColorScheme.Dark)]
    [InlineData("pheno", 1280, ColorScheme.Dark)]
    [InlineData("bortz", 1280, ColorScheme.Light)]
    public async Task IncompleteReading_FillsWithoutInventingInputsOrAllowingSubmission(string clock, int width, ColorScheme scheme)
    {
        await using var context = await NewContextAsync(true, width, 844);
        var page = await context.NewPageAsync();
        await page.EmulateMediaAsync(new() { ColorScheme = scheme });
        var errors = new List<string>();
        page.PageError += (_, error) => errors.Add(error);
        await page.GotoAsync($"/{clock}-age");
        await FillBioageStepOneAsync(page, "2026-09-01");
        var readout = page.Locator(".bioage-live-readout");
        var value = page.Locator(".bioage-live-readout__value");
        await Assertions.Expect(value).ToHaveTextAsync(new System.Text.RegularExpressions.Regex(@"^\d+\.\d$"));
        await Assertions.Expect(readout).ToHaveAttributeAsync("data-complete", "false");
        await Assertions.Expect(page.Locator("#calculateBioageButton")).ToBeHiddenAsync();
        Assert.All(await page.Locator(".biomarker-card input").EvaluateAllAsync<string[]>("inputs => inputs.map(input => input.value)"), value => Assert.Equal("", value));
        await Assertions.Expect(page.Locator("#continueButton")).ToBeHiddenAsync();
        Assert.Equal("0%", await readout.EvaluateAsync<string>("element => element.style.getPropertyValue('--bioage-number-fill')"));
        await WaitForManagedActionStacksSettledAsync(page);
        var initialPosition = await readout.BoundingBoxAsync();
        var baseline = await value.InnerTextAsync();
        await CaptureAsync("empty");

        await page.Locator("#glucoseUnit").SelectOptionAsync("1");
        await page.Locator("#glucose").FillAsync("8");
        await Assertions.Expect(value).Not.ToHaveTextAsync(baseline);
        await Assertions.Expect(page.Locator("#glucose")).ToBeFocusedAsync();
        var partial = await value.InnerTextAsync();
        Assert.Equal(1, await page.Locator(".biomarker-card input").EvaluateAllAsync<int>("inputs => inputs.filter(input => input.value !== '').length"));
        Assert.Null(await page.EvaluateAsync<string?>("sessionStorage.getItem('biomarkerData')"));
        await page.ReloadAsync();
        await Assertions.Expect(value).ToHaveTextAsync(partial);
        await Assertions.Expect(page.Locator("#glucose")).ToHaveValueAsync("8");
        Assert.Equal(1, await page.Locator(".biomarker-card input").EvaluateAllAsync<int>("inputs => inputs.filter(input => input.value !== '').length"));

        if (clock == "pheno") await FillPhenoBiomarkersAsync(page);
        else await FillBortzBiomarkersAsync(page);
        await Assertions.Expect(readout).ToHaveAttributeAsync("data-complete", "true");
        await Assertions.Expect(value).ToHaveTextAsync(await page.Locator("#animatedAge").InnerTextAsync());
        await Assertions.Expect(page.Locator("#continueButton")).ToBeEnabledAsync();
        await WaitForManagedActionStacksSettledAsync(page);
        var finalPosition = await readout.BoundingBoxAsync();
        Assert.NotNull(initialPosition);
        Assert.NotNull(finalPosition);
        Assert.InRange(finalPosition.X, initialPosition.X - 2, initialPosition.X + 2);
        Assert.InRange(finalPosition.Y, initialPosition.Y - 2, initialPosition.Y + 2);
        await CaptureAsync("complete");

        await page.Locator("#glucose").FillAsync("");
        await Assertions.Expect(readout).ToHaveAttributeAsync("data-complete", "false");
        await Assertions.Expect(page.Locator("#continueButton")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator($"#{clock}AgeResult")).ToBeHiddenAsync();
        await Assertions.Expect(value).ToHaveTextAsync(new System.Text.RegularExpressions.Regex(@"^\d+\.\d$"));
        Assert.False(await page.EvaluateAsync<bool>("() => { let sent = false; if (typeof storePhenoResultForNextStep === 'function') storePhenoResultForNextStep = () => { sent = true; }; else storeBortzResultForNextStep = () => { sent = true; }; proceedToNextPage(); return sent; }"));
        await Assertions.Expect(page.Locator("#glucose")).ToHaveValueAsync("");
        await CaptureAsync("partial");
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
        Assert.Empty(errors);

        async Task CaptureAsync(string state)
        {
            if (Environment.GetEnvironmentVariable("LWC_CAPTURE_BIOAGE_DESIGN") != "1") return;
            var directory = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.artifacts/bioage-live"));
            Directory.CreateDirectory(directory);
            await page.EvaluateAsync("scrollTo(0, 0)");
            await WaitForManagedActionStacksSettledAsync(page);
            await page.ScreenshotAsync(new() { Path = Path.Combine(directory, $"{clock}-{width}-{state}.png") });
        }
    }

    [Theory]
    [InlineData("pheno", 1280)]
    [InlineData("bortz", 390)]
    public async Task Join_UsesTheFirstClickAfterAFocusedEditHasRecalculated(string clock, int width)
    {
        await using var context = await NewContextAsync(width: width);
        var page = await context.NewPageAsync();
        await OpenPanelAsync(page, clock);
        var wbc = page.Locator("#wbc");
        await wbc.FillAsync("6.2");
        var join = page.Locator("#continueButton");
        await Assertions.Expect(join).ToBeEnabledAsync();
        await Assertions.Expect(wbc).ToBeFocusedAsync();
        await join.ClickAsync();
        await Assertions.Expect(page.Locator("#name")).ToBeVisibleAsync();
        Assert.Equal(6.2, await page.EvaluateAsync<double>("JSON.parse(sessionStorage.biomarkerData).Biomarkers[0].Wbc1000cellsuL"));
    }

    [Theory]
    [InlineData("pheno", "")]
    [InlineData("bortz", "")]
    [InlineData("pheno", "8")]
    [InlineData("bortz", "8")]
    public async Task ImmediateContinuation_ValidatesAndCalculatesTheExactEditedPanel(string clock, string value)
    {
        await using var context = await NewContextAsync();
        var page = await context.NewPageAsync();
        await OpenPanelAsync(page, clock);
        // Exercise the handoff in the same task as input/change; all writes and navigation are mocked.
        var result = await page.EvaluateAsync<double[]>(
            """
            ({ clock, value }) => {
                let handoff = null;
                const capture = (data, difference) => { handoff = { data, difference }; return false; };
                if (clock === 'pheno') storePhenoResultForNextStep = capture;
                else storeBortzResultForNextStep = capture;
                const input = document.getElementById('glucose');
                input.value = value;
                input.dispatchEvent(new Event('input', { bubbles: true }));
                input.dispatchEvent(new Event('change', { bubbles: true }));
                const disabled = document.getElementById('continueButton').disabled;
                proceedToNextPage();
                const actual = handoff?.difference;
                if (!value) return [disabled ? 1 : 0, handoff ? 1 : 0];
                calculateResult();
                const age = clock === 'pheno' ? lastCalculatedPhenoAge : lastCalculatedBortzAge;
                const chrono = window.calculateAgeAtDate(new Date(1980, 4, 20), new Date('2026-09-01T00:00:00'));
                return [disabled ? 1 : 0, handoff ? 1 : 0, actual, age - chrono, handoff?.data.Biomarkers[0].GluMmolL];
            }
            """, new { clock, value });
        Assert.Equal(1, result[0]);
        Assert.Equal(value == "" ? 0 : 1, result[1]);
        if (value != "")
        {
            Assert.Equal(result[3], result[2], 9);
            Assert.Equal(8, result[4]);
        }
    }

    [Theory]
    [InlineData("pheno", "dob-year", "1970")]
    [InlineData("bortz", "dob-year", "1970")]
    [InlineData("pheno", "blood-draw-date", "2025-09-01")]
    [InlineData("bortz", "blood-draw-date", "2025-09-01")]
    public async Task PersonalDetails_InvalidateAndRecalculateBeforeReturningToTheResult(string clock, string field, string value)
    {
        await using var context = await NewContextAsync();
        var page = await context.NewPageAsync();
        await OpenPanelAsync(page, clock);
        var oldAge = await page.Locator("#animatedAge").InnerTextAsync();
        var invalidated = await page.EvaluateAsync<bool>(
            """
            ({field, value}) => {
                lwcSetStep(1);
                const input = document.getElementById(field);
                input.value = value;
                input.dispatchEvent(new Event('input', { bubbles: true }));
                input.dispatchEvent(new Event('change', { bubbles: true }));
                return !document.getElementById('continueButton').classList.contains('show');
            }
            """, new { field, value });
        Assert.True(invalidated);
        await page.Locator("#lwcToStep2Btn").ClickAsync();
        await page.WaitForFunctionAsync("old => document.getElementById('animatedAge').textContent !== old && !document.getElementById('continueButton').disabled", oldAge);
    }

    [Theory]
    [InlineData("pheno", true)]
    [InlineData("bortz", true)]
    [InlineData("pheno", false)]
    [InlineData("bortz", false)]
    public async Task OffscreenReadout_AlwaysMatchesTheCompletedReading(string clock, bool reduce)
    {
        await using var context = await NewContextAsync(reduce, 390, 844);
        var page = await context.NewPageAsync();
        await OpenPanelAsync(page, clock);
        await page.Locator("#glucose").FocusAsync();
        await Assertions.Expect(page.Locator(".bioage-live-readout--shown")).ToBeVisibleAsync();
        var old = await page.Locator("#animatedAge").InnerTextAsync();
        var scroll = await page.EvaluateAsync<double>("scrollY");
        await page.Locator("#glucose").FillAsync("8");
        await page.WaitForFunctionAsync("old => document.getElementById('animatedAge').textContent !== old", old);
        await Assertions.Expect(page.Locator(".bioage-live-readout__value")).ToHaveTextAsync(await page.Locator("#animatedAge").InnerTextAsync());
        Assert.InRange(await page.EvaluateAsync<double>("scrollY"), scroll - 2, scroll + 2);
        await Assertions.Expect(page.Locator("#glucose")).ToBeFocusedAsync();
        if (reduce) Assert.Equal(0, await page.Locator(".bioage-roll--up, .bioage-roll--down").CountAsync());
    }

    [Theory]
    [InlineData("pheno")]
    [InlineData("bortz")]
    public async Task InvalidDates_RemainSilentDuringLiveEdits(string clock)
    {
        await using var context = await NewContextAsync();
        var page = await context.NewPageAsync();
        await OpenPanelAsync(page, clock);
        await page.EvaluateAsync("() => { window.__alerts = []; customAlert = message => { window.__alerts.push(message); return Promise.resolve(); }; }");
        await page.EvaluateAsync("() => { const d=document.getElementById('blood-draw-date'); d.value='1970-01-01'; d.dispatchEvent(new Event('input',{bubbles:true})); d.dispatchEvent(new Event('change',{bubbles:true})); }");
        await page.WaitForTimeoutAsync(600);
        Assert.Empty(await page.EvaluateAsync<string[]>("window.__alerts"));
        Assert.False(await page.Locator("#continueButton").IsVisibleAsync());
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    public async Task InvalidBortzWbc_RemainsSilentAndCannotReuseThePreviousReading(string value)
    {
        await using var context = await NewContextAsync();
        var page = await context.NewPageAsync();
        await OpenPanelAsync(page, "bortz");
        await page.EvaluateAsync("() => { window.__alerts = []; customAlert = message => { window.__alerts.push(message); return Promise.resolve(); }; }");
        await page.Locator("#wbc").FillAsync(value);
        await page.WaitForTimeoutAsync(600);
        Assert.Empty(await page.EvaluateAsync<string[]>("window.__alerts"));
        Assert.True(await page.Locator("#continueButton").IsDisabledAsync());
        var handedOff = await page.EvaluateAsync<bool>("() => { let handedOff=false; storeBortzResultForNextStep=()=>{ handedOff=true; return false; }; proceedToNextPage(); return handedOff; }");
        Assert.False(handedOff);
        await page.EvaluateAsync("() => { document.querySelectorAll('.biomarker-card input').forEach(input => { if (input.id !== 'wbc') input.value = ''; }); document.getElementById('wbc').dispatchEvent(new Event('change', { bubbles: true })); }");
        await Assertions.Expect(page.Locator(".bioage-live-readout__value")).ToHaveTextAsync("—");
    }

    [Theory]
    [InlineData("pheno")]
    [InlineData("bortz")]
    public async Task ManualUnitSelection_IsNotUndoneByLiveOrExplicitCalculation(string clock)
    {
        await using var context = await NewContextAsync();
        var page = await context.NewPageAsync();
        await OpenPanelAsync(page, clock);
        await page.Locator("#albuminUnit").SelectOptionAsync("0.1");
        await page.WaitForTimeoutAsync(600);
        Assert.Equal("0.1", await page.Locator("#albuminUnit").InputValueAsync());
        await page.EvaluateAsync("calculateResult()");
        Assert.Equal("0.1", await page.Locator("#albuminUnit").InputValueAsync());
        await page.ReloadAsync();
        await Assertions.Expect(page.Locator(".bioage-live-readout")).ToHaveAttributeAsync("data-complete", "true");
        Assert.Equal("0.1", await page.Locator("#albuminUnit").InputValueAsync());
    }

    [Theory]
    [InlineData("pheno")]
    [InlineData("bortz")]
    public async Task IncompleteReading_ConfirmedUnitSurvivesReload(string clock)
    {
        await using var context = await NewContextAsync();
        var page = await context.NewPageAsync();
        await page.GotoAsync($"/{clock}-age");
        await FillBioageStepOneAsync(page, "2026-09-01");
        await page.Locator("#albumin").FillAsync("45");
        var suggestion = page.Locator("#albumin-unit-suggestion");
        await Assertions.Expect(suggestion).ToHaveTextAsync("Use g/L");
        await Assertions.Expect(page.Locator("#albuminUnit")).ToHaveValueAsync("0.1");
        await suggestion.ClickAsync();
        await Assertions.Expect(page.Locator("#albuminUnit")).ToHaveValueAsync("1");
        await page.WaitForFunctionAsync("clock => JSON.parse(sessionStorage.getItem(`bioageDraft:${clock}:v1`))?.fields?.albuminUnit?.value === '1'", clock);
        var reading = await page.Locator(".bioage-live-readout__value").InnerTextAsync();
        await page.ReloadAsync();
        await Assertions.Expect(page.Locator(".bioage-live-readout__value")).ToHaveTextAsync(reading);
        await Assertions.Expect(page.Locator("#albuminUnit")).ToHaveValueAsync("1");
        Assert.Equal(1, await page.Locator(".biomarker-card input").EvaluateAllAsync<int>("inputs => inputs.filter(input => input.value !== '').length"));
    }

    [Theory]
    [InlineData("pheno")]
    [InlineData("bortz")]
    public async Task IncompleteReading_EquivalentUnitsKeepTheSameAge(string clock)
    {
        await using var context = await NewContextAsync();
        var page = await context.NewPageAsync();
        await page.GotoAsync($"/{clock}-age");
        await FillBioageStepOneAsync(page, "2026-09-01");
        var value = page.Locator(".bioage-live-readout__value");
        await Assertions.Expect(value).ToHaveTextAsync(new System.Text.RegularExpressions.Regex(@"^\d+\.\d$"));
        var baseline = await value.InnerTextAsync();
        await page.Locator("#glucoseUnit").SelectOptionAsync("18.016");
        await page.WaitForTimeoutAsync(500);
        Assert.Equal(baseline, await value.InnerTextAsync());
        await SetFormValuesAsync(page, new() { ["glucose"] = "8", ["glucoseUnit"] = "1" });
        await Assertions.Expect(value).Not.ToHaveTextAsync(baseline);
        var metric = await value.InnerTextAsync();
        await SetFormValuesAsync(page, new() { ["glucose"] = "144.128", ["glucoseUnit"] = "18.016" });
        await page.WaitForTimeoutAsync(500);
        Assert.Equal(metric, await value.InnerTextAsync());
        await Assertions.Expect(page.Locator("#continueButton")).ToBeHiddenAsync();
    }

    [Fact]
    public async Task EditingWbc_UpdatesCountHintsWithoutMeasuringOrReplacingTheFields()
    {
        await using var context = await NewContextAsync(reduce: false, width: 390, height: 844);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/bortz-age");
        await FillBioageStepOneAsync(page, "2026-09-01");
        var wbc = page.Locator("#wbc");
        await wbc.FillAsync("6.1");
        await page.Locator("#lymphocyte_percentage").FillAsync("3.5");
        await page.Locator("#neutrophil_percentage").FillAsync("3.2");
        await page.Locator("#monocyte_percentage").FillAsync("0.4");
        await wbc.FocusAsync();
        var reads = await wbc.EvaluateAsync<int>("""
            input => {
                const buttons = [...input.form.querySelectorAll('.bioage-unit-suggestion')];
                if (buttons.length !== 3) throw new Error('Expected three count suggestions');
                let reads = 0;
                const width = Object.getOwnPropertyDescriptor(HTMLElement.prototype, 'offsetWidth').get;
                for (const card of input.form.querySelectorAll('.biomarker-card')) {
                    Object.defineProperty(card, 'offsetWidth', { get() { reads++; return width.call(this); } });
                }
                for (const value of ['0.3', '6.1', '0.3', '6.1']) {
                    input.value = value;
                    input.dispatchEvent(new Event('input', { bubbles: true }));
                    if (buttons.some(button => !button.isConnected || button.hidden !== (value === '0.3')))
                        throw new Error('Count suggestions must follow WBC in place');
                }
                return reads;
            }
            """);
        Assert.Equal(0, reads);
        await Assertions.Expect(wbc).ToBeFocusedAsync();
    }

    [Theory]
    [InlineData("5", "2.1", "10⁹/L", "2.2", "10⁹/L", "0.7001", "0.7")]
    [InlineData("5", "2", "10⁹/L", "55", "%", "0,75", "0,25")]
    [InlineData("6.54", "28.6", "%", "4.198", "10⁹/L", "0.473", "0.471")]
    public async Task CombinedDifferentials_BlockFullAndPartialReadings(
        string total, string lymphocytes, string lymphocyteUnit, string neutrophils, string neutrophilUnit,
        string excess, string correction)
    {
        await using var context = await NewContextAsync(width: 390, height: 844);
        var page = await context.NewPageAsync();
        await OpenPanelAsync(page, "bortz");
        var next = page.Locator("#continueButton");
        var reading = page.Locator(".bioage-live-readout__value");
        var monocytes = page.Locator("#monocyte_percentage");
        await page.Locator("#wbc").FillAsync(total);
        await page.Locator("#lymphocyte_percentage").FillAsync(lymphocytes);
        await page.Locator("#lymphocyte_percentageUnit").SelectOptionAsync(new SelectOptionValue { Label = lymphocyteUnit });
        await page.Locator("#neutrophil_percentage").FillAsync(neutrophils);
        await page.Locator("#neutrophil_percentageUnit").SelectOptionAsync(new SelectOptionValue { Label = neutrophilUnit });
        await monocytes.FillAsync(correction);
        await page.Locator("#monocyte_percentageUnit").SelectOptionAsync(new SelectOptionValue { Label = "10³/µL" });
        await Assertions.Expect(next).ToBeEnabledAsync();

        await monocytes.FillAsync(excess);
        Assert.Equal("—", await reading.InnerTextAsync());
        Assert.False(await page.EvaluateAsync<bool>("() => LwcBioageFlow.flushLiveInstrument()"));
        await Assertions.Expect(monocytes).ToBeFocusedAsync();
        await Assertions.Expect(next).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#differential-total-error")).ToBeVisibleAsync();
        await page.EvaluateAsync("() => proceedToNextPage()");
        Assert.Null(await page.EvaluateAsync<string?>("sessionStorage.getItem('biomarkerData')"));
        await page.Locator("#albumin").FillAsync("");
        await page.EvaluateAsync("() => LwcBioageFlow.flushLiveInstrument()");
        await Assertions.Expect(reading).ToHaveTextAsync("—");
        await monocytes.FillAsync(correction);
        await Assertions.Expect(page.Locator("#differential-total-error")).ToBeHiddenAsync();
        await Assertions.Expect(reading).Not.ToHaveTextAsync("—");
    }

    [Theory]
    [InlineData("pheno", "lymphocyte")]
    [InlineData("bortz", "lymphocyte_percentage")]
    [InlineData("bortz", "neutrophil_percentage")]
    [InlineData("bortz", "monocyte_percentage")]
    public async Task DifferentialAboveWbc_BlocksFullAndPartialReadingsUntilCorrected(string clock, string id)
    {
        await using var context = await NewContextAsync(width: 390, height: 844);
        var page = await context.NewPageAsync();
        await OpenPanelAsync(page, clock);
        var wbc = page.Locator("#wbc");
        var count = page.Locator($"#{id}");
        var unit = page.Locator($"#{id}Unit");
        var next = page.Locator("#continueButton");
        if (clock == "bortz")
        {
            // Leave room for the count being tested before WBC drops below it.
            await page.Locator("#lymphocyte_percentage").FillAsync("15");
            await page.Locator("#neutrophil_percentage").FillAsync("20");
        }
        await wbc.FillAsync("6.1");
        await count.FillAsync("3,5");
        await unit.SelectOptionAsync(new SelectOptionValue { Label = "10³/µL" });
        await Assertions.Expect(next).ToBeEnabledAsync();

        await wbc.FillAsync("3");
        Assert.Equal("—", await page.Locator(".bioage-live-readout__value").InnerTextAsync());
        Assert.False(await page.EvaluateAsync<bool>("() => LwcBioageFlow.flushLiveInstrument()"));
        await Assertions.Expect(wbc).ToBeFocusedAsync();
        await Assertions.Expect(next).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator(".bioage-live-readout__value")).ToHaveTextAsync("—");
        await Assertions.Expect(count).ToHaveValueAsync("3,5");
        await Assertions.Expect(unit.Locator("option:checked")).ToHaveTextAsync("10³/µL");
        await Assertions.Expect(page.Locator($"#{id}-entry-error")).ToContainTextAsync("WBC");
        await page.EvaluateAsync("() => proceedToNextPage()");
        Assert.Null(await page.EvaluateAsync<string?>("sessionStorage.getItem('biomarkerData')"));

        await page.ReloadAsync();
        await Assertions.Expect(page.Locator($"#{id}-entry-error")).ToBeVisibleAsync();
        await Assertions.Expect(count).ToHaveValueAsync("3,5");
        await Assertions.Expect(unit.Locator("option:checked")).ToHaveTextAsync("10³/µL");
        await page.Locator("#albumin").FillAsync("");
        await page.EvaluateAsync("() => LwcBioageFlow.flushLiveInstrument()");
        await Assertions.Expect(page.Locator(".bioage-live-readout__value")).ToHaveTextAsync("—");
        await count.FillAsync("9");
        await wbc.FillAsync("");
        await page.EvaluateAsync("() => LwcBioageFlow.flushLiveInstrument()");
        await Assertions.Expect(page.Locator(".bioage-live-readout__value")).ToHaveTextAsync("—");
        await Assertions.Expect(count).ToHaveValueAsync("9");
        await unit.SelectOptionAsync(new SelectOptionValue { Label = "%" });
        await Assertions.Expect(page.Locator($"#{id}-entry-error")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator(".bioage-live-readout__value")).Not.ToHaveTextAsync("—");
        await count.FillAsync("101");
        await Assertions.Expect(page.Locator(".bioage-live-readout__value")).ToHaveTextAsync("—");
    }

    [Theory]
    [InlineData("pheno", "lymphocyte")]
    [InlineData("bortz", "lymphocyte_percentage")]
    public async Task DifferentialCount_OnlyChangesTheReadingAfterConfirmation(string clock, string id)
    {
        await using var context = await NewContextAsync(width: 390, height: 844);
        var page = await context.NewPageAsync();
        await page.GotoAsync($"/{clock}-age");
        await FillBioageStepOneAsync(page, "2026-09-01");
        var input = page.Locator($"#{id}");
        var unit = page.Locator($"#{id}Unit");
        var selected = unit.Locator("option:checked");
        var suggestion = page.Locator($"#{id}-unit-suggestion");
        var reading = page.Locator(".bioage-live-readout__value");
        var wbc = page.Locator("#wbc");
        await wbc.FillAsync("6");
        await input.FillAsync("1,");
        await Assertions.Expect(suggestion).ToBeHiddenAsync();
        await input.FillAsync("1,8");
        await Assertions.Expect(suggestion).ToHaveTextAsync("Use 10⁹/L");
        var original = await suggestion.ElementHandleAsync();
        await input.PressSequentiallyAsync("00");
        // A comma followed by three digits is ambiguous. Reuse the action when unambiguous again.
        await Assertions.Expect(suggestion).ToBeHiddenAsync();
        await input.PressAsync("Backspace");
        await Assertions.Expect(suggestion).ToBeVisibleAsync();
        Assert.True(await original!.EvaluateAsync<bool>("button => button.isConnected && !button.hidden"));
        await Assertions.Expect(input).ToBeFocusedAsync();

        await wbc.FillAsync("1.8");
        await Assertions.Expect(suggestion).ToBeHiddenAsync();
        await wbc.FillAsync("6");
        await Assertions.Expect(suggestion).ToBeVisibleAsync();
        await page.EvaluateAsync("() => window.LwcBioageFlow.flushLiveInstrument()");
        await Assertions.Expect(selected).ToHaveTextAsync("%");
        Assert.Equal(1.8, await page.EvaluateAsync<double>("([id, clock]) => window.LwcBioageFlow.readBiomarkerModelValue(id, clock)", new[] { id, clock }));
        var percentage = await reading.InnerTextAsync();
        await page.ReloadAsync();
        await Assertions.Expect(reading).ToHaveTextAsync(percentage);
        await Assertions.Expect(selected).ToHaveTextAsync("%");
        await Assertions.Expect(suggestion).ToBeVisibleAsync();
        await input.PressAsync("Tab");
        await Assertions.Expect(unit).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(suggestion).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(unit).ToBeFocusedAsync();
        await Assertions.Expect(selected).ToHaveTextAsync("10⁹/L");
        await Assertions.Expect(suggestion).ToBeHiddenAsync();
        await Assertions.Expect(reading).Not.ToHaveTextAsync(percentage);
        await Assertions.Expect(reading).ToHaveTextAsync(new System.Text.RegularExpressions.Regex(@"^\d+\.\d$"));
        var counted = await reading.InnerTextAsync();
        await page.ReloadAsync();
        await Assertions.Expect(selected).ToHaveTextAsync("10⁹/L");
        await Assertions.Expect(reading).ToHaveTextAsync(counted);
        await Assertions.Expect(input).ToHaveValueAsync("1,80");

        // 1.8 of 6 is the same reading as 30 %. Respect a subsequent explicit % even for unusually low values.
        await unit.SelectOptionAsync(new SelectOptionValue { Label = "%" });
        await input.FillAsync("30");
        await page.EvaluateAsync("() => window.LwcBioageFlow.flushLiveInstrument()");
        await Assertions.Expect(reading).ToHaveTextAsync(counted);
        await input.FillAsync("1.8");
        await Assertions.Expect(reading).ToHaveTextAsync(percentage);
        await Assertions.Expect(selected).ToHaveTextAsync("%");
        await Assertions.Expect(suggestion).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator($".biomarker-card:has(#{id})")).ToHaveAttributeAsync("data-bioage-range", "far");
    }

    [Theory]
    [InlineData("pheno")]
    [InlineData("bortz")]
    public async Task UpdateMode_KeepsItsExplicitCalculationAndExistingPresentation(string clock)
    {
        await using var context = await NewContextAsync();
        await context.AddInitScriptAsync("sessionStorage.setItem('selectedAthlete', JSON.stringify({Name:'Browser Test Athlete',DateOfBirth:{Year:1980,Month:5,Day:20},Biomarkers:[]}))");
        var page = await context.NewPageAsync();
        await page.GotoAsync($"/{clock}-age?update=1");
        await page.WaitForFunctionAsync("() => document.querySelector('#lwc-step-2')?.classList.contains('lwc-step--visible')");
        await FillBloodDrawDateAsync(page, "2026-09-01");
        if (clock == "bortz") await FillBortzBiomarkersAsync(page);
        else await FillPhenoBiomarkersAsync(page);
        await page.WaitForTimeoutAsync(600);
        Assert.False(await page.Locator("#continueButton").IsVisibleAsync());
        await FlowActionDockBrowserTests.RevealBioageResultAsync(page);
        await Assertions.Expect(page.Locator("#continueButton")).ToBeVisibleAsync();
        Assert.Equal(0, await page.Locator(".bioage-live-instrument, .bioage-live-readout, .bioage-age-lane, [data-bioage-range], [data-bioage-wake]").CountAsync());
    }

    [Theory]
    [InlineData("pheno", 390)]
    [InlineData("bortz", 1280)]
    public async Task AgeLane_DrawsTheResultAndTheAgeAtTheDrawOnOneScaleFromBirth(string clock, int width)
    {
        await using var context = await NewContextAsync(width: width);
        var page = await context.NewPageAsync();
        await OpenPanelAsync(page, clock);
        var first = await ReadLaneAsync(page);
        AssertDrawn(first, SettledEnd(first));
        Assert.Equal(first.Age >= first.Chronological, first.Tone == "average");

        var old = await page.Locator("#animatedAge").InnerTextAsync();
        await page.Locator("#glucose").FillAsync("30");
        await page.Locator("#glucose").BlurAsync();
        await page.WaitForFunctionAsync("old => document.getElementById('animatedAge').textContent !== old && document.querySelector('.bioage-age-lane').dataset.bioageGapTone === 'average'", old);
        var older = await ReadLaneAsync(page);
        AssertDrawn(older, SettledEnd(older));
        Assert.True(older.Knob > older.Tick);
    }

    [Fact]
    public async Task AgeLane_KeepsTheRollingFigureAndBothBarEndsTogetherOnAnInterruptedEdit()
    {
        await using var context = await NewContextAsync(width: 390);
        var page = await context.NewPageAsync();
        await OpenPanelAsync(page, "pheno");
        var original = await ReadLaneAsync(page);
        var now = DateTime.UtcNow;
        await page.Clock.InstallAsync(new() { TimeDate = now.AddMinutes(-1) });
        await page.Clock.PauseAtAsync(now);
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.NoPreference });

        await SetFormValuesAsync(page, new() { ["glucose"] = "30" });
        await page.Clock.RunForAsync(330); // Commit the field and advance partway through the rising count.
        var rising = await ReadLaneAsync(page);
        Assert.InRange(rising.Shown, original.Chronological + 1, rising.Age - 1);
        var risingEnd = SettledEnd(rising);
        AssertDrawn(rising, risingEnd);

        await SetFormValuesAsync(page, new() { ["glucose"] = "5" });
        await page.Clock.RunForAsync(89); // The previous count continues until the 90 ms commit debounce.
        var interrupted = await ReadLaneAsync(page);
        await page.Clock.RunForAsync(1);
        var resumed = await ReadLaneAsync(page);
        Assert.Equal(original.Age, resumed.Age);
        Assert.Equal(interrupted.Shown, resumed.Shown);
        var fallingEnd = Math.Ceiling((Math.Max(interrupted.Shown, resumed.Chronological) + 1) / 10) * 10;
        AssertDrawn(resumed, fallingEnd);

        await page.Clock.RunForAsync(310); // The knob crosses the draw tick on the way back.
        var falling = await ReadLaneAsync(page);
        Assert.InRange(falling.Shown, original.Age, resumed.Shown - 1);
        AssertDrawn(falling, fallingEnd);
        await page.Clock.RunForAsync(1000); // Finish the count and refit the settled pair.
        var settled = await ReadLaneAsync(page);
        Assert.Equal(original.Age, settled.Shown);
        AssertDrawn(settled, SettledEnd(original));
    }

    private static double SettledEnd(LaneReading lane) =>
        Math.Ceiling((Math.Max(lane.Age, lane.Chronological) + 1) / 10) * 10;

    [Fact]
    public async Task NarrowResult_LeavesRoomForTheEnlargedClockHeadingBesideShare()
    {
        await using var context = await NewContextAsync(width: 320, height: 568);
        var page = await context.NewPageAsync();
        await OpenPanelAsync(page, "bortz");
        var fits = await page.EvaluateAsync<bool>("""
            async () => {
                document.documentElement.style.fontSize = '200%';
                await document.fonts.ready;
                const result = document.querySelector('.bioageform.show');
                const share = result.querySelector('.bioage-result-share').getBoundingClientRect();
                const range = document.createRange();
                range.selectNodeContents(result.querySelector('#validAgeInput > div:first-child'));
                const lines = [...range.getClientRects()];
                return share.width >= 44 && lines.length > 0 && lines.every(line =>
                    line.right <= share.left || line.bottom <= share.top || line.top >= share.bottom);
            }
            """);
        Assert.True(fits, "The Share button covers part of the enlarged clock heading.");
    }

    private static void AssertDrawn(LaneReading lane, double end)
    {
        const double tolerance = .001;
        Assert.Equal("true", lane.Hidden);
        Assert.InRange(lane.Knob, lane.Shown / end - tolerance, lane.Shown / end + tolerance);
        Assert.InRange(lane.Tick, lane.Chronological / end - tolerance, lane.Chronological / end + tolerance);
        Assert.InRange(lane.Bar[0], Math.Min(lane.Knob, lane.Tick) - tolerance, Math.Min(lane.Knob, lane.Tick) + tolerance);
        Assert.InRange(lane.Bar[1], Math.Max(lane.Knob, lane.Tick) - tolerance, Math.Max(lane.Knob, lane.Tick) + tolerance);
    }

    private static Task<LaneReading> ReadLaneAsync(IPage page) =>
        page.EvaluateAsync<LaneReading>("""
            () => {
                const result = document.querySelector('.bioageform.show');
                const lane = result.querySelector('.bioage-age-lane');
                const box = lane.getBoundingClientRect();
                const years = element => {
                    const rect = lane.querySelector(element).getBoundingClientRect();
                    return [rect.left - box.left, rect.right - box.left, rect.left + rect.width / 2 - box.left].map(x => x / box.width);
                };
                return {
                    age: Number(document.getElementById('animatedAge').textContent),
                    shown: Number(result.querySelector('[data-bioage-result-visual]').textContent),
                    chronological: Number(result.dataset.chronologicalAge),
                    hidden: lane.getAttribute('aria-hidden'),
                    tone: lane.dataset.bioageGapTone,
                    knob: years('.bioage-age-lane__knob')[2],
                    tick: years('.bioage-age-lane__tick')[2],
                    bar: years('.bioage-age-lane__bar').slice(0, 2)
                };
            }
            """);

    private sealed class LaneReading
    {
        public double Age { get; set; }
        public double Shown { get; set; }
        public double Chronological { get; set; }
        public string Hidden { get; set; } = "";
        public string Tone { get; set; } = "";
        public double Knob { get; set; }
        public double Tick { get; set; }
        public double[] Bar { get; set; } = [];
    }

    [Theory]
    [InlineData("pheno", ColorScheme.Light)]
    [InlineData("pheno", ColorScheme.Dark)]
    [InlineData("bortz", ColorScheme.Light)]
    [InlineData("bortz", ColorScheme.Dark)]
    public async Task NarrowPanelWithNativeScrollbar_KeepsEveryUnitReadable(string clock, ColorScheme theme)
    {
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new()
        {
            Headless = true, IgnoreDefaultArgs = ["--hide-scrollbars"]
        });
        await using var context = await browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), Locale = "en-US",
            ViewportSize = new() { Width = 160, Height = 450 },
            ColorScheme = theme, ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await OpenPanelAsync(page, clock);
        await page.EvaluateAsync("() => document.fonts.ready");
        var clipped = await page.Locator("#lwc-step-2 select").EvaluateAllAsync<string[]>(
            """
            selects => {
                const context = document.createElement('canvas').getContext('2d');
                return selects.flatMap(select => {
                    if (!select.getBoundingClientRect().width) return [];
                    const style = getComputedStyle(select);
                    context.font = `${style.fontWeight} ${style.fontSize} ${style.fontFamily}`;
                    const width = select.clientWidth - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight);
                    return [...select.options].filter(option => context.measureText(option.textContent.trim()).width > width + 1)
                        .map(option => `${select.id}: ${option.textContent} exceeds ${width}px`);
                });
            }
            """);
        Assert.Empty(clipped);
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
    }

    [Theory]
    [InlineData("pheno", ColorScheme.Light)]
    [InlineData("pheno", ColorScheme.Dark)]
    [InlineData("bortz", ColorScheme.Light)]
    [InlineData("bortz", ColorScheme.Dark)]
    public async Task WaitingDomains_KeepTheirFieldNamesReadable(string clock, ColorScheme theme)
    {
        await using var context = await NewContextAsync();
        var page = await context.NewPageAsync();
        await page.EmulateMediaAsync(new() { ColorScheme = theme });
        await page.GotoAsync($"/{clock}-age");
        await FillBioageStepOneAsync(page, "2026-09-01");
        var contrast = await page.Locator("[data-bioage-wake='dormant'] .biomarker-card-header").First.EvaluateAsync<double>(
            """
            element => {
                const parse = value => value.match(/[\d.]+/g).map(Number);
                const foreground = parse(getComputedStyle(element).color);
                const opacity = Number(getComputedStyle(element.closest('fieldset')).opacity);
                let parent = element, background;
                while (parent) {
                    const color = parse(getComputedStyle(parent).backgroundColor);
                    if (color.length === 3 || color[3] > 0) { background = color; break; }
                    parent = parent.parentElement;
                }
                background ||= [255,255,255];
                const effective = foreground.slice(0,3).map((value,index) => value * opacity + background[index] * (1-opacity));
                const luminance = color => color.slice(0,3).map(value => {
                    value /= 255; return value <= .04045 ? value / 12.92 : ((value + .055) / 1.055) ** 2.4;
                }).reduce((total,value,index) => total + value * [.2126,.7152,.0722][index], 0);
                const light = luminance(effective), dark = luminance(background);
                return (Math.max(light,dark) + .05) / (Math.min(light,dark) + .05);
            }
            """);
        Assert.True(contrast >= 4.5, $"{clock} {theme}: waiting field names have only {contrast:F2}:1 contrast.");
    }

    [Theory]
    [InlineData("pheno", 390)]
    [InlineData("bortz", 390)]
    [InlineData("pheno", 1440)]
    [InlineData("bortz", 1440)]
    public async Task LastMeasurement_WaitsForEnterAndFocusesTheResultInAnyOrder(string clock, int width)
    {
        await using var context = await NewContextAsync(width: width, height: 844);
        var page = await context.NewPageAsync();
        await OpenPanelAsync(page, clock);
        var readout = page.Locator(".bioage-live-readout");
        var albumin = page.Locator("#albumin");
        var result = page.Locator(".bioageform.show");
        await albumin.FillAsync("");
        await Assertions.Expect(result).ToHaveCountAsync(0);
        if (width == 390)
        {
            var last = page.Locator(".biomarker-card input").Last;
            await last.PressAsync("Enter");
            await Assertions.Expect(albumin).ToBeFocusedAsync();
            await Assertions.Expect(albumin).ToHaveAttributeAsync("enterkeyhint", "done");
        }
        await WaitForManagedActionStacksSettledAsync(page);
        var top = await page.EvaluateAsync<double>("scrollY");
        await albumin.PressSequentiallyAsync("45");
        await Assertions.Expect(readout).ToHaveAttributeAsync("data-complete", "true");
        await Assertions.Expect(readout).ToHaveAttributeAsync("data-result-place", "below");
        await Assertions.Expect(albumin).ToBeFocusedAsync();
        Assert.InRange(Math.Abs(await page.EvaluateAsync<double>("scrollY") - top), 0, 2);
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(result).ToBeFocusedAsync();
        await Assertions.Expect(readout).ToHaveAttributeAsync("data-result-place", "here");
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.Locator(".bioage-result-share")).ToBeFocusedAsync();
        await page.EvaluateAsync("window.scrollTo({ top: document.documentElement.scrollHeight, behavior: 'instant' })");
        await Assertions.Expect(readout).ToHaveAttributeAsync("data-result-place", "above");
        await readout.PressAsync("Space");
        await Assertions.Expect(result).ToBeFocusedAsync();
        await Assertions.Expect(readout).ToHaveAttributeAsync("data-result-place", "here");
    }

    [Fact]
    public async Task ShortResult_AccountsForTheEnlargedDockAndCallsOnlyOnArrival()
    {
        await using var context = await NewContextAsync(false, 844, 390);
        var page = await context.NewPageAsync();
        await page.AddInitScriptAsync("""
            window.callsToResult = 0;
            document.addEventListener('animationstart', e => {
                if (e.animationName === 'bioage-result-call') callsToResult++;
            });
            """);
        await OpenPanelAsync(page, "bortz");
        await page.WaitForFunctionAsync("() => callsToResult === 1");
        await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
        await WaitForManagedActionStacksSettledAsync(page);
        await page.Locator("#albumin").FillAsync("46");
        await Assertions.Expect(page.Locator(".bioage-live-readout")).ToHaveAttributeAsync("data-complete", "true");
        await WaitForFiniteAnimationsAsync(page);
        Assert.Equal(1, await page.EvaluateAsync<int>("callsToResult"));
        await page.Keyboard.PressAsync("Enter");
        await page.WaitForFunctionAsync("""
            () => {
                const figure = document.querySelector('#animatedAge').getBoundingClientRect();
                const dock = document.querySelector('.flow-action-stack--docked').getBoundingClientRect();
                return figure.top >= 44 && figure.bottom <= dock.top
                    && document.querySelector('.bioage-live-readout').dataset.resultPlace === 'here';
            }
            """);
    }

    [Theory]
    [InlineData("pheno")]
    [InlineData("bortz")]
    public async Task ReadoutClick_ReturnsToTheResultAfterManualScroll(string clock)
    {
        await using var context = await NewContextAsync(true, 390, 844);
        var page = await context.NewPageAsync();
        await OpenPanelAsync(page, clock);
        await FlowActionDockBrowserTests.RevealBioageResultAsync(page);
        await Assertions.Expect(page.Locator("#animatedAge")).ToBeInViewportAsync();
        await page.Locator("#wbc").FocusAsync();
        await Assertions.Expect(page.Locator(".bioage-live-readout--shown")).ToBeVisibleAsync();
        await page.Locator(".bioage-live-readout--shown").ClickAsync();
        await Assertions.Expect(page.Locator("#animatedAge")).ToBeInViewportAsync();
    }

    [Theory]
    [InlineData("pheno")]
    [InlineData("bortz")]
    public async Task ExplicitCalculationDuringArrival_AlignsTheSettledResultBelowTheHeader(string clock)
    {
        await using var context = await NewContextAsync(false, 390, 844);
        var page = await context.NewPageAsync();
        await OpenPanelAsync(page, clock);
        await page.EvaluateAsync("() => document.fonts.ready");
        await page.EvaluateAsync(
            """
            () => {
                document.documentElement.style.fontSize = '200%';
                const result = document.querySelector('.bioageform.show');
                // Hold the real CSS arrival at its initial offset to reproduce a
                // Calculate click during the card's movement without a timer race.
                result.style.animation = 'none';
                void result.offsetWidth;
                result.style.removeProperty('animation');
                const arrival = result.getAnimations().find(animation => animation.animationName === 'bioage-card-settle');
                if (!arrival) throw new Error('The result arrival animation was not created.');
                arrival.pause();
                arrival.currentTime = 0;
                calculateResult();
            }
            """);
        await page.WaitForFunctionAsync("() => document.querySelector('.bioageform.show')?.dataset.bioageResultStage === 'rank'");
        var layout = await page.EvaluateAsync<double[]>(
            """
            () => {
                const result = document.querySelector('.bioageform.show');
                result.getAnimations().forEach(animation => animation.finish());
                return [document.querySelector('#validAgeInput > div:first-child').getBoundingClientRect().top,
                    parseFloat(getComputedStyle(document.documentElement).scrollPaddingTop),
                    document.querySelector('#animatedAge').getBoundingClientRect().bottom,
                    document.querySelector('.phenoage-result-actions, .bioage-result-actions').getBoundingClientRect().top];
            }
            """);
        Assert.True(layout[0] >= layout[1] - 1, $"{clock}: the settled label is behind the header ({layout[0]} < {layout[1]}).");
        Assert.True(layout[2] <= layout[3] - 8, $"{clock}: the settled score is behind the actions ({layout[2]} >= {layout[3]}).");
    }
}
