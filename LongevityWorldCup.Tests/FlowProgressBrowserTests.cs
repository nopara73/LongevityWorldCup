using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadD)]
public sealed class FlowProgressBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData("/pheno-age", 160, 16)]
    [InlineData("/pheno-age", 195, 16)]
    [InlineData("/pheno-age", 160, 32)]
    [InlineData("/pheno-age", 320, 32)]
    [InlineData("/bortz-age", 160, 16)]
    [InlineData("/bortz-age", 195, 16)]
    [InlineData("/bortz-age", 320, 32)]
    [InlineData("/apply?fake=1", 160, 16)]
    [InlineData("/apply?fake=1", 195, 16)]
    [InlineData("/apply?fake=1", 195, 32)]
    [InlineData("/apply?fake=1", 320, 32)]
    [InlineData("/apply", 320, 32)]
    [InlineData("/pheno-age", 1440, 16)]
    [InlineData("/apply?fake=1", 1024, 16)]
    public async Task JourneyHeader_FitsOnDesktopAndLeavesRoomForTheFormOnPhones(string path, int width, int rootSize)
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
        if (width < 850)
        {
            await Assertions.Expect(page.Locator("#lwc-site-header")).ToBeHiddenAsync();
            await Assertions.Expect(page.Locator("#mainProgressBar")).ToBeHiddenAsync();
        }
        else
        {
            await Assertions.Expect(page.Locator("#lwc-site-header #mainProgressBar")).ToBeVisibleAsync();
        }
        var issues = await page.Locator("#mainProgressBar .stage-label:visible").EvaluateAllAsync<string[]>("""
            labels => labels.flatMap(label => {
                const range = document.createRange();
                range.selectNodeContents(label);
                const lines = [...range.getClientRects()];
                const box = label.getBoundingClientRect();
                const text = label.textContent.trim();
                const failures = [];
                if (new Set(lines.map(rect => Math.round(rect.top))).size !== 1) failures.push(text + ' splits across lines');
                if (lines.some(rect => rect.left < box.left - 1 || rect.right > box.right + 1)) failures.push(text + ' overflows its stage');
                if (lines.some(rect => rect.left < -1 || rect.right > document.documentElement.clientWidth + 1)) failures.push(text + ' falls outside the viewport');
                if (parseFloat(getComputedStyle(label).fontSize) < parseFloat(getComputedStyle(document.documentElement).fontSize) * .75) failures.push(text + ' shrinks below the existing label size');
                return failures;
            })
            """);
        Assert.Equal(width < 850 ? 0 : 3, await page.Locator("#mainProgressBar .stage-label:visible").CountAsync());
        Assert.Empty(issues);
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= document.documentElement.clientWidth + 1"));
        if (path.StartsWith("/apply", StringComparison.Ordinal))
        {
            await page.WaitForFunctionAsync("() => document.querySelector('#division').options.length > 1");
            Assert.True(await page.Locator("#division").EvaluateAsync<bool>("select => select.scrollWidth <= select.clientWidth + 1"),
                "The selected division or its placeholder must fit at enlarged text.");
        }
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
        await AssertProgressAsync(1, null);

        for (var stage = 2; stage <= 7; stage++)
        {
            await page.WaitForFunctionAsync("() => !document.getElementById('nextButton')?.disabled");
            await page.Locator("#nextButton").ClickAsync();
            await page.WaitForFunctionAsync(
                "stage => document.body.dataset.convergenceStage === String(stage)", stage);

            await AssertProgressAsync(stage, "forward");
        }

        for (var stage = 6; stage >= 1; stage--)
        {
            await page.Locator("#backButton").ClickAsync();
            await page.WaitForFunctionAsync(
                "stage => document.body.dataset.convergenceStage === String(stage)", stage);
            await AssertProgressAsync(stage, "back");
        }

        async Task AssertProgressAsync(int stage, string? direction)
        {
            Assert.Equal(7, await page.Locator("#subProgressContainerItem .stage").CountAsync());
            Assert.Equal($"subStage{stage}", await page.Locator("#subProgressContainerItem [aria-current=step]").GetAttributeAsync("id"));
            Assert.Equal(stage - 1, await page.Locator("#subProgressContainerItem .completed").CountAsync());
            var markers = await page.Locator("#subProgressContainerItem").AriaSnapshotAsync();
            Assert.Equal("- text: 1 2 3 4 5 6 7", markers.Trim());
            Assert.Equal(direction, await page.Locator("#subProgressContainerItem").GetAttributeAsync("data-direction"));

            // The camera and lab stops stay on the meter from the first step, and the sticky row repeats their state.
            var kit = await page.EvaluateAsync<string[]>("""
                () => [...document.querySelectorAll('#subProgressContainerItem [data-kit]')].map(stage => {
                    const stop = stage.querySelector('.sub-progress-kit').getBoundingClientRect();
                    const twin = document.querySelector(`#site-sticky-progress .sticky-kit-stop[data-kit="${stage.dataset.kit}"]`);
                    const mirrored = ['active', 'completed'].every(state => twin?.classList.contains(state) === stage.classList.contains(state));
                    return `${stage.id}:${stop.width >= 24 && stop.height >= 24}:${mirrored}`;
                })
                """);
            Assert.Equal(new[] { "subStage4:true:true", "subStage5:true:true" }, kit);

            // The journey's Submit station and the sticky row fill with the same steps.
            Assert.Equal("stage3", await page.Locator("#mainProgressBar [aria-current=step]").GetAttributeAsync("id"));
            var station = await page.EvaluateAsync<double[]>(
                "() => ['#stage3', '#site-sticky-progress'].map(s => parseFloat(document.querySelector(s).style.getPropertyValue('--journey-progress')))");
            Assert.All(station, value => Assert.Equal(stage / 7.0, value, 3));
            var pillFill = await page.Locator("#site-sticky-progress .sticky-dot.active").EvaluateAsync<double>(
                "pill => parseFloat(getComputedStyle(pill).backgroundSize)");
            Assert.Equal(100.0 * stage / 7, pillFill, 3);
        }
    }

    [Theory]
    [InlineData("/apply?fake=1")]
    [InlineData("/pheno-age")]
    [InlineData("/bortz-age")]
    public async Task EnlargedJourneyActions_LeaveTheFormReachable(string path)
    {
        await using var context = await Browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = App.BaseAddress.ToString(),
            ReducedMotion = ReducedMotion.Reduce,
            ViewportSize = new ViewportSize { Width = 160, Height = 350 }
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.AddInitScriptAsync("document.addEventListener('DOMContentLoaded', () => document.documentElement.style.fontSize = '32px');");
        var page = await context.NewPageAsync();
        await page.GotoAsync(path);
        await page.WaitForFunctionAsync("() => document.body.classList.contains('flow-action-dock-ready')");
        var actions = page.Locator("[data-flow-dock]:visible").First;
        Assert.True(await actions.EvaluateAsync<bool>("""
            actions => {
                const rect = actions.getBoundingClientRect();
                return getComputedStyle(actions).position !== 'fixed' || rect.height <= innerHeight / 2;
            }
            """));
        foreach (var button in await actions.Locator("button:visible").AllAsync())
        {
            await button.ScrollIntoViewIfNeededAsync();
            Assert.True(await button.EvaluateAsync<bool>("""
                button => {
                    const rect = button.getBoundingClientRect();
                    return rect.left >= -1 && rect.right <= document.documentElement.clientWidth + 1
                        && rect.width >= 44 && rect.height >= 44
                        && button.contains(document.elementFromPoint(rect.x + rect.width / 2, rect.y + rect.height / 2));
                }
                """));
        }
        if (path.StartsWith("/apply", StringComparison.Ordinal))
        {
            await page.Locator("#division").SelectOptionAsync(new SelectOptionValue { Label = "Women's" });
            Assert.True(await page.Locator("#division").EvaluateAsync<bool>("select => select.scrollWidth <= select.clientWidth + 1"));

            var division = page.Locator("#division");
            await division.ClickAsync();
            await page.WaitForFunctionAsync("() => document.querySelector('#division').matches(':open')");
            var splitOptions = await division.Locator("option:enabled").EvaluateAllAsync<string[]>("""
                options => options.filter(option => {
                    const text = document.createRange();
                    text.selectNodeContents(option);
                    return text.getClientRects().length !== 1;
                }).map(option => option.textContent)
                """);
            Assert.Empty(splitOptions);
            await page.Keyboard.PressAsync("Escape");

            await page.EvaluateAsync("window.scrollTo({ top: document.body.scrollHeight, behavior: 'instant' })");
            await Assertions.Expect(page.Locator("#site-sticky-progress")).ToBeHiddenAsync();
            await Assertions.Expect(page.Locator("#site-sticky-header")).ToBeHiddenAsync();
            Assert.True(await page.EvaluateAsync<bool>("""
                () => {
                    const [camera, labs] = [...document.querySelectorAll('.sub-progress-kit')].map(e => e.getBoundingClientRect());
                    return camera.width > 0 && labs.width > 0 && camera.left >= 0
                        && camera.right <= labs.left && labs.right <= document.documentElement.clientWidth;
                }
                """), "Both application stops must fit at phone zoom.");

            await page.EvaluateAsync("() => { currentStage = 6; goToStage(6); }");
            Assert.True(await page.Locator("#subStage6").EvaluateAsync<bool>("""
                stage => {
                    const marker = getComputedStyle(stage, '::after');
                    const left = stage.getBoundingClientRect().right - parseFloat(marker.right) - parseFloat(marker.width);
                    return document.querySelector('#subStage5 .sub-progress-kit').getBoundingClientRect().right < left;
                }
                """), "The marker on step six must clear the lab sheet.");
        }
    }

    [Theory]
    [InlineData("/pheno-age", 9)]
    [InlineData("/bortz-age", 22)]
    public async Task CalculatorStation_TracksTheEnteredPanelAndResult(string path, int total)
    {
        await using var context = await Browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = App.BaseAddress.ToString(),
            ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync(path);
        await ExpectFractionAsync(0.5);
        await FlowActionDockBrowserTests.FillBioageStepOneAsync(page, "2026-09-01");
        await page.Locator("#wbc").FillAsync("6.54");
        await ExpectFractionAsync(0.5 + Math.Round(100.0 / total) / 200);

        await page.Locator("#lwcToStep1Btn").ClickAsync();
        await ExpectFractionAsync(0.5);
        await page.Locator("#lwcToStep2Btn").ClickAsync();
        await ExpectFractionAsync(0.5 + Math.Round(100.0 / total) / 200);
        if (path == "/pheno-age") await FlowActionDockBrowserTests.FillPhenoBiomarkersAsync(page);
        else await FlowActionDockBrowserTests.FillBortzBiomarkersAsync(page);
        await FlowActionDockBrowserTests.RevealBioageResultAsync(page);
        await Assertions.Expect(page.Locator("#phenoAgeResult.show, #bortzAgeResult.show")).ToBeVisibleAsync();
        await ExpectFractionAsync(1);

        Task ExpectFractionAsync(double expected) => page.WaitForFunctionAsync("""
            fraction => ['#stage2.active', '#site-sticky-progress'].every(selector => {
                const value = document.querySelector(selector)?.style.getPropertyValue('--journey-progress');
                return value && Math.abs(Number(value) - fraction) < 0.001;
            })
            """, expected);
    }

    [Theory]
    [InlineData(1440, 900, false)]
    [InlineData(390, 844, false)]
    [InlineData(390, 844, true)]
    public async Task JourneyRoute_ShowsTheDestinationThroughoutArrivalAndHistory(int width, int height, bool reducedMotion)
    {
        await using var context = await Browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = App.BaseAddress.ToString(),
            ReducedMotion = reducedMotion ? ReducedMotion.Reduce : ReducedMotion.NoPreference,
            ViewportSize = new ViewportSize { Width = width, Height = height }
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.AddInitScriptAsync("""
            window.__journeyFrames = [];
            window.__connectorMoved = false;
            function sampleJourney() {
                const bar = document.getElementById('mainProgressBar');
                const active = bar?.querySelector('.stage.active');
                if (active && bar.classList.contains('is-drawn')) {
                    const halo = getComputedStyle(active.querySelector('.stage-dot'), '::after');
                    const frame = [active.id, bar.querySelector('[aria-current=step]')?.id, Number(halo.opacity)].join(' ');
                    if (window.__journeyFrames.at(-1) !== frame) window.__journeyFrames.push(frame);
                    const leg = active.previousElementSibling && getComputedStyle(active.previousElementSibling, '::after');
                    window.__connectorFull = !!leg && parseFloat(leg.backgroundSize) >= 99.99;
                    if (!window.__connectorFull) window.__connectorMoved = true;
                }
                requestAnimationFrame(sampleJourney);
            }
            requestAnimationFrame(sampleJourney);
            """);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/join");
        await NavigateAsync("/pheno-age");
        await ExpectStationAsync("stage2", !reducedMotion);
        await NavigateAsync("/apply");
        await ExpectStationAsync("stage3", !reducedMotion);

        await page.ReloadAsync();
        await ExpectStationAsync("stage3", false);
        await page.GoBackAsync();
        await ExpectStationAsync("stage2", false);
        await page.GoForwardAsync();
        await ExpectStationAsync("stage3", false);
        await NavigateAsync("/pheno-age");
        await ExpectStationAsync("stage2", false);

        // A prior calculator visit in this tab must not animate an unrelated link to Apply.
        await NavigateAsync("/privacy");
        await NavigateAsync("/apply");
        await ExpectStationAsync("stage3", false);

        async Task NavigateAsync(string path)
        {
            await page.EvaluateAsync("path => { location.assign(path); }", path);
            await page.WaitForURLAsync($"**{path}");
        }

        async Task ExpectStationAsync(string stageId, bool connectorShouldMove)
        {
            if (width < 850)
            {
                await Assertions.Expect(page.Locator("#mainProgressBar [aria-current=step]")).ToHaveAttributeAsync("id", stageId);
                await Assertions.Expect(page.Locator("#mainProgressBar")).ToBeHiddenAsync();
                return;
            }
            await page.WaitForFunctionAsync("""
                id => window.__journeyFrames.at(-1) === [id, id, 1].join(' ')
                    && window.__connectorFull && document.querySelector('#mainProgressBar.is-live')
                """, stageId);
            Assert.Equal([$"{stageId} {stageId} 1"], await page.EvaluateAsync<string[]>("() => window.__journeyFrames"));
            Assert.Equal(connectorShouldMove, await page.EvaluateAsync<bool>("() => window.__connectorMoved"));
        }
    }
}
