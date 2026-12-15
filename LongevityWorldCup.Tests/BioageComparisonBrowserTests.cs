using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadC)]
public sealed class BioageComparisonBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    private async Task<IPage> OpenAsync(IBrowserContext context, string clock, string athleteFields = "")
    {
        await context.AddInitScriptAsync($$"""
            sessionStorage.setItem('selectedAthlete', JSON.stringify({
                Name:'Comparison Athlete', DateOfBirth:{Year:1980,Month:5,Day:20},{{athleteFields}}
                Biomarkers:[{Date:'2026-06-01',AlbGL:45,AlpUL:83,AltUL:22,ApoA1GL:1.52,
                    CholesterolMmolL:5.6,CreatUmolL:72,CrpMgL:1.35,CystatinCMgL:0.9,GluMmolL:5.1,
                    GgtUL:29,Hba1cMmolMol:35.5,LymPc:28.6,MchPg:31.8,McvFL:92,MonocytePc:7.2,
                    NeutrophilPc:64.2,Rbc10e12L:4.5,RdwPc:13.4,ShbgNmolL:45.6,UreaMmolL:5.4,
                    VitaminDNmolL:50,Wbc1000cellsuL:6.54}]
            }));
            """);
        var page = await context.NewPageAsync();
        await page.GotoAsync($"/{clock}-age?update=1");
        await page.WaitForFunctionAsync("() => !document.documentElement.hasAttribute('data-initial-view') && document.querySelector('.bioageform')?.classList.contains('bioage-biomarker-entry-ready')");
        return page;
    }

    [Theory]
    [InlineData("pheno")]
    [InlineData("bortz")]
    public async Task ComparisonTyping_KeepsNodesAndAvoidsPresentationLayoutReads(string clock)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, ReducedMotion = ReducedMotion.NoPreference
        });
        var page = await OpenAsync(context, clock);
        await page.Locator("#glucose").FillAsync("90");
        await WaitForFiniteAnimationsAsync(page);
        await page.EvaluateAsync("""
            () => {
                window.comparisonReads = 0;
                const width = Object.getOwnPropertyDescriptor(HTMLElement.prototype, 'offsetWidth');
                Object.defineProperty(HTMLElement.prototype, 'offsetWidth', {...width, get() {
                    if (this.matches('.bioage-input-comparison-chip,.bioage-biomarker-progress')) window.comparisonReads++;
                    return width.get.call(this);
                }});
                const other = document.querySelector('[data-bioage-comparison-for="glucose"]');
                window.otherComparisonNodes = [...other.childNodes];
            }
            """);
        await page.Locator("#wbc").PressSequentiallyAsync("5,9");
        await WaitForFiniteAnimationsAsync(page);
        Assert.Equal(0, await page.EvaluateAsync<int>("() => window.comparisonReads"));
        Assert.True(await page.EvaluateAsync<bool>("""
            () => {
                const chip = document.querySelector('[data-bioage-comparison-for="wbc"]');
                const children = [...chip.childNodes];
                document.querySelector('#wbc').dispatchEvent(new Event('input', {bubbles:true}));
                return children.every((child, i) => child === chip.childNodes[i])
                    && window.otherComparisonNodes.every((child, i) => child === document.querySelector('[data-bioage-comparison-for="glucose"]').childNodes[i]);
            }
            """));
        await Assertions.Expect(page.Locator("[data-bioage-comparison-for='wbc'] .bioage-input-comparison-chip__previous")).ToHaveTextAsync("6.54");
        await page.Locator("#wbc").FillAsync("-5,9");
        // Deltas of ten or more retain the existing one-decimal display rule.
        await Assertions.Expect(page.Locator("[data-bioage-comparison-for='wbc'] .bioage-input-comparison-chip__text")).ToHaveTextAsync("12.4 lower");
        await page.Locator("#wbc").FillAsync("");
        await Assertions.Expect(page.Locator("[data-bioage-comparison-for='wbc']")).ToBeHiddenAsync();
        await page.Locator("#wbc").FillAsync("6.54");
        await Assertions.Expect(page.Locator("[data-bioage-comparison-for='wbc']")).ToHaveAttributeAsync("aria-label", "same as last; last 6.54");
        await page.Locator("#glucoseUnit").SelectOptionAsync("18.016");
        await page.Locator("#glucose").FillAsync("90,08");
        await Assertions.Expect(page.Locator("[data-bioage-comparison-for='glucose'] .bioage-input-comparison-chip__previous")).ToHaveTextAsync("91.88");
        await Assertions.Expect(page.Locator("[data-bioage-comparison-for='glucose'] .bioage-input-comparison-chip__text")).ToHaveTextAsync("1.8 lower");
        await page.Locator("#glucoseUnit").SelectOptionAsync("1");
        await page.Locator("#glucose").FillAsync("5");
        await Assertions.Expect(page.Locator("[data-bioage-comparison-for='glucose']")).ToHaveAttributeAsync("aria-label", "0.1 lower; last 5.1");
    }

    [Theory]
    [InlineData("pheno", 320, "light")]
    [InlineData("pheno", 1440, "dark")]
    [InlineData("bortz", 320, "dark")]
    [InlineData("bortz", 1440, "light")]
    public async Task Comparisons_FitBelowIntactMeasurementsWithEnlargedText(string clock, int width, string theme)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 }, ReducedMotion = ReducedMotion.Reduce,
            ColorScheme = theme == "dark" ? ColorScheme.Dark : ColorScheme.Light
        });
        var page = await OpenAsync(context, clock);
        await page.EvaluateAsync("() => document.documentElement.style.fontSize = '200%'");
        if (clock == "bortz")
        {
            await FlowActionDockBrowserTests.FillBortzBiomarkersAsync(page);
        }
        else
        {
            await FlowActionDockBrowserTests.FillPhenoBiomarkersAsync(page);
        }
        await page.EvaluateAsync("() => document.fonts.ready");
        Assert.Equal(clock == "pheno" ? 9 : 22, await page.Locator(".bioage-input-comparison-chip:visible").CountAsync());
        Assert.True(await page.EvaluateAsync<bool>("""
            () => [...document.querySelectorAll('.bioage-input-comparison-chip:not([hidden])')].every(chip => {
                const input = document.getElementById(chip.dataset.bioageComparisonFor);
                const group = input.closest('.input-group');
                const row = input.closest('.biomarker-card');
                const cr = chip.getBoundingClientRect(), gr = group.getBoundingClientRect(), rr = row.getBoundingClientRect();
                return !group.contains(chip) && getComputedStyle(group).overflow === 'hidden'
                    && cr.top >= gr.bottom && cr.bottom <= rr.bottom + 1
                    && cr.left >= rr.left && cr.right <= rr.right + 1
                    && chip.scrollWidth <= chip.clientWidth + 1 && chip.scrollHeight <= chip.clientHeight + 1;
            })
            """));
    }

    [Theory]
    [InlineData("pheno", 1440, 900, "light")]
    [InlineData("bortz", 390, 844, "dark")]
    // Above the mobile dock breakpoint but below the default Back-first desktop row.
    [InlineData("pheno", 765, 3600, "dark")]
    public async Task UpdateSheet_OpensWithTheAthleteAndBackLeadsEachFoot(string clock, int width, int height, string theme)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height }, ReducedMotion = ReducedMotion.Reduce,
            ColorScheme = theme == "dark" ? ColorScheme.Dark : ColorScheme.Light
        });
        var page = await OpenAsync(context, clock,
            "DisplayName:'  Public Name  ',ProfilePicThumb:'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=',");
        await page.WaitForFunctionAsync("() => document.querySelector('.bioage-update-portrait-image')?.naturalWidth > 0");

        // Head: the card's first row carries the athlete's own portrait beside
        // the name and the instruction line, and the count follows under it.
        Assert.Equal(new[] { 1, 1, 1, 1, 1 }, await page.EvaluateAsync<int[]>("""
            () => {
                const form = document.querySelector('form.bioageform'), head = form.querySelector('.bioage-update-head');
                const portrait = head?.querySelector('.bioage-update-portrait-image'), title = head?.querySelector('#mainPageTitleH2');
                const lines = head?.querySelector('#mainInstructions'), count = form.querySelector('.bioage-biomarker-progress');
                if (!head || !portrait || !title || !lines || !count) return [0, 0, 0, 0, 0];
                const f = form.getBoundingClientRect(), h = head.getBoundingClientRect(), p = portrait.getBoundingClientRect(), t = title.getBoundingClientRect();
                return [
                    +(form.firstElementChild === head && title.textContent === 'Public Name'),
                    +(h.left >= f.left - 1 && h.right <= f.right + 1 && h.top >= f.top - 1),
                    +(p.right <= t.left && Math.abs(p.top - t.top) < 12),
                    +(count.getBoundingClientRect().top >= h.bottom - 1),
                    +portrait.currentSrc.startsWith('data:image/png')
                ];
            }
            """));

        var foot = """
            ([selector, cardSelector]) => {
                const stack = document.querySelector(selector), card = document.querySelector(cardSelector);
                const back = stack?.querySelector('.back-button'), next = [...(stack?.children || [])].find(child => child.matches('.option-button:not(.back-button)'));
                if (!stack || !back || !next) return [0, 0];
                const s = stack.getBoundingClientRect(), b = back.getBoundingClientRect(), n = next.getBoundingClientRect(), c = card.getBoundingClientRect();
                const pinned = !stack.classList.contains('flow-action-stack--docked') || innerWidth <= 760
                    || (Math.abs(s.left - c.left) <= 1 && Math.abs(s.right - c.right) <= 1);
                return [+(b.right <= n.left && b.left - s.left < s.width / 4), +pinned];
            }
            """;
        async Task CheckActionsAsync(string selector, string card, string primary)
        {
            var actions = page.Locator(selector);
            if (width == 765)
                await Assertions.Expect(page.Locator($"{selector}:not(.flow-action-stack--docked)")).ToBeVisibleAsync();
            Assert.Equal(new[] { 1, 1 }, await page.EvaluateAsync<int[]>(foot, new[] { selector, card }));
            await actions.Locator(".back-button").PressAsync("Tab");
            await Assertions.Expect(page.Locator(primary)).ToBeFocusedAsync();
        }

        await page.Locator("#albumin").FillAsync("4.1");
        await CheckActionsAsync("#lwcStepTwoActions", "form.bioageform", "#calculateBioageButton");
        await page.Locator("#calculateBioageButton").ClickAsync();
        await Assertions.Expect(page.Locator($"#{clock}AgeResult.show")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#continueButton")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator(".bioage-biomarker-progress")).ToHaveTextAsync("1 new biomarker");
        await CheckActionsAsync(clock == "pheno" ? ".phenoage-result-actions" : ".bioage-result-actions",
            $"#{clock}AgeResult", "#continueButton");
    }

    [Fact]
    public async Task EnlargedUpdate_KeepsActionsAndPartialCountsInsideTheirCards()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 768, Height = 1024 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await OpenAsync(context, "bortz");
        await page.EvaluateAsync("() => document.documentElement.style.fontSize = '200%'");
        await page.Locator("#albumin").FillAsync("4.1");
        await Assertions.Expect(page.Locator("#lwcStepTwoActions.flow-action-stack--docked")).ToBeVisibleAsync();
        await page.EvaluateAsync("() => document.fonts.ready");
        Assert.True(await page.Locator("#lwcStepTwoActions").EvaluateAsync<bool>("""
            row => row.scrollWidth <= row.clientWidth + 1 && [...row.children].every(button =>
                button.getBoundingClientRect().right <= row.getBoundingClientRect().right + 1)
            """));

        // A lift can repeatedly lose and regain hover at the button's lower edge.
        var review = page.Locator("#calculateBioageButton");
        var top = await review.EvaluateAsync<double>("e => e.getBoundingClientRect().top");
        await review.HoverAsync();
        Assert.Equal(top, await review.EvaluateAsync<double>("e => e.getBoundingClientRect().top"), 1);
        await review.ClickAsync();
        await Assertions.Expect(page.Locator(".bioage-partial-review")).ToContainTextAsync("1 measurement");
        await page.SetViewportSizeAsync(320, 568);
        await Assertions.Expect(page.Locator(".bioage-clock-coverage")).ToHaveCountAsync(2);
        Assert.True(await page.Locator(".bioage-partial-review").EvaluateAsync<bool>("""
            review => [review, ...review.querySelectorAll('.bioage-clock-coverage')].every(row =>
                row.scrollWidth <= row.clientWidth + 1 && row.scrollHeight <= row.clientHeight + 1)
            """));
    }
}
