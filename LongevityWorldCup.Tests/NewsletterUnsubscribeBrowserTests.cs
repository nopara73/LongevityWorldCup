using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadC)]
public sealed class NewsletterUnsubscribeBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData("", "Enter your email address.")]
    [InlineData("not-an-email", "Enter a valid email address.")]
    [InlineData("reader@", "Enter a valid email address.")]
    public async Task InvalidEmail_IsExplainedBesideTheFieldWithoutARequest(string email, string explanation)
    {
        await using var context = await UnsubscribeContextAsync();
        var requests = 0;
        await context.RouteAsync("**/api/home/unsubscribe", route => { requests++; return route.AbortAsync(); });
        var page = await OpenAsync(context);
        var input = page.Locator("#email");
        await input.FillAsync(email);
        await page.Locator("#unsubscribe-button").ClickAsync();
        await Assertions.Expect(input).ToBeFocusedAsync();
        await Assertions.Expect(input).ToHaveAttributeAsync("aria-invalid", "true");
        await Assertions.Expect(page.Locator("#message")).ToHaveTextAsync(explanation);
        await Assertions.Expect(input).ToHaveCSSAsync("border-top-color", await page.Locator("#message").EvaluateAsync<string>("el => getComputedStyle(el).borderLeftColor"));
        Assert.Equal(0, requests);
        await input.FillAsync("reader@example.test");
        await Assertions.Expect(input).Not.ToHaveAttributeAsync("aria-invalid", "true");
        await Assertions.Expect(page.Locator("#message")).ToBeEmptyAsync();
    }

    [Theory]
    [InlineData(200)]
    [InlineData(503)]
    [InlineData(400)]
    public async Task LateResponse_ConfirmsOnlyItsAddressAndPreservesTheNextEdit(int status)
    {
        await using var context = await UnsubscribeContextAsync();
        var requests = new ConcurrentQueue<RemovalRequest>();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/home/unsubscribe", async route =>
        {
            requests.Enqueue(ReadRequest(route));
            if (requests.Count == 1)
            {
                started.TrySetResult();
                await release.Task;
                await route.FulfillAsync(new()
                {
                    Status = status,
                    ContentType = "text/plain",
                    Body = status switch
                    {
                        200 => "Unsubscription successful.",
                        400 => "Too many newsletter attempts. Please try again later.",
                        _ => "Unavailable"
                    }
                });
            }
            else await route.FulfillAsync(new() { Status = 200, Body = "Unsubscription successful." });
        });
        try
        {
            var page = await OpenAsync(context);
            var input = page.Locator("#email");
            var button = page.Locator("#unsubscribe-button");
            var actionInk = await button.EvaluateAsync<string>("el => getComputedStyle(el).color");
            await input.FillAsync("first@example.test");
            await button.ClickAsync();
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Assertions.Expect(button).ToBeFocusedAsync();
            await Assertions.Expect(button).ToHaveCSSAsync("color", actionInk);
            await input.FillAsync("second@example.test");
            await input.PressAsync("Enter");
            await Assertions.Expect(button).ToHaveAttributeAsync("aria-busy", "true");
            release.TrySetResult();
            await Assertions.Expect(button).ToHaveAttributeAsync("aria-busy", "false");
            await Assertions.Expect(input).ToHaveValueAsync("second@example.test");
            await Assertions.Expect(input).ToBeFocusedAsync();
            await Assertions.Expect(page.Locator("#message")).ToContainTextAsync("first@example.test");
            if (status == 200)
                await Assertions.Expect(page.Locator("#message")).ToHaveTextAsync("Removed first@example.test from the yearly newsletter.");
            await Assertions.Expect(button).ToHaveTextAsync("Unsubscribe");
            Assert.Single(requests);

            await input.PressAsync("Enter");
            await Assertions.Expect(page.Locator("#message")).ToHaveTextAsync("Removed second@example.test from the yearly newsletter.");
            await Assertions.Expect(input).ToHaveValueAsync("");
            await Assertions.Expect(input).ToBeFocusedAsync();
            Assert.Equal(["first@example.test", "second@example.test"], requests.Select(request => request.Email));
            Assert.All(requests, request =>
            {
                Assert.Equal("POST", request.Method);
                Assert.Equal("application/json", request.ContentType);
            });
        }
        finally { release.TrySetResult(); }
    }

    [Theory]
    [InlineData("network")]
    [InlineData("gateway")]
    [InlineData("html-success")]
    [InlineData("unconfirmed")]
    [InlineData("validation-json")]
    [InlineData("limit")]
    public async Task Failure_KeepsTheAddressAndFocusForKeyboardRetry(string failure)
    {
        await using var context = await UnsubscribeContextAsync();
        var requests = new ConcurrentQueue<RemovalRequest>();
        const string limitMessage = "Too many newsletter attempts. Please try again later.";
        await context.RouteAsync("**/api/home/unsubscribe", async route =>
        {
            requests.Enqueue(ReadRequest(route));
            if (requests.Count > 1) await route.FulfillAsync(new() { Status = 200, Body = "Unsubscription successful." });
            else if (failure == "network") await route.AbortAsync();
            else if (failure == "html-success") await route.FulfillAsync(new() { Status = 200, ContentType = "text/html", Body = "<h1>Unavailable</h1>" });
            else if (failure == "unconfirmed") await route.FulfillAsync(new() { Status = 200, ContentType = "text/plain", Body = "Subscription successful." });
            else await route.FulfillAsync(new()
            {
                Status = failure == "gateway" ? 503 : 400,
                ContentType = failure == "gateway" ? "text/html" : failure == "limit" ? "text/plain" : "application/problem+json",
                Body = failure == "gateway" ? "<h1>Unavailable</h1>" : failure == "limit" ? limitMessage : "{\"errors\":{\"Email\":[\"Invalid email\"]}}"
            });
        });
        var page = await OpenAsync(context);
        var input = page.Locator("#email");
        var button = page.Locator("#unsubscribe-button");
        await input.FillAsync("reader@example.test");
        await button.ClickAsync();
        await Assertions.Expect(button).ToHaveTextAsync("Retry");
        await Assertions.Expect(button).ToBeFocusedAsync();
        await Assertions.Expect(input).ToHaveValueAsync("reader@example.test");
        await Assertions.Expect(page.Locator("#message")).ToHaveTextAsync(failure == "limit" ? limitMessage : "Couldn’t confirm the removal. Try again.");
        await button.PressAsync("Enter");
        await Assertions.Expect(page.Locator("#message")).ToHaveTextAsync("Removed reader@example.test from the yearly newsletter.");
        await Assertions.Expect(button).ToBeFocusedAsync();
        await Assertions.Expect(input).ToHaveValueAsync("");
        Assert.Equal(["reader@example.test", "reader@example.test"], requests.Select(request => request.Email));
    }

    [Fact]
    public async Task Timeout_RecoversAndALateResponseCannotOverwriteTheNextRemoval()
    {
        await using var context = await UnsubscribeContextAsync();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = new ConcurrentQueue<RemovalRequest>();
        await context.RouteAsync("**/api/home/unsubscribe", async route =>
        {
            requests.Enqueue(ReadRequest(route));
            if (requests.Count == 1)
            {
                started.TrySetResult();
                await release.Task;
                try { await route.FulfillAsync(new() { Status = 200, Body = "Unsubscription successful." }); }
                finally { finished.TrySetResult(); }
            }
            else await route.FulfillAsync(new() { Status = 200, Body = "Unsubscription successful." });
        });
        try
        {
            var page = await context.NewPageAsync();
            await page.Clock.InstallAsync();
            await page.GotoAsync("/unsubscribe", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var input = page.Locator("#email");
            var button = page.Locator("#unsubscribe-button");
            await input.FillAsync("first@example.test");
            await button.ClickAsync();
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await page.Clock.FastForwardAsync(10001);
            await Assertions.Expect(button).ToHaveTextAsync("Retry");
            await Assertions.Expect(button).ToBeFocusedAsync();
            Assert.Single(requests);
            await input.FillAsync("second@example.test");
            await input.PressAsync("Enter");
            await Assertions.Expect(page.Locator("#message")).ToHaveTextAsync("Removed second@example.test from the yearly newsletter.");
            release.TrySetResult();
            await finished.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Assertions.Expect(page.Locator("#message")).ToHaveTextAsync("Removed second@example.test from the yearly newsletter.");
            await Assertions.Expect(input).ToHaveValueAsync("");
            Assert.Equal(["first@example.test", "second@example.test"], requests.Select(request => request.Email));
        }
        finally { release.TrySetResult(); await finished.Task.WaitAsync(TimeSpan.FromSeconds(10)); }
    }

    [Theory]
    [InlineData(320, 844, false, "/unsubscribe.html")]
    [InlineData(1280, 844, true, "/unsubscribe")]
    [InlineData(844, 390, false, "/unsubscribe")]
    public async Task Confirmation_ContainsLongAddressesAndClearsWhenEditing(int width, int height, bool dark, string path)
    {
        await using var context = await UnsubscribeContextAsync(width, height, dark);
        await context.RouteAsync("**/api/home/unsubscribe", route => route.FulfillAsync(new() { Status = 200, Body = "Unsubscription successful." }));
        var page = await OpenAsync(context, path);
        var email = new string('a', 60) + "@" + new string('b', 60) + "." + new string('c', 60) + ".test";
        await page.Locator("#email").FillAsync(email);
        await page.Locator("#unsubscribe-button").ClickAsync();
        await Assertions.Expect(page.Locator("#message")).ToHaveTextAsync($"Removed {email} from the yearly newsletter.");
        var geometry = await page.EvaluateAsync<bool>("""
            () => {
                const message = document.querySelector('#message');
                const form = document.querySelector('#unsubscribe-form').getBoundingClientRect();
                const box = message.getBoundingClientRect();
                return document.documentElement.scrollWidth <= innerWidth && message.scrollWidth <= message.clientWidth
                    && box.left >= form.left - 1 && box.right <= form.right + 1
                    && document.querySelector('#unsubscribe-button').getBoundingClientRect().height >= 44;
            }
            """);
        Assert.True(geometry);
        await page.Locator("#email").FillAsync("another@example.test");
        await Assertions.Expect(page.Locator("#message")).ToBeEmptyAsync();
        await Assertions.Expect(page.Locator("#unsubscribe-button")).ToHaveTextAsync("Unsubscribe");
        Assert.EndsWith("/unsubscribe", page.Url);
    }

    [Fact]
    public async Task Typing_KeepsTheUnchangedActionIntact()
    {
        await using var context = await UnsubscribeContextAsync();
        var page = await OpenAsync(context);
        var button = page.Locator("#unsubscribe-button");
        await using var label = await button.EvaluateHandleAsync("button => button.firstChild");
        await page.Locator("#email").PressSequentiallyAsync("athlete@example.test");
        Assert.True(await label.EvaluateAsync<bool>("text => text.isConnected"));
    }

    [Theory]
    [InlineData(560, 700)]
    [InlineData(320, 640)]
    public async Task EnlargedText_StacksTheControlsAndShowsTheConfirmation(int width, int height)
    {
        await using var context = await UnsubscribeContextAsync(width, height);
        await context.RouteAsync("**/api/home/unsubscribe", route => route.FulfillAsync(new() { Status = 200, Body = "Unsubscription successful." }));
        var page = await OpenAsync(context);
        await page.AddStyleTagAsync(new() { Content = "html { font-size: 200% !important; }" });
        await page.EvaluateAsync("async () => { await document.fonts.ready; }");
        Assert.True(await page.EvaluateAsync<bool>("""
            () => {
                const field = document.querySelector('#email').getBoundingClientRect();
                const button = document.querySelector('#unsubscribe-button').getBoundingClientRect();
                return field.bottom <= button.top && Math.abs(field.width - button.width) < 1;
            }
            """));

        await page.Locator("#email").FillAsync("athlete@example.test");
        var button = page.Locator("#unsubscribe-button");
        await button.EvaluateAsync("el => el.scrollIntoView({ block: 'center', behavior: 'instant' })");
        await button.ClickAsync();
        var message = page.Locator("#message");
        await Assertions.Expect(message).ToHaveTextAsync("Removed athlete@example.test from the yearly newsletter.");
        await Assertions.Expect(message).ToBeInViewportAsync(new() { Ratio = 1 });
    }

    [Theory]
    [InlineData(1440, 900, false)]
    [InlineData(1440, 900, true)]
    [InlineData(844, 390, false)]
    [InlineData(390, 844, false)]
    [InlineData(390, 844, true)]
    public async Task Sequence_RefusalSitsUnderTheFieldAndDoneLeadsWithTheConfirmation(int width, int height, bool dark)
    {
        await using var context = await UnsubscribeContextAsync(width, height, dark);
        await context.RouteAsync("**/api/home/unsubscribe", route => route.FulfillAsync(new() { Status = 200, Body = "Unsubscription successful." }));
        var page = await OpenAsync(context);
        var at = $"{width}px (dark: {dark})";

        // Refused: the explanation answers right under the field, before the send button on phones.
        await page.Locator("#email").FillAsync("not-an-email");
        await page.Locator("#unsubscribe-button").ClickAsync();
        await Assertions.Expect(page.Locator("#message")).ToHaveTextAsync("Enter a valid email address.");
        var refused = await SequenceLayoutAsync(page);
        Assert.True(refused.MessageTop >= refused.FieldBottom - 1, $"Refusal at {at} sat above the field.");
        if (width < 560) Assert.True(refused.MessageBottom <= refused.ButtonTop + 1, $"Refusal at {at} sat under the send button, away from the field.");
        else Assert.True(refused.Joined, $"The field and button at {at} did not share a straight edge.");
        Assert.True(refused.LeadVisible && refused.ButtonFilled, $"Refusal at {at} changed the instruction or the send button.");

        // Done: the instruction has been carried out, the confirmation leads the band and the send button stands down.
        await page.Locator("#email").FillAsync("athlete@example.test");
        await page.Locator("#unsubscribe-button").ClickAsync();
        await Assertions.Expect(page.Locator("#message")).ToHaveTextAsync("Removed athlete@example.test from the yearly newsletter.");
        var done = await SequenceLayoutAsync(page);
        Assert.False(done.LeadVisible, $"The carried-out instruction still showed at {at}.");
        Assert.True(done.MessageBottom <= done.LabelTop + 1, $"The confirmation at {at} did not lead the band.");
        Assert.False(done.ButtonFilled, $"The send button at {at} stayed armed after the removal.");
        if (width >= 560) Assert.True(done.Joined, $"The outline broke the shared edge at {at}.");

        // A new address returns the page to its entry state.
        await page.Locator("#email").FillAsync("another@example.test");
        await Assertions.Expect(page.Locator("#message")).ToBeEmptyAsync();
        var entry = await SequenceLayoutAsync(page);
        Assert.True(entry.LeadVisible && entry.ButtonFilled, $"Editing at {at} did not restore the instruction and the send button.");
    }

    private static async Task<SequenceLayout> SequenceLayoutAsync(IPage page)
    {
        await page.Mouse.MoveAsync(0, 0);
        return await page.EvaluateAsync<SequenceLayout>(
            """
            () => {
                const box = selector => document.querySelector(selector).getBoundingClientRect();
                const probe = document.createElement('span');
                probe.style.color = 'var(--lwc-accent)';
                document.body.append(probe);
                const accent = getComputedStyle(probe).color;
                probe.remove();
                const button = document.querySelector('#unsubscribe-button');
                const fieldStyle = getComputedStyle(document.querySelector('#email'));
                const buttonStyle = getComputedStyle(button);
                return {
                    Joined: Math.abs(box('#email').right - box('#unsubscribe-button').left) < 1
                        && fieldStyle.borderRightWidth === '0px'
                        && fieldStyle.borderTopRightRadius === '0px' && fieldStyle.borderBottomRightRadius === '0px'
                        && buttonStyle.borderTopLeftRadius === '0px' && buttonStyle.borderBottomLeftRadius === '0px',
                    FieldBottom: box('#email').bottom,
                    LabelTop: box('#unsubscribe-form label').top,
                    ButtonTop: box('#unsubscribe-button').top,
                    MessageTop: box('#message').top,
                    MessageBottom: box('#message').bottom,
                    LeadVisible: document.querySelector('.unsubscribe-copy').getClientRects().length > 0,
                    ButtonFilled: getComputedStyle(button).backgroundColor === accent
                };
            }
            """);
    }

    internal static async Task AssertContainerBoundariesAsync(IPage page, ResponsiveContainerCondition[] conditions)
    {
        Assert.Equal(new[] { 11.25, 14, 31 }, conditions.Select(c => c.Value).Order());
        await NavigateAndSettleAsync(page, "/unsubscribe");
        foreach (var condition in conditions)
        {
            Assert.Null(condition.Name);
            Assert.Equal("rem", condition.Unit);
            Assert.Equal(condition.Value == 31 ? "min" : "max", condition.Bound);
            foreach (var font in new[] { 16, 32 })
            foreach (var delta in new[] { -1, 0, 1, 0, -1 })
            {
                var width = font * condition.Value + delta;
                var issues = await page.EvaluateAsync<string[]>("""
                    ({ font, width }) => {
                        document.documentElement.style.fontSize = font + 'px';
                        const panel = document.querySelector('.unsubscribe-panel');
                        Object.assign(panel.style, { boxSizing: 'content-box', width: width + 'px', maxWidth: 'none' });
                        const form = document.querySelector('#unsubscribe-form');
                        const input = form.querySelector('input');
                        const style = getComputedStyle(input);
                        const field = input.getBoundingClientRect();
                        const action = form.querySelector('button').getBoundingClientRect();
                        const issues = [];
                        if (panel.clientWidth !== width) issues.push('panel width');
                        if (form.scrollWidth > form.clientWidth + 1) issues.push('form overflow');
                        if ((parseFloat(style.paddingBottom) > parseFloat(style.paddingTop) + 1) !== (width <= 11.25 * font))
                            issues.push('two-line placeholder');
                        if (parseFloat(style.paddingInlineStart) !== font * (width <= 14 * font ? 0.5 : 1))
                            issues.push('field padding');
                        if (width >= 31 * font ? field.right !== action.left || field.top !== action.top
                                               : field.bottom > action.top || field.width !== action.width)
                            issues.push('field and action layout');
                        return issues;
                    }
                    """, new { font, width });
                Assert.True(issues.Length == 0, $"Unsubscribe at {width}px with {font}px text: {string.Join(", ", issues)}.");
            }
        }
    }

    private sealed class SequenceLayout
    {
        public bool Joined { get; set; }
        public double FieldBottom { get; set; }
        public double LabelTop { get; set; }
        public double ButtonTop { get; set; }
        public double MessageTop { get; set; }
        public double MessageBottom { get; set; }
        public bool LeadVisible { get; set; }
        public bool ButtonFilled { get; set; }
    }

    private Task<IBrowserContext> UnsubscribeContextAsync(int width = 390, int height = 844, bool dark = false) =>
        NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = width, Height = height }, ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light, ReducedMotion = ReducedMotion.Reduce });

    private static async Task<IPage> OpenAsync(IBrowserContext context, string path = "/unsubscribe")
    {
        var page = await context.NewPageAsync();
        await page.GotoAsync(path, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.Locator("#unsubscribe-button")).ToBeVisibleAsync();
        return page;
    }

    private static RemovalRequest ReadRequest(IRoute route)
    {
        using var payload = JsonDocument.Parse(route.Request.PostData!);
        return new(route.Request.Method, route.Request.Headers["content-type"], payload.RootElement.GetProperty("email").GetString()!);
    }
    private sealed record RemovalRequest(string Method, string ContentType, string Email);
}
