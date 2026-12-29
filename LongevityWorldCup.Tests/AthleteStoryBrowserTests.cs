using System.Text.Json;
using System.Text.Json.Nodes;
using System.Net.Http.Json;
using Microsoft.Playwright;
using Xunit;
using static Microsoft.Playwright.Assertions;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed class AthleteStoryBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture) : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData(1440, false)]
    [InlineData(390, true)]
    public async Task ResultRows_ShowTheirRealValuesThroughScrollAndToggles(int width, bool dark)
    {
        await using var context = await ContextAsync(width, dark);
        var page = await OpenAsync(context);
        var rows = page.Locator("tr.result-summary");
        var values = await rows.EvaluateAllAsync<string[]>("rows => rows.map(row => row.textContent)");
        var firstVisibleOpacity = await rows.First.EvaluateAsync<double>("""
            async row => {
                row.scrollIntoView({ block: 'center', behavior: 'instant' });
                await new Promise(requestAnimationFrame);
                return Number(getComputedStyle(row.closest('#athlete-biomarkers')).opacity);
            }
            """);
        Assert.Equal(1, firstVisibleOpacity);
        await rows.Last.ScrollIntoViewIfNeededAsync();
        await rows.Nth(2).ScrollIntoViewIfNeededAsync();
        var button = page.Locator("tr.result-summary button[aria-expanded]").Nth(2);
        for (var pass = 0; pass < 4; pass++)
        {
            await button.ClickAsync();
            await Expect(button).ToHaveAttributeAsync("aria-expanded", pass % 2 == 0 ? "true" : "false");
        }
        Assert.Equal(values, await rows.EvaluateAllAsync<string[]>("rows => rows.map(row => row.textContent)"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ProfileSections_AreReadableBeforeScrollingAndAfterChangingAthletes(bool reduced)
    {
        await using var context = await ContextAsync(390, false, reduced);
        var page = await OpenAsync(context);
        var sections = page.Locator("#ageVisualization, #athlete-stats, #athlete-proofs");
        Task<bool> ReadableAsync() => sections.EvaluateAllAsync<bool>(
            "elements => elements.length === 3 && elements.every(e => getComputedStyle(e).opacity === '1')");
        Assert.True(await ReadableAsync());
        var button = page.Locator("tr.result-summary button").Last;
        await button.FocusAsync();
        await Expect(button).ToBeFocusedAsync();
        await Expect(page.Locator("#athlete-biomarkers")).ToHaveCSSAsync("opacity", "1");
        await page.EvaluateAsync("""
            () => {
                window.closeModal({ fromHistory: true });
                window.openAthleteModalBySlug('valerie-orsoni', { suppressGuessMyAge: true });
            }
            """);
        await ReadyAsync(page);
        await Expect(page.Locator("#athleteName")).ToContainTextAsync("Valerie Orsoni");
        Assert.True(await ReadableAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TimelineAndFallback_StaySynchronizedWithTheChosenClock(bool reduced)
    {
        await using var context = await ContextAsync(390, true, reduced, history: true);
        var page = await OpenAsync(context);
        foreach (var clock in new[] { "Bortz", "Pheno" })
        {
            await page.Locator("#ageTab" + clock).ClickAsync();
            var select = page.Locator("#ageResultSelect");
            var count = await select.Locator("option").CountAsync();
            Assert.True(count > 1);
            await Expect(page.Locator(".age-story-timeline-dot")).ToHaveCountAsync(count);
            foreach (var index in new[] { 0, count - 1, 0 })
            {
                await select.SelectOptionAsync(index.ToString());
                await Expect(page.Locator(".age-story-timeline-dot").Nth(index)).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-selected"));
                var reading = await page.EvaluateAsync<JsonElement>("""
                    () => ({
                        text: document.getElementById('ageRadarFallbackValue').textContent,
                        date: document.getElementById('ageResultDate').textContent,
                        label: document.getElementById('ageResultSelect').selectedOptions[0].textContent,
                        bio: document.getElementById('ageRadarFallbackBio').textContent,
                        clock: document.getElementById('ageRadarChart').dataset.clock,
                        center: document.getElementById('ageRadarCenterValue').textContent,
                        selected: [...document.querySelectorAll('.age-story-timeline-dot')].findIndex(dot => dot.classList.contains('is-selected'))
                    })
                    """);
                Assert.Equal(reading.GetProperty("center").GetString(), reading.GetProperty("text").GetString());
                Assert.Equal(clock.ToLowerInvariant(), reading.GetProperty("clock").GetString());
                Assert.Equal(index, reading.GetProperty("selected").GetInt32());
                Assert.Contains(reading.GetProperty("date").GetString()!, reading.GetProperty("label").GetString());
                Assert.Contains(reading.GetProperty("bio").GetString()!.Split(": ")[1], reading.GetProperty("label").GetString());
            }
        }
    }

    [Fact]
    public async Task TouchTimeline_ScrubsWithoutSwitchingAthletes_AndVerticalPanOnlyScrolls()
    {
        await using var context = await ContextAsync(390, false, history: true);
        var page = await OpenAsync(context);
        var track = page.Locator(".age-story-timeline");
        await track.ScrollIntoViewIfNeededAsync();
        await WaitForFiniteAnimationsAsync(page, "#detailsModal, #detailsModal *");
        var cdp = await context.NewCDPSessionAsync(page);
        var bounds = (await track.BoundingBoxAsync())!;
        await DragAsync(cdp, bounds.X + bounds.Width - 10, bounds.Y + 22, bounds.X + 10, bounds.Y + 22);
        await Expect(page.Locator("#ageResultSelect")).ToHaveValueAsync("0");
        await Expect(page.Locator("#athleteName")).ToContainTextAsync("Benjamin Garden");
        await track.ScrollIntoViewIfNeededAsync();
        bounds = (await track.BoundingBoxAsync())!;
        var scroll = await page.Locator("#detailsModal .modal-content").EvaluateAsync<double>("e => e.scrollTop");
        await DragAsync(cdp, bounds.X + bounds.Width - 10, bounds.Y + 22, bounds.X + bounds.Width - 10, bounds.Y - 140);
        await Expect(page.Locator("#ageResultSelect")).ToHaveValueAsync("0");
        Assert.True(await page.Locator("#detailsModal .modal-content").EvaluateAsync<double>("e => e.scrollTop") > scroll + 30);
        await Expect(track).Not.ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-scrubbing"));
    }

    private static async Task DragAsync(ICDPSession cdp, float x1, float y1, float x2, float y2)
    {
        for (var step = 0; step <= 10; step++)
            await cdp.SendAsync("Input.dispatchTouchEvent", new Dictionary<string, object>
            {
                ["type"] = step == 0 ? "touchStart" : "touchMove",
                ["touchPoints"] = new[] { new { x = x1 + (x2 - x1) * step / 10, y = y1 + (y2 - y1) * step / 10, id = 1 } }
            });
        await cdp.SendAsync("Input.dispatchTouchEvent", new Dictionary<string, object> { ["type"] = "touchEnd", ["touchPoints"] = Array.Empty<object>() });
    }

    private async Task<IBrowserContext> ContextAsync(int width, bool dark, bool reduced = false, bool history = false)
    {
        var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 }, HasTouch = width < 600, IsMobile = width < 600,
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light,
            ReducedMotion = reduced ? ReducedMotion.Reduce : ReducedMotion.NoPreference
        });
        await context.AddInitScriptAsync("localStorage.setItem('gmaSkipAll', 'true');");
        if (history)
        {
            // Synthetic repeated panels isolate picker/gesture behavior from
            // changes to the public athlete's available laboratory history.
            using var client = App.CreateClient();
            var athletes = (await client.GetFromJsonAsync<JsonArray>("/api/data/athletes"))!;
            var athlete = athletes.Single(a => a?["Name"]?.GetValue<string>() == "Benjamin Garden")!.DeepClone().AsObject();
            athlete["DateOfBirth"] = JsonSerializer.SerializeToNode(AlbuminCapTestData.DateOfBirth);
            var first = JsonSerializer.SerializeToNode(AlbuminCapTestData.Marker(43))!;
            var latest = JsonSerializer.SerializeToNode(AlbuminCapTestData.Marker(50))!;
            latest["Date"] = "2026-02-01";
            athlete["Biomarkers"] = new JsonArray(first, latest, new JsonObject { ["Date"] = "2026-03-01", ["CrpMgL"] = 0 });
            await context.AddInitScriptAsync($"window.getSharedAthletes = async () => ([{athlete.ToJsonString()}]);");
        }
        return context;
    }

    private static async Task<IPage> OpenAsync(IBrowserContext context)
    {
        var page = await context.NewPageAsync();
        await AestheticSystemBrowserTests.NavigateAndSettleAsync(page, "/athlete/benjamin-garden");
        await ReadyAsync(page);
        await page.Keyboard.PressAsync("Shift");
        await WaitForFiniteAnimationsAsync(page, "#detailsModal, #detailsModal *");
        return page;
    }

    private static Task ReadyAsync(IPage page) => page.WaitForFunctionAsync("() => document.querySelector('#detailsModal .modal-content:not(.is-loading)') && document.querySelectorAll('tr.result-summary').length > 3");
}
