using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadA)]
public sealed class WebPushBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData(1280, false)]
    [InlineData(360, false)]
    [InlineData(1280, true)]
    [InlineData(360, true)]
    public async Task Bell_RequiresClickPersistsOptInAndCanUnsubscribe(int width, bool dark)
    {
        await using var app = await BrowserTestApp.StartAsync();
        app.ConfigureWebPush();
        await using var context = await Browser.NewContextAsync(new() { ViewportSize = new() { Width = width, Height = 850 }, Permissions = ["notifications"], ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light });
        await context.GrantPermissionsAsync(["notifications"], new() { Origin = app.BaseAddress.GetLeftPart(UriPartial.Authority) });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var subscription = JsonSerializer.Serialize(WebPushTests.Subscription(), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        // The bundled headless shell reports Notification.permission as denied even when CDP grants it.
        // Keep the real worker, HTTP API and UI; simulate permission and the provider subscription handshake.
        // Installed Chrome is used separately for the live permission/provider verification.
        await context.AddInitScriptAsync("""
            window.pushPermissionRequests = 0;
            Object.defineProperty(Notification, 'permission', { get: () => localStorage.getItem('testPushPermission') || 'default' });
            Notification.requestPermission = () => {
                window.pushPermissionRequests++;
                localStorage.setItem('testPushPermission', 'granted');
                return Promise.resolve('granted');
            };
            const documentSubscription = {
                toJSON: () => (SUBSCRIPTION),
                unsubscribe: async () => { localStorage.removeItem('testPushSubscribed'); return true; }
            };
            PushManager.prototype.getSubscription = async () => localStorage.getItem('testPushSubscribed') ? documentSubscription : null;
            PushManager.prototype.subscribe = async () => { localStorage.setItem('testPushSubscribed', '1'); return documentSubscription; };
            """.Replace("SUBSCRIPTION", subscription));
        var page = await context.NewPageAsync();
        await page.GotoAsync(app.BaseAddress + "events", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var bell = page.Locator("#webPushToggle");
        await Assertions.Expect(bell).ToBeVisibleAsync();
        Assert.Equal("default", await page.EvaluateAsync<string>("Notification.permission"));
        Assert.Equal(0, await page.EvaluateAsync<int>("window.pushPermissionRequests"));
        Assert.Equal("false", await bell.GetAttributeAsync("aria-pressed"));
        var bounds = await bell.BoundingBoxAsync();
        Assert.True(bounds!.Width >= 44 && bounds.Height >= 44);
        Assert.False(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth > window.innerWidth"));
        Assert.Equal(["Instagram", "YouTube", "X", "Nostr", "Reddit", "Threads", "Mastodon", "Telegram"], await page.Locator(".footer-follow-links .footer-link").AllTextContentsAsync().ContinueWith(t => t.Result.Select(s => s.Trim()).ToArray()));
        var footerShortcut = page.GetByRole(AriaRole.Link, new PageGetByRoleOptions { Name = "Get browser notifications on Highlights", Exact = true });
        Assert.Null(await footerShortcut.GetAttributeAsync("aria-current"));
        await page.EvaluateAsync("""
            () => {
                window.pushAnimations = [];
                document.querySelector('#webPushToggle').addEventListener('animationstart',
                    event => window.pushAnimations.push(event.animationName));
            }
            """);
        await footerShortcut.ClickAsync();
        await Assertions.Expect(page.Locator("#eventBoardTitle")).ToBeInViewportAsync();
        await Assertions.Expect(bell).ToBeFocusedAsync();
        await page.WaitForFunctionAsync("() => window.pushAnimations.includes('event-push-call')");
        Assert.Equal("none", await bell.Locator("i").EvaluateAsync<string>("e => getComputedStyle(e).animationName"));
        Assert.Equal(0, await page.EvaluateAsync<int>("window.pushPermissionRequests"));
        await bell.ClickAsync();
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-pressed", "true");
        await page.WaitForFunctionAsync("() => window.pushAnimations.includes('event-push-ring')");
        await Assertions.Expect(page.Locator("#webPushStatus")).ToHaveAttributeAsync("data-tone", "success");
        Assert.Equal(1, await page.EvaluateAsync<int>("window.pushPermissionRequests"));
        var about = await context.NewPageAsync();
        await about.GotoAsync(app.BaseAddress + "about");
        var shortcut = about.Locator(".footer .footer-push-link");
        var lit = new Regex(@"\bis-on\b");
        await Assertions.Expect(shortcut).ToHaveClassAsync(lit);
        // Reload starts an asynchronous preference refresh after document load.
        // Observe its final configuration response before asserting the restored UI.
        var refreshed = await page.RunAndWaitForResponseAsync(async () => await page.ReloadAsync(),
            response => response.Request.Method == "GET"
                && response.Url.EndsWith("/api/web-push/configuration", StringComparison.Ordinal));
        Assert.True(refreshed.Ok);
        await refreshed.FinishedAsync();
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-pressed", "true");
        Assert.Equal(0, await page.EvaluateAsync<int>("window.pushPermissionRequests"));
        await bell.ClickAsync();
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-pressed", "false");
        await Assertions.Expect(page.Locator("#webPushStatus")).ToHaveTextAsync("Announcement notifications off.");
        await Assertions.Expect(page.Locator("#webPushStatus")).ToHaveAttributeAsync("data-tone", "info");
        await Assertions.Expect(shortcut).Not.ToHaveClassAsync(lit);
        await about.ReloadAsync();
        await Assertions.Expect(shortcut).Not.ToHaveClassAsync(lit);
        using var client = app.CreateClient();
        using var worker = await client.GetAsync("/js/web-push-worker.js?v=test");
        Assert.Equal("/", Assert.Single(worker.Headers.GetValues("Service-Worker-Allowed")));
        Assert.Equal("no-cache", worker.Headers.CacheControl!.ToString());
    }

    [Theory]
    [InlineData(75000, true)]
    [InlineData(125000, false)]
    public async Task Bell_WaitsForSlowNativeRegistrationAndRemovesSubscriptionsAfterItsDeadline(int delay, bool enabled)
    {
        await using var app = await BrowserTestApp.StartAsync();
        app.ConfigureWebPush();
        await using var context = await Browser.NewContextAsync();
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var subscription = JsonSerializer.Serialize(WebPushTests.Subscription(), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        await context.AddInitScriptAsync("""
            window.testUnsubscribeCount = 0;
            window.testSubscribeStarted = false;
            window.testSubscription = null;
            window.testRetryRegisterStarted = false;
            window.testSyncAvailable = !!window.SyncManager;
            // Background Sync has its own native acknowledgment, outside this
            // test's virtual-time provider handshake.
            if (window.SyncManager) SyncManager.prototype.register = async () => {
                window.testRetryRegisterStarted = true;
            };
            // Deliver this document's own preference broadcasts after the
            // timeout has rendered, reproducing delayed message dispatch.
            const NativeBroadcastChannel = window.BroadcastChannel;
            const pushChannels = [];
            const pendingPushMessages = [];
            window.BroadcastChannel = class extends NativeBroadcastChannel {
                constructor(name) {
                    super(name);
                    if (name === 'lwc-web-push') pushChannels.push(this);
                }
                postMessage(message) {
                    if (this.name !== 'lwc-web-push') return super.postMessage(message);
                    pendingPushMessages.push(() => pushChannels.filter(channel => channel !== this)
                        .forEach(channel => channel.dispatchEvent(new MessageEvent('message', { data: message }))));
                }
            };
            window.flushOwnPushChanges = () => pendingPushMessages.splice(0).forEach(deliver => deliver());
            window.sendExternalPushChange = () => {
                const sender = new NativeBroadcastChannel('lwc-web-push');
                sender.postMessage('changed');
                sender.close();
            };
            Object.defineProperty(Notification, 'permission', { get: () => 'granted' });
            Notification.requestPermission = async () => 'granted';
            const documentSubscription = {
                toJSON: () => (SUBSCRIPTION),
                unsubscribe: async () => { window.testUnsubscribeCount++; window.testSubscription = null; return true; }
            };
            PushManager.prototype.getSubscription = async () => window.testSubscription;
            PushManager.prototype.subscribe = () => {
                window.testSubscribeStarted = true;
                return new Promise(resolve => setTimeout(() => { window.testSubscription = documentSubscription; resolve(documentSubscription); }, DELAY));
            };
            """.Replace("SUBSCRIPTION", subscription).Replace("DELAY", delay.ToString()));
        var page = await context.NewPageAsync();
        await page.Clock.InstallAsync();
        await page.GotoAsync(app.BaseAddress + "events", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var bell = page.Locator("#webPushToggle");
        await Assertions.Expect(bell).ToBeVisibleAsync();
        // Protocol round trips must not consume the gap between deadline and late result.
        await PauseBrowserClockAsync(page);
        await bell.ClickAsync();
        await page.WaitForFunctionAsync("() => window.testSubscribeStarted");
        await Assertions.Expect(bell).ToBeDisabledAsync();
        await Assertions.Expect(bell.Locator(".fa-spinner.fa-spin")).ToBeVisibleAsync();
        // Observe the deadline before releasing a late provider result; jumping
        // over both timers at once can coalesce them in the browser's fake clock.
        await page.Clock.FastForwardAsync(enabled ? delay : 120001);
        if (!enabled && await page.EvaluateAsync<bool>("window.testSyncAvailable"))
            await page.WaitForFunctionAsync("() => window.testRetryRegisterStarted");
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-pressed", enabled ? "true" : "false");
        await Assertions.Expect(bell).ToBeEnabledAsync();
        if (enabled)
        {
            Assert.Equal(0, await page.EvaluateAsync<int>("window.testUnsubscribeCount"));
            await bell.ClickAsync();
            await Assertions.Expect(bell).ToHaveAttributeAsync("aria-pressed", "false");
        }
        else
        {
            await Assertions.Expect(page.Locator("#webPushStatus")).ToHaveTextAsync("Notifications could not connect. Try again.");
            await page.EvaluateAsync("() => window.flushOwnPushChanges()");
            await Assertions.Expect(bell).ToBeEnabledAsync();
            await Assertions.Expect(page.Locator("#webPushStatus")).ToHaveTextAsync("Notifications could not connect. Try again.");
            await page.Clock.FastForwardAsync(delay - 120001);
        }
        await page.WaitForFunctionAsync("() => window.testUnsubscribeCount === 1");
        if (!enabled)
        {
            // A different sender must still refresh this document's preference.
            await page.EvaluateAsync("() => window.sendExternalPushChange()");
            await Assertions.Expect(page.Locator("#webPushStatus")).ToBeEmptyAsync();
            await Assertions.Expect(bell).ToBeEnabledAsync();
            await Assertions.Expect(bell).ToHaveAttributeAsync("aria-pressed", "false");
        }
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task Switch_HoldsItsPlaceAndStaysStillThroughQuickBackgroundChecks(bool subscribed, bool optOut)
    {
        await using var app = await BrowserTestApp.StartAsync();
        app.ConfigureWebPush();
        await using var context = await Browser.NewContextAsync(new()
        {
            ViewportSize = new() { Width = 390, Height = 844 },
            ColorScheme = subscribed ? ColorScheme.Light : ColorScheme.Dark,
            ReducedMotion = subscribed ? ReducedMotion.NoPreference : ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var subscription = JsonSerializer.Serialize(WebPushTests.Subscription(), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        await context.AddInitScriptAsync("""
            Object.defineProperty(Notification, 'permission', { get: () => 'granted' });
            Notification.requestPermission = async () => 'granted';
            const documentSubscription = {
                toJSON: () => (SUBSCRIPTION),
                unsubscribe: async () => { window.testSubscription = null; return true; }
            };
            PushManager.prototype.getSubscription = async () => window.testSubscription || null;
            PushManager.prototype.subscribe = async () => (window.testSubscription = documentSubscription);
            """.Replace("SUBSCRIPTION", subscription));
        // Hold preference checks so the page can be observed while one is in flight.
        var holding = true;
        var next = new TaskCompletionSource<IRoute>(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/web-push/configuration", async route =>
        {
            if (!holding) { await route.ContinueAsync(); return; }
            holding = false;
            next.TrySetResult(route);
        });
        var page = await context.NewPageAsync();
        await page.Clock.InstallAsync();
        await page.GotoAsync(app.BaseAddress + "events", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var bell = page.Locator("#webPushToggle");
        var rss = page.Locator(".event-feed-link");

        // The first check keeps the switch's place, so RSS does not move when it appears.
        // Measured on the page, not the viewport: the feed's opening scroll can run during the check.
        const string pagePosition = "e => { const r = e.getBoundingClientRect(); return [r.left + scrollX, r.top + scrollY]; }";
        var first = await next.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await page.EvaluateAsync("() => document.fonts.ready");
        Assert.False(await bell.IsVisibleAsync());
        var pending = await rss.EvaluateAsync<double[]>(pagePosition);
        await first.ContinueAsync();
        await Assertions.Expect(bell).ToBeVisibleAsync();
        var shown = await rss.EvaluateAsync<double[]>(pagePosition);
        Assert.InRange(Math.Abs(pending[0] - shown[0]), 0, 0.5);
        Assert.InRange(Math.Abs(pending[1] - shown[1]), 0, 0.5);

        if (subscribed) await bell.ClickAsync();
        var state = subscribed ? "on" : "off";
        var pressed = subscribed ? "true" : "false";
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-pressed", pressed);
        await Assertions.Expect(bell).ToHaveAttributeAsync("data-state", state);
        await bell.FocusAsync();
        await WaitForFiniteAnimationsAsync(page, "#webPushToggle, #webPushToggle *");
        const string trackColor = "e => getComputedStyle(e).backgroundColor";
        var restingColor = await bell.EvaluateAsync<string>(trackColor);
        await PauseBrowserClockAsync(page);

        // Returning to the tab starts a check. While it is quick, the switch stays as it stands.
        next = new TaskCompletionSource<IRoute>(TaskCreationOptions.RunContinuationsAsynchronously);
        holding = true;
        await page.EvaluateAsync("""
            () => {
                const bell = document.querySelector('#webPushToggle');
                const look = () => `${bell.dataset.state}|${bell.querySelector('i').className}|${bell.querySelectorAll('.lwc-wait-fill').length}`;
                window.testLooks = new Set([look()]);
                new MutationObserver(() => window.testLooks.add(look())).observe(bell, { attributes: true, childList: true, subtree: true });
                document.dispatchEvent(new Event('visibilitychange'));
            }
            """);
        var check = await next.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-busy", "true");
        await Assertions.Expect(bell).ToBeFocusedAsync();
        Assert.Equal([$"{state}|fas fa-bell|0"], await page.EvaluateAsync<string[]>("() => [...window.testLooks]"));
        Assert.Equal(restingColor, await bell.EvaluateAsync<string>(trackColor));

        if (optOut)
        {
            // Press the still-lit switch before the background check finishes.
            await Assertions.Expect(bell).ToBeEnabledAsync();
            await bell.PressAsync("Enter");
            Assert.Equal("off", await page.EvaluateAsync<string>("localStorage.lwcPush"));
            await Assertions.Expect(bell).ToHaveAttributeAsync("aria-pressed", "false");
            await check.ContinueAsync();
            await Assertions.Expect(bell).ToHaveAttributeAsync("data-state", "off");
            Assert.False(await page.EvaluateAsync<bool>("async () => (await LwcWebPush.state()).enabled"));
            Assert.True(await page.EvaluateAsync<bool>("window.testSubscription === null"));
            return;
        }

        // A check that runs long shows that it is working.
        await page.Clock.FastForwardAsync(400);
        await Assertions.Expect(bell).ToHaveAttributeAsync("data-state", "busy");
        await Assertions.Expect(bell.Locator(".fa-spinner.fa-spin")).ToBeVisibleAsync();
        await check.ContinueAsync();
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-busy", "false");
        await Assertions.Expect(bell).ToHaveAttributeAsync("data-state", state);
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-pressed", pressed);
        Assert.Equal(0, await bell.Locator(".lwc-wait-fill").CountAsync());
    }

    [Fact]
    public async Task Bell_EarlyPressIsNotMovedByTheDeferredOpeningScroll()
    {
        await using var app = await BrowserTestApp.StartAsync();
        app.ConfigureWebPush();
        await using var context = await Browser.NewContextAsync(new()
        {
            ViewportSize = new() { Width = 1280, Height = 720 },
            ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var subscription = JsonSerializer.Serialize(WebPushTests.Subscription(), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        await context.AddInitScriptAsync(
            """
            window.testSubscribeStarted = false;
            Object.defineProperty(Notification, 'permission', { get: () => 'granted' });
            Notification.requestPermission = async () => 'granted';
            const documentSubscription = {
                toJSON: () => (SUBSCRIPTION),
                unsubscribe: async () => true
            };
            PushManager.prototype.getSubscription = async () => null;
            PushManager.prototype.subscribe = async () => {
                window.testSubscribeStarted = true;
                return documentSubscription;
            };
            """.Replace("SUBSCRIPTION", subscription));
        var pendingFeed = new TaskCompletionSource<IRoute>(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/events", route => pendingFeed.TrySetResult(route));
        var page = await context.NewPageAsync();
        var clockTime = new DateTime(2026, 10, 19, 8, 0, 0, DateTimeKind.Utc);
        await page.Clock.InstallAsync(new() { Time = clockTime.ToString("O") });
        await page.Clock.PauseAtAsync(clockTime.AddMinutes(1));
        await page.GotoAsync(app.BaseAddress + "events", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var bell = page.Locator("#webPushToggle");
        await Assertions.Expect(bell).ToBeVisibleAsync();
        await page.EvaluateAsync("() => document.fonts.ready");
        var before = Assert.IsType<LocatorBoundingBoxResult>(await bell.BoundingBoxAsync());
        await page.Mouse.MoveAsync(before.X + before.Width / 2, before.Y + before.Height / 2);
        await page.Mouse.DownAsync();
        // The data can arrive during the press, but the feed waits for the click to render.
        var feed = await pendingFeed.Task.WaitAsync(TimeSpan.FromSeconds(15));
        await feed.FulfillAsync(new() { ContentType = "application/json", Body = "[]" });
        await page.EvaluateAsync("async () => { await Promise.all([window.getSharedEvents(), window.getSharedAthletes()]); }");
        await page.Clock.FastForwardAsync(600);
        var emptyRow = page.Locator(".events-empty-row");
        await Assertions.Expect(emptyRow).ToHaveCountAsync(0);
        var after = Assert.IsType<LocatorBoundingBoxResult>(await bell.BoundingBoxAsync());
        Assert.InRange(Math.Abs(before.X - after.X), 0, 0.5);
        Assert.InRange(Math.Abs(before.Y - after.Y), 0, 0.5);
        var response = await page.RunAndWaitForResponseAsync(async () =>
        {
            await page.Mouse.UpAsync();
            await page.Clock.ResumeAsync();
            await page.WaitForFunctionAsync("() => window.testSubscribeStarted");
        }, response => response.Request.Method == "POST"
            && response.Url.EndsWith("/api/web-push/subscribe", StringComparison.Ordinal));
        Assert.True(response.Ok);
        await response.FinishedAsync();
        await Assertions.Expect(emptyRow).ToBeVisibleAsync();
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-pressed", "true");
    }

    [Fact]
    public async Task Designer_OffersIndependentUncheckedPushDestinationWithNotificationPreview()
    {
        await using var context = await Browser.NewContextAsync(new() { ViewportSize = new() { Width = 360, Height = 850 } });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync(App.BaseAddress + "internal/custom-event-designer.html", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var checkbox = page.Locator("#sendWebPush");
        await Assertions.Expect(checkbox).Not.ToBeCheckedAsync();
        await page.Locator("#titleInput").FillAsync("[bold](A sport for time) 🏆");
        await page.Locator("#contentInput").FillAsync("[strong](The next round) is here.");
        await checkbox.CheckAsync();
        await Assertions.Expect(page.Locator("#webPushPreview .push-preview-title")).ToHaveTextAsync("A sport for time 🏆");
        await Assertions.Expect(page.Locator("#webPushPreview .push-preview-body")).ToHaveTextAsync("The next round is here.");
        Assert.True(await page.EvaluateAsync<bool>("buildEventPayload().sendToWebPush"));
        Assert.False(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth > window.innerWidth"));
        await page.ReloadAsync();
        await Assertions.Expect(checkbox).ToBeCheckedAsync();
    }

    [Fact]
    public async Task Worker_ClickRechecksStoredLinksAndFocusesTheReplacementHighlightsTab()
    {
        await using var context = await Browser.NewContextAsync(new() { BypassCSP = true });
        var page = await context.NewPageAsync();
        using var client = App.CreateClient();
        var source = await client.GetStringAsync("/js/web-push-worker.js");
        var result = await page.EvaluateAsync<JsonElement>("""
            async source => {
                const handlers = {}, opened = [], reused = [], focused = [];
                const origin = 'https://longevityworldcup.com';
                let windows = [], shown;
                const scope = {
                    location: { origin },
                    addEventListener: (type, callback) => { handlers[type] = callback; },
                    registration: { showNotification: async (_, options) => { shown = options; } },
                    clients: { matchAll: async () => windows, openWindow: async url => opened.push(url) }
                };
                new Function('self', 'importScripts', 'LwcWebPush', source)(scope, () => {}, { state: async () => ({ enabled: true }) });
                const fire = async (type, fields) => {
                    let work;
                    handlers[type]({ ...fields, waitUntil: promise => { work = promise; } });
                    await work;
                };
                const click = url => fire('notificationclick', { notification: { close() {}, data: { url } } });
                await fire('push', { data: { json: () => ({ id: 'late', title: 'Joined', url: '/events?event=late',
                    icon: 'https://other.example/icon', image: 'https://other.example/assets/social/test.png' }) } });
                await click(shown.data.url);
                await click('/events?badges=first');
                await click('/contribute');
                for (const url of ['/%69nternal/tool', '/unsubscribe?token=example', 'blob:' + origin + '/file',
                    'https://name@longevityworldcup.com/events?event=late', '/events?event=x&event=y', '/events?event=', '/events?badges=x&event=y'])
                    await click(url);
                const tab = (path, frameType, label) => ({
                    url: origin + path, frameType, focus: async () => focused.push('stale'),
                    navigate: async url => { reused.push([label, url]); return { focus: async () => focused.push(label) }; }
                });
                windows = [tab('/play', 'top-level', 'draft'), tab('/events', 'nested', 'embed'),
                    tab('/events?event=older', 'top-level', 'board')];
                await click('/events?event=late');
                windows = [{ ...windows[2], navigate: async () => { throw new Error('closed'); } }];
                await click('/events?event=another');
                return { opened, reused, focused, externalArt: !!(shown.icon || shown.image) };
            }
            """, source);
        const string origin = "https://longevityworldcup.com";
        Assert.False(result.GetProperty("externalArt").GetBoolean());
        var opened = result.GetProperty("opened").EnumerateArray().Select(item => item.GetString()!).ToArray();
        Assert.Equal([origin + "/events?event=late", origin + "/events?badges=first", origin + "/contribute",
            .. Enumerable.Repeat(origin + "/events", 7), origin + "/events?event=another"], opened);
        var reused = Assert.Single(result.GetProperty("reused").EnumerateArray());
        Assert.Equal("board", reused[0].GetString());
        Assert.Equal(origin + "/events?event=late", reused[1].GetString());
        Assert.Equal("board", Assert.Single(result.GetProperty("focused").EnumerateArray()).GetString());
    }

    [Fact]
    public async Task Worker_ShowsStableTaggedNotificationAndProtectsClickDestination()
    {
        await using var context = await Browser.NewContextAsync(new() { BypassCSP = true });
        var page = await context.NewPageAsync();
        await page.GotoAsync(App.BaseAddress + "events", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        using var client = App.CreateClient();
        var source = await client.GetStringAsync("/js/web-push-worker.js");
        var result = await page.EvaluateAsync<JsonElement>("""
            async source => {
                const handlers = {}, shown = [], opened = [], waits = [];
                let draftNavigated = false;
                const scope = {
                    location: { origin: location.origin },
                    addEventListener: (type, callback) => { handlers[type] = callback; },
                    registration: { showNotification: async (title, options) => shown.push({ title, ...options }) },
                    clients: {
                        matchAll: async () => [{ url: location.origin + '/internal/custom-event-designer.html', navigate: async () => { draftNavigated = true; }, focus: async () => {} }],
                        openWindow: async url => opened.push(url)
                    }
                };
                new Function('self', 'importScripts', 'LwcWebPush', source)(scope, () => {}, { state: async () => ({ enabled: true }) });
                const push = () => handlers.push({ data: { json: () => ({ id: 'same-event', title: 'A sport for time', body: 'Hello', url: 'https://unrelated.example/' }) }, waitUntil: p => waits.push(p) });
                push(); push(); await Promise.all(waits);
                handlers.notificationclick({ notification: { close() {}, data: { url: 'https://unrelated.example/' } }, waitUntil: p => waits.push(p) });
                await Promise.all(waits);
                const result = { shown: [...shown], opened: [...opened], draftNavigated };
                handlers.push({ data: { json: () => ({ id: 'campaign', title: 'Coming from the Rejuvenation Olympics?', url: '/rejuvenation-olympics', image: '/assets/social/rejuvenation-olympics.png' }) }, waitUntil: p => waits.push(p) });
                await Promise.all(waits);
                handlers.notificationclick({ notification: { close() {}, data: shown.at(-1).data }, waitUntil: p => waits.push(p) });
                await Promise.all(waits);
                // A page of this site that an announcement links to opens as itself; internal tools never do.
                const destinations = [];
                for (const url of ['/leaderboard?group=flags', '/athlete/benjamin-garden', '/internal/custom-event-designer.html', '/api/data/athletes']) {
                    handlers.push({ data: { json: () => ({ id: url, title: 'A sport for time', url }) }, waitUntil: p => waits.push(p) });
                    await Promise.all(waits);
                    destinations.push(new URL(shown.at(-1).data.url).pathname + new URL(shown.at(-1).data.url).search);
                }
                return { ...result, campaign: shown.at(-1 - destinations.length), campaignOpened: opened.at(-1), destinations };
            }
            """, source);
        Assert.Equal(2, result.GetProperty("shown").GetArrayLength());
        Assert.All(result.GetProperty("shown").EnumerateArray(), item =>
        {
            Assert.Equal("lwc-same-event", item.GetProperty("tag").GetString());
            Assert.False(item.GetProperty("renotify").GetBoolean());
            Assert.Equal(new Uri(App.BaseAddress, "events").ToString(), item.GetProperty("data").GetProperty("url").GetString());
        });
        Assert.Equal(new Uri(App.BaseAddress, "events").ToString(), result.GetProperty("opened")[0].GetString());
        Assert.False(result.GetProperty("draftNavigated").GetBoolean());
        Assert.Equal(new Uri(App.BaseAddress, "rejuvenation-olympics").ToString(), result.GetProperty("campaignOpened").GetString());
        Assert.Equal(new Uri(App.BaseAddress, "assets/social/rejuvenation-olympics.png").ToString(), result.GetProperty("campaign").GetProperty("image").GetString());
        Assert.Equal(["/leaderboard?group=flags", "/athlete/benjamin-garden", "/events", "/events"],
            result.GetProperty("destinations").EnumerateArray().Select(item => item.GetString()!).ToArray());
    }
}
