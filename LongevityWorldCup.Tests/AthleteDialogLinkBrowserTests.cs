using System.Text.Json.Nodes;
using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadD)]
public sealed class AthleteDialogLinkBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    private const string MichaelSlug = "michael-lustgarten";
    private const string ProfileImageA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    [Theory]
    [InlineData("/", "HTTPS://EXAMPLE.COM/profile", "https://example.com/profile")]
    [InlineData("/", "httpbin.org/profile", "https://httpbin.org/profile")]
    [InlineData("/", "//example.com/profile", "https://example.com/profile")]
    [InlineData("/about", "HTTPS://EXAMPLE.COM/profile", "https://example.com/profile")]
    public async Task PersonalLinks_PreserveTheirDestinationAcrossAllRenderers(
        string path, string link, string expectedHref)
    {
        await using var context = await NewContextAsync(Browser, App, width: 1100, height: 760);
        await context.AddInitScriptAsync("localStorage.setItem('gmaSkipAll', 'true');");
        await context.RouteAsync("**/api/data/athletes", async route =>
        {
            var response = await route.FetchAsync();
            var athletes = JsonNode.Parse(await response.TextAsync())!.AsArray();
            foreach (var athlete in athletes.OfType<JsonObject>())
            {
                athlete["PersonalLink"] = link;
                athlete["Badges"] = new JsonArray(new JsonObject { ["BadgeLabel"] = "Podcast" });
            }
            await route.FulfillAsync(new RouteFulfillOptions
            {
                Status = response.Status,
                ContentType = "application/json",
                Body = athletes.ToJsonString()
            });
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync(path);
        await AssertSharedDialogInstalledAsync(page);
        if (path == "/")
        {
            await page.WaitForSelectorAsync(".podium-personal-link");
            await Assertions.Expect(page.Locator(".podium-podcast-link")).ToHaveCountAsync(0);
            await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
            await Assertions.Expect(page.Locator(".leaderboard .badge-section :is(.badge-personal, .badge-podcast)")).ToHaveCountAsync(0);
            var links = await page.Locator(".podium-personal-link, .leaderboard .athlete-name-links a").AllAsync();
            Assert.NotEmpty(links);
            foreach (var rendered in links)
                Assert.Equal(expectedHref, await rendered.GetAttributeAsync("href"));
        }
        await page.EvaluateAsync("slug => window.openAthleteModalBySlug(slug)", MichaelSlug);
        await WaitForOpenAthleteDialogAsync(page, MichaelSlug);
        Assert.Equal(expectedHref, await page.Locator("#personalLink").GetAttributeAsync("href"));
    }

    [Fact]
    public async Task NameLinks_StaySearchableWithoutUsingAchievementSlots()
    {
        await using var context = await NewContextAsync(Browser, App, width: 1440, height: 900);
        await context.AddInitScriptAsync("localStorage.setItem('gmaSkipAll', 'true');");
        await RouteAthleteFixtureAsync(context, athletes =>
        {
            var michael = athletes.OfType<JsonObject>().Single(athlete =>
                athlete["AthleteSlug"]!.GetValue<string>() == "michael_lustgarten");
            michael["PersonalLink"] = "https://example.com/personal";
            michael["Badges"] = new JsonArray(new[]
            {
                "Podcast", "First applicants", "Pregnancy", "Host", "Perfect application", "≥2 submissions"
            }.Select(label => (JsonNode)new JsonObject { ["BadgeLabel"] = label }).ToArray());
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        var row = page.Locator(".leaderboard tbody tr[data-athlete-name]")
            .Filter(new() { Has = page.Locator(".athlete-name", new() { HasText = "Michael Lustgarten" }) });
        await Assertions.Expect(row.Locator(".athlete-identity .athlete-name-links a")).ToHaveCountAsync(1);
        await Assertions.Expect(row.Locator(".badge-section > .badge-class")).ToHaveCountAsync(4);
        await Assertions.Expect(row.Locator(".badge-overflow-count")).ToHaveTextAsync("+2");
        await Assertions.Expect(row.Locator(".badge-section :is(.badge-personal, .badge-podcast)")).ToHaveCountAsync(0);
        foreach (var link in await row.Locator(".athlete-name-links a").AllAsync())
        {
            Assert.Equal("_blank", await link.GetAttributeAsync("target"));
            Assert.Contains("noopener", await link.GetAttributeAsync("rel"));
            await link.FocusAsync();
            Assert.True(await link.EvaluateAsync<bool>("link => document.activeElement === link"));
            Assert.Null(await link.GetAttributeAsync("aria-describedby"));
            await Assertions.Expect(page.Locator(".badge-tip")).ToHaveAttributeAsync("aria-hidden", "true");
        }
        await page.Locator("#athleteSearch").FillAsync("personal page");
        await Assertions.Expect(row).ToBeVisibleAsync();
        await page.Locator(".clear-icon").ClickAsync();
        await row.Locator(".athlete-name").FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await WaitForOpenAthleteDialogAsync(page, MichaelSlug);
        await Assertions.Expect(page.Locator("#modalBadgeStrip :is(.badge-podcast, .fa-microphone)")).ToHaveCountAsync(0);
    }

    [Theory]
    [InlineData("/", "https://www.youtube.com/@alice", "https://www.youtube.com/@alice")]
    [InlineData("/", "www.youtube.com/@alice.example", "https://www.youtube.com/@alice.example")]
    [InlineData("/", "HTTPS://X.COM/alice", "https://x.com/alice")]
    [InlineData("/", "mailto:alice@example.com", "mailto:alice@example.com")]
    [InlineData("/", "alice@example.com", "mailto:alice@example.com")]
    [InlineData("/", "@alice", null)]
    [InlineData("/about", "@alice", null)]
    [InlineData("/about", "https://www.youtube.com/@alice", "https://www.youtube.com/@alice")]
    public async Task MediaContacts_PreserveTheirDestinationAcrossLeaderboardAndDialogs(
        string path,
        string contact,
        string? expectedHref)
    {
        await using var context = await NewContextAsync(Browser, App, width: 1100, height: 760);
        await context.AddInitScriptAsync("localStorage.setItem('gmaSkipAll', 'true');");
        await RouteAthleteFixtureAsync(context, athletes =>
        {
            foreach (var athlete in athletes.OfType<JsonObject>())
                athlete["MediaContact"] = contact;
        });

        var page = await context.NewPageAsync();
        await page.GotoAsync(path, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await AssertSharedDialogInstalledAsync(page);

        if (path == "/" && expectedHref is null)
        {
            await page.WaitForSelectorAsync(".podium-link-row .media-contact-handle");
            await page.WaitForSelectorAsync(".leaderboard .media-contact-handle",
                new PageWaitForSelectorOptions { State = WaitForSelectorState.Attached });
            var handles = await page.Locator(".media-contact-handle").AllAsync();
            foreach (var handle in handles)
                Assert.Equal(contact, await handle.TextContentAsync());

            var label = page.Locator(".leaderboard .media-contact-handle:visible").First;
            await label.EvaluateAsync("e => e.scrollIntoView({block:'center', behavior:'instant'})");
            var box = (await label.BoundingBoxAsync())!;
            var y = box.Y + box.Height / 2;
            await page.Mouse.MoveAsync(box.X + 1, y);
            await page.Mouse.DownAsync();
            await page.Mouse.MoveAsync(box.X + box.Width - 1, y, new() { Steps = 8 });
            await page.Mouse.UpAsync();
            Assert.Equal(contact, await page.EvaluateAsync<string>("getSelection().toString()"));
            await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
        }
        else if (path == "/")
        {
            await page.WaitForSelectorAsync(".podium-media-link");
            await page.WaitForSelectorAsync(".leaderboard .media-contact",
                new PageWaitForSelectorOptions { State = WaitForSelectorState.Attached });
            var contacts = await page.Locator(".podium-media-link, .leaderboard .media-contact").AllAsync();
            foreach (var link in contacts)
                Assert.Equal(expectedHref, await link.GetAttributeAsync("href"));
        }

        await page.EvaluateAsync("slug => window.openAthleteModalBySlug(slug)", MichaelSlug);
        await WaitForOpenAthleteDialogAsync(page, MichaelSlug);
        var modalContact = page.Locator("#mediaContact");
        Assert.True(await modalContact.IsVisibleAsync());
        Assert.Equal(expectedHref, await modalContact.GetAttributeAsync("href"));
        if (expectedHref is null)
            Assert.Equal(contact, await modalContact.TextContentAsync());
    }

    [Theory]
    [InlineData("/about")]
    [InlineData("/history")]
    [InlineData("/events")]
    [InlineData("/longevitymaxxing")]
    [InlineData("/pheno-age")]
    [InlineData("/bortz-age")]
    [InlineData("/dashboard")]
    public async Task PublicAthleteLinkSurfaces_InstallOneScopedDialogRuntime(string path)
    {
        using var client = App.CreateClient();

        var html = await client.GetStringAsync(path);

        Assert.Equal(1, CountOccurrences(html, "id=\"athleteDialogRuntime\""));
        Assert.Equal(1, CountOccurrences(html, "id=\"detailsModal\""));
        var deferred = path is "/pheno-age" or "/bortz-age" or "/dashboard";
        var source = deferred ? "data-src" : "src";
        Assert.Equal(1, CountOccurrences(html, $"<script {source}=\"/js/leaderboard-page.js?v="));
        Assert.Contains("data-athlete-dialog-only=\"true\"", html);
        Assert.Contains("href=\"/css/athlete-dialog/leaderboard-content.css?v=", html);
        Assert.Contains("href=\"/css/athlete-dialog/guess-my-age.css?v=", html);
        Assert.Contains("href=\"/css/athlete-dialog/age-visualization.css?v=", html);
        Assert.DoesNotContain("href=\"/css/leaderboard-content.css?", html);
        Assert.Contains("--athlete-dialog-layer:10020", html);
        Assert.Contains("window.athleteDialogModulesReady = Promise.all", html);
        Assert.DoesNotContain("<!--ATHLETE-DIALOG-", html);
    }

    [Fact]
    public async Task CalculatorHydration_DefersProfileAssetsAndKeepsAnEarlyClick()
    {
        await using var context = await NewContextAsync(Browser, App, width: 1024, height: 720);
        await context.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["CF-IPCountry"] = "US" });
        var page = await context.NewPageAsync();
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync("**/js/age-visualization.js*", async route =>
        {
            requested.TrySetResult();
            await release.Task;
            await route.ContinueAsync();
        });

        try
        {
            await page.GotoAsync("/bortz-age?Year=1980&Month=6&Day=15&Date=2026-06-01");
            await Assertions.Expect(page.Locator("#blood-draw-date")).ToHaveValueAsync("2026-06-01");
            Assert.False(requested.Task.IsCompleted);
            await Assertions.Expect(page.Locator("#detailsModal")).ToHaveCountAsync(0);

            var profile = page.Locator("#bortzLabAccessDescription a");
            await profile.ClickAsync();
            await requested.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Assertions.Expect(profile).ToHaveAttributeAsync("aria-busy", "true");
            Assert.Equal("/bortz-age", new Uri(page.Url).AbsolutePath);
        }
        finally { release.TrySetResult(); }

        await WaitForOpenAthleteDialogAsync(page, MichaelSlug);
        await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await WaitForOpenAthleteDialogAsync(page, MichaelSlug);
        await page.GoBackAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.Locator("#bortzLabAccessDescription a")).ToBeFocusedAsync();
    }

    [Theory]
    [InlineData("misc")]
    [InlineData("flags")]
    public async Task AboutAthleteLink_QueuesUntilHydratedAndCloseRestoresTheCallingPage(string delayedModule)
    {
        var app = App;
        var browser = Browser;
        await using var context = await NewContextAsync(browser, app, width: 1024, height: 720);
        await context.AddInitScriptAsync(
            """
            Object.defineProperty(window, '__athleteDialogNativeScrollApis', {
                configurable: true,
                value: {
                    scrollTo: window.scrollTo,
                    scrollBy: window.scrollBy,
                    scrollIntoView: Element.prototype.scrollIntoView
                }
            });
            """);

        var dialogModuleRequestReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseDialogModuleResponse = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync($"**/js/{delayedModule}.js*", async route =>
        {
            dialogModuleRequestReceived.TrySetResult();
            await releaseDialogModuleResponse.Task;
            await route.ContinueAsync();
        });
        var athleteRequestReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseAthleteResponse = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/data/athletes", async route =>
        {
            athleteRequestReceived.TrySetResult();
            await releaseAthleteResponse.Task;
            await route.ContinueAsync();
        });

        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(15_000);

        try
        {
            await page.GotoAsync("/about", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
            await AssertSharedDialogInstalledAsync(page);
            var scrollIsolation = await page.EvaluateAsync<ScrollIsolationDiagnostics>(
                """
                () => ({
                    ScrollToIsNative:
                        window.scrollTo === window.__athleteDialogNativeScrollApis.scrollTo,
                    ScrollByIsNative:
                        window.scrollBy === window.__athleteDialogNativeScrollApis.scrollBy,
                    ScrollIntoViewIsNative:
                        Element.prototype.scrollIntoView
                            === window.__athleteDialogNativeScrollApis.scrollIntoView,
                    ScrollRestoration: history.scrollRestoration,
                    ScrollGuardInstalled: window.__scrollGuardInstalled === true
                })
                """);
            Assert.True(scrollIsolation.ScrollToIsNative);
            Assert.True(scrollIsolation.ScrollByIsNative);
            Assert.True(scrollIsolation.ScrollIntoViewIsNative);
            Assert.Equal("auto", scrollIsolation.ScrollRestoration);
            Assert.False(scrollIsolation.ScrollGuardInstalled);
            await page.EvaluateAsync(
                """
                () => {
                    localStorage.removeItem('gmaSkipAll');
                    localStorage.removeItem('gmaAllGuesses');
                    sessionStorage.removeItem('gmaSeen');
                }
                """);

            var athleteLink = page.Locator(
                "main.documentation-page a[href='/athlete/michael-lustgarten']").First;
            await athleteLink.EvaluateAsync(
                "element => element.scrollIntoView({ behavior: 'auto', block: 'center' })");
            await page.EvaluateAsync(
                "() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
            await athleteLink.FocusAsync();
            var callingScrollY = await page.EvaluateAsync<double>("() => window.scrollY");

            Assert.True(callingScrollY > 0);
            Assert.True(await athleteLink.EvaluateAsync<bool>(
                "element => document.activeElement === element"));

            await athleteLink.ClickAsync();
            await dialogModuleRequestReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));

            // A click made before either the modules or athlete index are ready
            // must remain in this document. Falling through to the anchor would
            // reload the homepage athlete route and look deceptively correct.
            Assert.Equal("/about", new Uri(page.Url).AbsolutePath);
            Assert.Equal(1, await page.Locator("main.documentation-page").CountAsync());
            Assert.True(await page.Locator("#detailsModal .modal-content").EvaluateAsync<bool>(
                "element => element.classList.contains('is-loading')"));

            releaseDialogModuleResponse.TrySetResult();
            await athleteRequestReceived.Task.WaitAsync(TimeSpan.FromSeconds(5));
            releaseAthleteResponse.TrySetResult();
            await WaitForOpenAthleteDialogAsync(page, MichaelSlug);

            Assert.Equal($"/athlete/{MichaelSlug}", new Uri(page.Url).AbsolutePath);
            Assert.Equal(1, await page.Locator("main.documentation-page").CountAsync());
            Assert.False(await page.Locator("#detailsModal .modal-content").EvaluateAsync<bool>(
                "element => element.classList.contains('guess-mode')"));

            var skippedGuess = await page.EvaluateAsync<SkippedGuessDiagnostics>(
                """
                args => {
                    const guesses = JSON.parse(localStorage.getItem('gmaAllGuesses') || '{}');
                    const history = guesses[args.slug];
                    const guess = history?.byImage?.[args.imageId];
                    return {
                        Exists: Object.prototype.hasOwnProperty.call(guesses, args.slug),
                        Skipped: guess?.skipped === true,
                        ValueIsNull: guess?.value === null
                    };
                }
                """,
                new
                {
                    slug = MichaelSlug,
                    imageId = await page.Locator("#detailsModal .modal-content")
                        .GetAttributeAsync("data-profile-image-id")
                });
            Assert.True(skippedGuess.Exists);
            Assert.True(skippedGuess.Skipped);
            Assert.True(skippedGuess.ValueIsNull);

            await CloseAthleteDialogAsync(page, "/about");

            Assert.Equal(scrollIsolation.ScrollRestoration, await page.EvaluateAsync<string>("history.scrollRestoration"));
            Assert.InRange(
                Math.Abs(await page.EvaluateAsync<double>("() => window.scrollY") - callingScrollY),
                0,
                1);
            Assert.True(await athleteLink.EvaluateAsync<bool>(
                "element => document.activeElement === element"));
        }
        finally
        {
            releaseDialogModuleResponse.TrySetResult();
            releaseAthleteResponse.TrySetResult();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DelegatedHandler_OpensDynamicAndOfficialLinksButLeavesModifiedClicksNative(bool explicitNewTab)
    {
        var app = App;
        var browser = Browser;
        await using var context = await NewContextAsync(browser, app, width: 1100, height: 760);
        await context.RouteAsync("**/api/events", route => route.FulfillAsync(new RouteFulfillOptions
        {
            Status = 200,
            ContentType = "application/json",
            Body =
                """
                [
                  {
                    "Id": "athlete-dialog-dynamic-link",
                    "Type": 1,
                    "Text": "slug[michael_lustgarten]",
                    "OccurredAt": "2026-07-25T08:00:00Z",
                    "Relevance": 10
                  }
                ]
                """
        }));

        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(15_000);

        await page.GotoAsync("/events", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await AssertSharedDialogInstalledAsync(page);
        var eventLink = page.Locator(
            "#eventsTable tbody a.event-athlete-link[href='/athlete/michael-lustgarten']").First;
        await eventLink.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
        await InstallOpenTelemetryAsync(page);

        await eventLink.ClickAsync();
        await WaitForOpenAthleteDialogAsync(page, MichaelSlug);
        await AssertSingleSuppressedOpenAsync(page);
        Assert.Equal("/events", await page.EvaluateAsync<string>(
            "() => document.querySelector('main.event-board-page') ? '/events' : ''"));
        await CloseAthleteDialogAsync(page, "/events");

        await page.GotoAsync("/history", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await AssertSharedDialogInstalledAsync(page);
        var historyLink = page.Locator(
            "main.documentation-page a[href='https://www.longevityworldcup.com/athlete/michael-lustgarten']").First;
        await historyLink.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
        Assert.Null(await historyLink.GetAttributeAsync("target"));
        if (explicitNewTab)
        {
            await historyLink.EvaluateAsync("link => { link.target = '_blank'; link.rel = 'noopener noreferrer'; }");
        }
        Assert.Equal(explicitNewTab ? "_blank" : null, await historyLink.GetAttributeAsync("target"));

        var nativeActivations = await historyLink.EvaluateAsync<NativeActivationDiagnostics[]>(
            """
            link => {
                const cases = [
                    { Name: 'Control', init: { ctrlKey: true, button: 0 } },
                    { Name: 'Meta', init: { metaKey: true, button: 0 } },
                    { Name: 'Shift', init: { shiftKey: true, button: 0 } },
                    { Name: 'Alt', init: { altKey: true, button: 0 } },
                    { Name: 'Middle', init: { button: 1 } }
                ];

                return cases.map(testCase => {
                    let reachedWindow = false;
                    let preventedByDialogHandler = false;
                    const stopNativeActivation = event => {
                        reachedWindow = true;
                        preventedByDialogHandler = event.defaultPrevented;
                        event.preventDefault();
                    };
                    window.addEventListener('click', stopNativeActivation, { once: true });
                    link.dispatchEvent(new MouseEvent('click', {
                        bubbles: true,
                        cancelable: true,
                        ...testCase.init
                    }));
                    return {
                        Name: testCase.Name,
                        ReachedWindow: reachedWindow,
                        PreventedByDialogHandler: preventedByDialogHandler
                    };
                });
            }
            """);

        Assert.Equal(5, nativeActivations.Length);
        Assert.All(nativeActivations, activation =>
        {
            Assert.True(activation.ReachedWindow, $"{activation.Name} activation was swallowed.");
            Assert.False(
                activation.PreventedByDialogHandler,
                $"{activation.Name} activation lost its native link behavior.");
        });
        Assert.Equal("/history", new Uri(page.Url).AbsolutePath);
        Assert.False(await page.Locator("#detailsModal").IsVisibleAsync());

        await InstallOpenTelemetryAsync(page);
        var pageCountBeforeHistoryClick = context.Pages.Count;
        await historyLink.ClickAsync();
        await WaitForOpenAthleteDialogAsync(page, MichaelSlug);

        Assert.Equal(pageCountBeforeHistoryClick, context.Pages.Count);
        Assert.Equal(1, await page.Locator("main.documentation-page").CountAsync());
        await AssertSingleSuppressedOpenAsync(page);
        await CloseAthleteDialogAsync(page, "/history");

        await page.EvaluateAsync(
            """
            () => {
                const link = document.createElement('a');
                link.id = 'dynamicApexAthleteLink';
                link.href = 'https://longevityworldcup.com/athlete/michael-lustgarten';
                link.textContent = 'Dynamic apex athlete link';
                document.querySelector('.documentation-document').appendChild(link);
            }
            """);
        await InstallOpenTelemetryAsync(page);
        await page.Locator("#dynamicApexAthleteLink").ClickAsync();
        await WaitForOpenAthleteDialogAsync(page, MichaelSlug);
        await AssertSingleSuppressedOpenAsync(page);
        await CloseAthleteDialogAsync(page, "/history");

        await page.EvaluateAsync(
            """
            () => {
                const link = document.createElement('a');
                link.id = 'unknownAthleteLink';
                link.href = '/athlete/not-a-real-athlete';
                link.textContent = 'Unknown athlete';
                document.querySelector('.documentation-document').appendChild(link);
            }
            """);
        var unknownAthleteRequest = page.WaitForRequestAsync(request =>
            request.IsNavigationRequest
            && new Uri(request.Url).AbsolutePath == "/athlete/not-a-real-athlete");
        await Task.WhenAll(
            page.WaitForURLAsync(
                "**/athlete/not-a-real-athlete",
                new PageWaitForURLOptions { WaitUntil = WaitUntilState.DOMContentLoaded }),
            page.Locator("#unknownAthleteLink").ClickAsync());
        Assert.Equal(
            "/athlete/not-a-real-athlete",
            new Uri((await unknownAthleteRequest).Url).AbsolutePath);
        Assert.Equal("/athlete/not-a-real-athlete", new Uri(page.Url).AbsolutePath);
        Assert.Equal(404, (await (await unknownAthleteRequest).ResponseAsync())!.Status);
        await Assertions.Expect(page.Locator(".not-found-title")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task CanonicalAthleteSlug_OpensDialogWhenItDiffersFromTheCurrentName()
    {
        // Keep a real server route while simulating a renamed athlete in the
        // public snapshot; unknown server slugs correctly return 404 now.
        const string canonicalSlug = "michael-lustgarten";
        const string legacyNameSlug = "michael-lustgarten-renamed";

        var app = App;
        var browser = Browser;
        await using var context = await NewContextAsync(browser, app, width: 1100, height: 760);
        await context.AddInitScriptAsync(
            """
            if (!sessionStorage.getItem('canonical-slug-guess-seeded')) {
                localStorage.setItem('gmaAllGuesses', JSON.stringify({
                    'michael-lustgarten-renamed': {
                        value: 50,
                        skipped: false,
                        first: false,
                        exact: true
                    }
                }));
                sessionStorage.setItem('canonical-slug-guess-seeded', 'true');
            }
            """);
        await context.RouteAsync("**/api/data/athletes", async route =>
        {
            var response = await route.FetchAsync();
            var athletes = JsonNode.Parse(await response.TextAsync())!.AsArray();
            var michael = athletes
                .OfType<JsonObject>()
                .Single(athlete =>
                    athlete["Name"]?.GetValue<string>() == "Michael Lustgarten");
            michael["AthleteSlug"] = canonicalSlug.Replace('-', '_');
            michael["Name"] = "Michael Lustgarten Renamed";
            michael["DisplayName"] = "Michael Lustgarten, PhD";
            michael["ProfileImageId"] = ProfileImageA;
            michael["DateOfBirth"] = new JsonObject
            {
                // The guess was exact at 50. It stays exact after a birthday.
                ["Year"] = DateTime.UtcNow.Year - 52,
                ["Month"] = 1,
                ["Day"] = 1
            };
            michael["CrowdAge"] = 50;
            michael["CrowdCount"] = 150;

            // Another athlete now uses the old name and wins the alphabetical
            // tiebreak. The original profile still owns the canonical route.
            var namesake = (JsonObject)michael.DeepClone();
            namesake["AthleteSlug"] = "different_athlete";
            namesake["Name"] = "Michael Lustgarten";
            namesake["DisplayName"] = "Michael Lustgarten";
            namesake["ProfileImageId"] = new string('b', 64);
            athletes.Insert(0, namesake);

            await route.FulfillAsync(new RouteFulfillOptions
            {
                Status = response.Status,
                ContentType = "application/json",
                Body = athletes.ToJsonString()
            });
        });

        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(15_000);
        await page.GotoAsync("/about", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await AssertSharedDialogInstalledAsync(page);
        await page.EvaluateAsync(
            """
            slug => {
                const link = document.createElement('a');
                link.id = 'stableCanonicalAthleteLink';
                link.href = `/athlete/${slug}`;
                link.textContent = 'Renamed athlete';
                document.querySelector('.documentation-document').appendChild(link);
            }
            """,
            canonicalSlug);

        var requestedArchive = false;
        page.Request += (_, request) => requestedArchive |= request.Url.Contains("/api/data/archived-athletes", StringComparison.Ordinal);
        await page.Locator("#stableCanonicalAthleteLink").ClickAsync();
        await WaitForOpenAthleteDialogAsync(page, canonicalSlug);
        Assert.False(requestedArchive);
        Assert.StartsWith("Michael Lustgarten, PhD", await page.Locator("#athleteName").InnerTextAsync());
        var migratedGuess = await page.EvaluateAsync<GuessMigrationDiagnostics>(
            """
            args => {
                const guesses = JSON.parse(localStorage.getItem('gmaAllGuesses') || '{}');
                const guess = guesses[args.canonical]?.byImage?.[args.imageId];
                return {
                    CanonicalExists: Object.prototype.hasOwnProperty.call(guesses, args.canonical),
                    LegacyExists: Object.prototype.hasOwnProperty.call(guesses, args.legacy),
                    Value: guess?.value,
                    Exact: guess?.exact === true
                };
            }
            """,
            new { canonical = canonicalSlug, legacy = legacyNameSlug, imageId = ProfileImageA });
        Assert.True(migratedGuess.CanonicalExists);
        Assert.False(migratedGuess.LegacyExists);
        Assert.Equal(50, migratedGuess.Value);
        Assert.True(migratedGuess.Exact);
        Assert.False(await page.Locator("#detailsModal .modal-content").EvaluateAsync<bool>(
            "element => element.classList.contains('guess-mode')"));
        Assert.Equal(1, await page.Locator("#modalBadgeStrip .fa-bullseye").CountAsync());

        await CloseAthleteDialogAsync(page, "/about");
        await page.EvaluateAsync("localStorage.removeItem('gmaAllGuesses')");
        await page.GotoAsync(
            "/league/crowd",
            new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync(
            """
            args => JSON.parse(localStorage.getItem('gmaAllGuesses') || '{}')[args.slug]?.byImage?.[args.imageId]?.skipped === true
            """,
            new { slug = canonicalSlug, imageId = ProfileImageA });
        Assert.False(await page.EvaluateAsync<bool>(
            """
            legacySlug => Object.prototype.hasOwnProperty.call(
                JSON.parse(localStorage.getItem('gmaAllGuesses') || '{}'),
                legacySlug)
            """,
            legacyNameSlug));

        await page.GotoAsync(
            $"/athlete/{canonicalSlug}?guessmyage=1",
            new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await WaitForOpenAthleteDialogAsync(page, canonicalSlug);
        Assert.False(await page.Locator("#detailsModal .modal-content").EvaluateAsync<bool>(
            "element => element.classList.contains('guess-mode')"));
    }

    [Fact]
    public async Task CalculatorAthleteDialog_PaintsAboveTheFixedActionDock()
    {
        var app = App;
        var browser = Browser;
        await using var context = await NewContextAsync(browser, app, width: 390, height: 844);
        await context.AddInitScriptAsync("localStorage.setItem('gmaSkipAll', 'true');");

        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(15_000);
        await BioageFlowBrowserTests.OpenCalculatorForResultRevealAsync(page, "/pheno-age");
        await Assertions.Expect(page.Locator("#detailsModal")).ToHaveCountAsync(0);
        await page.WaitForSelectorAsync(".flow-action-stack--docked");
        await page.WaitForFunctionAsync("() => Boolean(window.LwcBioAgeRankPreview)");
        await page.EvaluateAsync(
            """
            () => {
                document.getElementById('phenoAgeResult')?.classList.add('show');
                return window.LwcBioAgeRankPreview.render('phenoAgeRankPreview', {
                    clock: 'pheno',
                    ageReduction: -5,
                    dateOfBirth: new Date(1990, 0, 1)
                });
            }
            """);

        var athleteLink = page.Locator("#phenoAgeRankPreview .bioage-rank-row-name a").First;
        await athleteLink.WaitForAsync(new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
        var profilePath = Assert.IsType<string>(await athleteLink.GetAttributeAsync("href"));
        Assert.DoesNotContain("_", profilePath);
        var athleteSlug = profilePath.Split('/', StringSplitOptions.RemoveEmptyEntries).Last();

        await athleteLink.ClickAsync();
        await WaitForOpenAthleteDialogAsync(page, athleteSlug);
        await AssertSharedDialogInstalledAsync(page);

        var layers = await page.EvaluateAsync<LayerDiagnostics>(
            """
            () => {
                const modal = document.getElementById('detailsModal');
                const dock = document.querySelector('.flow-action-stack--docked');
                const topmost = document.elementFromPoint(
                    Math.floor(innerWidth / 2),
                    Math.max(0, innerHeight - 8));
                return {
                    Modal: Number.parseInt(getComputedStyle(modal).zIndex, 10),
                    Dock: Number.parseInt(getComputedStyle(dock).zIndex, 10),
                    ModalOwnsBottomEdge: Boolean(topmost?.closest('#detailsModal'))
                };
            }
            """);

        Assert.True(layers.Modal > layers.Dock);
        Assert.True(layers.ModalOwnsBottomEdge);
        await CloseAthleteDialogAsync(page, "/pheno-age");
    }

    [Fact]
    public async Task LeaderboardAndStandaloneLinks_RenderTheSameDialogStructureAndGeometry()
    {
        var app = App;
        var browser = Browser;
        await using var context = await NewContextAsync(browser, app, width: 1280, height: 900);
        await context.AddInitScriptAsync("localStorage.setItem('gmaSkipAll', 'true');");

        var page = await context.NewPageAsync();
        page.SetDefaultTimeout(15_000);
        await page.GotoAsync(
            "/leaderboard",
            new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await AssertSharedDialogInstalledAsync(page);
        var leaderboardName = page.Locator(
            ".leaderboard tbody:not(.loading-skeleton) tr[data-athlete-name='Michael Lustgarten'] .athlete-name");
        await leaderboardName.WaitForAsync(
            new LocatorWaitForOptions { State = WaitForSelectorState.Visible });
        await leaderboardName.ClickAsync();
        await WaitForOpenAthleteDialogAsync(page, MichaelSlug);
        var leaderboardDialog = await MeasureDialogAsync(page);
        await CloseAthleteDialogAsync(page, "/leaderboard");

        await page.GotoAsync("/about", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await AssertSharedDialogInstalledAsync(page);
        var standaloneLink = page.Locator(
            "main.documentation-page a[href='/athlete/michael-lustgarten']").First;
        await standaloneLink.ClickAsync();
        await WaitForOpenAthleteDialogAsync(page, MichaelSlug);
        var standaloneDialog = await MeasureDialogAsync(page);

        Assert.StartsWith("Michael Lustgarten, PhD", await page.Locator("#athleteName").InnerTextAsync());
        Assert.Equal(leaderboardDialog.Structure, standaloneDialog.Structure);
        Assert.Equal(leaderboardDialog.ContentComputedStyle, standaloneDialog.ContentComputedStyle);
        Assert.Equal(leaderboardDialog.Boxes.Length, standaloneDialog.Boxes.Length);
        foreach (var expectedBox in leaderboardDialog.Boxes)
        {
            var actualBox = Assert.Single(
                standaloneDialog.Boxes,
                box => box.Name == expectedBox.Name);
            AssertEquivalentBox(expectedBox, actualBox);
        }

        await CloseAthleteDialogAsync(page, "/about");
        await page.GotoAsync("/", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await AssertSharedDialogInstalledAsync(page);
        await page.Locator(
                ".archive-table a[href='/athlete/michael-lustgarten']")
            .First
            .ClickAsync();
        await WaitForOpenAthleteDialogAsync(page, MichaelSlug);
        Assert.StartsWith("Michael Lustgarten, PhD", await page.Locator("#athleteName").InnerTextAsync());
    }

    private static async Task<IBrowserContext> NewContextAsync(
        IBrowser browser,
        BrowserTestApp app,
        int width,
        int height)
    {
        var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = app.BaseAddress.ToString(),
            Locale = "en-US",
            ViewportSize = new ViewportSize { Width = width, Height = height },
            ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        return context;
    }

    private static async Task AssertSharedDialogInstalledAsync(IPage page)
    {
        await page.WaitForFunctionAsync("() => typeof window.openAthleteModalBySlug === 'function'");
        Assert.Equal(1, await page.Locator("#detailsModal").CountAsync());
        Assert.Equal("dialog", await page.Locator("#detailsModal").GetAttributeAsync("role"));
    }

    private static Task WaitForOpenAthleteDialogAsync(IPage page, string athleteSlug) =>
        page.WaitForFunctionAsync(
            """
            slug => {
                const modal = document.getElementById('detailsModal');
                const content = modal?.querySelector('.modal-content');
                return modal?.style.display === 'block'
                    && content?.dataset.athleteSlug === slug
                    && !content.classList.contains('is-loading')
                    && !content.classList.contains('has-load-error')
                    && location.pathname === `/athlete/${slug}`;
            }
            """,
            athleteSlug);

    private static async Task CloseAthleteDialogAsync(IPage page, string expectedPath)
    {
        await page.Locator("#closeAthleteDetailsModal").ClickAsync();
        await page.WaitForFunctionAsync(
            """
            path => document.getElementById('detailsModal')?.style.display === 'none'
                && location.pathname === path
            """,
            expectedPath);
    }

    private static Task InstallOpenTelemetryAsync(IPage page) =>
        page.EvaluateAsync(
            """
            () => {
                const original = window.__athleteDialogOriginalOpen
                    || window.openAthleteModalBySlug;
                if (typeof original !== 'function') {
                    throw new Error('Shared athlete dialog opener is unavailable.');
                }

                window.__athleteDialogOriginalOpen = original;
                window.__athleteDialogOpenCalls = [];
                window.openAthleteModalBySlug = function(slug, options) {
                    window.__athleteDialogOpenCalls.push({
                        slug,
                        suppressGuessMyAge: options?.suppressGuessMyAge === true
                    });
                    return window.__athleteDialogOriginalOpen.call(this, slug, options);
                };
            }
            """);

    private static async Task AssertSingleSuppressedOpenAsync(IPage page)
    {
        var calls = await page.EvaluateAsync<OpenCallDiagnostics[]>(
            "() => window.__athleteDialogOpenCalls || []");
        var call = Assert.Single(calls);
        Assert.Equal(MichaelSlug, call.Slug);
        Assert.True(call.SuppressGuessMyAge);
    }

    private static async Task<DialogDiagnostics> MeasureDialogAsync(IPage page)
    {
        await page.WaitForFunctionAsync(
            """
            () => {
                const image = document.getElementById('modalProfilePic');
                return !image?.src || image.complete;
            }
            """);
        // Both entry points tell the same story once the reader reaches it.
        await RevealAthleteStoryAsync(page);
        await page.Locator("#detailsModal .modal-content").EvaluateAsync("content => content.scrollTo({ top: 0, behavior: 'instant' })");
        await page.WaitForFunctionAsync("() => !!window.Chart?.getChart(document.getElementById('ageRadarChart'))");
        await page.EvaluateAsync("() => document.fonts?.ready || Promise.resolve()");
        await page.EvaluateAsync(
            "() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");

        return await page.EvaluateAsync<DialogDiagnostics>(
            """
            () => {
                const modal = document.getElementById('detailsModal');
                const content = modal.querySelector('.modal-content');
                const structure = element => {
                    const own = `${element.tagName.toLowerCase()}#${element.id || ''}`;
                    return `${own}(${[...element.children].map(structure).join(',')})`;
                };
                const box = (name, element) => {
                    const rect = element.getBoundingClientRect();
                    return {
                        Name: name,
                        X: rect.x,
                        Y: rect.y,
                        Width: rect.width,
                        Height: rect.height
                    };
                };
                const style = getComputedStyle(content);

                return {
                    Structure: structure(modal),
                    ContentComputedStyle: JSON.stringify({
                        position: style.position,
                        display: style.display,
                        width: style.width,
                        maxWidth: style.maxWidth,
                        height: style.height,
                        maxHeight: style.maxHeight,
                        padding: style.padding,
                        overflowY: style.overflowY,
                        borderRadius: style.borderRadius,
                        backgroundColor: style.backgroundColor,
                        boxShadow: style.boxShadow
                    }),
                    Boxes: [
                        box('modal', modal),
                        box('content', content),
                        box('profile', document.getElementById('athlete-profile')),
                        box('portrait', document.getElementById('modalProfilePic')),
                        box('name', document.getElementById('athleteName')),
                        box('info', modal.querySelector('.athlete-info'))
                    ]
                };
            }
            """);
    }

    private static void AssertEquivalentBox(BoxDiagnostics expected, BoxDiagnostics actual)
    {
        const double renderingTolerance = 0.75;
        AssertEquivalentDimension(expected.Name, "x", expected.X, actual.X, renderingTolerance);
        AssertEquivalentDimension(expected.Name, "y", expected.Y, actual.Y, renderingTolerance);
        AssertEquivalentDimension(expected.Name, "width", expected.Width, actual.Width, renderingTolerance);
        AssertEquivalentDimension(expected.Name, "height", expected.Height, actual.Height, renderingTolerance);
    }

    private static void AssertEquivalentDimension(
        string boxName,
        string dimension,
        double expected,
        double actual,
        double tolerance)
        => Assert.True(
            Math.Abs(actual - expected) <= tolerance,
            $"The {boxName} {dimension} differed: expected {expected}, actual {actual}, tolerance {tolerance}.");

    private static int CountOccurrences(string source, string value) =>
        source.Split(value, StringSplitOptions.None).Length - 1;

    private sealed class SkippedGuessDiagnostics
    {
        public bool Exists { get; set; }
        public bool Skipped { get; set; }
        public bool ValueIsNull { get; set; }
    }

    private sealed class GuessMigrationDiagnostics
    {
        public bool CanonicalExists { get; set; }
        public bool LegacyExists { get; set; }
        public int Value { get; set; }
        public bool Exact { get; set; }
    }

    private sealed class NativeActivationDiagnostics
    {
        public string Name { get; set; } = "";
        public bool ReachedWindow { get; set; }
        public bool PreventedByDialogHandler { get; set; }
    }

    private sealed class OpenCallDiagnostics
    {
        public string Slug { get; set; } = "";
        public bool SuppressGuessMyAge { get; set; }
    }

    private sealed class DialogDiagnostics
    {
        public string Structure { get; set; } = "";
        public string ContentComputedStyle { get; set; } = "";
        public BoxDiagnostics[] Boxes { get; set; } = [];
    }

    private sealed class BoxDiagnostics
    {
        public string Name { get; set; } = "";
        public double X { get; set; }
        public double Y { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
    }

    private sealed class LayerDiagnostics
    {
        public int Modal { get; set; }
        public int Dock { get; set; }
        public bool ModalOwnsBottomEdge { get; set; }
    }

    private sealed class ScrollIsolationDiagnostics
    {
        public bool ScrollToIsNative { get; set; }
        public bool ScrollByIsNative { get; set; }
        public bool ScrollIntoViewIsNative { get; set; }
        public string ScrollRestoration { get; set; } = "";
        public bool ScrollGuardInstalled { get; set; }
    }
}
