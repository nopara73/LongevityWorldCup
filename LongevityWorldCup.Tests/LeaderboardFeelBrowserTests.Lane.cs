using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Business;
using Microsoft.AspNetCore.Http;
using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

public sealed partial class LeaderboardFeelBrowserTests
{
    [Fact]
    public async Task PhoneScoreAndRank_OpenThePreviewAcrossTheHeightOfThePortrait()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, HasTouch = true, IsMobile = true
        });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/leaderboard");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        var row = page.Locator(Rows + ":visible").Nth(4);
        await row.ScrollIntoViewIfNeededAsync();
        foreach (var selector in new[] { ".rank-td", ".age-reduction-td" })
        {
            var cell = (await row.Locator(selector).BoundingBoxAsync())!;
            var photo = (await row.Locator(".portrait").BoundingBoxAsync())!;
            var label = (await row.Locator(selector).Locator(".rank, .age-reduction").BoundingBoxAsync())!;
            Assert.InRange(Math.Abs(label.Y + label.Height / 2 - photo.Y - photo.Height / 2), 0, 1);
            await page.Touchscreen.TapAsync(cell.X + cell.Width / 2, photo.Y + 4);
            await Assertions.Expect(page.Locator("#leaderboard-peek")).ToBeVisibleAsync();
            await Assertions.Expect(page.Locator(".lb-lane.is-on")).ToHaveCountAsync(0);
            await page.Keyboard.PressAsync("Escape");
            await Assertions.Expect(page.Locator("#leaderboard-peek")).ToBeHiddenAsync();
        }
    }

    [Fact]
    public async Task RankedRow_ComparesAgainstTheFieldBeforeAndAfterHydration()
    {
        using var client = App.CreateClient();
        var source = JsonNode.Parse(await client.GetStringAsync("/api/data/athletes"))!.AsArray();
        var athletes = new PublicLeaderboardSnapshot(source, DateTime.UtcNow.Date)
            .Select("/league/bortz-improvement", QueryCollection.Empty).Snapshot.Rows;
        var leader = athletes.Min(row => row.EffectiveAgeReductionYears)!.Value;
        var athlete = athletes.First(row => row.EffectiveAgeReductionYears < 0 && row.EffectiveAgeReductionYears > leader);
        var expected = athlete.EffectiveAgeReductionYears!.Value / leader;

        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = 1440, Height = 900 } });
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/data/athletes", async route =>
        {
            await release.Task;
            await route.ContinueAsync();
        });
        var page = await context.NewPageAsync();
        try
        {
            await page.GotoAsync("/league/bortz-improvement", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var row = page.Locator(Rows).Filter(new() { Has = page.Locator($"a[href='{athlete.AthletePath}']") });
            var activeRow = row.And(page.Locator(".is-laned"));
            var reach = page.Locator(".lb-lane.is-on .lb-lane-reach");
            async Task HoverAndCheckReachAsync()
            {
                await row.Locator(".age-reduction").HoverAsync();
                await Assertions.Expect(activeRow).ToHaveCountAsync(1);
                var drawn = await reach.EvaluateAsync<double>(
                    "el => el.getBoundingClientRect().width / el.offsetWidth");
                Assert.InRange(drawn, expected - .001, expected + .001);
            }
            await HoverAndCheckReachAsync();
            release.TrySetResult();
            await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
            // Hydration replaces the row beneath the pointer. Start a new hover on the loaded row.
            await page.Mouse.MoveAsync(0, 0);
            await HoverAndCheckReachAsync();
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [Fact]
    public async Task TiedLeadersShareAFullBarAndSearchPreservesTheField()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = 1440, Height = 900 } });
        await RouteAthleteFixtureAsync(context, athletes =>
        {
            var template = athletes[0]!.DeepClone();
            athletes.Clear();
            foreach (var (name, age) in new[] { ("Twin A", 30), ("Twin B", 30), ("Runner", 40) })
            {
                var athlete = template.DeepClone();
                athlete["Name"] = name;
                athlete["DisplayName"] = name;
                athlete["AthleteSlug"] = name.Replace(' ', '-').ToLowerInvariant();
                athlete["DateOfBirth"] = new JsonObject { ["Year"] = 1970, ["Month"] = 1, ["Day"] = 1 };
                athlete["CrowdAge"] = age;
                athlete["CrowdCount"] = 100;
                athletes.Add(athlete);
            }
        });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/leaderboard?view=crowd&sort=age");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        async Task<double> ReachAsync(string name)
        {
            var row = page.Locator($"{Rows}[data-athlete-name='{name}']");
            await row.Locator(".age-reduction").HoverAsync();
            await Assertions.Expect(page.Locator(".is-laned")).ToHaveAttributeAsync("data-athlete-name", name);
            return await page.Locator(".lb-lane-reach").EvaluateAsync<double>("el => el.getBoundingClientRect().width / el.offsetWidth");
        }
        Assert.InRange(await ReachAsync("Twin A"), .999, 1.001);
        Assert.InRange(await ReachAsync("Twin B"), .999, 1.001);
        var runner = await ReachAsync("Runner");
        Assert.InRange(runner, .001, .999);
        await page.Locator("#athleteSearch").FillAsync("Runner");
        await Assertions.Expect(page.Locator(Rows + ":visible")).ToHaveCountAsync(1);
        Assert.Equal(runner, await ReachAsync("Runner"), 3);
    }

    [Fact]
    public async Task ComparisonLeavesTheHeaderAndFollowsTheLatestFocus()
    {
        var (context, page) = await OpenAsync();
        await using var _ = context;
        var rows = page.Locator(Rows + ":visible");
        var first = rows.Nth(4);
        var next = rows.Nth(5);
        await first.Locator(".age-reduction").HoverAsync();
        await Assertions.Expect(page.Locator(".lb-lane.is-on")).ToHaveCountAsync(1);
        var tableBodyColor = await first.EvaluateAsync<string>("row => getComputedStyle(row.parentElement).backgroundColor");
        await Assertions.Expect(first).ToHaveCSSAsync("background-color", tableBodyColor);
        await page.Locator("#athleteLeaderboard th").First.HoverAsync();
        await Assertions.Expect(page.Locator(".is-laned")).ToHaveCountAsync(0);

        await page.Keyboard.PressAsync("Tab");
        // Deliver the two input intents in one paint opportunity.
        await first.EvaluateAsync("""
            from => {
                from.dispatchEvent(new PointerEvent('pointerover', {bubbles: true, pointerType: 'mouse'}));
                from.nextElementSibling.querySelector('.athlete-name').focus();
                return new Promise(done => requestAnimationFrame(() => requestAnimationFrame(done)));
            }
            """);
        await Assertions.Expect(next.Locator(".athlete-name")).ToBeFocusedAsync();
        Assert.Equal(await next.GetAttributeAsync("data-athlete-name"),
            await page.Locator(".is-laned").GetAttributeAsync("data-athlete-name"));
    }
}
