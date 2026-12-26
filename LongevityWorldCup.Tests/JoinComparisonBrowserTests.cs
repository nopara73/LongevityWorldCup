using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed class JoinComparisonBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    private static async Task OpenListsAsync(IPage page)
    {
        await NavigateAndSettleAsync(page, "/join");
        await page.WaitForFunctionAsync("() => !document.getElementById('joinGoProButton').disabled");
        foreach (var summary in await page.Locator(".play-join-biomarkers summary").AllAsync())
        {
            await summary.FocusAsync();
            await page.Keyboard.PressAsync("Enter");
        }
        await WaitForFiniteAnimationsAsync(page);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SharedMarkersHighlightTheirPairWithoutWeakeningEitherTrack(bool dark)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1440, Height = 900 },
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light
        });
        var page = await context.NewPageAsync();
        await OpenListsAsync(page);
        Assert.Equal(9, await page.Locator(".play-join-card:not(.play-join-card--pro) li[data-twin]").CountAsync());
        Assert.Equal(9, await page.Locator(".play-join-card--pro li[data-twin]").CountAsync());
        Assert.Equal(13, await page.Locator(".play-join-card--pro li:not([data-twin])").CountAsync());
        foreach (var item in await page.Locator(".play-join-card:not(.play-join-card--pro) li[data-twin]").AllAsync())
        {
            await item.HoverAsync();
            var key = await item.GetAttributeAsync("data-twin");
            await Assertions.Expect(page.Locator(".is-twin-lit")).ToHaveCountAsync(2);
            await Assertions.Expect(page.Locator($".is-twin-lit[data-twin='{key}']")).ToHaveCountAsync(2);
        }
        await WaitForFiniteAnimationsAsync(page);
        var iconContrast = await page.EvaluateAsync<double[]>("""
            () => {
                const luminance = color => {
                    const channels = color.match(/[\d.]+/g).slice(0, 3).map(Number).map(c => c / 255)
                        .map(c => c <= .04045 ? c / 12.92 : ((c + .055) / 1.055) ** 2.4);
                    return channels[0] * .2126 + channels[1] * .7152 + channels[2] * .0722;
                };
                return [...document.querySelectorAll('.play-join-card--pro li:not([data-twin]), .play-join-card--pro li.is-twin-lit')].map(item => {
                    const style = getComputedStyle(item, '::before');
                    const values = [luminance(style.color), luminance(style.backgroundColor)].sort((a, b) => b - a);
                    return (values[0] + .05) / (values[1] + .05);
                });
            }
            """);
        Assert.All(iconContrast, ratio => Assert.True(ratio >= 3, $"Comparison symbol contrast is {ratio:0.00}:1."));
        await page.Locator(".play-join-card .track-name").First.HoverAsync();
        await WaitForFiniteAnimationsAsync(page);
        await Assertions.Expect(page.Locator(".is-twin-lit")).ToHaveCountAsync(0);
        Assert.True(await page.Locator(".play-join-card").EvaluateAllAsync<bool>("""
            cards => cards.every(card => getComputedStyle(card).opacity === '1' && getComputedStyle(card).filter === 'none')
            """));
        var otherTransform = await page.Locator(".play-join-card--pro").EvaluateAsync<string>("card => getComputedStyle(card).transform");
        Assert.Contains(otherTransform, new[] { "none", "matrix(1, 0, 0, 1, 0, 0)" });
    }

    [Fact]
    public async Task ChecklistShortcutShowsWhatEachCollapsedTrackStillNeedsFromOneDraw()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, IsMobile = true, HasTouch = true,
            ColorScheme = ColorScheme.Dark, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/join");
        var shortcut = page.Locator("#joinCheckTest");
        var dialog = page.Locator("#joinChecklist");
        var results = page.Locator(".join-check-result:visible");
        await Assertions.Expect(results).ToHaveCountAsync(0);
        await shortcut.TapAsync();
        foreach (var marker in await dialog.GetByRole(AriaRole.Checkbox).AllAsync())
            await marker.CheckAsync();
        await dialog.Locator("[data-track=pro]").TapAsync();
        await page.SetViewportSizeAsync(844, 390);
        await dialog.GetByRole(AriaRole.Checkbox, new() { Name = "BUN" }).TapAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Done" }).TapAsync();
        await Assertions.Expect(page.Locator(".play-join-biomarkers details[open]")).ToHaveCountAsync(0);
        await Assertions.Expect(results).ToHaveTextAsync(["All checked", "12 missing"]);

        await page.SetViewportSizeAsync(320, 640);
        await page.AddStyleTagAsync(new() { Content = "html { font-size: 200% !important; }" });
        Assert.True(await page.Locator(".play-join-card").EvaluateAllAsync<bool>(
            "cards => cards.every(card => card.scrollWidth <= card.clientWidth + 1)"));
        await shortcut.TapAsync();
        await Assertions.Expect(dialog.Locator("[data-track=pro]")).ToHaveAttributeAsync("aria-pressed", "true");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Show missing" }).TapAsync();
        await Assertions.Expect(dialog.GetByRole(AriaRole.Checkbox)).ToHaveCountAsync(12);
        Assert.True(await dialog.EvaluateAsync<bool>("dialog => dialog.scrollWidth <= dialog.clientWidth + 1"));
        await dialog.GetByRole(AriaRole.Checkbox).Last.TapAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(shortcut).ToBeFocusedAsync();
        await Assertions.Expect(results).ToHaveTextAsync(["All checked", "11 missing"]);
        await shortcut.TapAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Clear all" }).TapAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Done" }).TapAsync();
        await Assertions.Expect(results).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task BloodTestChecklistTracksOneDrawAcrossBothListsAndKeepsKeyboardFocusOnMissingMarkers()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1280, Height = 800 }
        });
        var page = await context.NewPageAsync();
        await OpenListsAsync(page);
        var opener = page.Locator(".join-checklist-open").First;
        await opener.PressAsync("Enter");
        var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Blood test checklist" });
        var amateur = dialog.Locator("[data-track=amateur]");
        var pro = dialog.Locator("[data-track=pro]");
        var markers = dialog.GetByRole(AriaRole.Checkbox);
        var filter = dialog.Locator(".join-checklist-filter");
        await Assertions.Expect(markers).ToHaveCountAsync(9);
        await dialog.GetByLabel("Glucose (Blood Sugar)").CheckAsync();
        await pro.ClickAsync();
        await Assertions.Expect(markers).ToHaveCountAsync(22);
        await Assertions.Expect(dialog.GetByRole(AriaRole.Checkbox, new() { Name = "Glucose", Exact = true })).ToBeCheckedAsync();
        await dialog.GetByLabel("Neutrophils").CheckAsync();
        await Assertions.Expect(pro).ToContainTextAsync("2 / 22");
        await Assertions.Expect(amateur).ToContainTextAsync("1 / 9");

        await amateur.ClickAsync();
        await filter.ClickAsync();
        await Assertions.Expect(markers).ToHaveCountAsync(8);
        await markers.First.FocusAsync();
        for (var left = 8; left > 0; left--)
        {
            await Assertions.Expect(markers.First).ToBeFocusedAsync();
            await page.Keyboard.PressAsync("Space");
        }
        await Assertions.Expect(filter).ToBeFocusedAsync();
        await Assertions.Expect(dialog.GetByText("All biomarkers checked")).ToBeVisibleAsync();
        await Assertions.Expect(amateur).ToContainTextAsync("9 / 9");
        await Assertions.Expect(pro).ToContainTextAsync("10 / 22");
        await pro.ClickAsync();
        await Assertions.Expect(markers).ToHaveCountAsync(12);
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(opener).ToBeFocusedAsync();

        await page.Locator(".join-checklist-open").Last.ClickAsync();
        await Assertions.Expect(dialog.Locator("input:checked:visible")).ToHaveCountAsync(10);
        await dialog.GetByText("Clear all").ClickAsync();
        await Assertions.Expect(dialog.Locator("input:checked")).ToHaveCountAsync(0);
        await Assertions.Expect(amateur).ToContainTextAsync("0 / 9");
        await Assertions.Expect(pro).ToContainTextAsync("0 / 22");
    }

    [Fact]
    public async Task TouchComparisonSurvivesPointerReleaseAndClearsWhenItsListCloses()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, IsMobile = true, HasTouch = true,
            ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await OpenListsAsync(page);
        await page.Locator(".play-join-card--pro li[data-twin=alb]").TapAsync();
        await Assertions.Expect(page.Locator(".is-twin-lit[data-twin=alb]")).ToHaveCountAsync(2);
        await page.Locator(".play-join-card--pro summary").TapAsync();
        await Assertions.Expect(page.Locator(".is-twin-lit")).ToHaveCountAsync(0);
        await page.Locator("#joinTrackBackBtn").ClickAsync();
        await page.Locator("#newGameBtn").ClickAsync();
        await page.Locator(".play-join-card--pro summary").TapAsync();
        await page.Locator(".play-join-card--pro li[data-twin=crp]").TapAsync();
        await Assertions.Expect(page.Locator(".is-twin-lit[data-twin=crp]")).ToHaveCountAsync(2);

        // Back from the checklist must leave the previous Play panel usable.
        await page.Locator(".play-join-card--pro .join-checklist-open").TapAsync();
        await Assertions.Expect(page.Locator("#joinChecklist")).ToBeVisibleAsync();
        await page.GoBackAsync();
        await Assertions.Expect(page.Locator("#joinChecklist")).ToBeHiddenAsync();
        await page.Locator("#newGameBtn").TapAsync();
        await Assertions.Expect(page.Locator("#joinTrackPanel")).ToBeVisibleAsync();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task LabChecklistPrintsSelectedTracksInCalculatorGroupsOnOneSheet(bool amateur, bool pro)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 },
            ColorScheme = ColorScheme.Dark, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/join");
        var cards = page.Locator(".play-join-card");
        if (amateur) await cards.First.Locator("summary").ClickAsync();
        if (pro) await cards.Last.Locator("summary").ClickAsync();
        if (amateur && pro)
        {
            await cards.Last.Locator(".join-checklist-open").ClickAsync();
            await page.Locator("#joinChecklist input:visible").First.CheckAsync();
            await page.Locator(".join-checklist-filter").ClickAsync();
        }
        else if (amateur || pro)
        {
            await page.EvaluateAsync("() => Object.defineProperty(navigator, 'share', { value: undefined })");
            await page.Locator(".play-join-biomarkers-share:visible").First.ClickAsync();
            await Assertions.Expect(page.Locator(".lwc-share__copy")).ToBeVisibleAsync();
        }
        else
        {
            await page.Locator("#joinCheckTest").ClickAsync();
            await page.Locator("#joinChecklist input:visible").First.CheckAsync();
            await page.Locator(".join-checklist-done").ClickAsync();
            await Assertions.Expect(page.Locator(".join-check-result:visible")).ToHaveTextAsync(["8 missing", "21 missing"]);
        }

        var expected = new List<string> { "Longevity World Cup" };
        if (amateur || !pro) await AddTrackAsync(cards.First, "Amateur", 9, [0, 4, 6, 7, 8]);
        if (pro || !amateur) await AddTrackAsync(cards.Last, "Professional", 22, [0, 8, 12, 15, 19, 20]);

        var pdf = await page.PdfAsync(new() { Format = "A4", PrintBackground = true });
        var pages = await page.EvaluateAsync<string[]>("""
            async encoded => {
                const pdf = await import('/js/pdf.min.js');
                pdf.GlobalWorkerOptions.workerSrc = '/js/pdf.worker.min.js';
                const task = pdf.getDocument({ data: Uint8Array.fromBase64(encoded) });
                try {
                    const doc = await task.promise;
                    const pages = [];
                    for (let i = 1; i <= doc.numPages; i++) {
                        const content = await (await doc.getPage(i)).getTextContent();
                        pages.push(content.items.map(item => item.str).join(' '));
                    }
                    return pages;
                } finally {
                    await task.destroy();
                }
            }
            """, Convert.ToBase64String(pdf));
        Assert.Equal(Compact(string.Concat(expected)), Compact(Assert.Single(pages)));

        static string Compact(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c))).ToLowerInvariant();

        async Task AddTrackAsync(ILocator card, string track, int count, int[] starts)
        {
            string[] groups = ["Immune", "Liver", "Kidney", "Metabolism", "Inflammation", "Hormones"];
            var names = await card.Locator("li").AllTextContentsAsync();
            Assert.Equal(count, names.Count);
            expected.Add($"{track} athlete {count} biomarkers needed");
            for (var i = 0; i < count; i++)
            {
                var group = Array.IndexOf(starts, i);
                if (group >= 0) expected.Add(groups[group]);
                expected.Add(names[i]);
            }
        }
    }

    [Theory]
    [InlineData(320, 640, false, false)]
    [InlineData(320, 640, true, true)]
    [InlineData(1280, 720, false, false)]
    [InlineData(390, 844, true, false)]
    [InlineData(600, 900, false, false)]
    [InlineData(768, 1024, false, false)]
    [InlineData(844, 390, true, false)]
    [InlineData(1440, 900, true, false)]
    [InlineData(390, 844, false, true)]
    [InlineData(1440, 900, true, true)]
    public async Task OpenComparisonFitsAndStaysStillWithReducedMotion(int width, int height, bool dark, bool enlargedText)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await OpenListsAsync(page);
        if (enlargedText) await page.AddStyleTagAsync(new() { Content = "html { font-size: 200% !important; }" });
        await page.Locator(".play-join-card--pro li[data-twin=alb]").HoverAsync();
        var problems = await page.EvaluateAsync<string[]>("""
            () => {
                const issues = [];
                if (document.documentElement.scrollWidth > innerWidth + 1) issues.push('page overflows');
                for (const list of document.querySelectorAll('.play-join-biomarkers ul')) {
                    if (list.scrollWidth > list.clientWidth + 1 || list.scrollHeight > list.clientHeight + 1) issues.push('list overflows');
                    const box = list.getBoundingClientRect();
                    for (const item of list.children) {
                        const range = document.createRange(); range.selectNodeContents(item);
                        for (const r of range.getClientRects()) {
                            if (r.left < box.left - 1 || r.right > box.right + 1 || r.bottom > box.bottom + 1) issues.push(item.textContent.trim() + ' clips');
                        }
                    }
                }
                for (const card of document.querySelectorAll('.play-join-card')) {
                    if (getComputedStyle(card).transform !== 'none') issues.push('card moves');
                    const summary = card.querySelector('.play-join-biomarkers summary');
                    const button = card.querySelector('.play-join-biomarkers-share');
                    const share = button.getBoundingClientRect();
                    const hit = getComputedStyle(button, '::after');
                    const row = summary.getBoundingClientRect();
                    const arrow = getComputedStyle(summary, '::after');
                    const center = arrow.position === 'absolute'
                        ? row.top + parseFloat(arrow.top) + parseFloat(arrow.height) / 2
                        : row.top + row.height / 2;
                    if (Math.abs(center - share.top - share.height / 2) > 1) issues.push('Share and collapse misaligned');
                    const hitRight = share.left + button.clientLeft + button.clientWidth - parseFloat(hit.right);
                    if (row.right - hitRight < 44 || parseFloat(hit.width) < 44 || parseFloat(hit.height) < 44)
                        issues.push('missing separate Share and collapse targets');
                    const text = document.createRange();
                    text.selectNodeContents(summary);
                    for (const line of text.getClientRects()) {
                        if (line.right > share.left && line.left < share.right && line.bottom > share.top && line.top < share.bottom)
                            issues.push(summary.textContent.trim() + ' overlaps Share');
                    }
                }
                if (document.getAnimations().some(a => a.effect?.target?.closest?.('.play-join-biomarkers') && a.playState === 'running')) issues.push('comparison animates');
                return issues;
            }
            """);
        Assert.True(problems.Length == 0, string.Join("; ", problems));
    }
}
