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
                    foreach (var delta in condition.BoundaryOffsets)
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
                        Columns("flow", down, 1, 4);
                        Columns("map", down, 1, 2);
                        Columns("duel", width <= 26 * fontSize, 1, 3);
                        Columns("portrait", width <= 18 * fontSize, 1, 3);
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

    [Theory]
    [InlineData(390, "/about")]
    [InlineData(1440, null)]
    public async Task ReturnBoard_BelongsOnlyToTheRulesetHistoryEntry(int width, string? referrer)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 900 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        const string board = "/league/pheno";
        var emblem = page.Locator(".rs-return");
        var next = page.Locator("#where-to-go-next + ul a[href^='/leaderboard'], #where-to-go-next + ul a[href='/league/pheno']");
        await page.GotoAsync("/ruleset", new() { Referer = new Uri(App.BaseAddress, board).AbsoluteUri });
        await Assertions.Expect(emblem).ToHaveAttributeAsync("href", board);
        await page.ReloadAsync();
        await Assertions.Expect(next).ToHaveAttributeAsync("href", board);
        await page.GotoAsync("/about");
        await page.GoBackAsync();
        await Assertions.Expect(emblem).ToHaveAttributeAsync("href", board);
        await page.GotoAsync("/about");
        await page.GotoAsync("/ruleset", new() { Referer = referrer is null ? null : new Uri(App.BaseAddress, referrer).AbsoluteUri });
        await Assertions.Expect(next).ToHaveAttributeAsync("href", "/leaderboard");
        await Assertions.Expect(emblem).ToHaveCountAsync(0);

        var invalid = width == 390 ? "/flag/not-a-real-flag" : "/league/gen-x/not-a-board";
        await page.GotoAsync("/ruleset?invalid", new() { Referer = new Uri(App.BaseAddress, invalid).AbsoluteUri });
        await Assertions.Expect(emblem).ToHaveCountAsync(0);
        await Assertions.Expect(next).ToHaveAttributeAsync("href", "/leaderboard");
    }

    [Fact]
    public async Task ReturnBoard_KeepsTheRankFragmentAndPlaceAfterALeagueDetour()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        const string board = "/league/gen-x#rank-7";
        await NavigateAndSettleAsync(page, board);
        await page.WaitForFunctionAsync("() => document.querySelector('#leaderboardStatus')?.textContent === 'Leaderboard loaded.'");
        var rules = page.Locator(".leaderboard-rules-link[href='/ruleset#point-system-ranking']");
        await page.EvaluateAsync("() => scrollTo({ top: 1400, behavior: 'instant' })");
        await rules.FocusAsync();
        var position = await page.EvaluateAsync<double>("scrollY");
        Assert.True(position > 500);
        await rules.PressAsync("Enter");
        var emblem = page.GetByRole(AriaRole.Link, new() { Name = "Gen X League", Exact = true }).And(page.Locator(".rs-return"));
        await Assertions.Expect(emblem).ToHaveAttributeAsync("href", board);
        await Assertions.Expect(page.Locator(".ruleset-next a").Last).ToHaveAttributeAsync("href", board);

        await page.SetViewportSizeAsync(320, 640);
        await page.EvaluateAsync("() => document.documentElement.style.fontSize = '200%'");
        await Assertions.Expect(page.Locator(".documentation-nav-current-text")).ToHaveTextAsync("Point system (ranking)");
        Assert.True(await emblem.EvaluateAsync<bool>("""
            link => {
                const label = document.querySelector('.documentation-nav-current-text');
                const badge = link.querySelector('.rs-return-badge').getBoundingClientRect();
                const icon = link.getBoundingClientRect();
                const toggle = document.querySelector('.documentation-nav-toggle-icon').getBoundingClientRect();
                return label.clientWidth > 0 && label.scrollWidth <= label.clientWidth + 1 &&
                    label.getBoundingClientRect().right <= icon.left && badge.width < icon.width &&
                    badge.right < toggle.left && document.elementFromPoint(icon.x + icon.width / 2, icon.y + icon.height / 2).closest('a') === link;
            }
            """));
        await page.EvaluateAsync("() => document.documentElement.style.removeProperty('font-size')");
        await page.SetViewportSizeAsync(390, 844);
        await page.Locator(".rs-board[href='/league/millennials']").ClickAsync();
        await page.WaitForURLAsync("**/league/millennials");
        await page.GoBackAsync();
        await emblem.ClickAsync();
        await page.WaitForURLAsync("**" + board);
        await page.WaitForFunctionAsync("() => document.querySelector('#leaderboardStatus')?.textContent === 'Leaderboard loaded.'");
        await page.WaitForFunctionAsync("position => Math.abs(scrollY - position) <= 3", position);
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
        var standings = new System.Collections.Concurrent.ConcurrentQueue<string>();
        page.Request += (_, request) =>
        {
            if (request.Url.StartsWith("https://github.com/user-attachments/", StringComparison.Ordinal))
                remotePictures.Enqueue(request.Url);
            if (new Uri(request.Url).AbsolutePath == "/api/data/standings")
                standings.Enqueue(request.Url);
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
            "How to optimize test submissions for LWC ranking?|Multiple Submissions|Potentially higher ranking but more effort and possible lab costs|VS|Single Strategic Submission|Cost-effective and manageable but may miss optimal results",
            "LWC Prize Money Distribution|Bitcoin Donations Received|Donation Allocation|Organizational Costs Covered|Prize Money Pool Funded|Wallet Setup Assistance|Payouts in mid-January",
            "Registration Process for Longevity World Cup|Play the game|I'm new here",
            "Biomarkers for PhenoAge Calculation|Glucose|Blood Sugar|MCV|Average Red Blood Cell Size|CRP|C-Reactive Protein|hs-CRP|Lymphocyte Percentage|Lymphocyte %|WBC Count|White Blood Cell Count|Leukocyte Count|ALP|Alkaline Phosphatase|Alk Phos|Albumin|Serum Albumin|Creatinine|Serum Creatinine|RDW|RDW-CV",
            "Compare biological age reduction|Is there a tie?|Older wins|Same birth date? Sort by name",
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
        Assert.Empty(standings);

        // The links come from matching individual mentions in the generated rules.
        Assert.Equal(new[]
        {
            "/league/amateur", "/leaderboard?filters=professional",
            "/league/silent-generation", "/league/baby-boomers", "/league/gen-x", "/league/millennials", "/league/gen-z", "/league/gen-alpha",
            "/leaderboard", "/play", "/play", "/pheno-age", "/bortz-age", "/leaderboard", "/rejuvenation-olympics", "/select-athlete"
        }, await page.Locator("""
            .rs-track > strong > a:has(.rs-emblem), .rs-boards a[aria-label], #prizes-and-payouts-body a[href^='/'],
            .ruleset-faq a[href^='/']
            """).EvaluateAllAsync<string[]>("links => links.map(a => a.getAttribute('href'))"));
        await Assertions.Expect(page.Locator(".rs-figure-link > .ruleset-figure--steps")).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator("#prizes-and-payouts-body a[href='/leaderboard']")).ToHaveTextAsync("Ultimate League");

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
    [InlineData(1440, ColorScheme.Light)]
    [InlineData(1440, ColorScheme.Dark)]
    [InlineData(390, ColorScheme.Dark)]
    public async Task Diagrams_ReadInThePagesOwnPlainLanguage(int width, ColorScheme theme)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 900 }, ColorScheme = theme,
            IsMobile = width < 600, HasTouch = width < 600, ReducedMotion = ReducedMotion.NoPreference
        });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/ruleset");
        await page.EvaluateAsync("() => document.querySelectorAll('.ruleset-faq-answer').forEach(answer => answer.removeAttribute('hidden'))");

        // Reaching each diagram plays nothing: no token, no hop, no pop.
        foreach (var figure in await page.Locator(".ruleset-figure").AllAsync())
        {
            await figure.EvaluateAsync("""
                figure => new Promise(resolve => {
                    figure.scrollIntoView({ block: 'center', behavior: 'instant' });
                    const observer = new IntersectionObserver(entries => {
                        if (entries.some(entry => entry.isIntersecting)) {
                            observer.disconnect();
                            requestAnimationFrame(() => requestAnimationFrame(resolve));
                        }
                    });
                    observer.observe(figure);
                })
                """);
            Assert.Equal(0, await figure.EvaluateAsync<int>("figure => figure.getAnimations({ subtree: true }).length + figure.querySelectorAll('.rf-token').length"));
        }
        Assert.Null(await page.EvaluateAsync<string?>("localStorage.getItem('lwc-ruleset-figures-seen')"));

        var problems = await page.EvaluateAsync<string[]>("""
            () => {
                const issues = [];
                const box = element => element.getBoundingClientRect();
                const style = element => getComputedStyle(element);

                // Every name band reads from the start edge, like the page around it.
                for (const head of document.querySelectorAll('.rf-title, .rf-hub'))
                    if (!['start', 'left'].includes(style(head).textAlign)) issues.push(`"${head.textContent.trim()}" is ${style(head).textAlign}`);

                // One tile for every mark: the same square, with corners, not a disc.
                const marks = [...document.querySelectorAll('.rf-medal, .rf-coin')];
                const sizes = new Set(marks.map(mark => `${Math.round(box(mark).width)}x${Math.round(box(mark).height)}`));
                if (sizes.size !== 1) issues.push(`marks come in ${[...sizes].join(', ')}`);
                for (const mark of marks) {
                    if (parseFloat(style(mark).borderTopLeftRadius) >= box(mark).width / 4) issues.push('a mark is a disc');
                    if (style(mark).backgroundImage !== 'none') issues.push('a mark is painted with a gradient');
                }

                // Contenders sit on straight halves, and the word between them stays small.
                for (const side of document.querySelectorAll('.rf-side')) {
                    const before = getComputedStyle(side, '::before');
                    if (before.content !== 'none' && before.clipPath !== 'none') issues.push('a contender is cut by a bolt');
                    if (!['start', 'left'].includes(style(side).textAlign)) issues.push('a contender is centred');
                }
                for (const word of document.querySelectorAll('.rf-versus span'))
                    if (parseFloat(style(word).fontSize) > parseFloat(style(document.body).fontSize)) issues.push('VS is louder than the text');

                // The money's steps share one row on a full plate and one column on a narrow one.
                const coins = [...document.querySelectorAll('.ruleset-figure--money .rf-coin')].map(box);
                const rows = new Set(coins.map(coin => Math.round(coin.top)));
                const columns = new Set(coins.map(coin => Math.round(coin.left)));
                if (rows.size !== 1 && columns.size !== 1) issues.push('the money steps zigzag');

                // Each tile joins the same line under the hub, even after the map stacks.
                const hub = box(document.querySelector('.rf-hub'));
                const leaves = document.querySelectorAll('.rf-leaf');
                const joints = [];
                let connectedTo = hub.bottom;
                for (const leaf of leaves) {
                    const bounds = box(leaf);
                    const chip = box(leaf.querySelector('.rf-chip'));
                    const tile = box(leaf.querySelector('svg'));
                    const wire = getComputedStyle(leaf, '::before');
                    const trunk = getComputedStyle(leaf, '::after');
                    if (trunk.content !== 'none') {
                        if (Math.abs(bounds.top - connectedTo) > 1) issues.push('gap in biomarker line');
                        connectedTo = bounds.top + parseFloat(trunk.height);
                        joints.push(bounds.left + parseFloat(trunk.left) + parseFloat(trunk.width) / 2);
                    }
                    if (wire.content === 'none' || !parseFloat(wire.width) || !parseFloat(wire.height)) {
                        issues.push(`Missing branch for ${leaf.textContent}`);
                    } else {
                        const x = bounds.left + parseFloat(wire.left);
                        const end = x + parseFloat(wire.width);
                        if (Math.abs(end - tile.left) <= 1) joints.push(x);
                        else if (Math.abs(x - tile.right) <= 1) joints.push(end);
                        else if (Math.abs((x + end) - (tile.left + tile.right)) <= 2 && Math.abs(bounds.top + parseFloat(wire.height) - tile.top) <= 1)
                            joints.push((x + end) / 2);
                        else issues.push(`Detached branch for ${leaf.textContent}`);
                    }
                    if (leaf.matches(':last-child') && connectedTo < bounds.top + parseFloat(wire.top) - 1)
                        issues.push('line ends before the last tile');
                    for (const alias of leaf.querySelectorAll('.rf-alias'))
                        if (box(alias).top < chip.bottom - 1) issues.push(`"${alias.textContent}" rides beside its name`);
                }
                if (leaves.length !== 9 || !joints.length || Math.max(...joints) - Math.min(...joints) > 1 || joints[0] < hub.left || joints[0] > hub.right)
                    issues.push(`Biomarkers do not share one line: ${joints}`);
                return issues;
            }
            """);
        Assert.True(problems.Length == 0, $"{width}px / {theme}: {string.Join("; ", problems)}");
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
            ["CRP"] = "C-Reactive Protein (CRP or hs-CRP)", ["Lymphocyte Percentage"] = "Lymphocyte Percentage (Lymphocyte %)",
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
        if (width == 320 && textPercent == 200)
        {
            // A non-overlay scrollbar can take another 15px out of this viewport.
            await page.SetViewportSizeAsync(width - 15, 900);
            Assert.True(await page.Locator(".ruleset-figure--steps").EvaluateAsync<bool>("""
                figure => {
                    const link = figure.closest('a');
                    const title = figure.querySelector('.rf-title');
                    return title.scrollWidth <= title.clientWidth + 1 && figure.scrollWidth <= figure.clientWidth + 1 &&
                        link.clientWidth >= figure.offsetWidth;
                }
                """));
        }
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
