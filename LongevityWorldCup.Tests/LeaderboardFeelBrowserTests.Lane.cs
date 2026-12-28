using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LongevityWorldCup.Website.Business;
using Microsoft.AspNetCore.Http;
using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

public sealed partial class LeaderboardFeelBrowserTests
{
    private sealed class PortraitEdges
    {
        public float X { get; init; }
        public float Top { get; init; }
        public float Bottom { get; init; }
        public double LabelCenterOffset { get; init; }
    }

    [Fact]
    public async Task PhoneScoreAndRank_OpenThePreviewAcrossTheHeightOfThePortrait()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, HasTouch = true, IsMobile = true
        });
        // A name tap should go straight to the profile for a player who chose Skip All.
        await context.AddInitScriptAsync("localStorage.setItem('gmaSkipAll', 'true')");
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/leaderboard");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        var row = page.Locator(Rows + ":visible").Nth(4);
        await row.ScrollIntoViewIfNeededAsync();
        var name = row.Locator(".athlete-name");
        var displayName = (await name.InnerTextAsync()).Trim();
        var preview = page.Locator("#leaderboard-peek");
        // A mouse move on a hybrid device can land between finger release and click.
        await page.EvaluateAsync("""
            () => document.addEventListener('touchend', () =>
                document.dispatchEvent(new PointerEvent('pointermove', { pointerType: 'mouse' })), { once: true })
            """);
        foreach (var selector in new[] { ".rank-td", ".age-reduction-td" })
        {
            var cell = row.Locator(selector);
            // Measure in the cell's padding box so the tap follows the cell through its entry animation.
            var edges = await cell.EvaluateAsync<PortraitEdges>("""
                cell => {
                    const box = cell.getBoundingClientRect();
                    const photo = cell.parentElement.querySelector('.portrait').getBoundingClientRect();
                    const label = cell.querySelector('.rank, .age-reduction').getBoundingClientRect();
                    const paddingTop = box.top + cell.clientTop;
                    return {
                        X: box.width / 2 - cell.clientLeft,
                        Top: photo.top + 4 - paddingTop,
                        Bottom: photo.bottom - 4 - paddingTop,
                        LabelCenterOffset: label.top + label.height / 2 - (photo.top + photo.height / 2)
                    };
                }
                """);
            Assert.InRange(Math.Abs(edges.LabelCenterOffset), 0, 1);
            foreach (var y in new[] { edges.Top, edges.Bottom })
            {
                await cell.TapAsync(new() { Position = new() { X = edges.X, Y = y }, Force = true });
                await Assertions.Expect(preview).ToBeVisibleAsync();
                await Assertions.Expect(preview).ToHaveAccessibleNameAsync($"{displayName} leaderboard preview");
                await Assertions.Expect(page.Locator(".lb-lane.is-on")).ToHaveCountAsync(0);
                await page.Keyboard.PressAsync("Escape");
                await Assertions.Expect(preview).ToBeHiddenAsync();
            }
        }

        // WebKit may follow a touch pointerup with a compatibility mouse click.
        await row.Locator(".age-reduction").EvaluateAsync("""
            score => {
                for (const type of ['pointerdown', 'pointerup'])
                    score.dispatchEvent(new PointerEvent(type, { bubbles: true, pointerType: 'touch', isPrimary: true }));
                score.dispatchEvent(new PointerEvent('click', { bubbles: true, pointerType: 'mouse', detail: 1 }));
            }
            """);
        await Assertions.Expect(preview).ToBeVisibleAsync();
        await Assertions.Expect(preview).ToHaveAccessibleNameAsync($"{displayName} leaderboard preview");
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(preview).ToBeHiddenAsync();

        var rank = await row.GetAttributeAsync("data-rank");
        var profileTitle = new Regex($@"^{Regex.Escape(displayName)}(?: \(#{rank}\))?$");
        await name.TapAsync();
        await Assertions.Expect(page.GetByRole(AriaRole.Dialog, new() { NameRegex = profileTitle })).ToBeVisibleAsync();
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
                await row.Locator(".age-reduction").HoverAsync(new() { Force = true });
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
        // Establish the reader's position at the table before hovering. The shared
        // link otherwise starts scrolling to its toolbar after the rows have loaded.
        await page.Locator("#athleteLeaderboard > table").EvaluateAsync(
            "table => table.scrollIntoView({ block: 'start', behavior: 'instant' })");
        async Task<double> ReachAsync(string name)
        {
            var row = page.Locator($"{Rows}[data-athlete-name='{name}']");
            await row.Locator(".age-reduction").HoverAsync(new() { Force = true });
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
        await first.Locator(".age-reduction").HoverAsync(new() { Force = true });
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
