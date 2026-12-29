using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.HomepageChromeRegressionBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed class HomepagePrizePoolBrowserTests(
    PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData(320, false)]
    [InlineData(390, true)]
    [InlineData(640, false)]
    [InlineData(1440, true)]
    public async Task EnlargedCopyConfirmation_KeepsTheFocusedControlInsideTheTicket(int width, bool dark)
    {
        await using var context = await NewContextAsync(Browser, App, ReducedMotion.Reduce);
        await context.AddInitScriptAsync("Object.defineProperty(navigator, 'clipboard', { configurable: true, value: { writeText: async () => {} } });");
        var page = await context.NewPageAsync();
        await page.Clock.InstallAsync();
        await page.SetViewportSizeAsync(width, 844);
        await page.EmulateMediaAsync(new() { ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light });
        await page.GotoAsync("/contribute", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.EvaluateAsync("() => document.documentElement.style.fontSize = '32px'");
        await SettleLayoutAsync(page);
        var button = page.Locator("#bitcoinCopyButton");
        await Assertions.Expect(button).ToBeEnabledAsync();
        await GuessMyAgeBrowserTests.PauseClockAsync(page);
        await button.FocusAsync();
        await button.PressAsync("Enter");
        await Assertions.Expect(page.Locator("#copiedText")).ToHaveTextAsync("Copied");
        Assert.True(await page.Locator(".btc-address").EvaluateAsync<bool>("""
            e => {
                const box = e.getBoundingClientRect(), button = e.querySelector('button');
                const b = button.getBoundingClientRect();
                const range = document.createRange(); range.selectNodeContents(e.querySelector('#copiedText'));
                return e.scrollWidth <= e.clientWidth + 1 && e.scrollHeight <= e.clientHeight + 1
                    && document.activeElement === button && b.left >= box.left - 1 && b.right <= box.right + 1
                    && b.top >= box.top - 1 && b.bottom <= box.bottom + 1
                    && [...range.getClientRects()].every(r => r.left >= box.left && r.right <= box.right);
            }
            """), $"The confirmation and focused copy button must fit at {width}px with enlarged text.");
    }

    [Theory]
    [InlineData(305, 831766, "0.0075")]
    [InlineData(320, 831766, "0.0075")]
    [InlineData(390, 831766, "0.0075")]
    [InlineData(640, 831766, "0.0075")]
    [InlineData(768, 831766, "0.0075")]
    [InlineData(1440, 831766, "0.0075")]
    [InlineData(320, 0, "0.000000")]
    [InlineData(390, 0, "0.000000")]
    public async Task EnlargedPrizeAmountAndUnit_KeepTheirCharactersTogether(int width, long satoshis, string amount)
    {
        await using var context = await NewContextAsync(Browser, App, ReducedMotion.Reduce);
        await context.RouteAsync("**/api/bitcoin/total-received", route => route.FulfillAsync(new()
        {
            ContentType = "application/json", Body = $"{{\"totalReceivedSatoshis\":{satoshis}}}"
        }));
        var page = await context.NewPageAsync();
        await page.SetViewportSizeAsync(width, 844);
        await page.GotoAsync("/contribute", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.Locator("#current-btc")).ToHaveTextAsync(amount);
        await page.EvaluateAsync("() => document.documentElement.style.fontSize = '32px'");
        await SettleLayoutAsync(page);
        foreach (var selector in new[] { "#current-btc", ".btc-status-unit" })
        {
            Assert.True(await page.Locator(selector).EvaluateAsync<bool>("""
                e => {
                    const range = document.createRange(); range.selectNodeContents(e);
                    const rects = [...range.getClientRects()];
                    const panel = e.closest('.btc-status').getBoundingClientRect();
                    return rects.length === 1 && rects[0].left >= panel.left
                        && rects[0].right <= panel.right;
                }
                """), $"{selector} must remain a readable whole at {width}px with enlarged text.");
        }
    }

    [Theory]
    [InlineData(831766, "0.0075", "0.0100")]
    [InlineData(0, "0.000000", "0.010000")]
    [InlineData(100000000, "0.90", "1.00")]
    [InlineData(200000000, "1.8", "10.0")]
    [InlineData(10000000000, "90", "100")]
    public async Task LoadedTotal_RemainsAvailableBeforeTheMeterIsViewed(long satoshis, string amount, string goal)
    {
        await using var context = await NewContextAsync(Browser, App, ReducedMotion.NoPreference);
        await context.RouteAsync("**/api/bitcoin/total-received", route => route.FulfillAsync(new()
        {
            ContentType = "application/json", Body = $"{{\"totalReceivedSatoshis\":{satoshis}}}"
        }));
        var page = await context.NewPageAsync();
        await page.GotoAsync("/", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.Locator(".btc-status-track")).ToHaveAttributeAsync("aria-valuetext", $"{amount} of {goal} BTC");
        await Assertions.Expect(page.Locator("#current-btc")).ToHaveTextAsync(amount);
        await Assertions.Expect(page.Locator("#goal-btc")).ToHaveTextAsync(goal);
        Assert.True(await page.Locator(".btc-status").EvaluateAsync<bool>("e => e.getBoundingClientRect().top > innerHeight"));
        Assert.True(await page.Locator("#current-btc").EvaluateAsync<bool>("""
            value => getComputedStyle(value).color !== 'rgba(0, 0, 0, 0)' && getComputedStyle(value, '::after').content === 'none'
            """));
        var percentage = await page.Locator(".btc-status-fill").EvaluateAsync<double>(
            "fill => 100 * fill.getBoundingClientRect().width / fill.parentElement.getBoundingClientRect().width");
        var expected = satoshis * 0.9 / 1e8 / double.Parse(goal, System.Globalization.CultureInfo.InvariantCulture) * 100;
        Assert.InRange(Math.Abs(percentage - expected), 0, .02);
    }

    [Theory]
    [InlineData(503, "unavailable")]
    [InlineData(200, "{\"totalReceivedSatoshis\":null}")]
    [InlineData(200, "{\"totalReceivedSatoshis\":-1}")]
    public async Task UnavailableFund_NeverInventsAnAmountOrProgress(int status, string body)
    {
        await using var context = await NewContextAsync(Browser, App, ReducedMotion.Reduce);
        var release = new TaskCompletionSource();
        await context.RouteAsync("**/api/bitcoin/total-received", async route =>
        {
            await release.Task;
            await route.FulfillAsync(new() { Status = status, ContentType = "application/json", Body = body });
        });
        var page = await context.NewPageAsync();
        try
        {
            await page.GotoAsync("/contribute", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.Locator("#current-btc")).ToHaveTextAsync("—");
            Assert.Null(await page.Locator(".btc-status-track").GetAttributeAsync("aria-valuenow"));
        }
        finally { release.TrySetResult(); }
        await Assertions.Expect(page.Locator(".btc-status-track")).ToHaveAttributeAsync("aria-valuetext", "Prize pool unavailable");
        await Assertions.Expect(page.Locator("#current-btc")).ToHaveTextAsync("—");
        Assert.Equal(0, await page.Locator(".btc-status-fill").EvaluateAsync<double>("e => e.getBoundingClientRect().width"));
    }

    [Fact]
    public async Task PodiumDonationLink_ShowsTheSettledBalanceOnArrival()
    {
        await using var context = await NewContextAsync(Browser, App);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        await Assertions.Expect(page.Locator(".btc-status-track")).ToHaveAttributeAsync("aria-busy", "false");
        var confirmed = await page.Locator("#current-btc").InnerTextAsync();
        Assert.NotEqual("—", confirmed);
        await page.Locator(".podium-item-lower[href='#contribute']").First.ClickAsync();
        await page.WaitForURLAsync("**/#contribute");
        await Assertions.Expect(page.Locator("#current-btc")).ToBeInViewportAsync();
        await Assertions.Expect(page.Locator("#current-btc")).ToHaveTextAsync(confirmed);
    }

    [Fact]
    public async Task ContributeQr_CloseKeepsKeyboardFocusAfterFragmentRestoration()
    {
        await using var context = await NewContextAsync(Browser, App, ReducedMotion.Reduce);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/contribute");
        var qr = page.Locator("img.qr-code-img[data-lwc-viewable]");
        await qr.PressAsync("Enter");
        var viewer = page.Locator("dialog.lwc-viewer");
        await Assertions.Expect(viewer).ToHaveAttributeAsync("data-state", "open");
        await viewer.GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true }).PressAsync("Enter");
        await Assertions.Expect(viewer).ToBeHiddenAsync();
        await SettleLayoutAsync(page);
        await Assertions.Expect(qr).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.Locator("#btcAddressLink")).ToBeFocusedAsync();
    }

    [Theory]
    [InlineData(390, 32)]
    [InlineData(195, 16)]
    public async Task NarrowTicket_KeepsBothEndsOfTheDonationAddressReadable(int width, int fontSize)
    {
        await using var context = await NewContextAsync(Browser, App, ReducedMotion.Reduce);
        var page = await context.NewPageAsync();
        await page.SetViewportSizeAsync(width, 844);
        await page.GotoAsync("/contribute");
        await page.EvaluateAsync("size => document.documentElement.style.fontSize = size + 'px'", fontSize);
        var link = page.Locator("#btcAddressLink");
        await Assertions.Expect(link).ToHaveTextAsync("bc1qph...w7hxz7");
        await SettleLayoutAsync(page);
        Assert.True(await link.EvaluateAsync<bool>("""
            link => {
                const range = document.createRange();
                range.selectNodeContents(link);
                const box = link.getBoundingClientRect();
                return link.scrollWidth <= link.clientWidth + 1
                    && [...range.getClientRects()].every(r => r.left >= box.left - 1 && r.right <= box.right + 1);
            }
            """), $"The address suffix must remain visible in a {width}px viewport with a {fontSize}px font.");
    }

    [Theory]
    [InlineData(390)]
    [InlineData(1440)]
    public async Task DonationAddress_KeepsTheSelectionWhenTheTicketStylesheetArrivesLate(int width)
    {
        await using var context = await NewContextAsync(Browser, App, ReducedMotion.Reduce);
        // The ticket's stylesheet is deferred. Drop the page's own request so the address is
        // fitted in the base layout, then add the stylesheet once the address is shown.
        var stylesheetRequests = 0;
        await context.RouteAsync("**/css/prize-pool.css*", async route =>
        {
            if (Interlocked.Increment(ref stylesheetRequests) == 1) await route.AbortAsync();
            else await route.ContinueAsync();
        });
        var page = await context.NewPageAsync();
        await page.SetViewportSizeAsync(width, 844);
        await page.GotoAsync("/contribute", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync("() => document.getElementById('btcAddressLink').href.includes('bc1q')");
        var link = page.Locator("#btcAddressLink");
        await Assertions.Expect(link).ToHaveTextAsync("bc1qph...w7hxz7");
        await link.SelectTextAsync();
        await page.AddStyleTagAsync(new() { Url = "/css/prize-pool.css?late" });
        await page.WaitForFunctionAsync("() => getComputedStyle(document.querySelector('.contribute-panel')).paddingTop === '0px'");
        Assert.Equal("bc1qph...w7hxz7", await page.EvaluateAsync<string>("() => getSelection().toString()"));
        Assert.True(await link.EvaluateAsync<bool>("e => e.scrollWidth <= e.clientWidth + 1"),
            $"The donation address must fit its stub without clipping at {width}px.");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RepeatedCopy_OnlyTheLatestAttemptCanConfirmOrSelectTheAddress(bool latestSucceeds)
    {
        await using var context = await NewContextAsync(Browser, App, ReducedMotion.Reduce);
        await context.AddInitScriptAsync("""
            window.copies = [];
            Object.defineProperty(navigator, 'clipboard', { configurable: true, value: {
                writeText: () => new Promise((resolve, reject) => copies.push({ resolve, reject }))
            }});
            window.selectionCopies = 0;
            document.execCommand = () => { selectionCopies++; return false; };
            """);
        var page = await context.NewPageAsync();
        await page.Clock.InstallAsync();
        await page.GotoAsync("/contribute", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var button = page.Locator("#bitcoinCopyButton");
        await Assertions.Expect(button).ToBeEnabledAsync();
        await GuessMyAgeBrowserTests.PauseClockAsync(page);
        await button.ClickAsync();
        await button.ClickAsync();
        await page.EvaluateAsync("ok => ok ? copies[1].resolve() : copies[1].reject()", latestSucceeds);
        await page.EvaluateAsync("ok => ok ? copies[0].reject() : copies[0].resolve()", latestSucceeds);

        var fallback = page.Locator("#bitcoinAddressFallback");
        Assert.Equal(latestSucceeds ? 0 : 1, await page.EvaluateAsync<int>("selectionCopies"));
        Assert.Equal(latestSucceeds, await page.Locator("#copiedText").IsVisibleAsync());
        Assert.Equal(!latestSucceeds, await page.Locator("#bitcoinCopyHelp").IsVisibleAsync());
        Assert.Equal(!latestSucceeds, await fallback.IsVisibleAsync());
        if (!latestSucceeds) await Assertions.Expect(fallback).ToBeFocusedAsync();
    }

    [Fact]
    public async Task FailedCopyAfterSuccess_ClearsTheSuccessStampAndPreservesManualCopy()
    {
        await using var context = await NewContextAsync(Browser, App, ReducedMotion.Reduce);
        await context.AddInitScriptAsync("""
            Object.defineProperty(navigator, 'clipboard', { configurable: true, value: {
                writeText: async () => { if (window.failCopy) throw new Error('denied'); }
            }});
            document.execCommand = () => false;
            """);
        var page = await context.NewPageAsync();
        await page.Clock.InstallAsync();
        await page.GotoAsync("/contribute", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var button = page.Locator("#bitcoinCopyButton");
        await Assertions.Expect(button).ToBeEnabledAsync();
        await GuessMyAgeBrowserTests.PauseClockAsync(page);
        await button.ClickAsync();
        await Assertions.Expect(page.Locator("#copiedText")).ToHaveTextAsync("Copied");
        Assert.True(await page.Locator(".btc-address").EvaluateAsync<bool>("e => e.classList.contains('is-copied')"));
        await page.EvaluateAsync("() => window.failCopy = true");
        await button.ClickAsync();
        await Assertions.Expect(page.Locator("#bitcoinAddressFallback")).ToBeFocusedAsync();
        Assert.False(await page.Locator(".btc-address").EvaluateAsync<bool>("e => e.classList.contains('is-copied')"));
        await Assertions.Expect(button.Locator("i")).ToHaveClassAsync("fas fa-copy");
        await Assertions.Expect(page.Locator("#bitcoinCopyHelp")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task ReducedMotionSubscription_DoesNotLeaveAPendingPlaneAnimation()
    {
        await using var context = await NewContextAsync(Browser, App, ReducedMotion.Reduce);
        await context.RouteAsync("**/api/home/subscribe", route => route.FulfillAsync(new()
        {
            Status = 200, ContentType = "text/plain", Body = "Subscription successful."
        }));
        var page = await context.NewPageAsync();
        await page.GotoAsync("/", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.Locator("#emailInput").FillAsync("test@example.test");
        await page.Locator("#newsletter-form button").ClickAsync();
        await Assertions.Expect(page.Locator("#newsletterStatus")).ToHaveTextAsync("Subscribed with test@example.test.");
        Assert.False(await page.Locator("#newsletter-form").EvaluateAsync<bool>("e => e.classList.contains('is-sent')"));
    }
}
