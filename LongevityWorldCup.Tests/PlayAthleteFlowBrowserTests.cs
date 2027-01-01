using Microsoft.Playwright;
using System.Text.Json;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadC)]
public sealed class PlayAthleteFlowBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AthleteLookup_CancelsOnPageHideAndRetriesOnReturn_WhileActiveFailuresStayVisible(bool leaving)
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 },
            ReducedMotion = ReducedMotion.Reduce
        });
        await context.AddInitScriptAsync("""
            window.__athleteRequests = 0;
            const actualFetch = window.fetch;
            window.fetch = (url, options) => {
                if (url !== '/api/data/athletes') return actualFetch(url, options);
                window.__athleteRequests++;
                if (window.__athleteRequests > 1) return Promise.resolve(new Response('[]'));
                window.__athleteSignal = options?.signal;
                return new Promise((resolve, reject) => {
                    window.__failAthletes = () => reject(new TypeError('Failed to fetch'));
                    options?.signal?.addEventListener('abort', () => reject(options.signal.reason));
                });
            };
            """);
        var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.Console += (_, message) => { if (message.Type == "error") errors.Add(message.Text); };
        await page.GotoAsync("/select-athlete");
        await page.WaitForFunctionAsync("() => typeof window.__failAthletes === 'function'");
        if (leaving)
        {
            await page.EvaluateAsync("""
                () => {
                    const input = document.getElementById('playAthleteInput');
                    input.value = 'Unsaved athlete search';
                    input.dispatchEvent(new Event('input', { bubbles: true }));
                    dispatchEvent(new PageTransitionEvent('pagehide', { persisted: true }));
                }
                """);
            Assert.True(await page.EvaluateAsync<bool>("() => window.__athleteSignal?.aborted === true"));
            await page.EvaluateAsync("() => dispatchEvent(new PageTransitionEvent('pageshow', { persisted: true }))");
            await page.WaitForFunctionAsync("() => window.__athleteRequests === 2");
            await Assertions.Expect(page.Locator("#playAthleteInput")).ToHaveValueAsync("Unsaved athlete search");
            Assert.DoesNotContain(errors, error => error.Contains("Error fetching athletes"));
        }
        else
        {
            await page.EvaluateAsync("() => window.__failAthletes()");
            await Assertions.Expect(page.Locator("#playAthleteError .athlete-load-retry")).ToBeVisibleAsync();
            Assert.Contains(errors, error => error.Contains("Error fetching athletes"));
        }
    }

    [Fact]
    public async Task AthleteLookup_StalledResponseOffersRetryForTheTypedName()
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.Clock.InstallAsync();
        await page.AddInitScriptAsync("""
            const fetchNormally = window.fetch;
            window.lookups = 0;
            window.fetch = async (url, options) => {
                if (url !== '/api/data/athletes') return fetchNormally(url, options);
                if (++lookups > 1) return Response.json([{Name:'Avery West', CurrentPlacement:42, Biomarkers:[]}]);
                window.lookupSignal = options.signal;
                return new Response(new ReadableStream({start(stream) {
                    stream.enqueue(new TextEncoder().encode('[{"Name":'));
                    lookupSignal.addEventListener('abort', () => stream.error(lookupSignal.reason));
                }}));
            };
            """);
        await page.GotoAsync("/select-athlete");
        var field = page.Locator("#playAthleteInput");
        await field.FillAsync("Avery");
        await page.Clock.FastForwardAsync(31000);
        var retry = page.GetByRole(AriaRole.Button, new() { Name = "Retry", Exact = true });
        await Assertions.Expect(retry).ToBeVisibleAsync();
        Assert.True(await page.EvaluateAsync<bool>("lookupSignal.aborted && lookups === 1"));
        await retry.ClickAsync();
        await Assertions.Expect(field).ToHaveValueAsync("Avery");
        await page.GetByRole(AriaRole.Option, new() { Name = "Avery West" }).ClickAsync();
        await Assertions.Expect(page.Locator("#playConfirmAthleteBtn")).ToBeEnabledAsync();
        await page.Locator("#playConfirmAthleteBtn").ClickAsync();
        await Assertions.Expect(page.Locator(".play-dashboard-rank")).ToHaveAttributeAsync("data-rank", "#42");
        Assert.Equal(2, await page.EvaluateAsync<int>("lookups"));
    }

    [Fact]
    public async Task RememberedAthlete_OpensImmediatelyAndFollowsConfirmedSwitches()
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.AddInitScriptAsync("""
            localStorage.selectedAthleteName = 'Sam Taylor';
            const decode = HTMLImageElement.prototype.decode;
            HTMLImageElement.prototype.decode = function () {
                if (this.alt === 'Sam Taylor headshot') return new Promise(() => {});
                return decode.call(this);
            };
            """);
        await page.RouteAsync("**/api/data/athletes**", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = """
                [{"Name":"Sam Taylor","ProfilePic":"/assets/favicon-512x512.png","Biomarkers":[]},
                 {"Name":"Avery West","ProfilePic":"/assets/favicon-512x512.png","Biomarkers":[]}]
                """
        }));
        await page.GotoAsync("/play");
        var crest = page.Locator(".play-menu-crest.is-remembered img.play-crest-portrait");
        await Assertions.Expect(crest).ToHaveAttributeAsync("data-athlete", "Sam Taylor");
        await page.Locator("#continueGameBtn").PressAsync("Enter");
        var change = page.GetByRole(AriaRole.Button, new() { Name = "Change athlete" });
        await Assertions.Expect(change).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#athleteDashboardTitle")).ToHaveTextAsync("Sam Taylor");
        await page.EvaluateAsync("window.firstCommand = document.querySelector('#athleteDashboardDynamicActions button')");
        await page.GoBackAsync();
        await Assertions.Expect(page.Locator("#continueGameBtn")).ToBeFocusedAsync();
        await page.Locator("#continueGameBtn").ClickAsync();
        await Assertions.Expect(change).ToBeVisibleAsync();
        Assert.True(await page.EvaluateAsync<bool>("() => window.firstCommand?.isConnected === true"));
        await change.ClickAsync();
        var input = page.Locator("#playAthleteInput");
        await Assertions.Expect(input).ToHaveValueAsync("Sam Taylor");
        await input.FillAsync("Avery");
        await page.GetByRole(AriaRole.Option, new() { Name = "Avery West" }).ClickAsync();
        await page.Locator("#playConfirmAthleteBtn").ClickAsync();
        await Assertions.Expect(page.Locator("#athleteDashboardTitle")).ToHaveTextAsync("Avery West");
        await page.GoBackAsync();
        await page.Locator("#playSelectionBackBtn").ClickAsync();
        await Assertions.Expect(crest).ToHaveAttributeAsync("data-athlete", "Avery West");
        await page.Locator("#continueGameBtn").ClickAsync();
        await Assertions.Expect(page.Locator("#athleteDashboardTitle")).ToHaveTextAsync("Avery West");
        Assert.Equal("/dashboard", new Uri(page.Url).AbsolutePath);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""[{"Name":"Other","DisplayName":"Former"}]""")]
    [InlineData("""[{"Name":"Former"},{"Name":"Former"}]""")]
    [InlineData("""[{"Name":"Former"},{"Name":"Former","Disqualification":{}}]""")]
    [InlineData("""[{"Name":"Former","Disqualification":{}}]""")]
    public async Task RememberedAthlete_RequiresOneActiveCanonicalName(string athletes)
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await page.AddInitScriptAsync("localStorage.selectedAthleteName = 'Former'");
        await page.RouteAsync("**/api/data/athletes**", route => route.FulfillAsync(new() { ContentType = "application/json", Body = athletes }));
        await page.GotoAsync("/play");
        await page.EvaluateAsync("() => window.modulesReady");
        await page.Locator("#continueGameBtn").ClickAsync();
        await Assertions.Expect(page.Locator("#playAthleteInput")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#playConfirmAthleteBtn")).ToBeDisabledAsync();
        Assert.Null(await page.EvaluateAsync<string?>("() => sessionStorage.getItem('selectedAthlete')"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RememberedAthlete_LateDirectoryChecksThePreviewWithoutReplacingAnEdit(bool editing)
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await page.AddInitScriptAsync("""
            localStorage.selectedAthleteName = "Former";
            sessionStorage.selectedAthlete = JSON.stringify({Name: "Former"});
            """);
        var directory = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync("**/api/data/athletes**", async route =>
        {
            await directory.Task;
            await route.FulfillAsync(new()
            {
                ContentType = "application/json",
                Body = editing
                    ? """[{"Name":"Former","DisplayName":"Current"},{"Name":"李明"}]"""
                    : """[{"Name":"Other"}]"""
            });
        });
        var input = page.Locator("#playAthleteInput");
        var confirm = page.Locator("#playConfirmAthleteBtn");
        var ime = editing ? await context.NewCDPSessionAsync(page) : null;
        try
        {
            await page.GotoAsync("/play", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Locator("#continueGameBtn").ClickAsync();
            await Assertions.Expect(input).ToHaveValueAsync("Former");
            if (ime is not null)
            {
                await input.SelectTextAsync();
                await ime.SendAsync("Input.imeSetComposition", new()
                {
                    ["text"] = "李", ["selectionStart"] = 1, ["selectionEnd"] = 1
                });
                await Assertions.Expect(confirm).ToBeDisabledAsync();
            }
        }
        finally { directory.TrySetResult(); }
        if (ime is null)
        {
            await Assertions.Expect(input).ToHaveValueAsync("");
        }
        else
        {
            // The crest changing means the new directory is already in use.
            await Assertions.Expect(page.Locator("#continueGameBtn")).ToHaveAttributeAsync("aria-description", "Current");
            await Assertions.Expect(input).ToHaveValueAsync("李");
            await Assertions.Expect(input).ToHaveAttributeAsync("aria-expanded", "false");
            await ime.SendAsync("Input.insertText", new() { ["text"] = "李明" });
            await Assertions.Expect(page.GetByRole(AriaRole.Option, new() { Name = "李明" })).ToBeVisibleAsync();
            await ime.DetachAsync();
        }
        await Assertions.Expect(confirm).ToBeDisabledAsync();
    }

    [Theory]
    [InlineData(ColorScheme.Light)]
    [InlineData(ColorScheme.Dark)]
    public async Task PlayForwardActions_KeepTheirGreenNavigationCue(ColorScheme theme)
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1280, Height = 900 },
            ColorScheme = theme,
            ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/play", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var start = page.Locator("#newGameBtn");
        await ExpectGreenPlayActionAsync(start);
        await start.ClickAsync();
        await page.WaitForDomContentLoadedUrlAsync("**/join");
        await page.Mouse.MoveAsync(0, 0);
        await ExpectGreenPlayActionAsync(page.Locator("#joinGoProButton"));
    }

    [Theory]
    [InlineData("joinMobileStartAmateurBtn", "pheno", "amateur")]
    [InlineData("joinMobileGoProButton", "bortz", "pro")]
    public async Task MobileJoinTrackActions_RecordClockSelection(
        string controlId,
        string expectedFlow,
        string expectedTrack)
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
        try
        {
            await page.GotoAsync("/join", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.WaitForFunctionAsync(
                "controlId => !document.getElementById(controlId)?.disabled",
                controlId);

            var selectionRequestTask = page.WaitForRequestAsync(request =>
                request.Url.Contains("/api/site-statistics/event", StringComparison.OrdinalIgnoreCase) &&
                (request.PostData ?? string.Empty).Contains("\"eventName\":\"onboarding_clock_selected\"", StringComparison.Ordinal));

            await page.Locator($"#{controlId}").ClickAsync();
            var selectionRequest = await selectionRequestTask;
            using var payload = JsonDocument.Parse(selectionRequest.PostData ?? "{}");
            var root = payload.RootElement;

            Assert.Equal("onboarding_clock_selected", root.GetProperty("eventName").GetString());
            Assert.Equal(expectedFlow, root.GetProperty("flow").GetString());
            Assert.Equal(expectedTrack, root.GetProperty("step").GetString());
            Assert.Equal("join_game", root.GetProperty("component").GetString());
            Assert.Equal("selected", root.GetProperty("outcome").GetString());
            Assert.Equal(expectedTrack, root.GetProperty("metadata").GetProperty("track").GetString());
        }
        finally
        {
            await page.CloseAsync();
        }
    }

    [Fact]
    public async Task PaymentOfferFailures_DistinguishPreparationFromStorage()
    {
        var app = App;
        var browser = Browser;
        await using var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = app.BaseAddress.ToString(),
            Locale = "en-US",
            ViewportSize = new ViewportSize { Width = 1280, Height = 900 }
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);

        var page = await context.NewPageAsync();
        await page.GotoAsync("/join", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync(
            "() => window.playAthleteFlow && !document.getElementById('joinGoProButton').disabled");

        await page.EvaluateAsync(
            """
            window.__paymentFailureMessage = null;
            window.customAlert = message => {
                window.__paymentFailureMessage = message;
                return Promise.resolve();
            };
            window.applyPaymentAdjustmentsToPaymentOffer = () => null;
            sessionStorage.removeItem('pendingPaymentOffer');
            """);

        await page.Locator("#joinGoProButton").ClickAsync();
        await page.WaitForFunctionAsync("() => window.__paymentFailureMessage !== null");

        Assert.Equal(
            "Payment details could not be prepared. Refresh the page and try again.",
            await page.EvaluateAsync<string>("window.__paymentFailureMessage"));
        Assert.Equal("/join", new Uri(page.Url).AbsolutePath);
        Assert.Null(await page.EvaluateAsync<string?>("sessionStorage.getItem('pendingPaymentOffer')"));

        await page.EvaluateAsync(
            """
            window.__paymentFailureMessage = null;
            window.applyPaymentAdjustmentsToPaymentOffer = offer => offer;
            Object.defineProperty(window, 'sessionStorage', {
                configurable: true,
                value: {
                    getItem: () => null,
                    removeItem: () => {},
                    setItem: () => { throw new Error('Storage denied'); }
                }
            });
            """);

        await page.Locator("#joinStartAmateurBtn").ClickAsync();
        await page.WaitForFunctionAsync("() => window.__paymentFailureMessage !== null");

        Assert.Equal(
            "Payment details could not be saved. Enable browser storage and try again.",
            await page.EvaluateAsync<string>("window.__paymentFailureMessage"));
        Assert.Equal("/join", new Uri(page.Url).AbsolutePath);
        Assert.Null(await page.EvaluateAsync<string?>("sessionStorage.getItem('pendingPaymentOffer')"));
    }

    [Fact]
    public async Task AmateurGoProAction_PreservesUpgradeOfferOnlyForExplicitUpgradeFlow()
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
            const athlete = {
                Name: 'Upgrade Browser Athlete',
                DisplayName: 'Upgrade Browser Athlete',
                DateOfBirth: { Year: 1980, Month: 5, Day: 20 },
                PersonalLink: 'https://example.test/upgrade-browser-athlete',
                Biomarkers: []
            };
            sessionStorage.setItem('selectedAthlete', JSON.stringify(athlete));
            localStorage.setItem('selectedAthleteName', athlete.Name);
            localStorage.setItem('hasApplication', 'true');
            """);

        var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
                errors.Add(message.Text);
        };
        page.PageError += (_, error) => errors.Add(error);

        await page.GotoAsync("/dashboard", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        var goProButton = page.GetByRole(AriaRole.Button).Filter(new LocatorFilterOptions { HasTextString = "Go pro" });
        await goProButton.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
        await goProButton.ClickAsync();
        await page.WaitForDomContentLoadedUrlAsync("**/bortz-age?update=1&upgrade=1");
        await page.WaitForFunctionAsync("() => document.querySelector('#lwc-step-2')?.classList.contains('lwc-step--visible')");

        Assert.Equal("Next", await page.Locator("#continueButton .flow-action__label").InnerTextAsync());

        var storedOffer = await page.EvaluateAsync<string?>("() => sessionStorage.getItem('pendingPaymentOffer')");
        Assert.NotNull(storedOffer);
        using (var paymentOffer = JsonDocument.Parse(storedOffer))
        {
            Assert.Equal("go-pro-upgrade", paymentOffer.RootElement.GetProperty("source").GetString());
            Assert.Equal("pro", paymentOffer.RootElement.GetProperty("offerType").GetString());
            Assert.Equal("USD", paymentOffer.RootElement.GetProperty("currency").GetString());
            Assert.Equal(80, paymentOffer.RootElement.GetProperty("amountUsd").GetDouble());
        }

        await page.Clock.SetFixedTimeAsync(new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc));
        await page.GotoAsync("/bortz-age?update=1", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync("() => document.querySelector('#lwc-step-2')?.classList.contains('lwc-step--visible')");

        Assert.Null(await page.EvaluateAsync<string?>("() => sessionStorage.getItem('pendingPaymentOffer')"));

        await page.GotoAsync("/bortz-age?update=1&upgrade=1", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync("() => document.querySelector('#lwc-step-2')?.classList.contains('lwc-step--visible')");
        Assert.True(await page.EvaluateAsync<bool>(
            "() => storeBortzResultForNextStep({ Biomarkers: [{Date: '2026-12-31'}] }, -4.2, -3.1)"));

        var rebuiltOffer = await page.EvaluateAsync<string?>("() => sessionStorage.getItem('pendingPaymentOffer')");
        Assert.NotNull(rebuiltOffer);
        using (var paymentOffer = JsonDocument.Parse(rebuiltOffer))
        {
            Assert.Equal("go-pro-upgrade", paymentOffer.RootElement.GetProperty("source").GetString());
            Assert.Equal(80, paymentOffer.RootElement.GetProperty("amountUsd").GetDouble());
        }

        Assert.True(await page.EvaluateAsync<bool>(
            "() => storeBortzResultForNextStep({ Biomarkers: [{Date: '2027-01-01'}] }, -4.2, -3.1)"));
        Assert.Null(await page.EvaluateAsync<string?>("() => sessionStorage.getItem('pendingPaymentOffer')"));
        Assert.Empty(errors);
    }

    [Fact]
    public async Task NewAthleteNavigation_KeepsJoinUrlPanelAndBackActionsInSync()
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
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
                errors.Add(message.Text);
        };
        page.PageError += (_, error) => errors.Add(error);

        await page.GotoAsync("/play", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await ExpectActivePlayPanelAsync(page, "playStartPanel");
        Assert.Equal("/play", new Uri(page.Url).AbsolutePath);

        var joinStatsRequestTask = page.WaitForRequestAsync(request =>
            request.Url.Contains("/api/site-statistics/event", StringComparison.OrdinalIgnoreCase) &&
            (request.PostData ?? string.Empty).Contains("\"eventName\":\"onboarding_entry_viewed\"", StringComparison.Ordinal));
        await page.Locator("#newGameBtn").ClickAsync();
        await page.WaitForDomContentLoadedUrlAsync("**/join");
        var joinStatsRequest = await joinStatsRequestTask;
        using (var statsPayload = JsonDocument.Parse(joinStatsRequest.PostData ?? "{}"))
        {
            var root = statsPayload.RootElement;
            Assert.Equal("onboarding_entry_viewed", root.GetProperty("eventName").GetString());
            Assert.Equal("onboarding", root.GetProperty("flow").GetString());
            Assert.Equal("/join", root.GetProperty("route").GetString());
            Assert.Equal("join_game", root.GetProperty("component").GetString());
            Assert.Equal("viewed", root.GetProperty("outcome").GetString());
        }
        await ExpectActivePlayPanelAsync(page, "joinTrackPanel");
        await ExpectNoPlayPanelTransitionAsync(page);
        await ExpectActionStackDockedInViewportAsync(page, ".play-join-actions");
        Assert.Equal("/join", new Uri(page.Url).AbsolutePath);
        Assert.True(await page.GetByRole(AriaRole.Button, new() { Name = "Start amateur" }).IsVisibleAsync());
        Assert.True(await page.Locator("#joinMobileGoProButton").IsVisibleAsync());
        Assert.True(await page.GetByRole(AriaRole.Link, new() { Name = "Try our longevitymaxxing lifestyle challenge instead" }).IsVisibleAsync());

        await page.GoBackAsync();
        await page.WaitForDomContentLoadedUrlAsync("**/play");
        await ExpectActivePlayPanelAsync(page, "playStartPanel");
        await ExpectNoPlayPanelTransitionAsync(page);
        Assert.Equal("/play", new Uri(page.Url).AbsolutePath);

        await page.GoForwardAsync();
        await page.WaitForDomContentLoadedUrlAsync("**/join");
        await ExpectActivePlayPanelAsync(page, "joinTrackPanel");
        await ExpectNoPlayPanelTransitionAsync(page);
        await ExpectActionStackDockedInViewportAsync(page, ".play-join-actions");
        Assert.Equal("/join", new Uri(page.Url).AbsolutePath);

        await page.GetByRole(AriaRole.Button, new() { Name = "Back" }).ClickAsync();
        await page.WaitForDomContentLoadedUrlAsync("**/play");
        await ExpectActivePlayPanelAsync(page, "playStartPanel");
        await ExpectNoPlayPanelTransitionAsync(page);
        Assert.Equal("/play", new Uri(page.Url).AbsolutePath);

        await page.GotoAsync("/join", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await ExpectActivePlayPanelAsync(page, "joinTrackPanel");
        await ExpectNoPlayPanelTransitionAsync(page);
        await ExpectActionStackDockedInViewportAsync(page, ".play-join-actions");
        Assert.Equal("/join", new Uri(page.Url).AbsolutePath);

        Assert.Empty(errors);
    }

    [Fact]
    public async Task ExistingAthleteNavigation_KeepsUrlPanelAndBackActionsInSync()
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

        await context.AddInitScriptAsync(
            """
            const athlete = {
                Name: 'Browser Test Athlete',
                DisplayName: 'Browser Test Athlete',
                DateOfBirth: { Year: 1980, Month: 5, Day: 20 },
                Division: 'Open',
                Flag: 'Hungary',
                PersonalLink: 'https://example.test/browser-test-athlete',
                MediaContact: 'browser-test-athlete@example.test',
                Why: 'Testing the athlete navigation flow.',
                ProfilePic: 'data:image/gif;base64,R0lGODlhAQABAIAAAAAAAP///ywAAAAAAQABAAACAUwAOw==',
                Biomarkers: []
            };
            window.sessionStorage.setItem('selectedAthlete', JSON.stringify(athlete));
            window.localStorage.setItem('selectedAthleteName', athlete.Name);
            window.localStorage.setItem('hasApplication', 'true');
            """);
        var releaseDirectory = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/data/athletes", async route =>
        {
            await releaseDirectory.Task;
            await route.FulfillAsync(new()
            {
                ContentType = "application/json",
                // The dashboard reads its rank from the board's index, which needs whole records.
                Body = """[{"Name":"Unconfirmed Preview","DateOfBirth":{"Year":1980,"Month":5,"Day":20},"Biomarkers":[]}]"""
            });
        });

        var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
                errors.Add(message.Text);
        };
        page.PageError += (_, error) => errors.Add(error);

        await page.GotoAsync("/play", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await ExpectActivePlayPanelAsync(page, "playStartPanel");
        Assert.Equal("/play", new Uri(page.Url).AbsolutePath);

        await page.Locator("#continueGameBtn").ClickAsync();
        await page.WaitForDomContentLoadedUrlAsync("**/select-athlete");
        await ExpectActivePlayPanelAsync(page, "athleteSelectionPanel");
        await ExpectNoPlayPanelTransitionAsync(page);
        Assert.Equal("/select-athlete", new Uri(page.Url).AbsolutePath);
        Assert.Equal("Browser Test Athlete", await page.Locator("#athleteSelectionTitle").InnerTextAsync());
        Assert.Equal("Browser Test Athlete", await page.Locator("#playAthleteInput").InputValueAsync());
        Assert.True(await page.Locator("#playConfirmAthleteBtn").IsEnabledAsync());
        await ExpectAthletePictureFallbackAsync(page, "#athleteSelectionPicture");

        await page.Locator("#playConfirmAthleteBtn").ClickAsync();
        await page.WaitForDomContentLoadedUrlAsync("**/dashboard");
        await ExpectActivePlayPanelAsync(page, "athleteDashboardPanel");
        await ExpectNoPlayPanelTransitionAsync(page);
        Assert.Equal("/dashboard", new Uri(page.Url).AbsolutePath);
        Assert.Equal("Browser Test Athlete", await page.Locator("#athleteDashboardTitle").InnerTextAsync());
        await ExpectAthletePictureFallbackAsync(page, "#athleteDashboardPicture");
        Assert.True(await page.GetByRole(AriaRole.Button, new() { Name = "Longevitymaxxing" }).IsVisibleAsync());

        await page.GoBackAsync();
        await page.WaitForDomContentLoadedUrlAsync("**/select-athlete");
        await ExpectActivePlayPanelAsync(page, "athleteSelectionPanel");
        await ExpectNoPlayPanelTransitionAsync(page);
        Assert.Equal("/select-athlete", new Uri(page.Url).AbsolutePath);
        Assert.Equal("Browser Test Athlete", await page.Locator("#playAthleteInput").InputValueAsync());
        Assert.True(await page.Locator("#playConfirmAthleteBtn").IsEnabledAsync());

        await page.Locator("#playAthleteInput").FillAsync("Unconfirmed");
        try { await Assertions.Expect(page.Locator("#playConfirmAthleteBtn")).ToBeDisabledAsync(); }
        finally { releaseDirectory.TrySetResult(); }
        await page.GetByRole(AriaRole.Option, new() { Name = "Unconfirmed Preview" }).ClickAsync();
        await Assertions.Expect(page.Locator("#athleteSelectionTitle")).ToHaveTextAsync("Unconfirmed Preview");
        await page.GoForwardAsync();
        await page.WaitForDomContentLoadedUrlAsync("**/dashboard");
        await ExpectActivePlayPanelAsync(page, "athleteDashboardPanel");
        await ExpectNoPlayPanelTransitionAsync(page);
        Assert.Equal("/dashboard", new Uri(page.Url).AbsolutePath);
        Assert.Equal("Browser Test Athlete", await page.Locator("#athleteDashboardTitle").InnerTextAsync());

        await page.GetByRole(AriaRole.Button, new() { Name = "Edit profile" }).ClickAsync();
        await page.WaitForDomContentLoadedUrlAsync("**/edit-profile");
        Assert.Equal("/edit-profile", new Uri(page.Url).AbsolutePath);
        await page.WaitForFunctionAsync("() => document.querySelector('#character-title')?.textContent?.trim() === 'Browser Test Athlete'");
        Assert.Equal("Browser Test Athlete", await page.Locator("#character-title").InnerTextAsync());
        await page.WaitForFunctionAsync("() => document.querySelector('#divisionDisplaySelect')?.value === 'Open'");
        Assert.Equal("Open", await page.Locator("#divisionDisplaySelect").InputValueAsync());

        await page.GetByRole(AriaRole.Button, new() { Name = "Back" }).ClickAsync();
        await page.WaitForDomContentLoadedUrlAsync("**/dashboard");
        await ExpectActivePlayPanelAsync(page, "athleteDashboardPanel");
        await ExpectNoPlayPanelTransitionAsync(page);
        Assert.Equal("/dashboard", new Uri(page.Url).AbsolutePath);
        Assert.Equal("Browser Test Athlete", await page.Locator("#athleteDashboardTitle").InnerTextAsync());

        await page.GetByRole(AriaRole.Button, new() { Name = "Change athlete" }).ClickAsync();
        await page.WaitForDomContentLoadedUrlAsync("**/select-athlete");
        await ExpectActivePlayPanelAsync(page, "athleteSelectionPanel");
        await ExpectNoPlayPanelTransitionAsync(page);
        Assert.Equal("/select-athlete", new Uri(page.Url).AbsolutePath);
        Assert.Equal("Browser Test Athlete", await page.Locator("#playAthleteInput").InputValueAsync());
        Assert.True(await page.Locator("#playConfirmAthleteBtn").IsEnabledAsync());

        Assert.Empty(errors);
    }

    // A resolved identity now opens the dashboard. Keep lookup pending until
    // the picker is requested so these tests exercise its cached preview.
    private static async Task OpenStoredAthletePickerAsync(IPage page)
    {
        var directory = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync("**/api/data/athletes", async route =>
        {
            var athlete = await directory.Task;
            await route.FulfillAsync(new() { ContentType = "application/json", Body = $"[{athlete}]" });
        });
        await page.Clock.InstallAsync();
        await page.GotoAsync("/play", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await ExpectActivePlayPanelAsync(page, "playStartPanel");
        // Check the portrait gate before the one-second preview deadline,
        // even when the renderer is busy between Playwright calls.
        await PauseBrowserClockAsync(page);
        await page.Locator("#continueGameBtn").ClickAsync();
        await page.WaitForFunctionAsync("() => window.location.pathname === '/select-athlete'");
        directory.SetResult(await page.EvaluateAsync<string>("sessionStorage.selectedAthlete"));
    }

    [Fact]
    public async Task ExistingAthleteSelectionWithStoredAthlete_WaitsForProfilePictureBeforeRevealingPanel()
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

        await context.AddInitScriptAsync(
            """
            const athlete = {
                Name: 'Slow Picture Athlete',
                DisplayName: 'Slow Picture Athlete',
                DateOfBirth: { Year: 1980, Month: 5, Day: 20 },
                Division: 'Open',
                Flag: 'Hungary',
                PersonalLink: 'https://example.test/slow-picture-athlete',
                MediaContact: 'slow-picture-athlete@example.test',
                Why: 'Testing the athlete navigation flow.',
                ProfilePic: '/slow-selected-athlete.svg',
                Biomarkers: []
            };
            window.sessionStorage.setItem('selectedAthlete', JSON.stringify(athlete));
            window.localStorage.setItem('selectedAthleteName', athlete.Name);
            window.localStorage.setItem('hasApplication', 'true');
            """);

        var imageRequestReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseImageResponse = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/slow-selected-athlete.svg", async route =>
        {
            imageRequestReceived.TrySetResult();
            await releaseImageResponse.Task;
            await route.FulfillAsync(new RouteFulfillOptions
            {
                Status = 200,
                ContentType = "image/svg+xml",
                Body =
                    """
                    <svg xmlns="http://www.w3.org/2000/svg" width="240" height="240" viewBox="0 0 240 240">
                        <rect width="240" height="240" fill="#12213a"/>
                        <circle cx="120" cy="84" r="42" fill="#78d6ff"/>
                        <path d="M42 218c16-54 48-82 78-82s62 28 78 82z" fill="#f4f9ff"/>
                    </svg>
                    """
            });
        });

        var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
                errors.Add(message.Text);
        };
        page.PageError += (_, error) => errors.Add(error);

        await OpenStoredAthletePickerAsync(page);
        await imageRequestReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await page.Clock.RunForAsync(500);

        await ExpectActivePlayPanelAsync(page, "playStartPanel");
        Assert.True(await page.Locator("#athleteSelectionPanel").IsHiddenAsync());

        releaseImageResponse.SetResult();
        await page.Clock.ResumeAsync();

        await ExpectActivePlayPanelAsync(page, "athleteSelectionPanel");
        await ExpectNoPlayPanelTransitionAsync(page);
        Assert.Equal("Slow Picture Athlete", await page.Locator("#athleteSelectionTitle").InnerTextAsync());
        Assert.Equal("Slow Picture Athlete", await page.Locator("#playAthleteInput").InputValueAsync());
        Assert.True(await page.Locator("#playConfirmAthleteBtn").IsEnabledAsync());
        await page.WaitForFunctionAsync(
            """
            () => {
                const image = document.querySelector('#athleteSelectionPicture img');
                return image
                    && image.complete
                    && image.naturalWidth >= 200
                    && image.src.includes('/slow-selected-athlete.svg')
                    && !image.classList.contains('athlete-picture-placeholder');
            }
            """);

        Assert.Empty(errors);
    }

    [Fact]
    public async Task ExistingAthleteSelectionWithStoredAthlete_WaitsForProfilePictureDecodeBeforeRevealingPanel()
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

        await context.AddInitScriptAsync(
            """
            const athlete = {
                Name: 'Decode Gated Athlete',
                DisplayName: 'Decode Gated Athlete',
                DateOfBirth: { Year: 1980, Month: 5, Day: 20 },
                Division: 'Open',
                Flag: 'Hungary',
                PersonalLink: 'https://example.test/decode-gated-athlete',
                MediaContact: 'decode-gated-athlete@example.test',
                Why: 'Testing the athlete navigation flow.',
                ProfilePic: '/assets/favicon-512x512.png',
                Biomarkers: []
            };
            window.sessionStorage.setItem('selectedAthlete', JSON.stringify(athlete));
            window.localStorage.setItem('selectedAthleteName', athlete.Name);
            window.localStorage.setItem('hasApplication', 'true');

            const originalDecode = HTMLImageElement.prototype.decode;
            const pendingProfileDecodes = [];
            window.__profilePictureDecodeCount = 0;
            window.__releaseProfilePictureDecode = () => {
                while (pendingProfileDecodes.length) pendingProfileDecodes.shift()();
            };
            HTMLImageElement.prototype.decode = function () {
                const source = this.currentSrc || this.src || '';
                if (source.includes('/assets/favicon-512x512.png')) {
                    window.__profilePictureDecodeCount += 1;
                    return new Promise(resolve => pendingProfileDecodes.push(resolve));
                }
                return originalDecode ? originalDecode.call(this) : Promise.resolve();
            };
            """);

        var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
                errors.Add(message.Text);
        };
        page.PageError += (_, error) => errors.Add(error);

        await OpenStoredAthletePickerAsync(page);
        await page.WaitForFunctionAsync(
            """
            () => window.__profilePictureDecodeCount > 0
                || !document.getElementById('athleteSelectionPanel')?.hidden
            """);
        await page.Clock.RunForAsync(500);

        Assert.True(await page.EvaluateAsync<bool>("() => window.__profilePictureDecodeCount > 0"));
        await ExpectActivePlayPanelAsync(page, "playStartPanel");
        Assert.True(await page.Locator("#athleteSelectionPanel").IsHiddenAsync());

        await page.EvaluateAsync("() => window.__releaseProfilePictureDecode()");
        await page.Clock.ResumeAsync();

        await ExpectActivePlayPanelAsync(page, "athleteSelectionPanel");
        await ExpectNoPlayPanelTransitionAsync(page);
        Assert.Equal("Decode Gated Athlete", await page.Locator("#athleteSelectionTitle").InnerTextAsync());
        Assert.Equal("Decode Gated Athlete", await page.Locator("#playAthleteInput").InputValueAsync());
        Assert.True(await page.Locator("#playConfirmAthleteBtn").IsEnabledAsync());
        await page.WaitForFunctionAsync(
            """
            () => {
                const image = document.querySelector('#athleteSelectionPicture img');
                return image
                    && image.complete
                    && image.naturalWidth > 0
                    && image.src.includes('/assets/favicon-512x512.png')
                    && !image.classList.contains('athlete-picture-placeholder');
            }
            """);

        Assert.Empty(errors);
    }

    [Fact]
    public async Task CachedFallbackPicture_CompletesReadinessWithoutASecondLoadEvent()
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
        await page.GotoAsync("/play", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync(
            "() => typeof window.playAthleteFlow?.replaceAthletePictureImmediately === 'function'");

        var result = await page.EvaluateAsync<string>(
            """
            async () => {
                const image = document.createElement('div');
                let source = '/tiny-athlete.png';
                let sourceComplete = true;
                Object.defineProperties(image, {
                    src: {
                        configurable: true,
                        get: () => source,
                        set: value => {
                            source = value;
                            sourceComplete = !String(value).includes('/assets/content-images/play-athlete-placeholder.jpg');
                        }
                    },
                    currentSrc: {
                        configurable: true,
                        get: () => source
                    },
                    naturalWidth: {
                        configurable: true,
                        get: () => 1
                    },
                    naturalHeight: {
                        configurable: true,
                        get: () => 1
                    },
                    complete: {
                        configurable: true,
                        get: () => sourceComplete
                    },
                    decode: {
                        configurable: true,
                        value: () => new Promise(resolve => setTimeout(() => {
                            sourceComplete = true;
                            resolve();
                        }, 0))
                    }
                });

                const frame = document.createElement('div');
                const originalRequestAnimationFrame = window.requestAnimationFrame;
                window.requestAnimationFrame = callback => window.setTimeout(
                    () => callback(performance.now()),
                    0);
                let completed;
                try {
                    const readiness = window.playAthleteFlow.replaceAthletePictureImmediately(
                        frame,
                        image,
                        source);
                    completed = await Promise.race([
                        readiness.then(() => true),
                        new Promise(resolve => setTimeout(() => resolve(false), 500))
                    ]);
                } finally {
                    window.requestAnimationFrame = originalRequestAnimationFrame;
                }

                return `${completed}|${source}|${image.classList.contains('athlete-picture-placeholder')}`;
            }
            """);

        Assert.StartsWith("true|/assets/content-images/play-athlete-placeholder.jpg?v=", result, StringComparison.Ordinal);
        Assert.EndsWith("|true", result, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(390, 844, true)]
    [InlineData(1280, 720, false)]
    public async Task ExistingAthleteSelectionWithSavedName_WaitsForAthleteMatchBeforeRevealingPanel(
        int viewportWidth,
        int viewportHeight,
        bool expectDockedActions)
    {
        var app = App;
        var browser = Browser;
        await using var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = app.BaseAddress.ToString(),
            Locale = "en-US",
            ViewportSize = new ViewportSize { Width = viewportWidth, Height = viewportHeight }
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);

        await context.AddInitScriptAsync(
            """
            window.localStorage.setItem('selectedAthleteName', 'Browser Api Athlete');
            window.localStorage.setItem('hasApplication', 'true');
            """);

        var athleteRequestReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseAthletesResponse = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/data/athletes", async route =>
        {
            athleteRequestReceived.TrySetResult();
            await releaseAthletesResponse.Task;
            await route.FulfillAsync(new RouteFulfillOptions
            {
                Status = 200,
                ContentType = "application/json",
                Body =
                    """
                    [{
                        "Name":"Browser Api Athlete",
                        "DisplayName":"Browser Api Athlete",
                        "DateOfBirth":{"Year":1980,"Month":5,"Day":20},
                        "Division":"Open",
                        "Flag":"Hungary",
                        "ProfilePic":"/assets/favicon-512x512.png",
                        "Biomarkers":[]
                    }]
                    """
            });
        });

        var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
                errors.Add(message.Text);
        };
        page.PageError += (_, error) => errors.Add(error);

        await page.GotoAsync("/play", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await ExpectActivePlayPanelAsync(page, "playStartPanel");

        await page.Locator("#continueGameBtn").ClickAsync();
        await page.WaitForFunctionAsync("() => window.location.pathname === '/select-athlete'");
        await athleteRequestReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await ExpectActivePlayPanelAsync(page, "playStartPanel");
        Assert.True(await page.Locator("#athleteSelectionPanel").IsHiddenAsync());

        releaseAthletesResponse.SetResult();

        await ExpectActivePlayPanelAsync(page, "athleteSelectionPanel");
        await page.WaitForFunctionAsync(
            """
            () => {
                const panel = document.getElementById('athleteSelectionPanel');
                const image = document.querySelector('#athleteSelectionPicture img');
                return panel && !panel.hidden
                    && !document.documentElement.classList.contains('play-panel-transitioning')
                    && image
                    && image.complete
                    && image.src.includes('/assets/favicon-512x512.png')
                    && !image.classList.contains('athlete-picture-placeholder');
            }
            """);
        var dockedWhenRefreshed = await page.Locator(".play-athlete-actions").EvaluateAsync<bool>(
            """
            async element => {
                window.LwcFlowActionDock?.refreshNow?.();
                const docked = element.classList.contains('flow-action-stack--docked');
                await new Promise(resolve => {
                    requestAnimationFrame(() => requestAnimationFrame(resolve));
                });
                return docked;
            }
            """);
        Assert.True(dockedWhenRefreshed == expectDockedActions,
            $"Selection actions should {(expectDockedActions ? "dock" : "stay inline")} as soon as the saved-athlete panel is ready.");
        if (expectDockedActions)
        {
            await page.WaitForFunctionAsync(
                """
                () => {
                    const element = document.querySelector('.play-athlete-actions');
                    if (!element
                        || !element.classList.contains('flow-action-stack--docked')
                        || element.classList.contains('flow-action-stack--dock-entering')
                        || element.getAnimations().some(animation =>
                            animation.playState === 'pending' || animation.playState === 'running')) {
                        return false;
                    }
                    const rect = element.getBoundingClientRect();
                    return rect.top >= -1 && rect.bottom <= window.innerHeight + 1;
                }
                """,
                null,
                new PageWaitForFunctionOptions { Timeout = 5_000 });
        }
        var actionLayout = await page.Locator(".play-athlete-actions").EvaluateAsync<ActionStackTransitionLayout>(
            """
            element => {
                const rect = element.getBoundingClientRect();
                return {
                    Docked: element.classList.contains('flow-action-stack--docked'),
                    Top: rect.top,
                    Bottom: rect.bottom,
                    ViewportHeight: window.innerHeight
                };
            }
            """);
        Assert.True(actionLayout.Docked == expectDockedActions,
            $"Selection actions should {(expectDockedActions ? "remain docked" : "remain inline")} after the saved-athlete panel is ready.");
        Assert.True(actionLayout.Top >= -1, $"Selection actions top {actionLayout.Top} was above the viewport.");
        Assert.True(actionLayout.Bottom <= actionLayout.ViewportHeight + 1,
            $"Selection actions bottom {actionLayout.Bottom} exceeded viewport height {actionLayout.ViewportHeight}.");
        await ExpectNoPlayPanelTransitionAsync(page);
        Assert.Equal("Browser Api Athlete", await page.Locator("#athleteSelectionTitle").InnerTextAsync());
        Assert.Equal("Browser Api Athlete", await page.Locator("#playAthleteInput").InputValueAsync());
        Assert.True(await page.Locator("#playConfirmAthleteBtn").IsEnabledAsync());
        await page.WaitForFunctionAsync(
            """
            () => {
                const image = document.querySelector('#athleteSelectionPicture img');
                return image
                    && image.complete
                    && image.src.includes('/assets/favicon-512x512.png')
                    && !image.classList.contains('athlete-picture-placeholder');
            }
            """);

        Assert.Empty(errors);
    }

    [Fact]
    public async Task ExistingAthleteSelectionWithSavedName_DoesNotRevealSelectionAfterBackBeforeMatchLoads()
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

        await context.AddInitScriptAsync(
            """
            window.localStorage.setItem('selectedAthleteName', 'Browser Api Athlete');
            window.localStorage.setItem('hasApplication', 'true');
            """);

        var athleteRequestReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseAthletesResponse = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var athleteResponseCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/data/athletes", async route =>
        {
            athleteRequestReceived.TrySetResult();
            await releaseAthletesResponse.Task;
            await route.FulfillAsync(new RouteFulfillOptions
            {
                Status = 200,
                ContentType = "application/json",
                Body =
                    """
                    [{
                        "Name":"Browser Api Athlete",
                        "DisplayName":"Browser Api Athlete",
                        "DateOfBirth":{"Year":1980,"Month":5,"Day":20},
                        "Division":"Open",
                        "Flag":"Hungary",
                        "ProfilePic":"/assets/favicon-512x512.png",
                        "Biomarkers":[]
                    }]
                    """
            });
            athleteResponseCompleted.TrySetResult();
        });

        var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
                errors.Add(message.Text);
        };
        page.PageError += (_, error) => errors.Add(error);

        await page.Clock.InstallAsync();
        await page.GotoAsync("/play", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await ExpectActivePlayPanelAsync(page, "playStartPanel");

        // Keep Back between the loading card at 450 ms and the preview deadline
        // at 1 s, even if the renderer stalls between assertions.
        await PauseBrowserClockAsync(page);
        await page.Locator("#continueGameBtn").ClickAsync();
        await page.WaitForFunctionAsync("() => window.location.pathname === '/select-athlete'");
        await athleteRequestReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await ExpectActivePlayPanelAsync(page, "playStartPanel");
        await page.Clock.RunForAsync(500);
        Assert.True(await page.Locator("body").EvaluateAsync<bool>(
            "body => body.classList.contains('play-route-hydrating') && body.getAttribute('aria-busy') === 'true'"));
        Assert.False(await page.Locator("#newGameBtn").IsVisibleAsync());

        await page.GoBackAsync();
        await page.Clock.ResumeAsync();
        await page.WaitForFunctionAsync("() => window.location.pathname === '/play'");
        await ExpectActivePlayPanelAsync(page, "playStartPanel");

        releaseAthletesResponse.SetResult();
        await athleteResponseCompleted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await WaitForTwoAnimationFramesAsync(page);

        Assert.Equal("/play", new Uri(page.Url).AbsolutePath);
        await ExpectActivePlayPanelAsync(page, "playStartPanel");
        Assert.True(await page.Locator("#athleteSelectionPanel").IsHiddenAsync());
        Assert.Empty(errors);
    }

    [Fact]
    public async Task ExistingAthleteSelectionWithHungLookup_LeavesHydrationAtDeadline()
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

        await context.AddInitScriptAsync(
            """
            const nativeSetTimeout = window.setTimeout.bind(window);
            window.setTimeout = (handler, delay, ...args) => nativeSetTimeout(
                handler,
                delay === 8000 ? 120 : delay,
                ...args);
            window.localStorage.setItem('selectedAthleteName', 'Never Arrives Athlete');
            window.localStorage.setItem('hasApplication', 'true');
            """);

        var athleteRequestReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseAthletesResponse = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var athleteResponseCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/data/athletes", async route =>
        {
            athleteRequestReceived.TrySetResult();
            await releaseAthletesResponse.Task;
            await route.FulfillAsync(new RouteFulfillOptions
            {
                Status = 200,
                ContentType = "application/json",
                Body = "[]"
            });
            athleteResponseCompleted.TrySetResult();
        });

        var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
                errors.Add(message.Text);
        };
        page.PageError += (_, error) => errors.Add(error);

        await page.GotoAsync("/play", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await ExpectActivePlayPanelAsync(page, "playStartPanel");
        await page.Locator("#continueGameBtn").ClickAsync();
        await athleteRequestReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await page.WaitForFunctionAsync(
            """
            () => window.location.pathname === '/select-athlete'
                && !document.body.classList.contains('play-route-hydrating')
                && !document.getElementById('athleteSelectionPanel').hidden
            """);

        Assert.Null(await page.Locator("body").GetAttributeAsync("aria-busy"));
        var backButton = page.Locator("#playSelectionBackBtn");
        Assert.True(await backButton.IsVisibleAsync());
        Assert.True(await backButton.IsEnabledAsync());

        await backButton.ClickAsync();
        await page.WaitForFunctionAsync("() => window.location.pathname === '/play'");
        await ExpectActivePlayPanelAsync(page, "playStartPanel");

        releaseAthletesResponse.SetResult();
        await athleteResponseCompleted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await WaitForTwoAnimationFramesAsync(page);
        Assert.Equal("/play", new Uri(page.Url).AbsolutePath);
        await ExpectActivePlayPanelAsync(page, "playStartPanel");
        Assert.Empty(errors);
    }

    [Fact]
    public async Task DirectExistingAthleteSelectionWithSavedName_WaitsForAthleteMatchBeforeRevealingPanel()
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

        await context.AddInitScriptAsync(
            """
            window.localStorage.setItem('selectedAthleteName', 'Browser Api Athlete');
            window.localStorage.setItem('hasApplication', 'true');
            """);

        var athleteRequestReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseAthletesResponse = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/data/athletes", async route =>
        {
            athleteRequestReceived.TrySetResult();
            await releaseAthletesResponse.Task;
            await route.FulfillAsync(new RouteFulfillOptions
            {
                Status = 200,
                ContentType = "application/json",
                Body =
                    """
                    [{
                        "Name":"Browser Api Athlete",
                        "DisplayName":"Browser Api Athlete",
                        "DateOfBirth":{"Year":1980,"Month":5,"Day":20},
                        "Division":"Open",
                        "Flag":"Hungary",
                        "ProfilePic":"/assets/favicon-512x512.png",
                        "Biomarkers":[]
                    }]
                    """
            });
        });

        var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
                errors.Add(message.Text);
        };
        page.PageError += (_, error) => errors.Add(error);

        // Hold the one-second picker timeout while we check the pending request.
        await page.Clock.InstallAsync();
        await PauseBrowserClockAsync(page);
        await page.GotoAsync("/select-athlete", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await athleteRequestReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(await page.Locator("#playStartPanel").IsHiddenAsync());
        Assert.True(await page.Locator("#athleteSelectionPanel").IsHiddenAsync());
        Assert.True(await page.Locator("body").EvaluateAsync<bool>(
            "body => body.classList.contains('play-route-hydrating')"));
        Assert.False(await page.Locator("html").EvaluateAsync<bool>(
            "html => html.classList.contains('play-route-ready')"));

        releaseAthletesResponse.SetResult();
        await page.Clock.ResumeAsync();

        await ExpectActivePlayPanelAsync(page, "athleteSelectionPanel");
        await ExpectNoPlayPanelTransitionAsync(page);
        Assert.Equal("/select-athlete", new Uri(page.Url).AbsolutePath);
        Assert.Equal("Browser Api Athlete", await page.Locator("#athleteSelectionTitle").InnerTextAsync());
        Assert.Equal("Browser Api Athlete", await page.Locator("#playAthleteInput").InputValueAsync());
        Assert.True(await page.Locator("#playConfirmAthleteBtn").IsEnabledAsync());
        await page.WaitForFunctionAsync(
            """
            () => {
                const image = document.querySelector('#athleteSelectionPicture img');
                return image
                    && image.complete
                    && image.src.includes('/assets/favicon-512x512.png')
                    && !image.classList.contains('athlete-picture-placeholder');
            }
            """);

        Assert.Empty(errors);
    }

    [Fact]
    public async Task DashboardRouteWithoutSelectedAthlete_FallsBackToSelectionPanel()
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
        page.Console += (_, message) =>
        {
            if (message.Type == "error")
                errors.Add(message.Text);
        };
        page.PageError += (_, error) => errors.Add(error);

        await page.GotoAsync("/dashboard", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync("() => window.location.pathname === '/select-athlete'");
        await ExpectActivePlayPanelAsync(page, "athleteSelectionPanel");
        await ExpectNoPlayPanelTransitionAsync(page);
        Assert.Equal("/select-athlete", new Uri(page.Url).AbsolutePath);
        await Assertions.Expect(page.Locator("#athleteSelectionTitle"))
            .ToHaveTextAsync("Athlete selection");

        Assert.Empty(errors);
    }

    private static async Task ExpectActivePlayPanelAsync(IPage page, string activePanelId)
    {
        await page.WaitForFunctionAsync(
            """
            activePanelId => {
                const panels = Array.from(document.querySelectorAll('.play-hub-panel'));
                const activePanel = document.getElementById(activePanelId);
                return activePanel
                    && !activePanel.hidden
                    && panels.every(panel => panel.id === activePanelId || panel.hidden);
            }
            """,
            activePanelId);
    }

    private static async Task ExpectGreenPlayActionAsync(ILocator action)
    {
        await Assertions.Expect(action).ToBeEnabledAsync();
        await Assertions.Expect(action).ToHaveCSSAsync("background-color", "rgb(31, 122, 56)");
        await Assertions.Expect(action).ToHaveCSSAsync("color", "rgb(255, 255, 255)");
        await action.HoverAsync();
        await Assertions.Expect(action).ToHaveCSSAsync("background-color", "rgb(23, 97, 45)");
        await Assertions.Expect(action).ToHaveCSSAsync("color", "rgb(255, 255, 255)");
    }

    private static async Task ExpectNoPlayPanelTransitionAsync(IPage page)
    {
        await page.WaitForFunctionAsync(
            """
            () => !document.documentElement.classList.contains('play-panel-transitioning')
            """);
    }

    private static Task WaitForTwoAnimationFramesAsync(IPage page)
        => page.EvaluateAsync(
            "() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");

    private static async Task ExpectActionStackDockedInViewportAsync(IPage page, string selector)
    {
        await page.WaitForFunctionAsync(
            """
            selector => {
                const element = document.querySelector(selector);
                if (!element?.classList.contains('flow-action-stack--docked')) return false;

                const rect = element.getBoundingClientRect();
                return rect.top >= -1
                    && rect.left >= -1
                    && rect.right <= window.innerWidth + 1
                    && rect.bottom <= window.innerHeight + 1;
            }
            """,
            selector);
    }

    private static async Task ExpectAthletePictureFallbackAsync(IPage page, string frameSelector)
    {
        await page.WaitForFunctionAsync(
            """
            frameSelector => {
                const image = document.querySelector(`${frameSelector} img`);
                return image
                    && image.complete
                    && image.naturalWidth > 16
                    && image.naturalHeight > 16
                    && image.src.includes('/assets/content-images/play-athlete-placeholder.jpg')
                    && image.naturalWidth === image.naturalHeight
                    && image.classList.contains('athlete-picture-placeholder');
            }
            """,
            frameSelector);
    }

    private sealed class ActionStackTransitionLayout
    {
        public bool Docked { get; set; }
        public double Top { get; set; }
        public double Bottom { get; set; }
        public double ViewportHeight { get; set; }
    }

}
