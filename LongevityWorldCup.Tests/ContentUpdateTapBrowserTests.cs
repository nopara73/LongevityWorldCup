using System.Text.Json;
using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;
using static LongevityWorldCup.Tests.PhoneKeyboardTapBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadC)]
public sealed class ContentUpdateTapBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    private Task<IBrowserContext> ContextAsync(bool phone = true) => NewContextAsync(Browser, App, new()
    {
        ViewportSize = new() { Width = phone ? 390 : 1440, Height = phone ? 844 : 900 },
        HasTouch = phone, IsMobile = phone, ReducedMotion = ReducedMotion.Reduce
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StandingsArriveDuringRankPress(bool cancel)
    {
        await using var context = await ContextAsync();
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/leaderboard");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        var row = page.Locator("tr[data-athlete-name]:visible").Nth(4);
        var name = await row.GetAttributeAsync("data-athlete-name");
        var href = await row.Locator(".athlete-name").EvaluateAsync<string>("e => e.href");
        await row.EvaluateAsync("""
            async row => {
                row.scrollIntoView({ block: 'center', behavior: 'instant' });
                const data = await window.getSharedAthletes();
                const first = [...row.parentElement.rows].find(r => r.dataset.athleteName && r.getClientRects().length);
                const fresh = data.filter(a => a.Name !== first.dataset.athleteName);
                window.getSharedAthletes = () => Promise.resolve(fresh);
                window.rankClicks = 0;
                window.addEventListener('click', () => window.rankClicks++, true);
            }
            """);
        await TapDuringUpdateAsync(row.Locator(".rank-td"), () => page.EvaluateAsync("""
            () => {
                document.querySelector('main[data-lwc-refresh-ready]').dispatchEvent(new CustomEvent('lwc:pull-refresh', {
                    detail: {waitUntil: p => window.refreshDone = p}
                }));
            }
            """), cancel);
        await page.EvaluateAsync("() => window.refreshDone");
        Assert.Equal(name, await page.Locator("tr[data-athlete-name]:visible").Nth(3).GetAttributeAsync("data-athlete-name"));
        var preview = page.Locator("#leaderboard-peek .lb-peek-top");
        if (cancel)
        {
            Assert.Equal(0, await page.EvaluateAsync<int>("window.rankClicks"));
            await Assertions.Expect(preview).ToBeHiddenAsync();
            return;
        }
        Assert.Equal(1, await page.EvaluateAsync<int>("window.rankClicks"));
        await Assertions.Expect(preview).ToBeVisibleAsync();
        await Assertions.Expect(preview).ToHaveAttributeAsync("href", href);
        // A second refresh can remove the athlete entirely. Do not carry
        // the open preview over to a different person or keep stale data.
        await page.EvaluateAsync("""
            async name => {
                const data = await window.getSharedAthletes();
                window.getSharedAthletes = async () => data.filter(a => a.Name !== name);
                await window.LoadLeaderboard(true, Infinity, true);
            }
            """, name);
        await Assertions.Expect(preview).ToBeHiddenAsync();
    }

    [Fact]
    public async Task FailedPortraitAndFallbackDoNotDisplaceAPressedRank()
    {
        await using var context = await ContextAsync();
        await RouteAthleteFixtureAsync(context, athletes =>
        {
            // Established athletes without a rank marker have no extra image wrapper.
            foreach (var athlete in athletes.OfType<System.Text.Json.Nodes.JsonObject>())
            {
                athlete["IsNew"] = false;
                athlete["Placements"] = null;
                athlete["ProfilePicLeaderboardThumb"] = athlete["ProfilePicThumb"] = null;
                athlete["ProfilePic"] = "/delayed-portrait.webp";
            }
        });
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/delayed-portrait.webp", async route =>
        {
            await release.Task;
            await route.AbortAsync();
        });
        await context.RouteAsync("**/assets/HdLogo_thumb_sm.png*", route => route.AbortAsync());
        try
        {
            var page = await context.NewPageAsync();
            await page.GotoAsync("/leaderboard", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
            var rows = page.Locator("tr[data-athlete-name]:visible");
            var photo = rows.First.Locator("img.portrait");
            var row = rows.Nth(4);
            var href = await row.Locator(".athlete-name").EvaluateAsync<string>("e => e.href");
            await row.EvaluateAsync("async e => { await document.fonts.ready; e.scrollIntoView({block:'center', behavior:'instant'}); }");
            var before = (await photo.BoundingBoxAsync())!;
            await TapDuringUpdateAsync(row.Locator(".rank-td"), async () =>
            {
                release.TrySetResult();
                await page.WaitForFunctionAsync("""
                    img => img.classList.contains('portrait-fallback') && img.complete && !img.naturalWidth
                    """, await photo.ElementHandleAsync());
            });
            await Assertions.Expect(page.Locator("#leaderboard-peek .lb-peek-top")).ToHaveAttributeAsync("href", href);
            Assert.Equal(before.Height, (await photo.BoundingBoxAsync())!.Height);
        }
        finally { release.TrySetResult(); }
    }

    [Theory]
    [InlineData("/leaderboard", "**/api/data/athletes")]
    [InlineData("/events", "**/api/events")]
    public async Task InitialResponseDoesNotMoveThePressedFooterLink(string path, string endpoint)
    {
        await using var context = await ContextAsync();
        // A retry row and a loaded feed both add height above the footer.
        var stories = JsonSerializer.Serialize(Enumerable.Range(1, 18).Select(day => new
        {
            Id = $"item-{day}", Type = 6, Text = $"Season update {day}\n\nNew standings are available.",
            OccurredAt = new DateTime(2026, 12, day, 10, 0, 0, DateTimeKind.Utc)
        }));
        var request = new TaskCompletionSource<IRoute>(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync(endpoint, route => request.TrySetResult(route));
        var page = await context.NewPageAsync();
        await page.GotoAsync(path, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var pending = await request.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var link = page.Locator("footer a[href='/ruleset']");
        await link.EvaluateAsync("""
            async el => {
                await document.fonts.ready;
                scrollTo({ top: document.documentElement.scrollHeight - innerHeight - 8, behavior: 'instant' });
                window.addEventListener('click', event => {
                    event.preventDefault();
                    window.rulesClick = el.contains(event.target);
                }, {capture: true, once: true});
            }
            """);
        await TapDuringUpdateAsync(link, async () =>
        {
            await pending.FulfillAsync(path == "/events"
                ? new() { ContentType = "application/json", Body = stories }
                : new() { Status = 400, ContentType = "application/json", Body = "{}" });
            await page.EvaluateAsync("async () => { await Promise.allSettled([window.__sharedAthletesRequest, window.__sharedEventsRequest]); }");
        });
        Assert.True(await page.EvaluateAsync<bool>("window.rulesClick === true"));
        if (path == "/events") await Assertions.Expect(page.Locator("tr.main-row")).ToHaveCountAsync(18);
        else await Assertions.Expect(page.Locator(".leaderboard-retry-button")).ToBeVisibleAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ArrivingStoryDoesNotStealTheFirstStoryPress(bool phone)
    {
        await using var context = await ContextAsync(phone);
        await context.RouteAsync("**/api/events", r => r.FulfillAsync(new() { ContentType = "application/json", Body = """
            [{"Id":"original","Type":6,"Text":"Season update\n\nThe new standings are here.","OccurredAt":"2026-12-18T10:00:00Z"}]
            """ }));
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/events");
        var original = page.Locator("tr[data-event-id=original] .custom-event-expander");
        await Assertions.Expect(original).ToBeInViewportAsync();
        await page.EvaluateAsync("""
            async () => {
                const previous = await window.getSharedEvents();
                const athletes = await window.getSharedAthletes();
                window.getSharedAthletes = async () => athletes;
                window.getSharedEvents = async () => [
                    {...previous[0], Id:'arrival', Text:'New results\n\nAnother story.', OccurredAt:'2026-12-19T10:00:00Z'},
                    ...previous
                ];
            }
            """);
        Task Update() => page.EvaluateAsync("""
            () => {
                window.refreshDone = window.loadEventsTable(null, true, null, true, {live:true});
            }
            """);
        if (phone) await TapDuringUpdateAsync(original, Update);
        else
        {
            await original.HoverAsync();
            await page.Mouse.DownAsync();
            await Update();
            await page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
            await page.Mouse.UpAsync();
        }
        await page.EvaluateAsync("() => window.refreshDone");
        await Assertions.Expect(original).ToHaveAttributeAsync("aria-expanded", "true");
        await Assertions.Expect(page.Locator("tr[data-event-id=arrival] .custom-event-expander")).ToHaveAttributeAsync("aria-expanded", "false");
    }
}
