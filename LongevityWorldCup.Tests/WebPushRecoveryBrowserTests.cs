using System.Text.Json;
using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadD)]
public sealed class WebPushRecoveryBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData(390)]
    [InlineData(187)] // 390px at 200% browser zoom with a native scrollbar.
    public async Task Warning_LeavesCalendarUncoveredAndStaysAccessibleAfterDismissal(int width)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            ViewportSize = new() { Width = width, Height = 844 }, ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var unavailable = false;
        await context.RouteAsync("**/api/web-push/configuration", route => route.FulfillAsync(new()
        {
            Status = unavailable ? 200 : 503, ContentType = "application/json", Body = """{"publicKey":null}"""
        }));
        await context.RouteAsync("**/api/events", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = """[{"Id":"calendar-day","Type":4,"Text":"count[256]","OccurredAt":"2026-12-01T12:00:00Z","Relevance":5}]"""
        }));
        var page = await context.NewPageAsync();
        await page.Clock.InstallAsync();
        await page.GotoAsync(App.BaseAddress + "events", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var status = page.Locator("#webPushStatus");
        var bell = page.Locator("#webPushToggle");
        await Assertions.Expect(status).ToHaveAttributeAsync("data-shown", "");
        var calendar = page.Locator(".event-pulse-slot .event-pulse");
        await Assertions.Expect(calendar).ToBeVisibleAsync();
        // The opening scroll can move both elements between two browser calls.
        var gap = await status.EvaluateAsync<double>("""
            e => document.querySelector('.event-pulse-slot .event-pulse').getBoundingClientRect().top - e.getBoundingClientRect().bottom
            """);
        Assert.True(gap >= 0, $"The notification overlaps the calendar by {-gap}px.");
        Assert.True(await bell.EvaluateAsync<bool>("e => e.getBoundingClientRect().right <= e.parentElement.getBoundingClientRect().right + 0.5"));

        await page.Clock.FastForwardAsync(9000);
        Assert.Null(await status.GetAttributeAsync("data-shown"));
        await Assertions.Expect(page.GetByRole(AriaRole.Status).And(status)).ToHaveTextAsync("Notification preferences could not sync. Try again.");
        await page.EvaluateAsync("""
            () => {
                window.warningChanges = 0;
                new MutationObserver(records => window.warningChanges += records.length)
                    .observe(document.querySelector('#webPushStatus'), {childList: true, characterData: true, subtree: true});
            }
            """);
        await page.RunAndWaitForResponseAsync(() => page.EvaluateAsync("dispatchEvent(new Event('online'))"),
            r => r.Url.EndsWith("/api/web-push/configuration", StringComparison.Ordinal));
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-busy", "false");
        Assert.Equal(0, await page.EvaluateAsync<int>("window.warningChanges"));
        Assert.Null(await status.GetAttributeAsync("data-shown"));

        unavailable = true;
        await page.EvaluateAsync("dispatchEvent(new Event('online'))");
        await Assertions.Expect(bell).ToBeHiddenAsync();
        await Assertions.Expect(status).ToBeEmptyAsync();
    }

    [Fact]
    public async Task Bell_ReleasesBusyStateWhenNativePermissionApisThrow()
    {
        await using var context = await Browser.NewContextAsync();
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.RouteAsync("**/api/web-push/configuration", route => route.FulfillAsync(new()
        {
            ContentType = "application/json", Body = """{"publicKey":"BA"}"""
        }));
        await context.AddInitScriptAsync("""
            window.permissionRequests = 0;
            Object.defineProperty(Notification, 'permission', { get: () => 'default' });
            Notification.requestPermission = () => { permissionRequests++; throw new Error('Permission unavailable'); };
            navigator.permissions.query = () => { throw new TypeError('Unsupported descriptor'); };
            """);
        var page = await context.NewPageAsync();
        await page.GotoAsync(App.BaseAddress + "events", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var bell = page.Locator("#webPushToggle");
        await Assertions.Expect(bell).ToBeVisibleAsync();
        Assert.Equal(0, await page.EvaluateAsync<int>("permissionRequests"));
        await bell.ClickAsync();
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-busy", "false");
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-pressed", "false");
        await Assertions.Expect(bell).ToBeEnabledAsync();
        await Assertions.Expect(page.Locator("#webPushStatus")).ToHaveTextAsync("Permission unavailable");
        Assert.Equal(1, await page.EvaluateAsync<int>("permissionRequests"));
        Assert.True(await page.EvaluateAsync<bool>("navigator.serviceWorker.getRegistration('/').then(value => !value)"));
    }

    [Theory]
    [InlineData(1280)]
    [InlineData(360)]
    public async Task Bell_ReportsFailedSyncRecoversOnReconnectAndKeepsOptOutAcrossReload(int width)
    {
        await using var app = await BrowserTestApp.StartAsync();
        app.ConfigureWebPush();
        await using var context = await Browser.NewContextAsync(new()
        {
            ViewportSize = new() { Width = width, Height = 850 }, ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var fixture = JsonSerializer.Serialize(WebPushTests.Subscription(), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        await context.AddInitScriptAsync("""
            window.permissionRequests = 0;
            Object.defineProperty(Notification, 'permission', { get: () => localStorage.getItem('permission') || 'default' });
            Notification.requestPermission = async () => { permissionRequests++; localStorage.setItem('permission', 'granted'); return 'granted'; };
            // Provider handshakes are fictional; never use real push subscriptions or background writes.
            if (window.SyncManager) SyncManager.prototype.register = async () => {};
            const wrap = value => ({ toJSON: () => value, unsubscribe: async () => { localStorage.removeItem('subscription'); return true; } });
            PushManager.prototype.getSubscription = async () => {
                const saved = localStorage.getItem('subscription');
                return saved ? wrap(JSON.parse(saved)) : null;
            };
            PushManager.prototype.subscribe = async () => {
                const count = Number(localStorage.getItem('providerSubscribes') || 0) + 1;
                localStorage.setItem('providerSubscribes', String(count));
                const value = SUBSCRIPTION;
                value.endpoint += '/' + count;
                localStorage.setItem('subscription', JSON.stringify(value));
                return wrap(value);
            };
            """.Replace("SUBSCRIPTION", fixture));
        var page = await context.NewPageAsync();
        await page.GotoAsync(app.BaseAddress + "events", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var bell = page.Locator("#webPushToggle");
        await Assertions.Expect(bell).ToBeVisibleAsync();
        Assert.Equal(0, await page.EvaluateAsync<int>("permissionRequests"));
        var subscribed = await page.RunAndWaitForResponseAsync(() => bell.ClickAsync(),
            response => response.Request.Method == "POST"
                && response.Url.EndsWith("/api/web-push/subscribe", StringComparison.Ordinal));
        Assert.True(subscribed.Ok);
        await subscribed.FinishedAsync();
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-pressed", "true");
        await context.RouteAsync("**/api/web-push/subscribe", route => route.FulfillAsync(new() { Status = 503 }));

        // Optional matched rendered evidence, using the actual previous entry point.
        var beforePath = Environment.GetEnvironmentVariable("LWC_PUSH_BEFORE_SCRIPT");
        if (beforePath is not null)
        {
            await context.RouteAsync("**/js/web-push.js*", route => route.FulfillAsync(new() { Path = beforePath, ContentType = "application/javascript" }));
            await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(bell).ToHaveAttributeAsync("aria-pressed", "true");
            await Capture(page, width, "before");
            await context.UnrouteAsync("**/js/web-push.js*");
        }
        var renewal = await page.RunAndWaitForResponseAsync(
            async () => await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded }),
            response => response.Request.Method == "POST"
                && response.Url.EndsWith("/api/web-push/subscribe", StringComparison.Ordinal));
        Assert.Equal(503, renewal.Status);
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-busy", "false");
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-pressed", "false");
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-label", "Turn off announcement notifications — sync pending");
        await Assertions.Expect(page.Locator("#webPushStatus")).ToHaveTextAsync("Notifications need syncing. Retrying automatically.");
        await Assertions.Expect(bell.Locator(".fa-exclamation-circle")).ToBeVisibleAsync();
        Assert.Equal(0, await page.EvaluateAsync<int>("permissionRequests"));
        Assert.False(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth > innerWidth"));
        await Capture(page, width, "after");

        await page.WaitForDocumentLoadedAsync("/events");
        await context.UnrouteAsync("**/api/web-push/subscribe");
        var renewalStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRenewal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/web-push/subscribe", async route =>
        {
            renewalStarted.TrySetResult();
            await releaseRenewal.Task;
            await route.FulfillAsync(new() { Status = 503 });
        }, new() { Times = 1 });
        try
        {
            // Reconnect while a refresh started before the network came back is still in flight.
            await page.EvaluateAsync("dispatchEvent(new PageTransitionEvent('pageshow'))");
            await renewalStarted.Task.WaitAsync(TimeSpan.FromSeconds(20));
            await Assertions.Expect(bell).ToHaveAttributeAsync("aria-busy", "true");
            await page.EvaluateAsync("dispatchEvent(new Event('online'))");
        }
        finally
        {
            releaseRenewal.TrySetResult();
        }
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-pressed", "true");
        await Assertions.Expect(page.Locator("#webPushStatus")).ToHaveTextAsync("");
        await context.RouteAsync("**/api/web-push/unsubscribe", route => route.FulfillAsync(new() { Status = 503 }));
        await bell.ClickAsync();
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-pressed", "false");
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-label", "Retry notification preferences");
        Assert.Null(await page.EvaluateAsync<string?>("localStorage.getItem('subscription')"));
        var optOut = await page.RunAndWaitForResponseAsync(
            async () => await page.ReloadAsync(new() { WaitUntil = WaitUntilState.DOMContentLoaded }),
            response => response.Request.Method == "POST"
                && response.Url.EndsWith("/api/web-push/unsubscribe", StringComparison.Ordinal));
        Assert.Equal(503, optOut.Status);
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-label", "Retry notification preferences");
        Assert.Equal("1", await page.EvaluateAsync<string>("localStorage.getItem('providerSubscribes')"));
        await context.UnrouteAsync("**/api/web-push/unsubscribe");
        await page.EvaluateAsync("dispatchEvent(new Event('online'))");
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-label", "Get announcement notifications");

        // Permission can change in browser settings before the subscription request returns.
        await context.RouteAsync("**/api/web-push/subscribe", async route =>
        {
            await page.EvaluateAsync("localStorage.setItem('permission', 'denied')");
            await route.ContinueAsync();
        }, new() { Times = 1 });
        await bell.ClickAsync();
        await Assertions.Expect(bell).ToHaveAttributeAsync("data-state", "blocked");
        await Assertions.Expect(page.Locator("#webPushStatus")).ToHaveTextAsync("Announcement notifications were not enabled.");
        Assert.Null(await page.EvaluateAsync<string?>("localStorage.getItem('subscription')"));

        await page.EvaluateAsync("localStorage.setItem('permission', 'granted'); dispatchEvent(new Event('online'))");
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-label", "Get announcement notifications");
        await bell.ClickAsync(); // A fresh provider identity can explicitly opt back in.
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-pressed", "true");
        await page.EvaluateAsync("localStorage.setItem('permission', 'denied'); dispatchEvent(new Event('online'))");
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-pressed", "false");
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-label", "Notifications blocked — allow them in browser settings");
        await Assertions.Expect(bell).ToBeDisabledAsync();
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-busy", "false");
        Assert.Null(await page.EvaluateAsync<string?>("localStorage.getItem('subscription')"));
        Assert.Equal(0, await page.EvaluateAsync<int>("permissionRequests"));
    }

    private static async Task Capture(IPage page, int width, string state)
    {
        var directory = Environment.GetEnvironmentVariable("LWC_PUSH_REVIEW_DIR");
        if (directory is null) return;
        Directory.CreateDirectory(directory);
        await page.EvaluateAsync("async () => { await document.fonts.ready; scrollTo({top:0, behavior:'instant'}); await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))); }");
        await page.ScreenshotAsync(new() { Path = Path.Combine(directory, $"{state}-{width}.png"), Animations = ScreenshotAnimations.Disabled });
    }
}
