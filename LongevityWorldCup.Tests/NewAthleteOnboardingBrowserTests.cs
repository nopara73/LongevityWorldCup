using Microsoft.Playwright;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Http;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using System.Globalization;
using System.Text.Json;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadD)]
public sealed partial class NewAthleteOnboardingBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    private static int s_nextClientAddress;
    private readonly string _clientAddress =
        $"2001:db8::{Interlocked.Increment(ref s_nextClientAddress):x}";

    [Fact]
    public async Task AmateurOnboarding_CarriesPhenoHandoffFromJoinToApplicationProofStage()
    {
        var bloodDrawDate = DateTime.UtcNow.Date.AddDays(-9).ToString("yyyy-MM-dd");

        await RunOnboardingBrowserAsync(async (page, errors) =>
        {
            await page.GotoAsync("/join", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.GetByRole(AriaRole.Button, new() { Name = "Start amateur" }).ClickAsync();
            await page.WaitForDomContentLoadedUrlAsync("**/pheno-age");

            Assert.Equal("/pheno-age", new Uri(page.Url).AbsolutePath);
            await AssertPendingPaymentOfferAsync(page, "amateur", 10);

            await page.Locator("#bioageStepOneBackButton").ClickAsync();
            await page.WaitForDomContentLoadedUrlAsync("**/join");

            Assert.Equal("/join", new Uri(page.Url).AbsolutePath);
            await AssertPendingPaymentOfferAsync(page, "amateur", 10);

            await page.GetByRole(AriaRole.Button, new() { Name = "Start amateur" }).ClickAsync();
            await page.WaitForDomContentLoadedUrlAsync("**/pheno-age");
            await FillAndCalculatePhenoAgeAsync(page, bloodDrawDate, mislabeledUnits: true);

            await page.Locator("#continueButton").ClickAsync();
            await page.WaitForDomContentLoadedUrlAsync("**/apply");
            await page.GetByRole(AriaRole.Heading, new() { Name = "Enter the arena" }).WaitForAsync();

            Assert.Equal("/apply", new Uri(page.Url).AbsolutePath);
            await AssertPhenoHandoffAsync(page, bloodDrawDate);

            await page.Locator("#backButton").ClickAsync();
            await page.WaitForDomContentLoadedUrlAsync("**/pheno-age");

            Assert.Equal("/pheno-age", new Uri(page.Url).AbsolutePath);

            await GoToFakeProofStageAsync(page);
            await AssertProofChecklistContainsAsync(
                page,
                "Collection date",
                "Lab/report source",
                "White blood cell count (WBC)",
                "Lymphocytes",
                "Albumin",
                "Glucose",
                "C-reactive protein (CRP)");
            Assert.True(await page.Locator("#nextButton").IsEnabledAsync());
            Assert.Empty(errors);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProOnboarding_CarriesBortzHandoffFromJoinToApplicationProofStage(bool conventionalApoValue)
    {
        const string bloodDrawDate = "2026-12-31";

        await RunOnboardingBrowserAsync(async (page, errors) =>
        {
            await page.Clock.SetFixedTimeAsync(new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc));
            await page.GotoAsync("/join", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Locator("#joinMobileGoProButton").ClickAsync();
            await page.WaitForDomContentLoadedUrlAsync("**/bortz-age");

            Assert.Equal("/bortz-age", new Uri(page.Url).AbsolutePath);
            await AssertPendingPaymentOfferAsync(page, "pro", 100);

            await page.Locator("#bioageStepOneBackButton").ClickAsync();
            await page.WaitForDomContentLoadedUrlAsync("**/join");

            Assert.Equal("/join", new Uri(page.Url).AbsolutePath);
            await AssertPendingPaymentOfferAsync(page, "pro", 100);

            await page.Locator("#joinMobileGoProButton").ClickAsync();
            await page.WaitForDomContentLoadedUrlAsync("**/bortz-age");
            await FillAndCalculateBortzAgeAsync(page, bloodDrawDate, mislabeledUnits: true, conventionalApoValue: conventionalApoValue);

            await page.Locator("#continueButton").ClickAsync();
            await page.WaitForDomContentLoadedUrlAsync("**/apply");
            await page.GetByRole(AriaRole.Heading, new() { Name = "Enter the arena" }).WaitForAsync();

            Assert.Equal("/apply", new Uri(page.Url).AbsolutePath);
            await AssertBortzHandoffAsync(page, bloodDrawDate);

            await page.Locator("#backButton").ClickAsync();
            await page.WaitForDomContentLoadedUrlAsync("**/bortz-age");

            Assert.Equal("/bortz-age", new Uri(page.Url).AbsolutePath);

            await GoToFakeProofStageAsync(page);
            await AssertProofChecklistContainsAsync(
                page,
                "Collection date",
                "Lab/report source",
                "White blood cell count (WBC)",
                "Lymphocytes",
                "Neutrophils",
                "Monocytes",
                "Red blood cell count (RBC)",
                "Albumin",
                "Alanine aminotransferase (ALT)",
                "Total cholesterol",
                "Sex hormone-binding globulin (SHBG)",
                "Vitamin D (25-OH)");
            Assert.True(await page.Locator("#nextButton").IsEnabledAsync());
            Assert.Empty(errors);
        });
    }

    [Theory]
    [InlineData("https://www.reddit.com/", "social", "newsletter")]
    [InlineData(null, "campaign", "newsletter")]
    [InlineData("https://www.perplexity.ai/", "ai", "newsletter")]
    [InlineData(null, "ai", "chatgpt.com")]
    public async Task AmateurOnboarding_SubmitsExpectedApplicationPayload(string? referrer, string firstSource, string utmSource)
    {
        var bloodDrawDate = DateTime.UtcNow.Date.AddDays(-9).ToString("yyyy-MM-dd");

        await RunOnboardingBrowserAsync(async (page, errors) =>
        {
            var campaign = $"outreach_{Guid.NewGuid():N}";
            await page.GotoAsync($"/?UTM_Source={utmSource}&UTM_MEDIUM=email&UTM_CAMPAIGN={campaign}&ref=keep#top",
                new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded, Referer = referrer });
            await CompleteAmateurHandoffToApplicationAsync(page, bloodDrawDate);

            var statistics = App.Services.GetRequiredService<SiteStatisticsService>();
            var payload = await SubmitFakeApplicationAndCapturePayloadAsync(page, async request =>
            {
                // The endpoint is stubbed to avoid mail/payment side effects. Persist its
                // server-side success event using the actual browser request's correlation headers.
                var submissionContext = new DefaultHttpContext();
                submissionContext.Request.Headers["X-LWC-Stats-Session"] =
                    await request.HeaderValueAsync("X-LWC-Stats-Session");
                submissionContext.Request.Headers.Referer = await request.HeaderValueAsync("Referer");
                submissionContext.Request.Headers["X-LWC-Stats-First-Touch"] = await request.HeaderValueAsync("X-LWC-Stats-First-Touch");
                await statistics.RecordServerEventAsync("application_submit_succeeded", submissionContext,
                    flow: "application", route: "/api/application/application", outcome: "succeeded",
                    metadata: new Dictionary<string, object?> { ["submissionKind"] = "full-application" });
            });
            var dashboard = await statistics.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "7d", Limit = 5000 });
            var events = dashboard.Events.Where(ev => ev.FirstCampaign == campaign).ToArray();
            Assert.Contains(events, ev => ev.EventName == "onboarding_entry_viewed");
            Assert.Contains(events, ev => ev.EventName == "calculator_result_generated");
            Assert.Contains(events, ev => ev.EventName == "application_submit_succeeded");
            Assert.Single(events.Select(ev => ev.SessionHash).Distinct());
            Assert.All(events, ev =>
            {
                Assert.Equal(firstSource, ev.FirstSource);
                Assert.Equal(referrer is null ? null : new Uri(referrer).Host, ev.FirstReferrerDomain);
                Assert.Equal(utmSource, ev.FirstUtmSource);
                Assert.Equal("email", ev.FirstUtmMedium);
                Assert.Equal("/", ev.LandingRoute);
            });

            AssertSubmittedApplicantBasics(payload, "amateur", 10);
            AssertSubmittedApplicantAgeDifferences(payload, expectBortzDifference: false);
            AssertSubmittedApplicantDateOfBirth(payload);
            AssertSubmittedPhenoBiomarkers(payload, bloodDrawDate);
            Assert.Empty(errors);
        });
    }

    [Theory]
    [InlineData("2026-12-31", "pro", 100)]
    [InlineData("2027-01-01", "amateur", 10)]
    public async Task ProOnboarding_SubmitsExpectedApplicationPayload(string bloodDrawDate, string offer, int price)
    {
        await RunOnboardingBrowserAsync(async (page, errors) =>
        {
            await page.Clock.SetFixedTimeAsync(new DateTime(2026, 12, 31, 18, 0, 0, DateTimeKind.Utc));
            await CompleteProHandoffToApplicationAsync(page, bloodDrawDate);

            var payload = await SubmitFakeApplicationAndCapturePayloadAsync(page);

            AssertSubmittedApplicantBasics(payload, offer, price);
            AssertSubmittedApplicantAgeDifferences(payload, expectBortzDifference: true);
            AssertSubmittedApplicantDateOfBirth(payload);
            AssertSubmittedBortzBiomarkers(payload, bloodDrawDate);
            Assert.Empty(errors);
        }, timezoneId: "Asia/Bangkok");
    }

    [Fact]
    public async Task ApplicationProfileUploadButton_IsPrimaryWhenProfilePictureRequired()
    {
        await RunOnboardingBrowserAsync(async (page, errors) =>
        {
            await page.GotoAsync("/apply", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Locator("#name[data-stage1-validity-listener='true']").WaitForAsync();

            await page.EvaluateAsync("() => { currentStage = 4; goToStage(4); }");

            var uploadButton = page.Locator("#uploadButton");
            await uploadButton.WaitForAsync();
            await page.WaitForFunctionAsync("() => document.getElementById('uploadButton')?.classList.contains('green')");

            var classes = await uploadButton.GetAttributeAsync("class");
            Assert.Contains("green", classes);
            Assert.DoesNotContain("grey", classes);
            Assert.DoesNotContain("flow-action--secondary", classes);
            Assert.False(await page.Locator("#nextButton").IsEnabledAsync());
            Assert.Empty(errors);
        });
    }

    [Fact]
    public async Task DirectPhenoSignup_ReplacesStaleProPaymentOffer()
    {
        var bloodDrawDate = DateTime.UtcNow.Date.AddDays(-9).ToString("yyyy-MM-dd");

        await RunOnboardingBrowserAsync(async (page, errors) =>
        {
            await page.GotoAsync("/pheno-age", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
            await SetPendingPaymentOfferAsync(page, "join-game", "pro", 100);
            await page.EvaluateAsync(
                """
                () => {
                    sessionStorage.setItem('bioageClock', 'bortz');
                    sessionStorage.setItem('chronoBortzDifference', '-4.20');
                }
                """);
            await FillAndCalculatePhenoAgeAsync(page, bloodDrawDate);
            await page.Locator("#continueButton").ClickAsync();
            await page.WaitForDomContentLoadedUrlAsync("**/apply");

            await AssertPaymentOfferAsync(page, "direct-pheno-age", "amateur", 10);
            Assert.Equal("pheno", await page.EvaluateAsync<string?>(
                "() => sessionStorage.getItem('bioageClock')"));
            Assert.Null(await page.EvaluateAsync<string?>(
                "() => sessionStorage.getItem('chronoBortzDifference')"));
            Assert.Empty(errors);
        });
    }

    [Fact]
    public async Task DirectBortzSignup_ReplacesStaleAmateurPaymentOffer()
    {
        const string bloodDrawDate = "2026-12-31";

        await RunOnboardingBrowserAsync(async (page, errors) =>
        {
            await page.Clock.SetFixedTimeAsync(new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc));
            await page.GotoAsync("/bortz-age", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
            await SetPendingPaymentOfferAsync(page, "join-game", "amateur", 10);
            await FillAndCalculateBortzAgeAsync(page, bloodDrawDate);
            await page.Locator("#continueButton").ClickAsync();
            await page.WaitForDomContentLoadedUrlAsync("**/apply");

            await AssertPaymentOfferAsync(page, "direct-bortz-age", "pro", 100);
            Assert.Empty(errors);
        });
    }

    [Fact]
    public async Task LegacyClockInference_UsesOfferAndPanelCompletenessWithZeroDifferences()
    {
        await RunOnboardingBrowserAsync(async (page, errors) =>
        {
            await page.GotoAsync("/apply?fake=1", new PageGotoOptions
            {
                WaitUntil = WaitUntilState.DOMContentLoaded
            });

            var clocks = await page.EvaluateAsync<string[]>(
                """
                () => {
                    const phenoEntry = {
                        Date: '2026-06-01',
                        AlbGL: 45,
                        CreatUmolL: 72,
                        GluMmolL: 5,
                        CrpMgL: 1.35,
                        Wbc1000cellsuL: 6.54,
                        LymPc: 28.6,
                        McvFL: 92,
                        RdwPc: 13.4,
                        AlpUL: 83
                    };
                    const bortzEntry = {
                        ...phenoEntry,
                        UreaMmolL: 5.4,
                        CholesterolMmolL: 5.6,
                        CystatinCMgL: 0.9,
                        Hba1cMmolMol: 35.5,
                        GgtUL: 29,
                        Rbc10e12L: 4.5,
                        MonocytePc: 7.2,
                        NeutrophilPc: 64.2,
                        AltUL: 22,
                        ShbgNmolL: 45.6,
                        VitaminDNmolL: 50,
                        MchPg: 31.8,
                        ApoA1GL: 1.52
                    };

                    sessionStorage.removeItem('bioageClock');
                    sessionStorage.setItem('pendingPaymentOffer', JSON.stringify({
                        source: 'join-game',
                        offerType: 'amateur',
                        currency: 'USD',
                        amountUsd: 10
                    }));
                    const pheno = readStoredBioageClock(
                        { Biomarkers: [phenoEntry] },
                        '0.00',
                        '0.00');

                    sessionStorage.setItem('pendingPaymentOffer', JSON.stringify({
                        source: 'join-game',
                        offerType: 'pro',
                        currency: 'USD',
                        amountUsd: 100
                    }));
                    const staleProPheno = readStoredBioageClock(
                        { Biomarkers: [phenoEntry] },
                        '0.00',
                        '0.00');
                    sessionStorage.setItem('biomarkerData', JSON.stringify({
                        Biomarkers: [phenoEntry]
                    }));
                    sessionStorage.setItem('chronoPhenoDifference', '0.00');
                    sessionStorage.setItem('chronoBortzDifference', '0.00');
                    const staleProBackDestination = getConvergenceBackDestination();

                    sessionStorage.removeItem('pendingPaymentOffer');
                    const fallbackPheno = readStoredBioageClock(
                        { Biomarkers: [phenoEntry] },
                        '0.00',
                        '0.00');
                    const fallbackBortz = readStoredBioageClock(
                        { Biomarkers: [bortzEntry] },
                        '0.00',
                        '0.00');
                    return [pheno, staleProPheno, fallbackPheno, fallbackBortz, staleProBackDestination];
                }
                """);

            Assert.Equal(["pheno", "pheno", "pheno", "bortz", "/pheno-age"], clocks);
            Assert.Empty(errors);
        });
    }

    [Theory]
    [InlineData("pheno")]
    [InlineData("bortz")]
    public async Task BioageResults_PreserveApprovedValuesPersonalityAndRankCopy(string clock)
    {
        var isBortz = clock == "bortz";
        var route = isBortz
            ? "/bortz-age?Year=1980&Month=6&Day=15&Date=2026-06-01&AlbGL=45&AlpUL=70&UreaMmolL=5&CholesterolMmolL=4.5&CreatUmolL=80&CystatinCMgL=0.9&Hba1cMmolMol=33.33&CrpMgL=1&GgtUL=20&Rbc10e12L=4.8&McvFL=90&RdwPc=13&GluMmolL=5&MchPg=30&ApoA1GL=1.5&LymPc=30&AltUL=25&ShbgNmolL=40&VitaminDNmolL=200&Wbc1000cellsuL=5.5&MonocytePc=6&NeutrophilPc=60"
            : "/pheno-age?Year=1980&Month=6&Day=15&Date=2026-06-01&AlbGL=45&CreatUmolL=80&GluMmolL=5&CrpMgL=1&Wbc1000cellsuL=5.5&LymPc=30&McvFL=90&RdwPc=13&AlpUL=70";
        var resultSelector = isBortz ? "#bortzAgeResult" : "#phenoAgeResult";
        var rankSelector = isBortz ? "#bortzAgeRankPreview" : "#phenoAgeRankPreview";
        var expectedAge = isBortz ? "39.4" : "38.0";
        var expectedReduction = isBortz ? "- 6.5 years 🚀" : "- 8.0 years 🚀";
        var expectedRank = isBortz ? "#27" : "#157";
        var expectedMeta = isBortz ? "Bortz Age · 27 of 30" : "Pheno Age · 157 of 217";
        var expectedPercentile = isBortz ? "Top 90%" : "Top 73%";
        var expectedNeighbors = isBortz
            ? new[]
            {
                "#25 Avery -9.7y",
                "#26 Blair -7.5y",
                "#27 You -6.5y",
                "#28 Casey -4.4y",
                "#29 Devon -2.8y"
            }
            : new[]
            {
                "#155 Avery -8.095y",
                "#156 Blair -7.964y",
                "#157 You -7.962y",
                "#158 Casey -7.919y",
                "#159 Casey -7.919y"
            };
        var approvedRankFieldJson = BuildApprovedRankFieldJson(clock);

        await RunOnboardingBrowserAsync(
            async (page, errors) =>
            {
                await page.RouteAsync("**/api/data/athletes", route => route.FulfillAsync(new RouteFulfillOptions
                {
                    Status = 200,
                    ContentType = "application/json",
                    Body = approvedRankFieldJson
                }));
                await page.GotoAsync(route, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
                await Assertions.Expect(page.Locator("#blood-draw-date")).ToHaveValueAsync("2026-06-01");
                await page.Locator("#lwcToStep2Btn").ClickAsync();
                await page.WaitForFunctionAsync(
                    "() => document.querySelector('#lwc-step-2')?.classList.contains('lwc-step--visible')");

                if (isBortz)
                {
                    await page.EvaluateAsync(
                        """
                        () => {
                            document.getElementById('hba1c').value = '5.2';
                            document.getElementById('hba1cUnit').value = '0.0915';
                            document.getElementById('vitamin_d').value = '80';
                            document.getElementById('vitamin_dUnit').value = '0.4';
                        }
                        """);
                }

                await FlowActionDockBrowserTests.RevealBioageResultAsync(page);
                await page.WaitForSelectorAsync($"{resultSelector}.show");
                await page.WaitForFunctionAsync(
                    "selector => document.querySelector(selector)?.getAttribute('aria-busy') === 'false'",
                    rankSelector);

                Assert.Equal(expectedAge, await page.Locator("#animatedAge").TextContentAsync());
                Assert.Equal(expectedReduction, await page.Locator("#yearsText").TextContentAsync());
                if (isBortz)
                {
                    Assert.Equal("38.0", await page.Locator("#phenoAgeValue").TextContentAsync());
                    Assert.Equal("(↓ 8.0y)", await page.Locator("#phenoAgeDelta").TextContentAsync());
                }

                Assert.Equal(expectedRank, await page.Locator($"{rankSelector} .bioage-rank-number").TextContentAsync());
                Assert.Equal(expectedMeta, await page.Locator($"{rankSelector} .bioage-rank-meta").TextContentAsync());
                Assert.Equal(expectedPercentile, await page.Locator($"{rankSelector} .bioage-rank-percentile").TextContentAsync());
                var actualNeighbors = await page.Locator($"{rankSelector} .bioage-rank-row").EvaluateAllAsync<string[]>(
                    """
                    rows => rows.map(row => [
                        row.querySelector('.bioage-rank-row-place')?.textContent?.trim(),
                        row.querySelector('.bioage-rank-row-name')?.textContent?.trim(),
                        row.querySelector('.bioage-rank-row-score')?.textContent?.trim()
                    ].join(' '))
                    """);
                Assert.Equal(expectedNeighbors, actualNeighbors);
                Assert.Empty(errors);
            },
            timezoneId: "Europe/Budapest");
    }

    private async Task RunOnboardingBrowserAsync(
        Func<IPage, List<string>, Task> testBody,
        string? timezoneId = null)
    {
        var app = App;
        var browser = Browser;
        await using var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = app.BaseAddress.ToString(),
            Locale = "en-US",
            TimezoneId = timezoneId,
            ExtraHTTPHeaders = new Dictionary<string, string>
            {
                ["X-Forwarded-For"] = _clientAddress
            },
            ViewportSize = new ViewportSize { Width = 390, Height = 844 }
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);

        var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
            {
                var location = message.Location;
                errors.Add(string.IsNullOrWhiteSpace(location)
                    ? message.Text
                    : $"{message.Text} [{location}]");
            }
        };
        page.PageError += (_, error) => errors.Add(error);

        await testBody(page, errors);
    }

    private static string BuildApprovedRankFieldJson(string clock)
    {
        var field = new List<object>();
        var birthDate = new { Year = 1980, Month = 6, Day = 15 };
        void AddCopies(string name, int count, params object[] panels)
        {
            var athlete = new { Name = name, DateOfBirth = birthDate, Biomarkers = panels };
            field.AddRange(Enumerable.Repeat(athlete, count));
        }

        // A fixed field keeps the preview reproducible as athletes submit new results.
        // For each clock one athlete has a lower absolute age in 2016 but a better reduction in 2026.
        if (clock == "bortz")
        {
            AddCopies("Avery", 25, Panel(date: "2016-06-01"), Panel(cystatinC: 0.73));
            AddCopies("Blair", 1, Panel(cystatinC: 0.85));
            AddCopies("Casey", 1, Panel(cystatinC: 1.015));
            AddCopies("Devon", 2, Panel(cystatinC: 1.1));
        }
        else
        {
            AddCopies("Avery", 154, Panel(albumin: 45.357));
            AddCopies("Blair", 1, Panel(albumin: 45.005));
            AddCopies("Casey", 60, Panel(albumin: 44.885));
            AddCopies("Devon", 1, Panel(date: "2016-06-01"), Panel(albumin: 46));
        }

        return JsonSerializer.Serialize(field);

        static object Panel(double albumin = 45, double cystatinC = 0.9, string date = "2026-06-01") => new
        {
            Date = date, AlbGL = albumin, CystatinCMgL = cystatinC,
            AlpUL = 70, UreaMmolL = 5, CholesterolMmolL = 4.5, CreatUmolL = 80,
            Hba1cMmolMol = 33.33, CrpMgL = 1, GgtUL = 20, Rbc10e12L = 4.8,
            McvFL = 90, RdwPc = 13, GluMmolL = 5, MchPg = 30, ApoA1GL = 1.5,
            LymPc = 30, AltUL = 25, ShbgNmolL = 40, VitaminDNmolL = 200,
            Wbc1000cellsuL = 5.5, MonocytePc = 6, NeutrophilPc = 60
        };
    }

    private static async Task CompleteAmateurHandoffToApplicationAsync(IPage page, string bloodDrawDate)
    {
        await page.GotoAsync("/join", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.GetByRole(AriaRole.Button, new() { Name = "Start amateur" }).ClickAsync();
        await page.WaitForDomContentLoadedUrlAsync("**/pheno-age");
        await FillAndCalculatePhenoAgeAsync(page, bloodDrawDate);
        await page.Locator("#continueButton").ClickAsync();
        await page.WaitForDomContentLoadedUrlAsync("**/apply");
        await page.GetByRole(AriaRole.Heading, new() { Name = "Enter the arena" }).WaitForAsync();
    }

    private static async Task CompleteProHandoffToApplicationAsync(IPage page, string bloodDrawDate)
    {
        await page.GotoAsync("/join", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.Locator("#joinMobileGoProButton").ClickAsync();
        await page.WaitForDomContentLoadedUrlAsync("**/bortz-age");
        await FillAndCalculateBortzAgeAsync(page, bloodDrawDate);
        await page.Locator("#continueButton").ClickAsync();
        await page.WaitForDomContentLoadedUrlAsync("**/apply");
        await page.GetByRole(AriaRole.Heading, new() { Name = "Enter the arena" }).WaitForAsync();
    }

    private static async Task FillAndCalculatePhenoAgeAsync(IPage page, string bloodDrawDate, bool mislabeledUnits = false)
    {
        await FillBioageStepOneAsync(page, bloodDrawDate);
        await SetFormValuesAsync(
            page,
            new Dictionary<string, string>
            {
                ["wbc"] = "6.54",
                ["wbcUnit"] = "1",
                ["lymphocyte"] = "28.6",
                ["lymphocyteUnit"] = "1",
                ["mcv"] = "92",
                ["mcvUnit"] = "1",
                ["rcdw"] = "13.4",
                ["rcdwUnit"] = "1",
                ["albumin"] = "45",
                ["albuminUnit"] = "1",
                ["ap"] = "83",
                ["apUnit"] = "1",
                ["creatinine"] = "72",
                ["creatinineUnit"] = mislabeledUnits ? "0.0113" : "1",
                ["glucose"] = "5",
                ["glucoseUnit"] = mislabeledUnits ? "18.016" : "1",
                ["crp"] = "1.35",
                ["crpUnit"] = "10"
            }, unitDefaults: mislabeledUnits);
        if (mislabeledUnits) await ConfirmUnitsAsync(page, "creatinine", "glucose");

        await FlowActionDockBrowserTests.RevealBioageResultAsync(page);
        await page.WaitForSelectorAsync("#phenoAgeResult.show");
        await page.WaitForSelectorAsync("#continueButton.show");
    }

    private static async Task FillAndCalculateBortzAgeAsync(IPage page, string bloodDrawDate,
        bool mislabeledUnits = false, bool conventionalApoValue = false)
    {
        await FillBioageStepOneAsync(page, bloodDrawDate);
        await SetFormValuesAsync(
            page,
            new Dictionary<string, string>
            {
                ["wbc"] = "6.54",
                ["wbcUnit"] = "1",
                ["lymphocyte_percentage"] = "28.6",
                ["lymphocyte_percentageUnit"] = "1",
                ["neutrophil_percentage"] = "64.2",
                ["neutrophil_percentageUnit"] = "1",
                ["monocyte_percentage"] = "7.2",
                ["monocyte_percentageUnit"] = "1",
                ["rbc"] = "4.5",
                ["rbcUnit"] = "1",
                ["mcv"] = "92",
                ["mcvUnit"] = "1",
                ["mch"] = "31.8",
                ["mchUnit"] = "1",
                ["rdw"] = "13.4",
                ["rdwUnit"] = "1",
                ["albumin"] = "45",
                ["albuminUnit"] = "1",
                ["alt"] = "22",
                ["altUnit"] = "1",
                ["alp"] = "83",
                ["alpUnit"] = "1",
                ["ggt"] = "29",
                ["ggtUnit"] = "1",
                ["urea"] = "5.4",
                ["ureaUnit"] = mislabeledUnits ? "2.801" : "1",
                ["creatinine"] = "72",
                ["creatinineUnit"] = mislabeledUnits ? "0.0113" : "1",
                ["cystatin_c"] = "0.9",
                ["cystatin_cUnit"] = mislabeledUnits ? "0.1" : "1",
                ["glucose"] = "5",
                ["glucoseUnit"] = mislabeledUnits ? "18.016" : "1",
                ["hba1c"] = mislabeledUnits ? "5.39825" : "35.5",
                ["hba1cUnit"] = "1",
                ["cholesterol"] = "5.6",
                ["cholesterolUnit"] = "1",
                ["apoa1"] = mislabeledUnits && conventionalApoValue ? "152" : "1.52",
                ["apoa1Unit"] = mislabeledUnits && !conventionalApoValue ? "100" : "1",
                ["crp"] = "1.35",
                ["crpUnit"] = "1",
                ["shbg"] = "45.6",
                ["shbgUnit"] = mislabeledUnits ? "0.0347" : "1",
                ["vitamin_d"] = "50",
                ["vitamin_dUnit"] = "1"
            }, unitDefaults: mislabeledUnits);

        if (mislabeledUnits)
        {
            await ConfirmUnitsAsync(page, "urea", "creatinine", "cystatin_c", "glucose", "apoa1", "shbg");
            // 5.39825 could also be eAG. Only the sheet can tell us to choose %.
            await Assertions.Expect(page.Locator("#hba1c-unit-suggestion")).ToBeHiddenAsync();
            await page.Locator("#hba1cUnit").SelectOptionAsync("0.0915");
        }

        await FlowActionDockBrowserTests.RevealBioageResultAsync(page);
        await page.WaitForSelectorAsync("#bortzAgeResult.show");
        await page.WaitForSelectorAsync("#continueButton.show");
    }

    private static async Task FillBioageStepOneAsync(IPage page, string bloodDrawDate)
    {
        await page.Locator("#dob-year").SelectOptionAsync("1980");
        await page.Locator("#dob-month").SelectOptionAsync("5");
        await page.WaitForFunctionAsync(
            "() => Array.from(document.querySelector('#dob-day')?.options || []).some(option => option.value === '20')");
        await page.Locator("#dob-day").SelectOptionAsync("20");
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, bloodDrawDate);
        await page.Locator("#lwcToStep2Btn").ClickAsync();
        await page.WaitForFunctionAsync(
            "() => document.querySelector('#lwc-step-2')?.classList.contains('lwc-step--visible')");
    }

    private static async Task ConfirmUnitsAsync(IPage page, params string[] fields)
    {
        foreach (var id in fields)
        {
            var suggestion = page.Locator($"#{id}-unit-suggestion");
            await suggestion.ClickAsync();
            await Assertions.Expect(suggestion).ToBeHiddenAsync();
        }
    }

    private static async Task SetFormValuesAsync(IPage page, Dictionary<string, string> values, bool unitDefaults = false)
    {
        await page.EvaluateAsync(
            """
            ({values, unitDefaults}) => {
                // Establish the page's unit defaults before typing any measurements.
                if (unitDefaults) {
                    for (const [id, value] of Object.entries(values)) {
                        if (id.endsWith('Unit')) document.getElementById(id).value = value;
                    }
                }
                for (const [id, value] of Object.entries(values)) {
                    if (unitDefaults && id.endsWith('Unit')) continue;
                    const element = document.getElementById(id);
                    if (!element) throw new Error(`Missing bioage field: ${id}`);
                    element.value = value;
                    element.dispatchEvent(new Event('input', { bubbles: true }));
                    element.dispatchEvent(new Event('change', { bubbles: true }));
                }
            }
            """,
            new { values, unitDefaults });
    }

    private static async Task AssertPendingPaymentOfferAsync(IPage page, string expectedOfferType, double expectedAmountUsd)
        => await AssertPaymentOfferAsync(page, "join-game", expectedOfferType, expectedAmountUsd);

    private static async Task SetPendingPaymentOfferAsync(IPage page, string source, string offerType, double amountUsd)
    {
        await page.EvaluateAsync(
            """
            offer => {
                sessionStorage.setItem('pendingPaymentOffer', JSON.stringify({
                    source: offer.source,
                    offerType: offer.offerType,
                    currency: 'USD',
                    amountUsd: offer.amountUsd
                }));
            }
            """,
            new { source, offerType, amountUsd });
    }

    private static async Task AssertPaymentOfferAsync(IPage page, string expectedSource, string expectedOfferType, double expectedAmountUsd)
    {
        var offer = await page.EvaluateAsync<JsonElement>(
            """
            () => {
                const offer = JSON.parse(sessionStorage.getItem('pendingPaymentOffer') || '{}');
                return {
                    source: offer.source,
                    offerType: offer.offerType,
                    currency: offer.currency,
                    amountUsd: offer.amountUsd
                };
            }
            """);

        Assert.Equal(expectedSource, offer.GetProperty("source").GetString());
        Assert.Equal(expectedOfferType, offer.GetProperty("offerType").GetString());
        Assert.Equal("USD", offer.GetProperty("currency").GetString());
        Assert.Equal(expectedAmountUsd, offer.GetProperty("amountUsd").GetDouble());
    }

    private static async Task AssertPhenoHandoffAsync(IPage page, string bloodDrawDate)
    {
        var handoff = await page.EvaluateAsync<JsonElement>(
            """
            () => {
                const biomarkerData = JSON.parse(sessionStorage.getItem('biomarkerData') || '{}');
                const latest = biomarkerData.Biomarkers?.[0] || {};
                const offer = JSON.parse(sessionStorage.getItem('pendingPaymentOffer') || '{}');
                const chronoPhenoDifference = sessionStorage.getItem('chronoPhenoDifference');

                return {
                    offerType: offer.offerType,
                    amountUsd: offer.amountUsd,
                    bioageClock: sessionStorage.getItem('bioageClock'),
                    hasChronoPhenoDifference: !!(chronoPhenoDifference && chronoPhenoDifference.trim()),
                    chronoPhenoDifference: chronoPhenoDifference === null ? null : Number(chronoPhenoDifference),
                    dobYear: biomarkerData.DateOfBirth?.Year,
                    dobMonth: biomarkerData.DateOfBirth?.Month,
                    dobDay: biomarkerData.DateOfBirth?.Day,
                    markerDate: latest.Date,
                    albGL: latest.AlbGL,
                    alpUL: latest.AlpUL,
                    creatUmolL: latest.CreatUmolL,
                    crpMgL: latest.CrpMgL,
                    gluMmolL: latest.GluMmolL,
                    lymPc: latest.LymPc,
                    mcvFL: latest.McvFL,
                    rdwPc: latest.RdwPc,
                    wbc1000cellsuL: latest.Wbc1000cellsuL,
                    markerKeys: Object.keys(latest).filter(key => key !== 'Date').sort()
                };
            }
            """);

        Assert.Equal("amateur", handoff.GetProperty("offerType").GetString());
        Assert.Equal(10, handoff.GetProperty("amountUsd").GetDouble());
        Assert.Equal("pheno", handoff.GetProperty("bioageClock").GetString());
        Assert.True(handoff.GetProperty("hasChronoPhenoDifference").GetBoolean());
        Assert.True(double.IsFinite(handoff.GetProperty("chronoPhenoDifference").GetDouble()));
        Assert.Equal(1980, handoff.GetProperty("dobYear").GetInt32());
        Assert.Equal(5, handoff.GetProperty("dobMonth").GetInt32());
        Assert.Equal(20, handoff.GetProperty("dobDay").GetInt32());
        Assert.Equal(bloodDrawDate, handoff.GetProperty("markerDate").GetString());
        Assert.Equal(45, handoff.GetProperty("albGL").GetDouble());
        Assert.Equal(83, handoff.GetProperty("alpUL").GetDouble());
        Assert.Equal(72, handoff.GetProperty("creatUmolL").GetDouble());
        Assert.Equal(1.35, handoff.GetProperty("crpMgL").GetDouble(), 2);
        Assert.Equal(5, handoff.GetProperty("gluMmolL").GetDouble());
        Assert.Equal(28.6, handoff.GetProperty("lymPc").GetDouble(), 1);
        Assert.Equal(92, handoff.GetProperty("mcvFL").GetDouble());
        Assert.Equal(13.4, handoff.GetProperty("rdwPc").GetDouble(), 1);
        Assert.Equal(6.54, handoff.GetProperty("wbc1000cellsuL").GetDouble(), 2);

        var canonicalDifferences = SubmittedAgeDifferenceCalculator.Calculate(
            new DateOfBirthData { Year = 1980, Month = 5, Day = 20 },
            [new BiomarkerData
            {
                Date = bloodDrawDate,
                AlbGL = 45,
                AlpUL = 83,
                CreatUmolL = 72,
                CrpMgL = 1.35,
                GluMmolL = 5,
                LymPc = 28.6,
                McvFL = 92,
                RdwPc = 13.4,
                Wbc1000cellsuL = 6.54
            }],
            includePheno: true,
            includeBortz: false);
        Assert.NotNull(canonicalDifferences.PhenoDifference);
        Assert.Equal(
            Math.Round(canonicalDifferences.PhenoDifference.Value, 2),
            handoff.GetProperty("chronoPhenoDifference").GetDouble(),
            precision: 2);

        var markerKeys = handoff
            .GetProperty("markerKeys")
            .EnumerateArray()
            .Select(key => key.GetString() ?? throw new InvalidOperationException("Marker key was not a string."))
            .ToArray();
        Assert.Equal(
            [
                "AlbGL",
                "AlpUL",
                "CreatUmolL",
                "CrpMgL",
                "GluMmolL",
                "LymPc",
                "McvFL",
                "RdwPc",
                "Wbc1000cellsuL"
            ],
            markerKeys);
    }

    private static async Task AssertBortzHandoffAsync(IPage page, string bloodDrawDate)
    {
        var handoff = await page.EvaluateAsync<JsonElement>(
            """
            () => {
                const biomarkerData = JSON.parse(sessionStorage.getItem('biomarkerData') || '{}');
                const latest = biomarkerData.Biomarkers?.[0] || {};
                const offer = JSON.parse(sessionStorage.getItem('pendingPaymentOffer') || '{}');
                const chronoBortzDifference = sessionStorage.getItem('chronoBortzDifference');
                const chronoPhenoDifference = sessionStorage.getItem('chronoPhenoDifference');

                return {
                    offerType: offer.offerType,
                    amountUsd: offer.amountUsd,
                    bioageClock: sessionStorage.getItem('bioageClock'),
                    hasChronoBortzDifference: !!(chronoBortzDifference && chronoBortzDifference.trim()),
                    hasChronoPhenoDifference: !!(chronoPhenoDifference && chronoPhenoDifference.trim()),
                    chronoBortzDifference: chronoBortzDifference === null ? null : Number(chronoBortzDifference),
                    chronoPhenoDifference: chronoPhenoDifference === null ? null : Number(chronoPhenoDifference),
                    dobYear: biomarkerData.DateOfBirth?.Year,
                    dobMonth: biomarkerData.DateOfBirth?.Month,
                    dobDay: biomarkerData.DateOfBirth?.Day,
                    markerDate: latest.Date,
                    albGL: latest.AlbGL,
                    alpUL: latest.AlpUL,
                    altUL: latest.AltUL,
                    apoA1GL: latest.ApoA1GL,
                    cholesterolMmolL: latest.CholesterolMmolL,
                    creatUmolL: latest.CreatUmolL,
                    crpMgL: latest.CrpMgL,
                    cystatinCMgL: latest.CystatinCMgL,
                    gluMmolL: latest.GluMmolL,
                    ggtUL: latest.GgtUL,
                    hba1cMmolMol: latest.Hba1cMmolMol,
                    lymPc: latest.LymPc,
                    mchPg: latest.MchPg,
                    mcvFL: latest.McvFL,
                    monocytePc: latest.MonocytePc,
                    neutrophilPc: latest.NeutrophilPc,
                    rbc10e12L: latest.Rbc10e12L,
                    rdwPc: latest.RdwPc,
                    shbgNmolL: latest.ShbgNmolL,
                    ureaMmolL: latest.UreaMmolL,
                    vitaminDNmolL: latest.VitaminDNmolL,
                    wbc1000cellsuL: latest.Wbc1000cellsuL,
                    markerKeys: Object.keys(latest).filter(key => key !== 'Date').sort()
                };
            }
            """);

        Assert.Equal("pro", handoff.GetProperty("offerType").GetString());
        Assert.Equal(100, handoff.GetProperty("amountUsd").GetDouble());
        Assert.Equal("bortz", handoff.GetProperty("bioageClock").GetString());
        Assert.True(handoff.GetProperty("hasChronoBortzDifference").GetBoolean());
        Assert.True(handoff.GetProperty("hasChronoPhenoDifference").GetBoolean());
        Assert.True(double.IsFinite(handoff.GetProperty("chronoBortzDifference").GetDouble()));
        Assert.True(double.IsFinite(handoff.GetProperty("chronoPhenoDifference").GetDouble()));
        Assert.Equal(1980, handoff.GetProperty("dobYear").GetInt32());
        Assert.Equal(5, handoff.GetProperty("dobMonth").GetInt32());
        Assert.Equal(20, handoff.GetProperty("dobDay").GetInt32());
        Assert.Equal(bloodDrawDate, handoff.GetProperty("markerDate").GetString());
        Assert.Equal(45, handoff.GetProperty("albGL").GetDouble());
        Assert.Equal(83, handoff.GetProperty("alpUL").GetDouble());
        Assert.Equal(22, handoff.GetProperty("altUL").GetDouble());
        Assert.Equal(1.52, handoff.GetProperty("apoA1GL").GetDouble(), 2);
        Assert.Equal(5.6, handoff.GetProperty("cholesterolMmolL").GetDouble(), 1);
        Assert.Equal(72, handoff.GetProperty("creatUmolL").GetDouble());
        Assert.Equal(1.35, handoff.GetProperty("crpMgL").GetDouble(), 2);
        Assert.Equal(0.9, handoff.GetProperty("cystatinCMgL").GetDouble(), 1);
        Assert.Equal(5, handoff.GetProperty("gluMmolL").GetDouble());
        Assert.Equal(29, handoff.GetProperty("ggtUL").GetDouble());
        Assert.Equal(35.5, handoff.GetProperty("hba1cMmolMol").GetDouble(), 1);
        Assert.Equal(28.6, handoff.GetProperty("lymPc").GetDouble(), 1);
        Assert.Equal(31.8, handoff.GetProperty("mchPg").GetDouble(), 1);
        Assert.Equal(92, handoff.GetProperty("mcvFL").GetDouble());
        Assert.Equal(7.2, handoff.GetProperty("monocytePc").GetDouble(), 1);
        Assert.Equal(64.2, handoff.GetProperty("neutrophilPc").GetDouble(), 1);
        Assert.Equal(4.5, handoff.GetProperty("rbc10e12L").GetDouble(), 1);
        Assert.Equal(13.4, handoff.GetProperty("rdwPc").GetDouble(), 1);
        Assert.Equal(45.6, handoff.GetProperty("shbgNmolL").GetDouble(), 1);
        Assert.Equal(5.4, handoff.GetProperty("ureaMmolL").GetDouble(), 1);
        Assert.Equal(50, handoff.GetProperty("vitaminDNmolL").GetDouble());
        Assert.Equal(6.54, handoff.GetProperty("wbc1000cellsuL").GetDouble(), 2);

        var canonicalDifferences = SubmittedAgeDifferenceCalculator.Calculate(
            new DateOfBirthData { Year = 1980, Month = 5, Day = 20 },
            [new BiomarkerData
            {
                Date = bloodDrawDate,
                AlbGL = 45,
                AlpUL = 83,
                AltUL = 22,
                ApoA1GL = 1.52,
                CholesterolMmolL = 5.6,
                CreatUmolL = 72,
                CrpMgL = 1.35,
                CystatinCMgL = 0.9,
                GluMmolL = 5,
                GgtUL = 29,
                Hba1cMmolMol = 35.5,
                LymPc = 28.6,
                MchPg = 31.8,
                McvFL = 92,
                MonocytePc = 7.2,
                NeutrophilPc = 64.2,
                Rbc10e12L = 4.5,
                RdwPc = 13.4,
                ShbgNmolL = 45.6,
                UreaMmolL = 5.4,
                VitaminDNmolL = 50,
                Wbc1000cellsuL = 6.54
            }],
            includePheno: true,
            includeBortz: true);
        Assert.NotNull(canonicalDifferences.PhenoDifference);
        Assert.NotNull(canonicalDifferences.BortzDifference);
        Assert.Equal(
            Math.Round(canonicalDifferences.PhenoDifference.Value, 2),
            handoff.GetProperty("chronoPhenoDifference").GetDouble(),
            precision: 2);
        Assert.Equal(
            Math.Round(canonicalDifferences.BortzDifference.Value, 2),
            handoff.GetProperty("chronoBortzDifference").GetDouble(),
            precision: 2);

        var markerKeys = handoff
            .GetProperty("markerKeys")
            .EnumerateArray()
            .Select(key => key.GetString() ?? throw new InvalidOperationException("Marker key was not a string."))
            .ToArray();
        Assert.Equal(
            [
                "AlbGL",
                "AlpUL",
                "AltUL",
                "ApoA1GL",
                "CholesterolMmolL",
                "CreatUmolL",
                "CrpMgL",
                "CystatinCMgL",
                "GgtUL",
                "GluMmolL",
                "Hba1cMmolMol",
                "LymPc",
                "MchPg",
                "McvFL",
                "MonocytePc",
                "NeutrophilPc",
                "Rbc10e12L",
                "RdwPc",
                "ShbgNmolL",
                "UreaMmolL",
                "VitaminDNmolL",
                "Wbc1000cellsuL"
            ],
            markerKeys);
    }

    private static async Task<JsonElement> SubmitFakeApplicationAndCapturePayloadAsync(
        IPage page, Func<IRequest, Task>? onSubmission = null)
    {
        var payloadTask = await CaptureApplicationPostPayloadAsync(page, onSubmission);

        await GoToFakeApplicationFinalStageAsync(page);
        await page.Locator("#nextButton").ClickAsync();

        return await payloadTask.WaitAsync(TimeSpan.FromSeconds(10));
    }

    private static async Task<Task<JsonElement>> CaptureApplicationPostPayloadAsync(
        IPage page, Func<IRequest, Task>? onSubmission = null)
    {
        var payloadSource = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);

        await page.RouteAsync("**/api/application/submission-report", async route =>
        {
            await route.FulfillAsync(new RouteFulfillOptions
            {
                Status = 204,
                Body = ""
            });
        });

        await page.RouteAsync("**/api/application/application", async route =>
        {
            if (!route.Request.Method.Equals("POST", StringComparison.OrdinalIgnoreCase))
            {
                await route.ContinueAsync();
                return;
            }

            try
            {
                Assert.False(string.IsNullOrWhiteSpace(await route.Request.HeaderValueAsync("X-LWC-Stats-Session")));
                using var document = JsonDocument.Parse(route.Request.PostData ?? "{}");
                if (onSubmission is not null)
                    await onSubmission(route.Request);
                payloadSource.TrySetResult(document.RootElement.Clone());
            }
            catch (Exception exception)
            {
                payloadSource.TrySetException(exception);
            }

            await route.FulfillAsync(new RouteFulfillOptions
            {
                Status = 200,
                ContentType = "application/json",
                Body = """{"success":true,"paymentRequired":false}"""
            });
        });

        return payloadSource.Task;
    }

    private static void AssertSubmittedApplicantBasics(JsonElement payload, string expectedOfferType, double expectedAmountUsd)
    {
        Assert.Equal("Fake Athlete", payload.GetProperty("name").GetString());
        Assert.False(string.IsNullOrWhiteSpace(payload.GetProperty("division").GetString()));
        Assert.Equal("Cyberspace", payload.GetProperty("flag").GetString());
        Assert.Contains("quantify healthy aging", payload.GetProperty("why").GetString());
        Assert.Equal("media+fake@longevityworldcup.com", payload.GetProperty("mediaContact").GetString());
        Assert.Equal("fake.athlete@longevityworldcup.com", payload.GetProperty("accountEmail").GetString());
        Assert.Equal("https://example.com/fake-athlete", payload.GetProperty("personalLink").GetString());
        var submissionId = payload.GetProperty("submissionId").GetString();
        Assert.True(
            Guid.TryParse(submissionId, out _)
            || (submissionId?.StartsWith("submission-", StringComparison.Ordinal) ?? false));
        Assert.Equal(JsonValueKind.Null, payload.GetProperty("freePass").ValueKind);
        Assert.Equal(JsonValueKind.Null, payload.GetProperty("discount").ValueKind);

        var profilePic = payload.GetProperty("profilePic").GetString();
        Assert.StartsWith("data:image/png;base64,", profilePic);

        var proofPics = payload.GetProperty("proofPics").EnumerateArray().ToArray();
        var proofPic = Assert.Single(proofPics).GetString();
        Assert.StartsWith("data:image/png;base64,", proofPic);

        var paymentOffer = payload.GetProperty("paymentOffer");
        Assert.Equal("join-game", paymentOffer.GetProperty("source").GetString());
        Assert.Equal(expectedOfferType, paymentOffer.GetProperty("offerType").GetString());
        Assert.Equal("USD", paymentOffer.GetProperty("currency").GetString());
        Assert.Equal(expectedAmountUsd, paymentOffer.GetProperty("amountUsd").GetDouble());
    }

    private static void AssertSubmittedApplicantAgeDifferences(JsonElement payload, bool expectBortzDifference)
    {
        AssertFiniteNumericString(payload.GetProperty("chronoPhenoDifference"));
        if (expectBortzDifference)
        {
            AssertFiniteNumericString(payload.GetProperty("chronoBortzDifference"));
        }
        else
        {
            Assert.Equal(JsonValueKind.Null, payload.GetProperty("chronoBortzDifference").ValueKind);
        }
    }

    private static void AssertSubmittedApplicantDateOfBirth(JsonElement payload)
    {
        var dateOfBirth = payload.GetProperty("dateOfBirth");
        Assert.Equal(1980, dateOfBirth.GetProperty("Year").GetInt32());
        Assert.Equal(5, dateOfBirth.GetProperty("Month").GetInt32());
        Assert.Equal(20, dateOfBirth.GetProperty("Day").GetInt32());
    }

    private static void AssertSubmittedPhenoBiomarkers(JsonElement payload, string bloodDrawDate)
    {
        var marker = Assert.Single(payload.GetProperty("biomarkers").EnumerateArray().ToArray());
        Assert.Equal(bloodDrawDate, marker.GetProperty("Date").GetString());
        Assert.Equal(45, marker.GetProperty("AlbGL").GetDouble());
        Assert.Equal(83, marker.GetProperty("AlpUL").GetDouble());
        Assert.Equal(72, marker.GetProperty("CreatUmolL").GetDouble());
        Assert.Equal(1.35, marker.GetProperty("CrpMgL").GetDouble(), 2);
        Assert.Equal(5, marker.GetProperty("GluMmolL").GetDouble());
        Assert.Equal(28.6, marker.GetProperty("LymPc").GetDouble(), 1);
        Assert.Equal(92, marker.GetProperty("McvFL").GetDouble());
        Assert.Equal(13.4, marker.GetProperty("RdwPc").GetDouble(), 1);
        Assert.Equal(6.54, marker.GetProperty("Wbc1000cellsuL").GetDouble(), 2);

        Assert.Equal(
            [
                "AlbGL",
                "AlpUL",
                "CreatUmolL",
                "CrpMgL",
                "Date",
                "GluMmolL",
                "LymPc",
                "McvFL",
                "RdwPc",
                "Wbc1000cellsuL"
            ],
            marker.EnumerateObject().Select(property => property.Name).OrderBy(name => name, StringComparer.Ordinal).ToArray());
    }

    private static void AssertSubmittedBortzBiomarkers(JsonElement payload, string bloodDrawDate)
    {
        var marker = Assert.Single(payload.GetProperty("biomarkers").EnumerateArray().ToArray());
        Assert.Equal(bloodDrawDate, marker.GetProperty("Date").GetString());
        Assert.Equal(45, marker.GetProperty("AlbGL").GetDouble());
        Assert.Equal(83, marker.GetProperty("AlpUL").GetDouble());
        Assert.Equal(22, marker.GetProperty("AltUL").GetDouble());
        Assert.Equal(1.52, marker.GetProperty("ApoA1GL").GetDouble(), 2);
        Assert.Equal(5.6, marker.GetProperty("CholesterolMmolL").GetDouble(), 1);
        Assert.Equal(72, marker.GetProperty("CreatUmolL").GetDouble());
        Assert.Equal(1.35, marker.GetProperty("CrpMgL").GetDouble(), 2);
        Assert.Equal(0.9, marker.GetProperty("CystatinCMgL").GetDouble(), 1);
        Assert.Equal(5, marker.GetProperty("GluMmolL").GetDouble());
        Assert.Equal(29, marker.GetProperty("GgtUL").GetDouble());
        Assert.Equal(35.5, marker.GetProperty("Hba1cMmolMol").GetDouble(), 1);
        Assert.Equal(28.6, marker.GetProperty("LymPc").GetDouble(), 1);
        Assert.Equal(31.8, marker.GetProperty("MchPg").GetDouble(), 1);
        Assert.Equal(92, marker.GetProperty("McvFL").GetDouble());
        Assert.Equal(7.2, marker.GetProperty("MonocytePc").GetDouble(), 1);
        Assert.Equal(64.2, marker.GetProperty("NeutrophilPc").GetDouble(), 1);
        Assert.Equal(4.5, marker.GetProperty("Rbc10e12L").GetDouble(), 1);
        Assert.Equal(13.4, marker.GetProperty("RdwPc").GetDouble(), 1);
        Assert.Equal(45.6, marker.GetProperty("ShbgNmolL").GetDouble(), 1);
        Assert.Equal(5.4, marker.GetProperty("UreaMmolL").GetDouble(), 1);
        Assert.Equal(50, marker.GetProperty("VitaminDNmolL").GetDouble());
        Assert.Equal(6.54, marker.GetProperty("Wbc1000cellsuL").GetDouble(), 2);

        Assert.Equal(
            [
                "AlbGL",
                "AlpUL",
                "AltUL",
                "ApoA1GL",
                "CholesterolMmolL",
                "CreatUmolL",
                "CrpMgL",
                "CystatinCMgL",
                "Date",
                "GgtUL",
                "GluMmolL",
                "Hba1cMmolMol",
                "LymPc",
                "MchPg",
                "McvFL",
                "MonocytePc",
                "NeutrophilPc",
                "Rbc10e12L",
                "RdwPc",
                "ShbgNmolL",
                "UreaMmolL",
                "VitaminDNmolL",
                "Wbc1000cellsuL"
            ],
            marker.EnumerateObject().Select(property => property.Name).OrderBy(name => name, StringComparer.Ordinal).ToArray());
    }

    private static void AssertFiniteNumericString(JsonElement value)
    {
        Assert.Equal(JsonValueKind.String, value.ValueKind);
        Assert.True(double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed));
        Assert.True(double.IsFinite(parsed));
    }

    private static async Task GoToFakeApplicationFinalStageAsync(IPage page)
    {
        await GoToFakeProofStageAsync(page);
        await AdvanceOnboardingStageAsync(page, "Final details");
        await AdvanceOnboardingStageAsync(page, "Application");
        await page.WaitForFunctionAsync("() => !document.getElementById('nextButton')?.disabled");
    }

    private static async Task GoToFakeProofStageAsync(IPage page)
    {
        await page.GotoAsync("/apply?fake=1", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.GetByRole(AriaRole.Heading, new() { Name = "Enter the arena" }).WaitForAsync();
        await AdvanceOnboardingStageAsync(page, "Finding your why");
        await AdvanceOnboardingStageAsync(page, "The price of glory");
        await AdvanceOnboardingStageAsync(page, "Almost there");
        await AdvanceOnboardingStageAsync(page, "Don't trust, verify");
        await page.WaitForFunctionAsync(
            "() => document.getElementById('uploadProofButton')?.getAttribute('data-listener') === 'true'");
    }

    private static async Task AssertProofChecklistContainsAsync(IPage page, params string[] expectedLabels)
    {
        var proofChecklist = await page.Locator("#biomarker-checklist").InnerTextAsync();
        foreach (var expectedLabel in expectedLabels)
            Assert.Contains(expectedLabel, proofChecklist);
    }

    private static async Task AdvanceOnboardingStageAsync(IPage page, string expectedHeading)
    {
        await page.WaitForFunctionAsync("() => !document.getElementById('nextButton')?.disabled");
        await page.Locator("#nextButton").ClickAsync();
        await page.GetByRole(AriaRole.Heading, new() { Name = expectedHeading }).WaitForAsync();
    }
}
