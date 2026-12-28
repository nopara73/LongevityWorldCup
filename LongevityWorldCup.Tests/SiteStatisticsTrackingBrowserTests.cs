using Microsoft.Playwright;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;
using LongevityWorldCup.Website.Business;
using Microsoft.Extensions.DependencyInjection;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadA)]
public sealed class SiteStatisticsTrackingBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData("http://localhost/", false, false)]
    [InlineData("http://preview.localhost/", false, false)]
    [InlineData("http://127.0.0.1/", false, false)]
    [InlineData("http://[::1]/", false, false)]
    [InlineData("https://longevityworldcup.com/", true, false)]
    [InlineData("https://longevityworldcup.com/", false, true)]
    [InlineData("https://www.longevityworldcup.com/", false, true)]
    [InlineData("https://longevityworldcup.com/mortality-age#sex=1&sbp=115&apob=90", false, false, false, true)]
    [InlineData("http://lwc7tszawiykmkjoq4u2yxramezkwbdys2wxr2fmf6sdr6ug5t36ckqd.onion/", false, true)]
    [InlineData("https://longevityworldcup.com/longevitymaxxing?token=private-access-token&utm_source=longevityworldcup&utm_medium=email&utm_campaign=longevitymaxxing&utm_content=daily_reminder", false, true, true)]
    public async Task GoogleAnalyticsSkipsLocalAutomatedAndPrivateVisits(string url, bool automated, bool shouldLoad, bool emailCampaign = false, bool retiredPage = false)
    {
        using var client = App.CreateClient();
        using var response = await client.GetAsync(retiredPage ? new Uri(url).AbsolutePath : "/");
        if (retiredPage) Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        var privacyScript = Regex.Match(html, "<script id=\"pageAnalyticsPrivacy\">(?<code>[\\s\\S]*?)</script>").Groups["code"].Value;
        var script = Regex.Match(html, "<script id=\"googleAnalytics\">(?<code>[\\s\\S]*?)</script>").Groups["code"].Value;
        Assert.NotEmpty(script);
        if (retiredPage)
        {
            Assert.NotEmpty(privacyScript);
            Assert.True(html.IndexOf("id=\"pageAnalyticsPrivacy\"", StringComparison.Ordinal) < html.IndexOf("id=\"googleAnalytics\"", StringComparison.Ordinal));
        }

        await using var context = await Browser.NewContextAsync();
        await context.AddInitScriptAsync($"Object.defineProperty(navigator, 'webdriver', {{ get: () => {automated.ToString().ToLowerInvariant()} }});");
        var tagRequests = 0;
        await context.RouteAsync("**/*", async route =>
        {
            if (route.Request.Url.StartsWith("https://www.googletagmanager.com/gtag/js", StringComparison.Ordinal))
                Interlocked.Increment(ref tagRequests);
            await route.FulfillAsync(new()
            {
                ContentType = route.Request.ResourceType == "document" ? "text/html" : "application/javascript",
                Body = route.Request.ResourceType == "document"
                    ? $"<!doctype html><html><head><script>{privacyScript}</script><script>{script}</script><script>history.replaceState({{}}, '', location.pathname);</script></head><body></body></html>"
                    : ""
            });
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync(url);
        if (shouldLoad)
            await page.WaitForFunctionAsync("() => !!document.querySelector('script[src*=\"googletagmanager.com/gtag/js\"]')");

        Assert.Equal(shouldLoad, await page.EvaluateAsync<bool>("() => window.dataLayer.some(args => args[0] === 'config')"));
        Assert.Equal(!shouldLoad, await page.EvaluateAsync<bool>("() => window['ga-disable-G-PSSCLBW37H'] === true"));
        Assert.Equal(shouldLoad ? 1 : 0, tagRequests);
        if (emailCampaign)
        {
            Assert.DoesNotContain('?', page.Url);
            var configJson = await page.EvaluateAsync<string>("() => JSON.stringify(window.dataLayer.find(args => args[0] === 'config')[2])");
            var config = JsonSerializer.Deserialize<Dictionary<string, string>>(configJson)!;
            Assert.Equal(4, config.Count);
            Assert.Equal("longevityworldcup", config["campaign_source"]);
            Assert.Equal("email", config["campaign_medium"]);
            Assert.Equal("longevitymaxxing", config["campaign_name"]);
            Assert.Equal("daily_reminder", config["campaign_content"]);
            Assert.DoesNotContain("private-access-token", JsonSerializer.Serialize(config));
        }
    }

    [Fact]
    public async Task AiJourneyPreservesFirstTouchAndDoesNotTransmitFormValues()
    {
        await using var context = await Browser.NewContextAsync(new() { BaseURL = App.BaseAddress.ToString() });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var payloads = new List<string>();
        var page = await context.NewPageAsync();
        page.Request += (_, request) =>
        {
            if (request.Url.EndsWith("/api/site-statistics/event", StringComparison.Ordinal) && request.PostData is { } body)
                payloads.Add(body);
        };
        // Exercise the real legacy redirect and the browser's first-touch capture.
        await page.GotoAsync("/onboarding/pheno-age.html?UTM_SOURCE=chatgpt.com&utm_campaign=ai-journey&AlbGL=49.8765");
        await page.WaitForFunctionAsync("() => !!window.LwcSiteStats");
        var firstUse = page.WaitForResponseAsync(r => r.Url.EndsWith("/api/site-statistics/event", StringComparison.Ordinal) && (r.Request.PostData?.Contains("\"eventName\":\"calculator_used\"", StringComparison.Ordinal) ?? false));
        await page.Locator("#dob-year option[value='1990']").WaitForAsync(new() { State = WaitForSelectorState.Attached });
        await page.Locator("#dob-year").PressAsync("Space");
        await page.Keyboard.PressAsync("ArrowDown");
        await page.Keyboard.PressAsync("Enter");
        await firstUse;
        await page.WaitForFunctionAsync("() => !!sessionStorage.getItem('lwcSiteStatsFirstTouch')");
        var session = await page.EvaluateAsync<string>("sessionStorage.getItem('lwcSiteStatsSessionId')");
        await page.ReloadAsync();
        var secondUse = page.WaitForResponseAsync(r => r.Url.EndsWith("/api/site-statistics/event", StringComparison.Ordinal) && (r.Request.PostData?.Contains("\"eventName\":\"calculator_used\"", StringComparison.Ordinal) ?? false));
        await page.Locator("#dob-year option[value='1990']").WaitForAsync(new() { State = WaitForSelectorState.Attached });
        await page.Locator("#dob-year").PressAsync("Space");
        await page.Keyboard.PressAsync("ArrowDown");
        await page.Keyboard.PressAsync("Enter");
        await secondUse;
        await page.GotoAsync("/apply?utm_source=claude");
        var started = page.WaitForResponseAsync(r => r.Url.EndsWith("/api/site-statistics/event", StringComparison.Ordinal) && (r.Request.PostData?.Contains("\"eventName\":\"application_started\"", StringComparison.Ordinal) ?? false));
        await page.Locator("#name").FillAsync("Private Fixture Name");
        await started;
        await page.Locator("#name").FillAsync("Private Fixture Name Again");
        var response = await page.EvaluateAsync<int>("async () => (await fetch('/api/application/application', {method:'POST', headers:{'Content-Type':'application/json'}, body:'{}'})).status");
        Assert.Equal(400, response);
        // Flush all pending client events deterministically with a marker and the dashboard read.
        var marker = page.WaitForResponseAsync(r => r.Url.EndsWith("/api/site-statistics/event", StringComparison.Ordinal) && (r.Request.PostData?.Contains("journey_finished", StringComparison.Ordinal) ?? false));
        await page.EvaluateAsync("window.LwcSiteStats.track('journey_finished')");
        await marker;
        var statistics = App.Services.GetRequiredService<SiteStatisticsService>();
        var report = await statistics.GetDashboardAsync(new() { Source = "ai:chatgpt", Range = "7d" });
        var end = Assert.Single(report.Events, e => e.EventName == "journey_finished");
        var events = report.Events.Where(e => e.SessionHash == end.SessionHash).ToArray();
        Assert.Single(events, e => e.EventName == "calculator_used");
        Assert.Single(events, e => e.EventName == "application_started");
        Assert.Contains(events, e => e.EventName == "application_submit_failed");
        Assert.DoesNotContain(events, e => e.EventName == "application_submit_succeeded");
        Assert.All(events, e => { Assert.Equal("chatgpt", e.AiProvider); Assert.Equal("/pheno-age", e.LandingRoute); });
        Assert.DoesNotContain(payloads, body => body.Contains("49.8765", StringComparison.Ordinal) || body.Contains("Private Fixture", StringComparison.Ordinal));
        Assert.All(payloads, body => Assert.Equal(session, JsonDocument.Parse(body).RootElement.GetProperty("sessionId").GetString()));
    }

    [Theory]
    [InlineData("/pheno-age?AlbGL=privacyprobe", "/pheno-age?Year=present", "chatgpt", 390)]
    [InlineData("https://[invalid", "/join", "claude", 1280)]
    public async Task Tracker_RestrictsRestoredFirstTouchToPublicFieldsAndRecoversMalformedStorage(
        string storedRoute, string expectedRoute, string expectedSource, int width)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            ViewportSize = new() { Width = width, Height = 844 }
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.AddInitScriptAsync($$"""
            sessionStorage.setItem("lwcSiteStatsSessionId", "privacyprobe@example.test");
            sessionStorage.setItem("lwcSiteStatsFirstTouch", JSON.stringify({
                landingRoute: {{JsonSerializer.Serialize(storedRoute)}},
                firstReferrerDomain: "https://example.test/username/privacyprobe",
                firstSource: "campaign",
                firstUtmSource: "chatgpt",
                firstUtmTerm: "privacyprobe@example.test",
                firstUtmContent: { nested: "privacyprobe" },
                accountEmail: "privacyprobe@example.test"
            }));
            """);
        var page = await context.NewPageAsync();
        string? touch = null;
        string? session = null;
        await page.RouteAsync("**/api/first-touch-probe", async route =>
        {
            touch = await route.Request.HeaderValueAsync("X-LWC-Stats-First-Touch");
            session = await route.Request.HeaderValueAsync("X-LWC-Stats-Session");
            await route.FulfillAsync(new() { Status = 204 });
        });
        await page.GotoAsync("/join?utm_source=claude");
        await page.WaitForFunctionAsync("() => !!window.LwcSiteStats");
        await page.EvaluateAsync("async () => { await fetch('/api/first-touch-probe'); }");

        Assert.False(string.IsNullOrWhiteSpace(session));
        Assert.DoesNotContain("privacyprobe", session);
        Assert.False(string.IsNullOrWhiteSpace(touch));
        var decoded = Uri.UnescapeDataString(touch);
        Assert.DoesNotContain("privacyprobe", decoded);
        using var header = JsonDocument.Parse(decoded);
        Assert.Equal(expectedRoute, header.RootElement.GetProperty("landingRoute").GetString());
        Assert.Equal(expectedSource, header.RootElement.GetProperty("firstUtmSource").GetString());

        var recorded = page.WaitForRequestAsync(request => request.Url.EndsWith("/api/site-statistics/event", StringComparison.Ordinal)
            && request.PostData?.Contains("\"eventName\":\"restored_visit\"", StringComparison.Ordinal) == true);
        await page.EvaluateAsync("window.LwcSiteStats.track('restored_visit')");
        var body = (await recorded).PostData!;
        Assert.DoesNotContain("privacyprobe", body);
        using var payload = JsonDocument.Parse(body);
        Assert.Equal(session, payload.RootElement.GetProperty("sessionId").GetString());
        Assert.Equal(expectedRoute, payload.RootElement.GetProperty("landingRoute").GetString());
        Assert.Equal(expectedSource, payload.RootElement.GetProperty("firstUtmSource").GetString());
    }

    [Fact]
    public async Task Tracker_KeepsCurrentDocumentAttributionWhenStorageAndBeaconAreUnavailable()
    {
        await using var context = await Browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = App.BaseAddress.ToString()
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.AddInitScriptAsync("""
            Object.defineProperty(window, "sessionStorage", {
                get() { throw new DOMException("Storage blocked", "SecurityError"); }
            });
            navigator.sendBeacon = () => false;
            """);
        var page = await context.NewPageAsync();
        var submissionSession = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync("**/api/application/application", async route =>
        {
            submissionSession.TrySetResult(await route.Request.HeaderValueAsync("X-LWC-Stats-Session"));
            await route.FulfillAsync(new() { Status = 200, ContentType = "application/json", Body = "{}" });
        });
        await page.GotoAsync("/join?utm_source=newsletter&UTM_SOURCE=ignored&utm_campaign=storage-fallback");
        var recorded = page.WaitForResponseAsync(response =>
            response.Url.EndsWith("/api/site-statistics/event", StringComparison.Ordinal) &&
            (response.Request.PostData?.Contains("\"eventName\":\"acquisition_test\"", StringComparison.Ordinal) ?? false) &&
            response.Ok);
        await page.EvaluateAsync("""
            async () => {
                await fetch("/api/application/application", { method: "POST" });
                window.LwcSiteStats.track("acquisition_test");
            }
            """);
        var response = await recorded;
        using var payload = JsonDocument.Parse(response.Request.PostData!);
        Assert.Equal(await submissionSession.Task, payload.RootElement.GetProperty("sessionId").GetString());
        Assert.Equal("storage-fallback", payload.RootElement.GetProperty("firstCampaign").GetString());
        Assert.Equal("newsletter", payload.RootElement.GetProperty("firstUtmSource").GetString());
    }

    [Fact]
    public async Task Tracker_ReportsOnlyTheFailedApiActionAndPublicErrorKinds()
    {
        await using var context = await Browser.NewContextAsync(new() { BaseURL = App.BaseAddress.ToString() });
        var page = await context.NewPageAsync();
        await page.RouteAsync("**/tracking-probe", route => route.FulfillAsync(new()
        {
            ContentType = "text/html",
            Body = """
                <script>window.fetch = async () => new Response(null, {status: 503});</script>
                <script src="/js/site-statistics-tracking.js"></script>
                """
        }));
        await page.GotoAsync("/tracking-probe");
        var events = await page.EvaluateAsync<string[]>("""
            async () => {
                const reports = [];
                navigator.sendBeacon = (_, body) => { reports.push(body.text()); return true; };
                await fetch("/api/longevitymaxxing/check-in/receipt");
                await fetch("/api/other?next=/api/longevitymaxxing/check-in");
                await fetch("https://example.test/api/longevitymaxxing/check-in");
                await fetch("/api/longevitymaxxing/check-in?from=today", {method: "POST"});
                const message = "Private form value 49.8765";
                window.dispatchEvent(new ErrorEvent("error", {message, error: new TypeError(message)}));
                window.dispatchEvent(new ErrorEvent("error", {message, error: {name: message}}));
                return (await Promise.all(reports)).map(body => {
                    const {eventName, errorCode} = JSON.parse(body);
                    return eventName + "/" + errorCode;
                });
            }
            """);
        Assert.Equal(["api_request_failed/http_503", "client_error_observed/TypeError", "client_error_observed/error"], events);
    }

    [Fact]
    public async Task Tracker_ForwardsOnlyConfirmedBusinessConversionsToGoogleAnalyticsOnce()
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
        await page.RouteAsync("**/api/application/application**", route =>
            route.FulfillAsync(new RouteFulfillOptions
            {
                Status = route.Request.Url.Contains("failure=1", StringComparison.Ordinal) ? 500 : 200,
                ContentType = "application/json",
                Body = route.Request.PostData is null ? "{}" : """{"success":true,"paymentRequired":false}"""
            }));
        await page.RouteAsync("**/api/longevitymaxxing/signup", route =>
            route.FulfillAsync(new RouteFulfillOptions
            {
                Status = 200,
                ContentType = "application/json",
                Body = "{}"
            }));

        await page.GotoAsync("/", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync("() => !!window.LwcSiteStats && !!window.submitApplicationWithRecovery");
        await page.EvaluateAsync(
            """
            window.__googleAnalyticsCalls = [];
            window.gtag = (...args) => window.__googleAnalyticsCalls.push(args);
            """);

        await page.EvaluateAsync(
            """
            async () => {
                const succeeded = { component: "calculator", outcome: "succeeded" };
                window.LwcSiteStats.track("calculator_result_generated", succeeded);
                window.LwcSiteStats.track("calculator_result_generated", succeeded);
                window.LwcSiteStats.track("application_submit_clicked", {
                    component: "application",
                    outcome: "clicked"
                });

                // Even HTTP 200 is not a conversion unless the form confirmed its receipt.
                await fetch("/api/application/application", { method: "POST" });
                await fetch("/api/application/application?failure=1", { method: "POST" });
                await fetch("/api/longevitymaxxing/signup", { method: "POST" });
            }
            """);
        Assert.Equal(["calculator_result_generated"], await page.EvaluateAsync<string[]>(
            "() => window.__googleAnalyticsCalls.filter(args => args[0] === 'event').map(args => args[1])"));
        await page.EvaluateAsync("""
            async () => {
                await window.submitApplicationWithRecovery({submissionId:'tracking-test'});
                await window.submitApplicationWithRecovery({submissionId:'tracking-test'});
                window.LwcSiteStats.trackGoogleKeyEvent("challenge_signup_succeeded");
                window.LwcSiteStats.trackGoogleKeyEvent("challenge_signup_succeeded");
            }
            """);

        var calls = await page.EvaluateAsync<string[][]>(
            """
            window.__googleAnalyticsCalls
                .filter(args => args[0] === "event")
                .map(args => [
                    String(args[0]),
                    String(args[1]),
                    String(args.length)
                ])
            """);

        Assert.Equal(
            [
                "calculator_result_generated",
                "application_submit_succeeded",
                "challenge_signup_succeeded"
            ],
            calls.Select(call => call[1]));
        Assert.All(calls, call =>
        {
            Assert.Equal("event", call[0]);
            Assert.Equal("2", call[2]);
        });
    }
}
