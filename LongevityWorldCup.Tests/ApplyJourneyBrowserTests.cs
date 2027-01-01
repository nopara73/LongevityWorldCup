using System.Text.Json;
using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;
using static LongevityWorldCup.Tests.FlowActionDockBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed class ApplyJourneyBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ApplicationSubmission_OnlyOffersAReviewAfterAcceptanceAndPreservesTheRememberedAthlete(bool accepted)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await page.RouteAsync("**/api/application/submission-report", route => route.FulfillAsync(new() { Status = 204 }));
        await page.RouteAsync("**/api/application/application", route => route.FulfillAsync(new()
        {
            Status = accepted ? 200 : 400, ContentType = "application/json",
            Body = accepted ? """{"success":true,"paymentRequired":false}""" : """{"message":"Rejected"}"""
        }));
        await page.GotoAsync("/apply");
        // Stage 1 is in the HTML before initialization adds the divisions that fillFakeData selects from.
        await page.WaitForFunctionAsync("""
            () => document.body.dataset.convergenceStage === '1'
                && !document.documentElement.hasAttribute('data-initial-view')
            """);
        await page.EvaluateAsync("""
            () => {
                localStorage.selectedAthleteName = 'Another athlete';
                fillFakeData();
                document.getElementById('name').value = 'Lina Fox';
                sessionStorage.bioageClock = 'pheno';
                sessionStorage.chronoPhenoDifference = '-2';
                sessionStorage.biomarkerData = JSON.stringify({DateOfBirth:{Year:1990,Month:1,Day:9},
                    Biomarkers:[{Date:'2026-05-28',...Object.fromEntries(PHENO_RESULT_BIOMARKER_KEYS.map(key => [key, 5]))}]});
                currentStage = 7;
                goToStage(7);
            }
            """);
        var sent = page.WaitForRequestAsync("**/api/application/application");
        await page.Locator("#nextButton").ClickAsync();
        await sent;
        await Assertions.Expect(page.Locator("#custom-alert-close")).ToBeVisibleAsync();
        Assert.Equal("Another athlete", await page.EvaluateAsync<string>("localStorage.selectedAthleteName"));
        Assert.Equal(accepted ? "Lina Fox" : null, await page.EvaluateAsync<string?>("JSON.parse(localStorage.getItem('applicationInReview'))?.name"));
        if (!accepted) return;

        await page.GotoAsync("/select-athlete");
        var input = page.Locator("#playAthleteInput");
        await input.FillAsync("Lina Fox");
        await Assertions.Expect(page.Locator(".athlete-option--waiting")).ToBeVisibleAsync();
        await input.PressAsync("Enter");
        await page.WaitForURLAsync("**/review?from=waiting-application");
        await Assertions.Expect(page.Locator("#contactEmailPlaceholder")).ToHaveTextAsync("fake.athlete@longevityworldcup.com");
    }

    [Theory]
    [InlineData("pheno", "2026-09-01")]
    [InlineData("bortz", "2027-01-01")]
    public async Task LabUpload_ContinuesToApplyWithoutRepeatingProofOrEmail(string clock, string drawDate)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, HasTouch = true, IsMobile = true,
            ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        var id = Guid.NewGuid().ToString();
        const string email = "labs@example.test";
        await page.RouteAsync("**/api/labs/submit", route => route.FulfillAsync(new()
        {
            Json = new { applicationId = id }
        }));
        await page.RouteAsync("**/api/labs/resume", route => route.FulfillAsync(new()
        {
            Json = new { applicationId = id, email, clock, draft = new { stage = 1 }, version = 0 }
        }));
        await page.RouteAsync("**/api/labs/progress", route => route.FulfillAsync(new() { Json = new { version = 1 } }));
        await page.RouteAsync("**/api/application/submission-report", route => route.FulfillAsync(new() { Status = 204 }));
        await page.RouteAsync("**/api/application/application", route => route.FulfillAsync(new()
        {
            Json = new { success = true, paymentRequired = false }
        }));

        await page.Clock.SetFixedTimeAsync(new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc));
        await page.GotoAsync($"/{clock}-age");
        if (clock == "bortz")
            await page.EvaluateAsync("sessionStorage.setItem('pendingPaymentOffer', JSON.stringify({ source:'join-game', offerType:'pro', amountUsd:100, currency:'USD' }))");
        await FillBioageStepOneAsync(page, drawDate);
        await page.Locator("#wbc").FillAsync("6.5");
        await page.Locator("#uploadLabs").ClickAsync();
        var files = ProofReviewWorkspaceBrowserTests.CreatePages(3);
        // Paste one more page while the selected reports are still being read.
        await page.Locator("#lab-files").EvaluateAsync("""
            (input, bytes) => {
                const data = new DataTransfer();
                data.items.add(new File([Uint8Array.from(atob(bytes), c => c.charCodeAt(0))], 'extra.png', { type: 'image/png' }));
                input.addEventListener('change', () => input.dispatchEvent(
                    new ClipboardEvent('paste', { clipboardData: data, bubbles: true, cancelable: true })), { once: true });
            }
            """, Convert.ToBase64String(files[2].Buffer));
        await page.Locator("#lab-files").SetInputFilesAsync(files[..2]);
        await page.Locator("#lab-email").FillAsync(email);
        var intake = await page.RunAndWaitForRequestAsync(() => page.Locator(".lab-submit").ClickAsync(), "**/api/labs/submit");
        using var upload = JsonDocument.Parse(intake.PostData!);
        Assert.Equal(3, upload.RootElement.GetProperty("proofPics").GetArrayLength());
        Assert.Equal(drawDate, upload.RootElement.GetProperty("drawDate").GetString());
        Assert.Equal(clock, upload.RootElement.GetProperty("clock").GetString());
        if (clock == "bortz")
        {
            var offer = upload.RootElement.GetProperty("paymentOffer");
            Assert.Equal("amateur", offer.GetProperty("offerType").GetString());
            Assert.Equal(10, offer.GetProperty("amountUsd").GetDecimal());
        }
        Assert.Equal(email, upload.RootElement.GetProperty("accountEmail").GetString());

        await page.WaitForSelectorAsync("#name:visible");
        await Assertions.Expect(page.Locator("[data-received].completed")).ToHaveCountAsync(2);
        await Assertions.Expect(page.Locator("#backButton")).ToBeHiddenAsync();
        await page.Locator("#name").FillAsync("Lina Fox");
        await page.Locator("#division").SelectOptionAsync(new SelectOptionValue { Label = "Open" });
        await page.Locator("#flag").FillAsync("Cyberspace");
        await page.Locator("#flag").BlurAsync();
        var next = page.Locator("#nextButton");
        await next.ClickAsync();
        await page.Locator("#why").FillAsync("I want to keep running with my grandchildren when I turn ninety.");
        await next.ClickAsync();
        await page.WaitForSelectorAsync("body[data-convergence-stage='3']");
        await next.ClickAsync();
        await page.WaitForSelectorAsync("body[data-convergence-stage='4']");
        await page.Locator("#profilePicInput").SetInputFilesAsync(files[0]);
        await page.Locator("#cropButton").ClickAsync();
        await next.ClickAsync();
        await page.Locator("#mediaContact").FillAsync("@lina_runs");
        await Assertions.Expect(next).ToHaveTextAsync("Apply");
        var submit = await page.RunAndWaitForRequestAsync(() => next.ClickAsync(), "**/api/application/application");
        using var request = JsonDocument.Parse(submit.PostData!);
        var applicant = request.RootElement;
        Assert.Equal(upload.RootElement.GetProperty("token").GetString(), applicant.GetProperty("labToken").GetString());
        Assert.Equal(id, applicant.GetProperty("submissionId").GetString());
        Assert.Equal(email, applicant.GetProperty("accountEmail").GetString());
        Assert.False(applicant.TryGetProperty("proofPics", out _));
        Assert.False(applicant.TryGetProperty("biomarkers", out _));
    }

    private static Task StubAthleteChoicesAsync(IBrowserContext context) =>
        context.RouteAsync("**/api/data/athletes", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = """
                [
                  {"Name":"Juno Vale","Flag":"Iceland","Division":"Women's","DateOfBirth":{"Year":1984,"Month":2,"Day":29},"LowestBortzAge":38,"Biomarkers":[]},
                  {"Name":"Juno Vales","DateOfBirth":{"Year":1987,"Month":5,"Day":16},"Biomarkers":[]},
                  {"Name":"Mira North","DisplayName":"Mira"},
                  {"Name":"Mira West","DisplayName":"Mira"}
                ]
                """
        }));

    [Theory]
    [InlineData(390, false)]
    [InlineData(1440, false)]
    [InlineData(390, true)]
    public async Task ExistingName_MovesTheDraftInTheCurrentTab(int width, bool cancelFirst)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 }, ReducedMotion = ReducedMotion.Reduce
        });
        await StubAthleteChoicesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply");
        await page.EvaluateAsync("""
            () => {
                sessionStorage.setItem("selectedAthlete", JSON.stringify({Name:"Another athlete"}));
                sessionStorage.setItem("bioageClock", "pheno");
                sessionStorage.setItem("bioageDraft:pheno:v1", JSON.stringify({
                    version:1, clock:"pheno", step:2, fields:{albumin:{value:"4.31"}}
                }));
            }
            """);
        await page.Locator("#name").FillAsync("Juno Vale");
        await page.Locator("#name").BlurAsync();
        var action = page.Locator("#nameAthleteMatch").GetByRole(AriaRole.Button);
        await Assertions.Expect(action).ToHaveAccessibleNameAsync(new System.Text.RegularExpressions.Regex("Juno Vale"));
        var errors = new System.Collections.Concurrent.ConcurrentQueue<string>();
        page.PageError += (_, message) => errors.Enqueue(message);
        if (cancelFirst)
        {
            // Back can restore the application and interrupt its pending navigation.
            Assert.True(await action.EvaluateAsync<bool>("""
                row => {
                    let cancelled = false;
                    navigation.addEventListener('navigate', function cancelOnce(event) {
                        if (event.destination.sameDocument) return;
                        event.preventDefault();
                        cancelled = event.defaultPrevented;
                        navigation.removeEventListener('navigate', cancelOnce);
                    });
                    row.click();
                    return cancelled;
                }
                """));
        }
        if (width == 390) await action.PressAsync("Enter");
        else await action.ClickAsync(new() { Modifiers = [KeyboardModifier.Control] });
        await page.WaitForURLAsync("**/pheno-age?update=1");
        await Assertions.Expect(page.Locator("#albumin")).ToHaveValueAsync("4.31");
        Assert.Equal("Juno Vale", await page.EvaluateAsync<string>("JSON.parse(sessionStorage.selectedAthlete).Name"));
        await Assertions.Expect(page.Locator("#blood-draw-date")).ToHaveValueAsync("");
        Assert.Single(context.Pages);
        Assert.Empty(errors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExistingAthlete_OnlyMovesTheChosenPanelAndKeepsItsExactUnits(bool throughPlay)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, ReducedMotion = ReducedMotion.Reduce
        });
        await StubAthleteChoicesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/bortz-age");
        await FillBioageStepOneAsync(page, "2026-08-14");
        await FillBortzBiomarkersAsync(page);
        await page.Locator("#albuminUnit").SelectOptionAsync("0.1");
        await page.Locator("#albumin").FillAsync("4.3810");
        // These options have the same conversion factor, but different labels.
        await page.Locator("#wbcUnit").SelectOptionAsync(new SelectOptionValue { Index = 1 });
        await RevealBioageResultAsync(page);
        const string readPanel = """
            () => [...document.querySelectorAll('.biomarker-card input, .biomarker-card select, #blood-draw-date')]
                .map(field => [field.id, field.value, field.selectedIndex].join(':'))
            """;
        var expected = await page.EvaluateAsync<string[]>(readPanel);
        Assert.Equal(45, expected.Length);
        const string other = """{"version":1,"clock":"pheno","step":2,"fields":{"albumin":{"value":"39"}}}""";
        await page.EvaluateAsync("raw => sessionStorage.setItem('bioageDraft:pheno:v1', raw)", other);

        if (throughPlay)
        {
            await page.ReloadAsync();
            await Assertions.Expect(page.Locator("#albumin")).ToHaveValueAsync("4.3810");
            await page.GotoAsync("/play");
            await page.Locator("#continueGameBtn").ClickAsync();
            await page.Locator("#playAthleteInput").FillAsync("Juno Vale");
            await page.Locator(".athlete-option[data-value='Juno Vale']").ClickAsync();
            await page.Locator("#playConfirmAthleteBtn").ClickAsync();
            await page.Locator("[data-dashboard-destination='/bortz-age']").ClickAsync();
        }
        else
        {
            await page.Locator("#continueButton").ClickAsync();
            await page.Locator("#name").FillAsync("Juno Vale");
            await page.Locator("#name").BlurAsync();
            await page.Locator("#nameAthleteMatch button").EvaluateAsync("row => { row.click(); row.click(); }");
        }

        await page.WaitForURLAsync("**/bortz-age?update=1");
        await Assertions.Expect(page.Locator("#mainPageTitleH2")).ToHaveTextAsync("Juno Vale");
        await Assertions.Expect(page.Locator("#dob-day")).ToHaveValueAsync("29");
        Assert.Equal(expected, await page.EvaluateAsync<string[]>(readPanel));
        Assert.Equal(other, await page.EvaluateAsync<string>("sessionStorage.getItem('bioageDraft:pheno:v1')"));
        Assert.Null(await page.EvaluateAsync<string?>("sessionStorage.getItem('bioageDraft:bortz:v1')"));
        await Assertions.Expect(page.Locator("#continueButton")).ToBeHiddenAsync();
        if (!throughPlay)
        {
            await page.GoBackAsync();
            await page.Locator("#nameAthleteMatch button").ClickAsync();
            await page.WaitForURLAsync("**/bortz-age?update=1");
            await Assertions.Expect(page.Locator("#albumin")).ToHaveValueAsync("4.3810");
        }
    }

    [Fact]
    public async Task LeavingThePicker_CancelsTheOfferWithoutLosingThePublicDraft()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        await StubAthleteChoicesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/pheno-age");
        await FillBioageStepOneAsync(page, "2026-08-14");
        await page.Locator("#albumin").FillAsync("43.001");
        await page.GotoAsync("/play");
        await page.Locator("#continueGameBtn").ClickAsync();
        await page.Locator("#playAthleteInput").FillAsync("Juno");
        await page.GoBackAsync();
        await page.Locator("#continueGameBtn").ClickAsync();
        await page.Locator("#playAthleteInput").FillAsync("Juno Vales");
        await page.Locator(".athlete-option[data-value='Juno Vales']").ClickAsync();
        await page.Locator("#playConfirmAthleteBtn").ClickAsync();
        await page.Locator("[data-dashboard-destination='/pheno-age']").ClickAsync();
        await Assertions.Expect(page.Locator("#mainPageTitleH2")).ToHaveTextAsync("Juno Vales");
        await Assertions.Expect(page.Locator("#albumin")).ToBeEmptyAsync();
        await page.GotoAsync("/pheno-age");
        await Assertions.Expect(page.Locator("#albumin")).ToHaveValueAsync("43.001");
    }

    [Fact]
    public async Task ExistingUpdate_LeavesThePublicSheetOutOfTheNextAthletesUpdate()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        await StubAthleteChoicesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply");
        await page.EvaluateAsync("""
            () => {
                const sheet = { version:1, clock:'pheno', step:2, fields:{albumin:{value:'39'}} };
                sessionStorage.setItem('bioageClock', 'pheno');
                sessionStorage.setItem('bioageDraft:pheno:v1', JSON.stringify(sheet));
                sessionStorage.setItem('bioageDraft:pheno:update:Juno%20Vale:v1', JSON.stringify({
                    ...sheet, athleteName:'Juno Vale', fields:{albumin:{value:'43'}}
                }));
            }
            """);
        await page.Locator("#name").FillAsync("Juno Vale");
        await page.Locator("#name").BlurAsync();
        await page.Locator("#nameAthleteMatch button").ClickAsync();
        await Assertions.Expect(page.Locator("#albumin")).ToHaveValueAsync("43");
        await page.GotoAsync("/select-athlete");
        await page.Locator("#playAthleteInput").FillAsync("Juno Vales");
        await page.Locator(".athlete-option[data-value='Juno Vales']").ClickAsync();
        await page.Locator("#playConfirmAthleteBtn").ClickAsync();
        await page.Locator("[data-dashboard-destination='/pheno-age']").ClickAsync();
        await Assertions.Expect(page.Locator("#mainPageTitleH2")).ToHaveTextAsync("Juno Vales");
        await Assertions.Expect(page.Locator("#albumin")).ToBeEmptyAsync();
        Assert.Equal("39", await page.EvaluateAsync<string>("JSON.parse(sessionStorage['bioageDraft:pheno:v1']).fields.albumin.value"));
    }

    [Theory]
    [InlineData(320, 640, 160)]
    [InlineData(844, 390, 100)]
    public async Task AthleteMatch_StaysQuietWhileTypingAndFitsTheName(int width, int height, int percent)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height }, ReducedMotion = ReducedMotion.Reduce
        });
        await StubAthleteChoicesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply");
        await page.WaitForFunctionAsync("() => !!document.querySelector('#flag[data-keydown-listener]')");
        await page.EvaluateAsync("percent => document.documentElement.style.fontSize = percent + '%'", percent);
        var name = page.Locator("#name");
        await name.FocusAsync();
        Assert.Equal(0, await page.EvaluateAsync<int>("""
            () => {
                const observer = new MutationObserver(() => {});
                observer.observe(document.querySelector('#nameAthleteMatch'), {attributes:true, childList:true, subtree:true});
                const field = document.getElementById('name');
                for (const value of ['M','Mi','Mir','Mira']) {
                    field.value = value;
                    field.dispatchEvent(new Event('input', {bubbles:true}));
                }
                const count = observer.takeRecords().length;
                observer.disconnect();
                return count;
            }
            """));
        await name.BlurAsync();
        await Assertions.Expect(page.Locator("#nameError")).ToHaveTextAsync("An athlete with that name is already registered.");
        await Assertions.Expect(page.Locator("#nameAthleteMatch button")).ToHaveCountAsync(0);
        await name.FillAsync("Juno Vale");
        await name.BlurAsync();
        var action = page.Locator("#nameAthleteMatch button");
        await Assertions.Expect(action).ToBeVisibleAsync();
        await page.EvaluateAsync("() => document.fonts.ready");
        Assert.True(await action.EvaluateAsync<bool>("""
            row => {
                const name = row.querySelector('.application-athlete-match-name');
                const meta = row.querySelector('.application-athlete-match-meta');
                return meta.scrollHeight <= meta.clientHeight + 1
                    && name.scrollWidth <= name.clientWidth + 1 && name.clientHeight <= 2 * parseFloat(getComputedStyle(name).lineHeight) + 1
                    && row.scrollWidth <= row.clientWidth + 1 && row.clientHeight >= 44;
            }
            """));
        await ExpectNoHorizontalOverflowAsync(page);
    }

    [Theory]
    [InlineData(320)]
    [InlineData(390)]
    [InlineData(768)]
    [InlineData(1440)]
    public async Task FlagSuggestions_ReserveSpaceAndLeaveNameAndDivisionReachable(int width)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 },
            ReducedMotion = ReducedMotion.Reduce,
            IsMobile = width < 600,
            HasTouch = width < 600
        });
        var pending = new TaskCompletionSource<IRoute>(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/data/flags", route => pending.TrySetResult(route));
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var flag = page.Locator("#flag");
        await page.Locator("#name").FillAsync("Review Athlete");
        await flag.FillAsync("United");
        // The first query should get its matches even if it beats the directory.
        var directory = await pending.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await directory.FulfillAsync(new()
        {
            ContentType = "application/json", Body = """["United Kingdom","United States","Hungary"]"""
        });
        await Assertions.Expect(page.Locator("#flag-autocomplete-list")).ToBeVisibleAsync();
        var positions = await page.EvaluateAsync<double[]>("""
            () => [document.getElementById('flag-autocomplete-list').getBoundingClientRect().top,
                   document.getElementById('flag').getBoundingClientRect().bottom]
            """);
        Assert.True(positions[0] >= positions[1], "Suggestions must follow the field without covering earlier controls.");

        // A real pointer gesture must reach its intended field without Escape.
        if (width < 600) await page.Locator("#name").TapAsync();
        else await page.Locator("#name").ClickAsync();
        await Assertions.Expect(page.Locator("#name")).ToBeFocusedAsync();
        await Assertions.Expect(flag).ToHaveValueAsync("United");
        await Assertions.Expect(page.Locator("#flag-autocomplete-list")).ToHaveCountAsync(0);

        await flag.FocusAsync();
        await page.Locator("#division").ClickAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator("#division")).ToBeFocusedAsync();
        await Assertions.Expect(flag).ToHaveValueAsync("United");
        await flag.FocusAsync();
        await flag.PressAsync("ArrowDown");
        await flag.PressAsync("Enter");
        Assert.StartsWith("United ", await flag.InputValueAsync());
        await Assertions.Expect(flag).ToHaveAttributeAsync("aria-expanded", "false");
        await flag.FillAsync("Hungary");
        var option = page.GetByRole(AriaRole.Option, new() { Name = "Hungary", Exact = true });
        if (width < 600) await option.TapAsync();
        else await option.ClickAsync();
        await Assertions.Expect(flag).ToHaveValueAsync("Hungary");
        await Assertions.Expect(flag).ToHaveAttributeAsync("aria-expanded", "false");
        await ExpectNoHorizontalOverflowAsync(page);
    }

    [Theory]
    [InlineData(320, 480)]
    [InlineData(390, 400)]
    [InlineData(844, 390)]
    [InlineData(1440, 900)]
    public async Task FlagSuggestions_KeepEveryKeyboardOptionAboveTheActionDock(int width, int height)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            ReducedMotion = ReducedMotion.Reduce,
            IsMobile = width < 600,
            HasTouch = width < 900
        });
        await context.RouteAsync("**/api/data/athletes", route => route.FulfillAsync(new()
        {
            ContentType = "application/json", Body = "[]"
        }));
        await context.RouteAsync("**/api/data/flags", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = JsonSerializer.Serialize(Enumerable.Range(1, 15).Select(n => $"United Territory {n:00}"))
        }));
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply");
        var flag = page.Locator("#flag");
        await Assertions.Expect(flag).ToHaveAttributeAsync("data-keydown-listener", "true");
        await page.Locator("#name").FillAsync("Review Athlete");
        await flag.FillAsync("United");
        await page.WaitForFunctionAsync("""
            () => {
                const list = document.getElementById('flag-autocomplete-list')?.getBoundingClientRect();
                const dock = document.querySelector('.flow-action-stack--docked')?.getBoundingClientRect();
                return list && list.bottom <= (dock?.top ?? innerHeight);
            }
            """);
        Assert.True(await page.EvaluateAsync<bool>("""
            () => {
                const box = id => document.getElementById(id).getBoundingClientRect();
                const gap = box('flag-autocomplete-list').top - box('flag').bottom;
                return gap >= 0 && gap <= 12 && Math.abs(box('nameError').top - box('name').bottom) <= 1;
            }
            """), "The suggestions and name check should stay attached to their fields.");
        for (var index = 0; index < 15; index++)
        {
            await flag.PressAsync("ArrowDown");
            var visible = await page.EvaluateAsync<bool>("""
                () => {
                    const active = document.getElementById(document.getElementById('flag').getAttribute('aria-activedescendant')).getBoundingClientRect();
                    const dock = document.querySelector('.flow-action-stack--docked')?.getBoundingClientRect();
                    const sticky = document.querySelector('#site-sticky-header.visible')?.getBoundingClientRect();
                    return active.top >= (sticky?.bottom ?? 0) - 1 && active.bottom <= (dock?.top ?? innerHeight) + 1;
                }
                """);
            Assert.True(visible, $"Suggestion {index + 1} must remain visible above the action dock.");
        }
        await flag.PressAsync("Enter");
        await Assertions.Expect(flag).ToHaveValueAsync("United Territory 15");
        await Assertions.Expect(flag).ToHaveAttributeAsync("aria-expanded", "false");
    }

    [Fact]
    public async Task FinalContactStage_KeepsACurrentStepUntilSubmission()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply?fake=1");
        await page.WaitForFunctionAsync("() => !document.getElementById('nextButton').disabled");
        await page.EvaluateAsync("() => { currentStage = 7; goToStage(7); }");
        await Assertions.Expect(page.Locator("#subProgressContainerItem [aria-current=step]")).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator("#subStage7")).ToHaveAttributeAsync("aria-current", "step");
        await page.Locator("#backButton").ClickAsync();
        await Assertions.Expect(page.Locator("#subProgressContainerItem [aria-current=step]")).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator("#subStage6")).ToHaveAttributeAsync("aria-current", "step");
    }

    [Fact]
    public async Task PortraitBanner_ReopensUploadAfterReturningToThePhotoStage()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply?fake=1");
        await page.WaitForFunctionAsync("() => !document.getElementById('nextButton').disabled");
        await page.EvaluateAsync("() => { currentStage = 4; goToStage(4); }");
        await page.RunAndWaitForFileChooserAsync(() => page.Locator("#illustrationImage").ClickAsync());
        await page.Locator("#nextButton").ClickAsync();
        await page.Locator("#backButton").ClickAsync();
        await page.RunAndWaitForFileChooserAsync(() => page.Locator("#illustrationImage").ClickAsync());
    }

    private const string SeedProofSession = """
        window.sessionStorage.setItem('biomarkerData', JSON.stringify({
            Biomarkers: [{ Date: '2026-06-19', AlbGL: 45, GluMmolL: 5.1 }]
        }));
        """;

    private const string MeasureStageHeader = """
        () => {
            const card = document.querySelector('.convergence-stage-layout');
            const title = document.querySelector('h1');
            const banner = document.getElementById('illustrationImage');
            const segments = Array.from(document.querySelectorAll('#subProgressContainerItem .stage'));
            const visible = element => {
                const rect = element.getBoundingClientRect();
                const style = getComputedStyle(element);
                return rect.width > 1 && rect.height > 1 && style.display !== 'none' && style.visibility !== 'hidden';
            };
            const cardRect = card.getBoundingClientRect();
            const bannerRect = banner.getBoundingClientRect();
            return {
                Title: title.textContent.trim(),
                TitleInCard: card.contains(title),
                TitleTop: title.getBoundingClientRect().top - cardRect.top,
                BannerVisible: visible(banner),
                BannerTop: bannerRect.top - cardRect.top,
                BannerHeight: bannerRect.height,
                Segments: segments.filter(visible).length,
                Filled: segments.filter(segment => segment.classList.contains('active') || segment.classList.contains('completed')).length,
                Current: segments.filter(segment => segment.getAttribute('aria-current') === 'step').map(segment => segments.indexOf(segment) + 1),
                DrawnNumbers: Array.from(document.querySelectorAll('#subProgressContainerItem .stage-dot')).filter(visible).length,
                StoryTiles: Array.from(document.querySelectorAll('#descriptionForm .convergence-stage-copy'))
                    .filter(visible)
                    .filter(element => getComputedStyle(element).backgroundColor !== 'rgba(0, 0, 0, 0)').length
            };
        }
        """;

    [Theory]
    [InlineData(1440, 900)]
    [InlineData(390, 844)]
    public async Task EveryStage_SharesOneBannerMeterAndTitleHeaderInsideTheCard(int width, int height)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            ReducedMotion = ReducedMotion.Reduce,
            IsMobile = width < 600,
            HasTouch = width < 600
        });
        await context.AddInitScriptAsync(SeedProofSession);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply?fake=1");
        await page.WaitForFunctionAsync("() => document.body.dataset.convergenceStage === '1' && !document.getElementById('nextButton').disabled");

        var headers = new List<StageHeader>();
        for (var stage = 1; stage <= 7; stage++)
        {
            if (stage > 1)
                await page.EvaluateAsync("stage => { currentStage = stage; goToStage(stage); }", stage);
            await page.Locator("#illustrationImage").EvaluateAsync("image => image.decode()");
            await page.EvaluateAsync("async () => { await document.fonts.ready; await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))); }");
            var header = await page.EvaluateAsync<StageHeader>(MeasureStageHeader);
            var scenario = $"{width}px stage {stage} ({header.Title})";

            Assert.True(header.TitleInCard, $"{scenario}: the stage title should head the card.");
            Assert.DoesNotMatch(@"^\d", header.Title);
            Assert.True(header.BannerVisible, $"{scenario}: every stage should open with its banner.");
            Assert.True(Math.Abs(header.BannerTop) <= 2, $"{scenario}: the banner should be the card's top edge.");
            Assert.Equal(7, header.Segments);
            Assert.Equal(stage, header.Filled);
            Assert.Equal(new[] { stage }, header.Current);
            Assert.Equal(0, header.DrawnNumbers);
            Assert.Equal(0, header.StoryTiles);
            headers.Add(header);
        }

        Assert.All(headers, header => Assert.InRange(header.BannerHeight, headers[0].BannerHeight - 1, headers[0].BannerHeight + 1));
        // Stage 4 with a saved portrait drops the title below the portrait; the others share one title line.
        Assert.All(headers.Where((_, index) => index != 3),
            header => Assert.InRange(header.TitleTop, headers[0].TitleTop - 1, headers[0].TitleTop + 1));
        await ExpectNoHorizontalOverflowAsync(page);
    }

    [Theory]
    [InlineData(1440, 900)]
    [InlineData(390, 844)]
    public async Task UploadStagesAndNotes_UseOneControlWidthAndOneNoteShape(int width, int height)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            ReducedMotion = ReducedMotion.Reduce,
            IsMobile = width < 600,
            HasTouch = width < 600
        });
        await context.AddInitScriptAsync(SeedProofSession);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply");
        await page.WaitForFunctionAsync("() => document.body.dataset.convergenceStage === '1' && typeof window.setupProofUploadHTML === 'function'");

        const string measureUpload = """
            selector => {
                const form = document.getElementById('inputForm');
                const style = getComputedStyle(form);
                const column = form.getBoundingClientRect().width - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight);
                return [document.querySelector(selector).getBoundingClientRect().width, column];
            }
            """;
        const string measureNote = """
            selector => {
                const style = getComputedStyle(document.querySelector(selector));
                return [style.borderInlineStartWidth, style.borderTopWidth, style.borderTopLeftRadius, style.backgroundColor].join('|');
            }
            """;

        await page.EvaluateAsync("() => { currentStage = 4; goToStage(4); }");
        var profileUpload = await page.EvaluateAsync<double[]>(measureUpload, "#uploadButton");
        var guidance = await page.EvaluateAsync<string>(measureNote, ".convergence-upload-guidance");

        await page.EvaluateAsync("() => { currentStage = 5; goToStage(5); }");
        await page.WaitForFunctionAsync("() => document.querySelector('#biomarker-checklist .biomarker-item')");
        var proofUpload = await page.EvaluateAsync<double[]>(measureUpload, "#uploadProofButton");
        var tracker = await page.EvaluateAsync<string>(measureNote, "#biomarker-checklist");
        await page.Locator("#proofPicInput").SetInputFilesAsync(new FilePayload { Name = "page.png", MimeType = "image/png", Buffer = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==") });
        await page.WaitForFunctionAsync("() => !document.getElementById('proofPicInput').disabled && document.querySelector('#proofImageContainer .proof-page-card')");
        var proofCard = await page.EvaluateAsync<string>(measureNote, "#proofImageContainer");

        await page.EvaluateAsync("() => { currentStage = 6; goToStage(6); }");
        var hint = await page.EvaluateAsync<string>(measureNote, ".convergence-helper-text");

        await page.EvaluateAsync("() => { currentStage = 7; goToStage(7); }");
        var congrats = await page.EvaluateAsync<string>(measureNote, "#congratsText");

        Assert.InRange(profileUpload[0], profileUpload[1] - 1, profileUpload[1] + 1);
        Assert.InRange(proofUpload[0], proofUpload[1] - 1, proofUpload[1] + 1);
        // The tracker is a card in the same shape as the proof pages, not a note.
        Assert.Equal(proofCard, tracker);
        Assert.NotEqual(guidance, tracker);
        var guidanceParts = guidance.Split('|');
        var congratsParts = congrats.Split('|');
        Assert.Equal("3px", guidanceParts[0]);
        Assert.Equal("0px", guidanceParts[1]);
        Assert.Equal(guidanceParts[..3], congratsParts[..3]);
        Assert.Equal("rgba(0, 0, 0, 0)", hint.Split('|')[3]);
    }

    [Theory]
    [InlineData(390, 844)]
    [InlineData(320, 640)]
    [InlineData(768, 700)]
    // The shorter header now lets the first stage fit inline at 600px.
    [InlineData(1024, 510)]
    public async Task DockedStages_EndTheCardAtItsContent(int width, int height)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            ReducedMotion = ReducedMotion.Reduce,
            IsMobile = true,
            HasTouch = true
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply?fake=1");
        await page.WaitForFunctionAsync("() => document.body.dataset.convergenceStage === '1' && !document.getElementById('nextButton').disabled");

        foreach (var stage in new[] { 1, 3, 6 })
        {
            // The previous iteration scrolls to the card's end to check clearance.
            // Reset the anchor so every stage exercises its overflowing first screen.
            await page.EvaluateAsync("stage => { window.scrollTo({ top: 0, behavior: 'instant' }); currentStage = stage; goToStage(stage); window.LwcFlowActionDock?.refreshNow(); }", stage);
            await page.WaitForFunctionAsync("() => document.querySelector('.convergence-actions')?.classList.contains('flow-action-stack--docked')");
            const string measureTail = """
                () => {
                    const card = document.querySelector('.convergence-stage-layout').getBoundingClientRect();
                    const fieldset = Array.from(document.querySelectorAll('#inputForm > fieldset'))
                        .find(element => getComputedStyle(element).display !== 'none');
                    return card.bottom - fieldset.getBoundingClientRect().bottom;
                }
                """;
            try
            {
                await page.WaitForFunctionAsync($"() => ({measureTail})() <= 48", options: new() { Timeout = 3_000 });
            }
            catch (TimeoutException)
            {
            }
            var tail = await page.EvaluateAsync<double[]>(
                $$"""
                () => {
                    const tail = ({{measureTail}})();
                    const dock = document.querySelector('.convergence-actions').getBoundingClientRect();
                    window.scrollTo(0, document.documentElement.scrollHeight);
                    const scrolledCard = document.querySelector('.convergence-stage-layout').getBoundingClientRect();
                    return [tail, scrolledCard.bottom, dock.height, innerHeight];
                }
                """);
            Assert.True(tail[0] <= 48, $"{width}px stage {stage}: the card keeps an empty {tail[0]}px tail under its content.");
            Assert.True(tail[1] <= tail[3] - tail[2] + 1, $"{width}px stage {stage}: the docked actions cover the card's end.");
        }

        await ExpectNoHorizontalOverflowAsync(page);
    }

    [Theory]
    [InlineData(1440, 900)]
    [InlineData(390, 844)]
    public async Task Review_ClosesTheJourneyWithTheStageCardAnatomy(int width, int height)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            ReducedMotion = ReducedMotion.Reduce,
            IsMobile = width < 600,
            HasTouch = width < 600
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/review");
        await page.WaitForSelectorAsync(".application-review-copy.primary");
        await page.EvaluateAsync("async () => { await document.fonts.ready; window.LwcFlowActionDock?.refreshNow(); }");

        var layout = await page.EvaluateAsync<double[]>(
            """
            () => {
                const panel = document.querySelector('.application-review-panel');
                const rect = panel.getBoundingClientRect();
                const visual = document.querySelector('.application-review-visual').getBoundingClientRect();
                const title = document.querySelector('.application-review-title').getBoundingClientRect();
                const titleStyle = getComputedStyle(document.querySelector('.application-review-title'));
                const foot = document.querySelector('.application-review-foot');
                const footStyle = getComputedStyle(foot);
                const footContent = foot.getBoundingClientRect().width - parseFloat(footStyle.paddingLeft) - parseFloat(footStyle.paddingRight);
                const home = document.querySelector('.application-review-actions .back-button').getBoundingClientRect();
                const footInset = foot.getBoundingClientRect().left + parseFloat(footStyle.paddingLeft);
                return [rect.width, visual.top - rect.top, visual.width, title.top - visual.bottom,
                    titleStyle.textAlign === 'left' ? 1 : 0, Math.abs(home.width - footContent), parseFloat(getComputedStyle(panel).borderTopLeftRadius),
                    Math.abs(home.left - footInset), home.width];
            }
            """);

        Assert.True(layout[0] <= 640.5, $"{width}px: the review card should match the stage card width ({layout[0]}px).");
        Assert.True(Math.Abs(layout[1]) <= 2 && Math.Abs(layout[2] - layout[0]) <= 2, $"{width}px: the artwork band should be the card's top edge.");
        Assert.True(layout[3] >= 0, $"{width}px: the title should follow the artwork.");
        Assert.Equal(1, layout[4]);
        if (width >= 769)
            Assert.True(layout[7] <= 1 && layout[8] <= 200, $"{width}px: Home should be a compact control at the footer's inset ({layout[8]}px).");
        else
            Assert.True(layout[5] <= 1, $"{width}px: Home should span the footer band.");
        Assert.Equal(12, layout[6]);
        await ExpectNoHorizontalOverflowAsync(page);
    }

    public sealed class StageHeader
    {
        public string Title { get; set; } = "";
        public bool TitleInCard { get; set; }
        public double TitleTop { get; set; }
        public bool BannerVisible { get; set; }
        public double BannerTop { get; set; }
        public double BannerHeight { get; set; }
        public int Segments { get; set; }
        public int Filled { get; set; }
        public int[] Current { get; set; } = [];
        public int DrawnNumbers { get; set; }
        public int StoryTiles { get; set; }
    }
}
