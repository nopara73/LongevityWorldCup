using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadD)]
public sealed class FlowProgressBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    internal static async Task AssertContainerBoundariesAsync(IPage page, ResponsiveContainerCondition[] conditions)
    {
        var condition = Assert.Single(conditions);
        Assert.Equal("journey", condition.Name);
        Assert.Equal("max", condition.Bound);
        Assert.Equal("rem", condition.Unit);
        await NavigateAndSettleAsync(page, "/pheno-age");
        var threshold = condition.Value * 16;
        foreach (var delta in new[] { -1, 0, 1, 0, -1 })
        {
            var width = threshold + delta;
            var measurements = await page.Locator("#mainProgressBar").EvaluateAsync<double[]>(
                """
                async (track, width) => {
                    Object.assign(track.style, { boxSizing: 'content-box', width: width + 'px' });
                    await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                    const stages = [...track.querySelectorAll('.stage')];
                    const lane = track.querySelector('.stages');
                    return [parseFloat(getComputedStyle(track).width),
                        track.querySelector('.stage-dot').getClientRects().length,
                        Math.max(0, lane.scrollWidth - lane.clientWidth),
                        Math.max(...stages.map(stage => stage.querySelector('.stage-label').getBoundingClientRect().right
                            - stage.getBoundingClientRect().right))];
                }
                """, width);
            Assert.Equal(width, measurements[0], 1);
            Assert.Equal(width <= threshold ? 0 : 1, measurements[1]);
            Assert.InRange(measurements[2], 0, 1);
            Assert.True(measurements[3] <= 1, $"At {width}px a label leaves its leg by {measurements[3]}px.");
        }
    }

    [Theory]
    [InlineData("/pheno-age?fake=1", 390, 640)]
    [InlineData("/bortz-age?fake=1", 1440, 900)]
    [InlineData("/apply?fake=1", 390, 640)]
    public async Task Track_IsTheOnlyProgressAndStaysAtTheTopOfAScrolledPage(string path, int width, int height)
    {
        await using var context = await NewJourneyContextAsync(width, height, ReducedMotion.Reduce);
        var page = await context.NewPageAsync();
        await page.GotoAsync(path);
        await page.WaitForFunctionAsync("() => !document.documentElement.hasAttribute('data-initial-view')");
        if (!path.StartsWith("/apply", StringComparison.Ordinal)) await page.Locator("#lwcToStep2Btn").ClickAsync();
        else await page.EvaluateAsync("() => { currentStage = 3; goToStage(3); }");
        Assert.Equal(0, await page.Locator("#site-sticky-progress, main .lwc-dot, main .journey-step").CountAsync());

        await page.EvaluateAsync("() => scrollTo({ top: document.documentElement.scrollHeight, behavior: 'instant' })");
        await page.WaitForFunctionAsync("() => scrollY > 60");
        var track = await page.Locator("#mainProgressBar").EvaluateAsync<double[]>(
            """
            track => {
                const box = track.getBoundingClientRect();
                const labels = [...track.querySelectorAll('.stage-label')].map(label => label.getBoundingClientRect().top);
                const hit = document.elementFromPoint(innerWidth / 2, box.bottom - 2);
                return [box.top, box.bottom, Math.min(...labels), track.contains(hit) ? 1 : 0,
                    parseFloat(getComputedStyle(document.documentElement).scrollPaddingTop)];
            }
            """);
        Assert.InRange(track[0], -8, 0);
        Assert.InRange(track[1], 40, 64);
        Assert.True(track[2] >= 4, $"The labels sit at {track[2]}px on the scrolled page.");
        Assert.Equal(1, track[3]);
        Assert.True(track[4] >= track[1], "Anchors and focus must land below the track.");
        Assert.Equal("step", await page.Locator("#mainProgressBar > .stages > .stage.active").GetAttributeAsync("aria-current"));
    }

    [Theory]
    [InlineData(390, 844)]
    [InlineData(1440, 900)]
    public async Task Runner_CarriesOnFromTheCalculatorAndRestsOnAReload(int width, int height)
    {
        await using var context = await NewJourneyContextAsync(width, height, ReducedMotion.NoPreference);
        await context.AddInitScriptAsync(
            """
            window.journeySamples = [];
            const sample = () => {
                const lane = document.querySelector('#mainProgressBar .stages');
                if (lane?.style.getPropertyValue('--journey-x')) window.journeySamples.push(Number(getComputedStyle(lane).getPropertyValue('--journey-x')));
                requestAnimationFrame(sample);
            };
            requestAnimationFrame(sample);
            """);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/pheno-age?fake=1");
        await page.WaitForFunctionAsync("() => !document.documentElement.hasAttribute('data-initial-view')");
        var arrival = await RestAsync(page);
        Assert.All(arrival, x => Assert.InRange(x, arrival[^1] - 0.5, arrival[^1] + 0.5));
        await page.Locator("#lwcToStep2Btn").ClickAsync();
        await page.WaitForFunctionAsync("() => document.getElementById('lwcDot2').classList.contains('lwc-dot--on')");
        var finish = (await RestAsync(page))[^1];
        var legEnd = await page.EvaluateAsync<double>(StepPosition, new { id = "lwcDot2", progress = 1 });
        Assert.InRange(finish, legEnd - 1, legEnd + 1);

        await page.EvaluateAsync("() => { location.href = '/apply?fake=1'; }");
        await page.WaitForURLAsync("**/apply?fake=1");
        await page.WaitForFunctionAsync("() => !document.documentElement.hasAttribute('data-initial-view')");
        var carried = await RestAsync(page);
        var target = await page.EvaluateAsync<double>(StepPosition, new { id = "subStage1", progress = 0.5 });
        Assert.InRange(carried[0], finish - 4, finish + 4);
        Assert.InRange(carried[^1], target - 1, target + 1);
        Assert.Contains(carried, x => x > finish + 6 && x < target - 2);

        await page.ReloadAsync();
        await page.WaitForFunctionAsync("() => !document.documentElement.hasAttribute('data-initial-view')");
        var reloaded = await RestAsync(page);
        Assert.All(reloaded, x => Assert.InRange(x, target - 1.5, target + 1.5));
    }

    [Fact]
    public async Task Track_ReservesTheSamePlaceOnEveryPageOfTheJourney()
    {
        await using var context = await NewJourneyContextAsync(390, 844, ReducedMotion.Reduce);
        var page = await context.NewPageAsync();
        var places = new List<string>();
        foreach (var path in new[] { "/pheno-age", "/bortz-age", "/apply" })
        {
            await page.GotoAsync(path);
            await page.WaitForFunctionAsync("() => !document.documentElement.hasAttribute('data-initial-view')");
            await page.EvaluateAsync("() => document.fonts.ready");
            places.Add(await page.EvaluateAsync<string>(
                "() => JSON.stringify([...document.querySelectorAll('#mainProgressBar, #mainProgressBar .stage')].map(e => { const b = e.getBoundingClientRect(); return [b.left, b.top, b.width, b.height].map(v => Math.round(v)); }))"));
        }
        // The current leg's label is bold, which may move a stage by a pixel or two, never the track.
        Assert.Single(places.Select(place => place[..place.IndexOf("],", StringComparison.Ordinal)]).Distinct());
    }

    private const string StepPosition = """
        ({ id, progress }) => {
            const step = document.getElementById(id).getBoundingClientRect();
            return step.left + step.width * progress - document.querySelector('#mainProgressBar .stages').getBoundingClientRect().left;
        }
        """;

    private static async Task<double[]> RestAsync(IPage page)
    {
        await page.WaitForFunctionAsync(
            "() => window.journeySamples.length > 40 && new Set(window.journeySamples.slice(-30)).size === 1");
        return await page.EvaluateAsync<double[]>("() => window.journeySamples");
    }

    private async Task<IBrowserContext> NewJourneyContextAsync(int width, int height, ReducedMotion motion)
    {
        var context = await Browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = App.BaseAddress.ToString(),
            Locale = "en-US",
            ReducedMotion = motion,
            ViewportSize = new ViewportSize { Width = width, Height = height }
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        return context;
    }

    [Theory]
    [InlineData("/pheno-age", 160, 16)]
    [InlineData("/pheno-age", 195, 16)]
    [InlineData("/pheno-age", 320, 32)]
    [InlineData("/bortz-age", 160, 16)]
    [InlineData("/bortz-age", 195, 16)]
    [InlineData("/bortz-age", 320, 32)]
    [InlineData("/apply?fake=1", 160, 16)]
    [InlineData("/apply?fake=1", 195, 16)]
    [InlineData("/apply?fake=1", 320, 32)]
    public async Task JourneyLabels_KeepWholeWordsAtPhoneZoomAndEnlargedText(string path, int width, int rootSize)
    {
        await using var context = await Browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = App.BaseAddress.ToString(),
            ReducedMotion = ReducedMotion.Reduce,
            ViewportSize = new ViewportSize { Width = width, Height = 640 }
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.AddInitScriptAsync($"document.addEventListener('DOMContentLoaded', () => document.documentElement.style.fontSize = '{rootSize}px', {{ once: true }});");
        var page = await context.NewPageAsync();
        await page.GotoAsync(path, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.EvaluateAsync("() => document.fonts.ready");
        var issues = await page.Locator("#mainProgressBar .stage-label").EvaluateAllAsync<string[]>("""
            labels => labels.flatMap(label => {
                const range = document.createRange();
                range.selectNodeContents(label);
                const lines = [...range.getClientRects()];
                const box = label.getBoundingClientRect();
                const text = label.textContent.trim();
                const failures = [];
                if (new Set(lines.map(rect => Math.round(rect.top))).size !== 1) failures.push(text + ' splits across lines');
                if (lines.some(rect => rect.left < box.left - 1 || rect.right > box.right + 1)) failures.push(text + ' overflows its stage');
                if (parseFloat(getComputedStyle(label).fontSize) < parseFloat(getComputedStyle(document.documentElement).fontSize) * .75) failures.push(text + ' shrinks below the existing label size');
                return failures;
            })
            """);
        Assert.Equal(3, await page.Locator("#mainProgressBar .stage-label").CountAsync());
        Assert.Empty(issues);
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= document.documentElement.clientWidth + 1"));
    }

    [Theory]
    [InlineData(390, 844)]
    [InlineData(1440, 900)]
    public async Task ApplicationSubProgress_TracksEachOfTheSevenStepsInBothDirections(int width, int height)
    {
        await using var context = await Browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = App.BaseAddress.ToString(),
            Locale = "en-US",
            ReducedMotion = ReducedMotion.Reduce,
            ViewportSize = new ViewportSize { Width = width, Height = height }
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);

        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply?fake=1", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });

        await page.WaitForFunctionAsync("() => !document.getElementById('nextButton')?.disabled");
        await AssertProgressAsync(1);

        for (var stage = 2; stage <= 7; stage++)
        {
            await page.WaitForFunctionAsync("() => !document.getElementById('nextButton')?.disabled");
            await page.Locator("#nextButton").ClickAsync();
            await page.WaitForFunctionAsync(
                "stage => document.body.dataset.convergenceStage === String(stage)", stage);

            await AssertProgressAsync(stage);
        }

        for (var stage = 6; stage >= 1; stage--)
        {
            await page.Locator("#backButton").ClickAsync();
            await page.WaitForFunctionAsync(
                "stage => document.body.dataset.convergenceStage === String(stage)", stage);
            await AssertProgressAsync(stage);
        }

        async Task AssertProgressAsync(int stage)
        {
            Assert.Equal(7, await page.Locator("#subProgressContainerItem .journey-step").CountAsync());
            Assert.Equal($"subStage{stage}", await page.Locator("#subProgressContainerItem [aria-current=step]").GetAttributeAsync("id"));
            Assert.Equal(stage - 1, await page.Locator("#subProgressContainerItem .completed").CountAsync());
            var markers = await page.Locator("#subProgressContainerItem").AriaSnapshotAsync();
            Assert.Equal("- text: 1 2 3 4 5 6 7", markers.Trim());
        }
    }
}
