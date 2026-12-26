using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadD)]
public sealed class WebPushShortcutBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Fact]
    public async Task WithoutServerKey_FooterOmitsShortcutAndKeepsRss()
    {
        await using var app = await BrowserTestApp.StartAsync();
        using var client = app.CreateClient();
        var html = await client.GetStringAsync("/about");
        Assert.DoesNotContain("/events#webPushToggle", html);
        Assert.Contains("/feeds/events.rss", html);
    }

    [Fact]
    public async Task WithoutBrowserSupport_FooterAndMenuOfferOnlyRss()
    {
        await using var context = await Browser.NewContextAsync();
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.AddInitScriptAsync("delete window.PushManager; delete window.Notification;");
        var page = await context.NewPageAsync();
        await page.GotoAsync(App.BaseAddress + "events");
        await Assertions.Expect(page.Locator("#webPushToggle")).ToBeHiddenAsync();
        await page.Locator("header .site-menu-toggle").ClickAsync();
        foreach (var scope in new[] { ".footer", "#site-menu" })
        {
            await Assertions.Expect(page.Locator(scope + " .footer-push-link")).ToBeHiddenAsync();
            await Assertions.Expect(page.Locator(scope + " .footer-subscriptions a[href='/feeds/events.rss']")).ToBeVisibleAsync();
        }
    }

    [Theory]
    [InlineData(390, 844, 100)]
    [InlineData(640, 320, 100)]
    [InlineData(320, 640, 200)]
    public async Task BlockedShortcut_LandsClearOfHeaderAndExplainsRefusal(int width, int height, int textPercent)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            ViewportSize = new() { Width = width, Height = height }, ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.AddInitScriptAsync($$"""
            document.addEventListener('readystatechange', () => document.documentElement.style.fontSize = '{{textPercent}}%', { once: true });
            """);
        await context.AddInitScriptAsync("""
            Object.defineProperty(Notification, 'permission', { get: () => 'denied' });
            window.prompts = 0;
            Notification.requestPermission = () => { prompts++; return Promise.resolve('denied'); };
            """);
        var page = await context.NewPageAsync();
        await page.GotoAsync(App.BaseAddress + "about");
        await page.Locator("header .site-menu-toggle").ClickAsync();
        await page.Locator("#site-menu .footer-push-link").PressAsync("Enter");
        var bell = page.Locator("#webPushToggle");
        await Assertions.Expect(bell).ToBeFocusedAsync();
        await Assertions.Expect(bell).ToHaveAttributeAsync("data-state", "blocked");
        await Assertions.Expect(page.Locator(".footer-push-link .fa-bell-slash")).ToBeVisibleAsync();
        Assert.True(await bell.EvaluateAsync<bool>("""
            b => {
                const r = b.getBoundingClientRect();
                return r.top >= window.lwcPageHeaderInset(b) + 4 && r.bottom <= innerHeight - 4 &&
                    r.left >= 0 && r.right <= innerWidth && !b.classList.contains('is-calling');
            }
            """));
        await page.Keyboard.PressAsync("Enter");
        var status = page.Locator("#webPushStatus");
        await Assertions.Expect(status).ToHaveAttributeAsync("data-shown", "");
        await Assertions.Expect(status).ToHaveTextAsync("Announcement notifications were not enabled.");
        Assert.True(await status.EvaluateAsync<bool>("""
            s => {
                const box = s.getBoundingClientRect();
                return box.bottom <= innerHeight && box.left >= 0 && box.right <= innerWidth &&
                    s.scrollWidth <= s.clientWidth && s.scrollHeight <= s.clientHeight;
            }
            """), "The entire explanation should fit below the switch.");
        await Assertions.Expect(bell).ToBeFocusedAsync();
        Assert.Equal(0, await page.EvaluateAsync<int>("window.prompts"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CachedOn_EarlyOptOutNeverEnablesAfterDelayedCheck(bool stillEnabled)
    {
        await using var context = await Browser.NewContextAsync();
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.AddInitScriptAsync("""
            localStorage.lwcPush = 'on';
            Object.defineProperty(Notification, 'permission', { get: () => 'granted' });
            window.subscribes = 0;
            navigator.serviceWorker.getRegistration = () => new Promise(resolve => window.release = resolve);
            navigator.serviceWorker.register = async () => ({active: true, pushManager: {
                getSubscription: async () => null,
                subscribe: () => { subscribes++; throw new Error('Unexpected opt-in'); }
            }});
            """);
        var page = await context.NewPageAsync();
        // Keep the cached switch actionable. After the initial grace period the slow
        // check intentionally replaces it with a disabled spinner.
        await page.Clock.InstallAsync();
        await PauseBrowserClockAsync(page);
        await page.GotoAsync(App.BaseAddress + "events#webPushToggle");
        await page.WaitForFunctionAsync("() => !!window.release");
        var bell = page.Locator("#webPushToggle");
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-pressed", "true");
        await Assertions.Expect(bell).ToBeEnabledAsync();
        await page.EvaluateAsync("""
            enabled => LwcWebPush.state(value => { value.enabled = enabled; value.revision++; })
            """, stillEnabled);
        await bell.PressAsync("Enter");
        // Navigating away can abandon the initial read. The opt-out must already
        // be durable before the check returns, including when another tab opted out.
        await page.WaitForFunctionAsync("async () => (await LwcWebPush.state()).enabled === false",
            null, new() { Timeout = 5000 });
        Assert.Equal("off", await page.EvaluateAsync<string>("localStorage.lwcPush"));
        await page.Clock.ResumeAsync();
        await page.EvaluateAsync("window.release()");
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-busy", "false");
        Assert.Equal(0, await page.EvaluateAsync<int>("window.subscribes"));
        Assert.False(await page.EvaluateAsync<bool>("async () => (await LwcWebPush.state()).enabled"));
        await Assertions.Expect(bell).ToHaveAttributeAsync("data-state", "off");
    }

    [Fact]
    public async Task InitialCheck_IgnoresStalePermissionAndDoesNotStealFocusAfterNavigation()
    {
        await using var context = await Browser.NewContextAsync();
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.AddInitScriptAsync("""
            localStorage.lwcPush = 'on';
            Object.defineProperty(Notification, 'permission', { get: () => 'default' });
            navigator.serviceWorker.getRegistration = () => new Promise(resolve => window.release = resolve);
            """);
        var page = await context.NewPageAsync();
        await page.GotoAsync(App.BaseAddress + "events#webPushToggle");
        await page.WaitForFunctionAsync("() => !!window.release");
        var bell = page.Locator("#webPushToggle");
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-pressed", "false");
        await page.EvaluateAsync("location.hash = 'eventBoardTitle'; window.release()");
        await Assertions.Expect(bell).ToHaveAttributeAsync("aria-busy", "false");
        await Assertions.Expect(bell).Not.ToBeFocusedAsync();
    }
}
