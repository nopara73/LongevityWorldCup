using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed class RulesetFiguresBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    /// <summary>Crosses every ruleset-figure container boundary in both directions on the rendered figures.</summary>
    internal static async Task AssertContainerBoundariesAsync(IPage page, ResponsiveContainerCondition[] conditions)
    {
        Assert.Equal(new[] { 18d, 26d, 42d }, conditions.Select(condition => condition.Value).Order());
        var wasReduced = await page.EvaluateAsync<bool>("() => matchMedia('(prefers-reduced-motion: reduce)').matches");
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
        try
        {
            await page.SetViewportSizeAsync(1920, 900);
            await NavigateAndSettleAsync(page, "/ruleset");
            await page.EvaluateAsync("() => document.querySelectorAll('.ruleset-faq-answer').forEach(answer => answer.removeAttribute('hidden'))");
            foreach (var fontSize in new[] { 16, 32 })
            {
                await page.EvaluateAsync("size => document.documentElement.style.fontSize = size + 'px'", fontSize);
                foreach (var condition in conditions)
                {
                    Assert.Equal("ruleset-figure", condition.Name);
                    Assert.Equal("max", condition.Bound);
                    Assert.Equal("rem", condition.Unit);
                    foreach (var delta in new[] { -1, 0, 1, 0, -1 })
                    {
                        var width = condition.Value * fontSize + delta;
                        var result = await page.EvaluateAsync<JsonElement>("""
                            async width => {
                                const figures = [...document.querySelectorAll('.ruleset-figure')];
                                for (const figure of figures) Object.assign(figure.style, { boxSizing: 'content-box', inlineSize: `${width}px`, maxInlineSize: 'none' });
                                await document.fonts.ready;
                                await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                                const columns = selector => getComputedStyle(document.querySelector(selector)).gridTemplateColumns.split(' ').length;
                                return {
                                    widths: figures.map(figure => parseFloat(getComputedStyle(figure).width)),
                                    line: columns('.ruleset-figure--money .rf-line'), steps: columns('.ruleset-figure--steps .rf-line'), flow: columns('.rf-flow'),
                                    medal: document.querySelector('.rf-medal').getBoundingClientRect().width,
                                    duel: columns('.rf-duel'), map: columns('.rf-map'), portrait: columns('.rf-portrait')
                                };
                            }
                            """, width);
                        var scenario = $"{condition.Value}rem at {width}px, {fontSize}px text";
                        Assert.All(result.GetProperty("widths").EnumerateArray(), item => Assert.Equal(width, item.GetDouble(), 1));
                        void Columns(string part, bool narrow, int below, int above) => Assert.True(
                            result.GetProperty(part).GetInt32() == (narrow ? below : above), $"{scenario}: {part} has {result.GetProperty(part)} columns.");
                        var down = width <= 42 * fontSize;
                        Columns("line", down, 1, 6);
                        Columns("steps", down, 1, 2);
                        Columns("flow", down, 2, 6);
                        Assert.Equal((width <= 26 * fontSize ? 5 : 7) * fontSize, result.GetProperty("medal").GetDouble(), 1);
                        var stacked = width <= 18 * fontSize;
                        Columns("duel", stacked, 1, 3);
                        Columns("map", stacked, 2, 3);
                        Columns("portrait", stacked, 1, 3);
                        var problems = await FindClippedWordsAsync(page);
                        Assert.True(problems.Length == 0, $"{scenario}: {string.Join("; ", problems)}");
                    }
                }
            }
        }
        finally
        {
            await page.EvaluateAsync("() => document.documentElement.style.removeProperty('font-size')");
            await page.EmulateMediaAsync(new() { ReducedMotion = wasReduced ? ReducedMotion.Reduce : ReducedMotion.NoPreference });
        }
    }

    [Fact]
    public async Task EveryDiagramOfTheRuleset_IsDrawnWithItsOwnNameAndWords()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1440, Height = 900 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        var remotePictures = new System.Collections.Concurrent.ConcurrentQueue<string>();
        page.Request += (_, request) =>
        {
            if (request.Url.StartsWith("https://github.com/user-attachments/", StringComparison.Ordinal))
                remotePictures.Enqueue(request.Url);
        };
        await NavigateAndSettleAsync(page, "/ruleset");

        var markdown = await File.ReadAllTextAsync(Path.Combine(FindRepositoryRoot(), "LongevityWorldCup.Documentation", "Ruleset.md"));
        var names = Regex.Matches(markdown, @"!\[(?<alt>[^\]]+)\]\(").Select(match => match.Groups["alt"].Value).ToArray();
        Assert.Equal(7, names.Length);
        Assert.Equal(0, await page.Locator(".documentation-document img").CountAsync());
        Assert.Equal(names, await page.Locator(".ruleset-figure").EvaluateAllAsync<string[]>("figures => figures.map(figure => figure.getAttribute('aria-label'))"));
        Assert.Equal(new[]
        {
            "Season Duration|Defines competition cycle|VS|Test Validity|Specifies test acceptance",
            "How to optimize test submissions for LWC2025 ranking?|Multiple Submissions|Potentially higher ranking but increased cost and effort|VS|Single Strategic Submission|Cost-effective and manageable but may miss optimal results",
            "LWC2025 Prize Money Distribution|Bitcoin Donations Received|Donation Allocation|Organizational Costs Covered|Prize Money Pool Funded|Payouts in January|Wallet Setup Assistance",
            "Registration Process for Longevity World Cup|Visit Website|Follow Instructions",
            "Biomarkers for PhenoAge Calculation|Glucose|Blood Sugar|MCV|Average Red Blood Cell Size|CRP|CRP|hs-CRP|Lymphocyte Percentage|Lymphocyte %|Absolute Lymphocyte Count|WBC Count|WBC Count|Leukocyte Count|ALP|Alkaline Phosphatase|Alk Phos|Albumin|Serum Albumin|Creatinine|Serum Creatinine|RDW|RDW-CV",
            "Consider PhenoAge|Is there a tie?|Consider Age|Is there still a tie?|Alphabetical Order|Declare Winner",
            "Profile Picture Compliance|Editing Freedom|Personal Image"
        }, await page.Locator(".ruleset-figure").EvaluateAllAsync<string[]>("""
            figures => figures.map(figure => {
                const words = [];
                const walker = document.createTreeWalker(figure, NodeFilter.SHOW_TEXT);
                while (walker.nextNode()) if (walker.currentNode.data.trim()) words.push(walker.currentNode.data.trim());
                return words.join('|');
            })
            """));

        await page.Locator(".documentation-next").ScrollIntoViewIfNeededAsync();
        Assert.Empty(remotePictures);

        // Sample the two closed pieces of the pie in its own SVG coordinates.
        var costShare = await page.Locator(".ruleset-figure--money .rf-green svg").EvaluateAsync<double>("""
            svg => {
                const [pool, costs] = svg.querySelectorAll('path');
                let poolArea = 0, costArea = 0;
                for (let y = 0.5; y < 48; y++) for (let x = 0.5; x < 48; x++) {
                    const point = new DOMPoint(x, y);
                    if (pool.isPointInFill(point)) poolArea++;
                    if (costs.isPointInFill(point)) costArea++;
                }
                return costArea / (poolArea + costArea);
            }
            """);
        Assert.InRange(costShare, 0.09, 0.11);
    }

    [Theory]
    [InlineData(ReducedMotion.NoPreference, 1440, 900, 100)]
    [InlineData(ReducedMotion.NoPreference, 320, 640, 200)]
    [InlineData(ReducedMotion.Reduce, 1440, 900, 100)]
    public async Task PrizeMoneyToken_MeasuresBeforePlaybackAndRunsOnce(ReducedMotion motion, int width, int height, int textPercent)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height }, ReducedMotion = motion
        });
        await context.AddInitScriptAsync("""
            window.moneyPlayback = { tokens: 0, coins: 0, readsDuringPlayback: 0 };
            const animate = Element.prototype.animate;
            Element.prototype.animate = function (...args) {
                if (this.closest('.ruleset-figure--money')) {
                    if (this.matches('.rf-token')) window.moneyPlayback.tokens++;
                    if (this.matches('.rf-coin')) window.moneyPlayback.coins++;
                }
                return animate.apply(this, args);
            };
            const bounds = Element.prototype.getBoundingClientRect;
            Element.prototype.getBoundingClientRect = function () {
                if (this.matches('.rf-coin') && this.closest('.ruleset-figure--money')?.querySelector('.rf-token'))
                    window.moneyPlayback.readsDuringPlayback++;
                return bounds.call(this);
            };
            """);
        var page = await context.NewPageAsync();
        for (var visit = 0; visit < 2; visit++)
        {
            await NavigateAndSettleAsync(page, "/ruleset");
            var figure = page.Locator(".ruleset-figure--money");
            await page.EvaluateAsync("percent => document.documentElement.style.fontSize = percent + '%'", textPercent);
            var firstCoin = figure.Locator(".rf-coin").First;
            await firstCoin.EvaluateAsync("el => el.scrollIntoView({ block: 'center', behavior: 'instant' })");
            await firstCoin.EvaluateAsync("""
                el => new Promise(resolve => {
                    const observer = new IntersectionObserver(entries => {
                        if (entries.some(e => e.isIntersecting)) {
                            observer.disconnect();
                            requestAnimationFrame(() => requestAnimationFrame(resolve));
                        }
                    });
                    observer.observe(el);
                })
                """);
            var plays = visit == 0 && motion == ReducedMotion.NoPreference;
            var playback = await page.EvaluateAsync<JsonElement>("window.moneyPlayback");
            Assert.Equal(plays ? 1 : 0, playback.GetProperty("tokens").GetInt32());
            Assert.Equal(plays ? 6 : 0, playback.GetProperty("coins").GetInt32());
            Assert.Equal(0, playback.GetProperty("readsDuringPlayback").GetInt32());
            await page.WaitForFunctionAsync("""
                () => {
                    const figure = document.querySelector('.ruleset-figure--money');
                    return !figure.querySelector('.rf-token') && figure.getAnimations({subtree:true}).length === 0;
                }
                """, options: new() { Timeout = 3000 });
            if (motion == ReducedMotion.Reduce)
                Assert.Null(await page.EvaluateAsync<string?>("localStorage.getItem('lwc-ruleset-figures-seen')"));
        }
    }

    [Fact]
    public async Task BiomarkerListAndDiagram_LightTheSameMarker()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1440, Height = 1200 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/ruleset");
        await page.Locator("#from-which-biomarkers-can-i-calculate-my-pheno-age ~ .ruleset-faq-toggle").ClickAsync();
        var expected = new Dictionary<string, string>
        {
            ["Glucose"] = "Glucose (Blood Sugar)", ["MCV"] = "Mean Corpuscular Volume (MCV or Average Red Blood Cell Size)",
            ["CRP"] = "C-Reactive Protein (CRP or hs-CRP)", ["Lymphocyte Percentage"] = "Lymphocyte Percentage (Lymphocyte % or Absolute Lymphocyte Count)",
            ["WBC Count"] = "White Blood Cell Count (WBC Count, Leukocyte Count)", ["ALP"] = "Alkaline Phosphatase (ALP, Alk Phos)",
            ["Albumin"] = "Albumin (Serum Albumin)", ["Creatinine"] = "Creatinine (Serum Creatinine)", ["RDW"] = "Red Cell Distribution Width (RDW, RDW-CV)"
        };
        var leaves = page.Locator(".rf-leaf");
        Assert.Equal(expected.Count, await leaves.CountAsync());
        for (var index = 0; index < expected.Count; index++)
        {
            var name = await leaves.Nth(index).Locator(".rf-chip").InnerTextAsync();
            await leaves.Nth(index).HoverAsync();
            Assert.Equal("none", await leaves.Nth(index).Locator(".rf-chip").EvaluateAsync<string>("chip => getComputedStyle(chip).transform"));
            await Assertions.Expect(page.Locator(".ruleset-term-list li.is-lit")).ToHaveTextAsync(expected[name]);
            await Assertions.Expect(page.Locator(".rf-leaf.is-lit .rf-chip")).ToHaveTextAsync(name);
            await page.Locator("#from-which-biomarkers-can-i-calculate-my-pheno-age-answer .ruleset-term-list li").Filter(new() { HasTextString = expected[name] }).First.HoverAsync();
            await Assertions.Expect(page.Locator(".rf-leaf.is-lit .rf-chip")).ToHaveTextAsync(name);
        }
        await page.Mouse.MoveAsync(2, 2);
        await Assertions.Expect(page.Locator(".is-lit")).ToHaveCountAsync(0);
    }

    [Theory]
    [InlineData(1440, 100, ColorScheme.Light)]
    [InlineData(820, 100, ColorScheme.Dark)]
    [InlineData(390, 100, ColorScheme.Light)]
    [InlineData(360, 100, ColorScheme.Light)]
    [InlineData(320, 100, ColorScheme.Dark)]
    [InlineData(320, 200, ColorScheme.Dark)]
    [InlineData(195, 100, ColorScheme.Light)]
    [InlineData(1440, 200, ColorScheme.Dark)]
    [InlineData(390, 200, ColorScheme.Light)]
    public async Task Figures_KeepEveryWordWholeAndInsideItsPlate(int width, int textPercent, ColorScheme theme)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 900 }, ColorScheme = theme,
            IsMobile = width < 600, HasTouch = width < 600, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/ruleset");
        await page.EvaluateAsync("percent => { document.documentElement.style.fontSize = `${percent}%`; document.querySelectorAll('.ruleset-faq-answer').forEach(answer => answer.removeAttribute('hidden')); }", textPercent);
        await page.EvaluateAsync("async () => { await document.fonts.ready; await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))); }");
        var problems = await FindClippedWordsAsync(page);
        Assert.True(problems.Length == 0, $"{width}px / {textPercent}% / {theme}: {string.Join("; ", problems)}");
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= innerWidth"));
    }

    /// <summary>Words that leave their plate, leave their box, break inside, or run over another word.</summary>
    private static Task<string[]> FindClippedWordsAsync(IPage page) => page.EvaluateAsync<string[]>("""
        () => {
            const problems = [];
            for (const figure of document.querySelectorAll('.ruleset-figure')) {
                const plate = figure.getBoundingClientRect();
                if (figure.scrollWidth > figure.clientWidth + 1) problems.push(`${figure.className} overflows by ${figure.scrollWidth - figure.clientWidth}px`);
                const words = [];
                const walker = document.createTreeWalker(figure, NodeFilter.SHOW_TEXT);
                while (walker.nextNode()) {
                    const text = walker.currentNode;
                    for (const match of text.data.matchAll(/\S+/g)) {
                        const range = document.createRange();
                        range.setStart(text, match.index);
                        range.setEnd(text, match.index + match[0].length);
                        const lines = [...range.getClientRects()].filter(rect => rect.width > 0);
                        // A hyphenated word may part at its own hyphen.
                        if (lines.length > 1 && !match[0].includes('-')) problems.push(`"${match[0]}" breaks in the middle`);
                        for (const rect of lines) {
                            if (rect.left < plate.left - 0.5 || rect.right > plate.right + 0.5) problems.push(`"${match[0]}" leaves its plate`);
                            const box = text.parentElement.closest('.rf-node, .rf-chip, .rf-hub, .rf-title');
                            const frame = box?.getBoundingClientRect();
                            if (frame && (rect.left < frame.left - 0.5 || rect.right > frame.right + 0.5 || rect.top < frame.top - 1 || rect.bottom > frame.bottom + 1)) problems.push(`"${match[0]}" leaves its box`);
                            words.push([match[0], rect]);
                        }
                    }
                }
                for (let i = 0; i < words.length; i++) for (let j = i + 1; j < words.length; j++) {
                    const [a, x] = words[i], [b, y] = words[j];
                    if (Math.min(x.right, y.right) - Math.max(x.left, y.left) > 1 && Math.min(x.bottom, y.bottom) - Math.max(x.top, y.top) > 4) problems.push(`"${a}" runs over "${b}"`);
                }
            }
            return [...new Set(problems)].slice(0, 8);
        }
        """);
}

public sealed class RulesetFiguresTests
{
    [Fact]
    public void UnknownPictures_StayPictures()
    {
        const string html = "<p>Text</p>\n<p><img src=\"https://github.com/user-attachments/assets/00000000-0000-0000-0000-000000000000\" alt=\"A new diagram\" /></p>";
        Assert.Equal(html, RulesetFigures.Draw(html));
    }

    [Fact]
    public void KnownPictures_KeepTheirEncodedName()
    {
        var name = WebUtility.HtmlEncode("Seasons \"and\" <tests>");
        var html = RulesetFigures.Draw($"<p><img src=\"https://github.com/user-attachments/assets/337ab8a6-935b-4986-8e63-28aa6f494582\" alt=\"{name}\" /></p>");
        Assert.StartsWith($"<figure class=\"ruleset-figure ruleset-figure--duel\" role=\"img\" aria-label=\"{name}\">", html);
        Assert.DoesNotContain("<img", html);
    }
}
