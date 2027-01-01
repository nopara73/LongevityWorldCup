using System.Text.Json.Nodes;
using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;
using static LongevityWorldCup.Tests.FlowActionDockBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadC)]
public sealed class RejuvenationOlympicsStandingsBrowserTests(
    PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Fact]
    public async Task Chase_DoesNotDelayPointerExitAfterTheEntrance()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/rejuvenation-olympics");
        await Assertions.Expect(page.Locator(".ro-standings")).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-settled"));
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.NoPreference });
        var link = page.Locator(".ro-row.is-chasing .ro-row-link").First;
        await link.HoverAsync();
        await page.Mouse.MoveAsync(0, 0);
        Assert.True(await link.EvaluateAsync<bool>("""
            e => getComputedStyle(e.querySelector('.ro-row-bar'), '::after').transitionDelay
                .split(',').every(delay => parseFloat(delay) === 0)
            """), "Leaving a settled row must release the notch without replaying the entrance delay.");
    }

    [Fact]
    public async Task Chase_TouchGapWaitsUntilTheEntranceHasFilledTheBars()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 320 }, IsMobile = true, HasTouch = true,
            ReducedMotion = ReducedMotion.NoPreference
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/rejuvenation-olympics");
        await Assertions.Expect(page.Locator(".ro-standings")).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-ready"));
        var standings = page.Locator(".ro-standings");
        await standings.EvaluateAsync("""
            e => {
                const observer = new MutationObserver(() => {
                    if (!e.classList.contains('is-playing')) return;
                    observer.disconnect();
                    e.dataset.testGapAtEntrance = getComputedStyle(e.querySelector('.ro-row.is-chasing .ro-row-bar')).getPropertyValue('--ro-gap');
                });
                observer.observe(e, {attributes:true, attributeFilter:['class']});
                scrollBy({ top: e.getBoundingClientRect().top - innerHeight + 32, behavior: 'instant' });
            }
            """);
        await Assertions.Expect(standings).ToHaveAttributeAsync("data-test-gap-at-entrance", "rgba(0, 0, 0, 0)");
        await Assertions.Expect(page.Locator(".ro-standings")).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-settled"));
        Assert.NotEqual("rgba(0, 0, 0, 0)", await page.Locator(".ro-row.is-chasing .ro-row-bar").First
            .EvaluateAsync<string>("e => getComputedStyle(e).getPropertyValue('--ro-gap')"));
    }

    [Theory]
    [InlineData(1440, 900, ColorScheme.Light)]
    [InlineData(1440, 900, ColorScheme.Dark)]
    [InlineData(390, 844, ColorScheme.Light)]
    [InlineData(390, 844, ColorScheme.Dark)]
    public async Task Chase_KeepsPodiumCentredAndBarEdgesAligned(int width, int height, ColorScheme theme)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height }, ColorScheme = theme, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/rejuvenation-olympics");
        await Assertions.Expect(page.Locator(".ro-standings")).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-ready"));
        await page.EvaluateAsync("() => document.fonts.ready");
        Assert.True(await page.Locator(".ro-standings").EvaluateAsync<bool>("""
            e => {
                const centre = r => r.left + r.width / 2;
                const bounds = e.getBoundingClientRect();
                const lists = [...e.querySelectorAll('.ro-podium,.ro-board')];
                const bars = [...e.querySelectorAll('.ro-row-bar')].map(b => b.getBoundingClientRect());
                return lists.every(l => Math.abs(centre(l.getBoundingClientRect()) - centre(bounds)) <= 2)
                    && bars.every(b => Math.abs(b.left - bars[0].left) <= 1 && Math.abs(b.right - bars[0].right) <= 1);
            }
            """));
    }

    [Theory]
    [InlineData(1440, 900)]
    [InlineData(390, 844)]
    [InlineData(320, 640)]
    public async Task Podium_StaysAPodiumOnPhonesAndEveryLaneRunsFromNameToScore(int width, int height)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/rejuvenation-olympics");
        await Assertions.Expect(page.Locator(".ro-standings")).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-settled"));
        await page.EvaluateAsync("() => document.fonts.ready");
        var issues = await page.Locator(".ro-standings").EvaluateAsync<string[]>("""
            standings => {
                const issues = [];
                const box = e => e.getBoundingClientRect();
                const [first, second, third] = [1, 2, 3].map(place => box(standings.querySelector(`.ro-step[data-place='${place}'] .ro-step-block`)));
                if (!(second.right <= first.left + 1 && first.right <= third.left + 1)) issues.push('steps are not side by side as 2-1-3');
                if (Math.abs(first.bottom - second.bottom) > 1 || Math.abs(first.bottom - third.bottom) > 1) issues.push('steps do not stand on one floor');
                if (!(first.top < second.top && second.top < third.top)) issues.push('steps do not rise to the champion');
                for (const row of standings.querySelectorAll('.ro-row-link')) {
                    const [name, score, bar] = ['.ro-row-name', '.ro-row-score', '.ro-row-bar'].map(s => box(row.querySelector(s)));
                    if (Math.abs(bar.left - name.left) > 1 || Math.abs(bar.right - score.right) > 1) issues.push(`${row.textContent.trim()}: lane does not run from name to score`);
                    if (bar.top < Math.max(name.bottom, score.bottom) - 1) issues.push(`${row.textContent.trim()}: lane is not under the name and score`);
                }
                return issues;
            }
            """);
        Assert.True(issues.Length == 0, $"{width}px: {string.Join("; ", issues)}");
    }

    [Theory]
    [InlineData(ColorScheme.Light)]
    [InlineData(ColorScheme.Dark)]
    public async Task Chase_ShowsTheGapWithoutHoverOnTouchScreens(ColorScheme theme)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, ColorScheme = theme,
            IsMobile = true, HasTouch = true, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/rejuvenation-olympics");
        await Assertions.Expect(page.Locator(".ro-standings")).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-ready"));
        Assert.True(await page.Locator(".ro-row.is-chasing .ro-row-bar").First.EvaluateAsync<bool>("""
            e => matchMedia('(hover: none)').matches
                && getComputedStyle(e).getPropertyValue('--ro-gap') !== 'rgba(0, 0, 0, 0)'
            """));
    }

    [Theory]
    [InlineData(-10d, 2)]
    [InlineData(2d, 0)]
    [InlineData(0d, 0)]
    [InlineData(null, 0)]
    public async Task Chase_OnlyMarksAVisibleGapToAValidBronzeScore(double? bronze, int expectedChasers)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        using var client = App.CreateClient();
        var rows = JsonNode.Parse(await client.GetStringAsync("/api/data/standings"))!.AsArray();
        double?[] scores = [-20, -15, bronze, -8, -10, -12, null, 2];
        for (var i = 0; i < rows.Count; i++) rows[i]!["ageReduction"] = scores[i];
        await context.RouteAsync("**/api/data/standings", route => route.FulfillAsync(new()
        { Status = 200, ContentType = "application/json", Body = rows.ToJsonString() }));
        var page = await context.NewPageAsync();
        await page.GotoAsync("/rejuvenation-olympics");
        await Assertions.Expect(page.Locator(".ro-standings")).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-ready"));
        await Assertions.Expect(page.Locator(".ro-row.is-chasing")).ToHaveCountAsync(expectedChasers);
        Assert.True(await page.EvaluateAsync<bool>("""
            () => [...document.querySelectorAll('.ro-row:not(.is-chasing) .ro-row-bar')]
                .every(e => getComputedStyle(e, '::after').content === 'none')
            """), "Ties, stronger fills and unavailable scores must not advertise a remaining podium gap.");
        if (expectedChasers == 0) return;
        Assert.Equal("0.500", await page.Locator(".ro-board").EvaluateAsync<string>("e => e.style.getPropertyValue('--ro-cut')"));
        var link = page.Locator(".ro-row.is-chasing .ro-row-link").First;
        await link.FocusAsync();
        Assert.True(await link.EvaluateAsync<bool>("""
            e => getComputedStyle(e.querySelector('.ro-row-bar')).getPropertyValue('--ro-gap') !== 'rgba(0, 0, 0, 0)'
                && getComputedStyle(e.querySelector('.ro-row-bar'), '::after').opacity === '0.9'
            """));
        await Assertions.Expect(link).ToHaveAttributeAsync("href", rows[3]!["path"]!.GetValue<string>());
        await Assertions.Expect(link).ToContainTextAsync(rows[3]!["name"]!.GetValue<string>());
        Assert.Equal(0, await page.Locator(".ro-standings").EvaluateAsync<int>("e => e.getAnimations({subtree:true}).filter(a=>a.playState==='running').length"));
    }

    [Theory]
    [InlineData(1440, 900, ColorScheme.Light, 100)]
    [InlineData(1440, 900, ColorScheme.Dark, 200)]
    [InlineData(390, 844, ColorScheme.Light, 100)]
    [InlineData(390, 844, ColorScheme.Dark, 200)]
    [InlineData(320, 480, ColorScheme.Light, 200)]
    [InlineData(768, 1024, ColorScheme.Dark, 200)]
    [InlineData(844, 390, ColorScheme.Light, 200)]
    public async Task Standings_PreserveRanksLinksScoresAndFullTextWithoutInternalOverflow(int width, int height, ColorScheme theme, int text)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height }, ColorScheme = theme, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        var standingsResponse = await page.RunAndWaitForResponseAsync(
            () => page.GotoAsync("/rejuvenation-olympics"),
            response => new Uri(response.Url).AbsolutePath == "/api/data/standings" && response.Ok);
        await standingsResponse.FinishedAsync();
        await Assertions.Expect(page.Locator(".ro-standings")).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-ready"));
        await page.AddStyleTagAsync(new() { Content = $"html {{font-size:{text}% !important}}" });
        await page.EvaluateAsync("() => document.fonts.ready");
        var rows = JsonNode.Parse(await (await context.APIRequest.GetAsync(new Uri(App.BaseAddress, "/api/data/standings").ToString())).TextAsync())!.AsArray();
        var links = page.Locator(".ro-step-link, .ro-row-link");
        await Assertions.Expect(links).ToHaveCountAsync(8);
        for (var i = 0; i < rows.Count; i++)
        {
            await Assertions.Expect(links.Nth(i)).ToHaveAttributeAsync("href", rows[i]!["path"]!.GetValue<string>());
            await Assertions.Expect(links.Nth(i)).ToContainTextAsync(rows[i]!["name"]!.GetValue<string>());
        }
        Assert.True(await page.EvaluateAsync<bool>("""
            () => [...document.querySelectorAll('.ro-step-name,.ro-step-score,.ro-row-name,.ro-row-score,.ro-clock')]
                .every(e => e.scrollWidth <= e.clientWidth + 1 && e.scrollHeight <= e.clientHeight + 1)
            """));
        Assert.Equal(0, await page.Locator(".ro-standings").EvaluateAsync<int>("e => e.getAnimations({subtree:true}).filter(a=>a.playState==='running').length"));
        Assert.True(await page.Locator(".ro-clock-part").Last.EvaluateAsync<bool>("""
            e => { const cells=[...e.children].map(c=>c.getBoundingClientRect()); return cells.every(c=>Math.abs(c.top-cells[0].top)<1); }
            """), "The hours, minutes and seconds must remain readable as one time at supported widths.");
        await ExpectNoHorizontalOverflowAsync(page);
        await links.First.FocusAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(links.Nth(1)).ToBeFocusedAsync();
    }

    [Theory]
    [InlineData("failure")]
    [InlineData("invalid")]
    [InlineData("stalled")]
    public async Task UnavailableStandings_HandTheTimelineStraightToTheActions(string mode)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        if (mode == "stalled")
            await context.AddInitScriptAsync("""
                const originalFetch = window.fetch;
                window.fetch = (url, options) => url === '/api/data/standings'
                    ? new Promise((resolve,reject) => options.signal.addEventListener('abort', () => reject(new Error('aborted'))))
                    : originalFetch(url, options);
                """);
        else
            await context.RouteAsync("**/api/data/standings", route => route.FulfillAsync(new()
            { Status = mode == "failure" ? 503 : 200, ContentType = "application/json", Body = "{}" }));
        var page = await context.NewPageAsync();
        await page.GotoAsync("/rejuvenation-olympics");
        await Assertions.Expect(page.Locator(".ro-standings")).ToHaveCountAsync(0, new() { Timeout = 15000 });
        Assert.True(await page.Locator(".ro-actions").EvaluateAsync<bool>(
            "e => Math.abs(e.getBoundingClientRect().top - document.querySelector('.ro-timeline').getBoundingClientRect().bottom) <= 1"));
        await Assertions.Expect(page.Locator(".ro-actions a").First).ToBeVisibleAsync();
        await ExpectNoHorizontalOverflowAsync(page);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Standings_KeepTheKeyboardDestinationInViewWhenLoadingFinishes(bool available, bool inActions)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 },
            IsMobile = true, HasTouch = true,
            ReducedMotion = inActions ? ReducedMotion.NoPreference : ReducedMotion.Reduce
        });
        var response = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await HoldStandingsAsync(context, response.Task, available);
        var page = await context.NewPageAsync();
        try
        {
            await page.GotoAsync("/rejuvenation-olympics", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.EvaluateAsync("() => document.fonts.ready");
            await page.Locator(".ro-timeline-heading a").FocusAsync();
            await page.Keyboard.PressAsync("Tab");
            await Assertions.Expect(page.Locator(".ro-standings-title a")).ToBeFocusedAsync();
            var session = await context.NewCDPSessionAsync(page);
            await session.SendAsync("Emulation.setPageScaleFactor", new() { ["pageScaleFactor"] = 2 });
            if (inActions)
            {
                await page.Keyboard.PressAsync("Tab");
                await page.Keyboard.PressAsync("Tab");
                await Assertions.Expect(page.Locator(".ro-actions a[href='/leaderboard']")).ToBeFocusedAsync();
                await ExpectFocusedTextInViewAsync(page);
            }
        }
        finally
        {
            response.TrySetResult();
        }

        if (available) await page.Locator(".ro-standings.is-ready").WaitForAsync();
        else await Assertions.Expect(page.Locator(".ro-standings")).ToHaveCountAsync(0);

        if (available && !inActions)
        {
            await Assertions.Expect(page.Locator(".ro-standings-title a")).ToBeFocusedAsync();
            for (var i = 0; i < 4; i++) await page.Keyboard.PressAsync("Tab");
            await Assertions.Expect(page.Locator(".ro-row-link").First).ToBeFocusedAsync();
        }
        else
        {
            await Assertions.Expect(page.Locator(".ro-actions a[href='/leaderboard']")).ToBeFocusedAsync();
        }
        await ExpectFocusedTextInViewAsync(page);
    }

    [Fact]
    public async Task Guide_TabShowsRulesAndAnnouncementBeforeTheStandingsAtPinchZoom()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 },
            IsMobile = true, HasTouch = true, ReducedMotion = ReducedMotion.Reduce
        });
        await HoldStandingsAsync(context, Task.CompletedTask);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/rejuvenation-olympics");
        await page.Locator(".ro-lead a").FocusAsync();
        var session = await context.NewCDPSessionAsync(page);
        await session.SendAsync("Emulation.setPageScaleFactor", new() { ["pageScaleFactor"] = 2.5 });
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.Locator(".ro-body a[href='/ruleset']")).ToBeFocusedAsync();
        await ExpectFocusedTextInViewAsync(page);

        await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.Locator(".ro-standings-title a")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Shift+Tab");
        await Assertions.Expect(page.Locator(".ro-timeline-heading a")).ToBeFocusedAsync();
        await ExpectFocusedTextInViewAsync(page);
    }

    private static async Task ExpectFocusedTextInViewAsync(IPage page)
    {
        await page.WaitForFunctionAsync("""
            () => {
                const text = document.createRange();
                const link = document.activeElement;
                text.selectNodeContents(link.querySelector('.ro-row-name') || link.firstChild);
                const r = text.getBoundingClientRect(), v = visualViewport;
                return r.width > 0 && r.left >= v.offsetLeft - 1 && r.right <= v.offsetLeft + v.width + 1
                    && r.top >= v.offsetTop - 1 && r.bottom <= v.offsetTop + v.height + 1;
            }
            """);
    }

    [Fact]
    public async Task Standings_WrappedNamesKeepTheFocusedJoinLinkInView()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 320, Height = 568 },
            IsMobile = true, HasTouch = true, ReducedMotion = ReducedMotion.Reduce
        });
        var response = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await HoldStandingsAsync(context, response.Task);
        var page = await context.NewPageAsync();
        var join = page.Locator(".ro-actions a[href='/join']");
        try
        {
            await page.GotoAsync("/rejuvenation-olympics", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.AddStyleTagAsync(new() { Content = "html { font-size: 200% !important }" });
            await page.EvaluateAsync("() => document.fonts.ready");
            await page.Locator(".ro-standings-title a").FocusAsync();
            await page.Keyboard.PressAsync("Tab");
            await Assertions.Expect(join).ToBeFocusedAsync();
            await Assertions.Expect(join).ToBeInViewportAsync();
        }
        finally
        {
            response.TrySetResult();
        }

        await page.Locator(".ro-standings.is-ready").WaitForAsync();
        await Assertions.Expect(join).ToBeFocusedAsync();
        await Assertions.Expect(join).ToBeInViewportAsync();
    }

    [Theory]
    [InlineData(true, ".ro-actions .ro-button", "/join")]
    [InlineData(false, ".ro-standings-title a", "/leaderboard")]
    [InlineData(true, ".ro-actions .ro-button", null)]
    public async Task Standings_DoNotReplaceTheLinkUnderAFinger(bool available, string selector, string? destination)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 320, Height = 568 },
            IsMobile = true, HasTouch = true, ReducedMotion = ReducedMotion.Reduce
        });
        var response = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await HoldStandingsAsync(context, response.Task, available);
        var page = await context.NewPageAsync();
        var touch = await context.NewCDPSessionAsync(page);
        var loaded = page.WaitForResponseAsync("**/api/data/standings");
        try
        {
            await page.GotoAsync("/rejuvenation-olympics", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.AddStyleTagAsync(new() { Content = "html { font-size: 200% !important }" });
            await page.EvaluateAsync("""
                async () => {
                    await document.fonts.ready;
                    document.addEventListener('click', event => {
                        event.preventDefault();
                        window.tapped = event.target.closest('a')?.getAttribute('href') || '';
                    }, true);
                }
                """);
            var link = page.Locator(selector);
            // A canceled tap still produces pointerup. The board must recover without a click.
            if (destination is null)
                await link.EvaluateAsync("a => a.addEventListener('touchend', e => e.preventDefault(), { once: true, passive: false })");
            await link.EvaluateAsync("a => a.scrollIntoView({ block: 'center', behavior: 'instant' })");
            var box = (await link.BoundingBoxAsync())!;
            await touch.SendAsync("Input.dispatchTouchEvent", new()
            {
                ["type"] = "touchStart",
                ["touchPoints"] = new[] { new { x = box.X + box.Width / 2, y = box.Y + box.Height / 2 } }
            });
        }
        finally
        {
            response.TrySetResult();
        }

        await (await loaded).FinishedAsync();
        // Give the response a chance to change the layout before the finger lifts.
        await page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
        await touch.SendAsync("Input.dispatchTouchEvent", new() { ["type"] = "touchEnd", ["touchPoints"] = Array.Empty<object>() });
        if (destination is not null)
            await page.WaitForFunctionAsync("() => typeof window.tapped === 'string'");
        if (available) await page.Locator(".ro-standings.is-ready").WaitForAsync();
        else await Assertions.Expect(page.Locator(".ro-standings")).ToHaveCountAsync(0);
        Assert.Equal(destination, await page.EvaluateAsync<string?>("() => window.tapped"));
    }

    private static Task HoldStandingsAsync(IBrowserContext context, Task release, bool available = true) =>
        context.RouteAsync("**/api/data/standings", async route =>
        {
            await release;
            if (available)
                await route.FulfillAsync(new()
                {
                    Json = Enumerable.Range(1, 8).Select(rank => new
                    {
                        rank, name = $"Runner {rank}", path = $"/sample/{rank}", ageReduction = rank - 9, decimals = 1
                    })
                });
            else
                await route.FulfillAsync(new() { Status = 503, Body = "{}" });
        });

    [Fact]
    public async Task Countdown_TicksAcrossEveryInclusiveDeadline_AndDisappearsAfterFinalExpiration()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        var start = DateTime.Parse("2026-10-30T23:59:59Z", null, System.Globalization.DateTimeStyles.AdjustToUniversal);
        await page.Clock.InstallAsync(new() { Time = start.ToString("O") });
        await page.Clock.SetFixedTimeAsync(start);
        await page.Clock.PauseAtAsync(start);
        await page.GotoAsync("/rejuvenation-olympics");
        foreach (var (time, index) in new[] { ("2026-10-30T23:59:59Z", 0), ("2027-03-30T23:59:59Z", 1), ("2027-04-15T23:59:59Z", 2) })
        {
            await page.Clock.SetFixedTimeAsync(DateTime.Parse(time, null, System.Globalization.DateTimeStyles.AdjustToUniversal));
            await page.EvaluateAsync("() => window.dispatchEvent(new Event('pageshow'))");
            await Assertions.Expect(page.Locator(".ro-clock")).ToHaveTextAsync("0d00:00:01");
            await page.Clock.SetFixedTimeAsync(DateTime.Parse(time, null, System.Globalization.DateTimeStyles.AdjustToUniversal).AddSeconds(1));
            await page.Clock.RunForAsync(1000);
            await Assertions.Expect(page.Locator(".ro-milestones li").Nth(index)).ToHaveAttributeAsync("data-ro-state", "past");
        }
        await Assertions.Expect(page.Locator(".ro-clock")).ToHaveCountAsync(0);
    }

    [Theory]
    [InlineData("focus")]
    [InlineData("reduce")]
    [InlineData("scroll")]
    public async Task Entrance_KeepsScoresAndSettlesForTheReader(string interaction)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = 390, Height = 320 } });
        var page = await context.NewPageAsync();
        // Keep the automatic finish timer from racing the interaction under test.
        var start = DateTime.UtcNow;
        await page.Clock.InstallAsync(new() { Time = start.AddMinutes(-1).ToString("O") });
        await page.Clock.PauseAtAsync(start);
        await page.GotoAsync("/rejuvenation-olympics");
        var standings = page.Locator(".ro-standings");
        await Assertions.Expect(standings).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-ready"));
        await Assertions.Expect(standings).Not.ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-in"));
        // Approach the board at the viewport edge. A direct jump skips the entrance.
        await standings.EvaluateAsync("e => scrollBy({ top: e.getBoundingClientRect().top - innerHeight + 32, behavior: 'instant' })");
        await Assertions.Expect(standings).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-playing"));
        await AssertScoresAsync();
        if (interaction == "reduce") await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
        else if (interaction == "scroll") await standings.EvaluateAsync("e => e.scrollIntoView({ block: 'start', behavior: 'instant' })");
        else await page.Locator(".ro-step-link").First.FocusAsync();
        await Assertions.Expect(standings).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-settled"));
        Assert.Equal(0, await standings.EvaluateAsync<int>("e => e.getAnimations({subtree:true}).filter(a=>a.playState==='running').length"));
        await AssertScoresAsync();
        if (interaction == "focus") Assert.Equal("1", await page.Locator(":focus").EvaluateAsync<string>("e => getComputedStyle(e).opacity"));

        async Task AssertScoresAsync() => Assert.True(await standings.EvaluateAsync<bool>("""
            e => [...e.querySelectorAll('[data-value]')].every(s => s.textContent ===
                (Number(s.dataset.value)>0?'+':'') + Number(s.dataset.value).toFixed(Number(s.dataset.decimals)) + ' years')
            """));
    }

    [Fact]
    public async Task JumpToFooter_SettlesSkippedBandsWithoutWaitingForAScrollBack()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = 844, Height = 390 } });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/rejuvenation-olympics");
        await page.Locator(".ro-standings.is-ready").WaitForAsync();
        await page.EvaluateAsync("() => window.scrollTo({ top: document.documentElement.scrollHeight, behavior: 'instant' })");
        await Assertions.Expect(page.Locator(".ro-standings.is-settled")).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator(".ro-timeline-heading")).ToHaveCSSAsync("opacity", "1");
        await Assertions.Expect(page.Locator(".ro-button")).ToHaveCSSAsync("opacity", "1");
    }

    [Fact]
    public async Task SettledBoard_PreservesScoreTextWhenTabbingBetweenAthletes()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/rejuvenation-olympics");
        var board = page.Locator(".ro-standings.is-settled.is-ready");
        await board.WaitForAsync();
        await board.EvaluateAsync("board => board.initialScores = [...board.querySelectorAll('[data-value]')].map(e => e.firstChild)");
        await board.Locator(".ro-standings-title a").FocusAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(board.Locator(".ro-step-link").First).ToBeFocusedAsync();
        Assert.True(await board.EvaluateAsync<bool>("board => board.initialScores.length === 8 && board.initialScores.every(node => node.isConnected)"));
    }

    [Fact]
    public async Task MissingWebAnimations_ShowsAllAthletesWithoutAnEntrance()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.NoPreference });
        await context.AddInitScriptAsync("Element.prototype.animate = undefined; Element.prototype.getAnimations = undefined;");
        var page = await context.NewPageAsync();
        var errors = new List<string>();
        page.PageError += (_, error) => errors.Add(error);
        await page.GotoAsync("/rejuvenation-olympics");
        var board = page.Locator(".ro-standings.is-ready");
        await board.ScrollIntoViewIfNeededAsync();
        await Assertions.Expect(board).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-settled"));
        var links = board.Locator(".ro-step-link, .ro-row-link");
        await Assertions.Expect(links).ToHaveCountAsync(8);
        await Assertions.Expect(links.First).ToHaveCSSAsync("opacity", "1");
        Assert.Empty(errors);
    }

    [Fact]
    public async Task MissingPortrait_KeepsThePageOwnedArtworkAndAthleteIdentity()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        await context.RouteAsync("**/api/data/standings", async route =>
        {
            var response = await route.FetchAsync();
            var data = JsonNode.Parse(await response.TextAsync())!.AsArray();
            data[0]!["thumb"] = "/missing-review-portrait.webp";
            data[0]!["name"] = "Review Athlete";
            data[1]!["ageReduction"] = null;
            await route.FulfillAsync(new() { Response = response, Body = data.ToJsonString() });
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/rejuvenation-olympics");
        var image = page.Locator(".ro-step-portrait img").First;
        await Assertions.Expect(image).ToHaveAttributeAsync("src", new System.Text.RegularExpressions.Regex("^/assets/HdLogo_thumb_sm\\.png\\?v=[0-9a-f]{16}$"));
        await PortraitSystemBrowserTests.AssertApprovedArtworkAsync(image, (await image.GetAttributeAsync("src"))!);
        await Assertions.Expect(image).ToHaveAttributeAsync("data-lwc-image-role", "brand");
        await Assertions.Expect(image).ToHaveAttributeAsync("data-athlete-name", "Review Athlete");
        await Assertions.Expect(image).ToHaveAttributeAsync("alt", "");
        await Assertions.Expect(page.Locator(".ro-step-link").First).ToHaveAttributeAsync("aria-label", new System.Text.RegularExpressions.Regex("^Review Athlete, rank"));
        await Assertions.Expect(page.Locator(".ro-step-score").Nth(1)).ToHaveTextAsync("\u2014");

        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.NoPreference });
        await page.Locator(".ro-step-link").First.PressAsync("Enter");
        await page.WaitForURLAsync("**/athlete/**", new() { WaitUntil = WaitUntilState.Commit });
        Assert.False(await page.EvaluateAsync<bool?>("JSON.parse(sessionStorage.getItem('lwc-route-handover'))?.handover ?? null"));
    }
}
