using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;
using static LongevityWorldCup.Tests.ProofUploadLayoutBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed class ProofDeskBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    internal static async Task AssertContainerBoundariesAsync(IPage page, ResponsiveContainerCondition[] conditions)
    {
        var savedState = await page.EvaluateAsync<string?[]>(
            "() => ['selectedAthlete', 'biomarkerData'].map(key => sessionStorage.getItem(key))");
        var wasReduced = await page.EvaluateAsync<bool>("() => matchMedia('(prefers-reduced-motion: reduce)').matches");
        try
        {
            await page.SetViewportSizeAsync(1920, 900);
            await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
            await page.EvaluateAsync("() => {" + AthleteState + "}");
            await NavigateAndSettleAsync(page, "/proofs");
            await page.WaitForFunctionAsync("() => document.getElementById('proofPicInput')?.dataset.listener === 'true'");
            await page.Locator("#proofPicInput").SetInputFilesAsync(await CreateProofImagesAsync(page.Context, 1));
            await page.WaitForFunctionAsync("() => document.body.classList.contains('proof-upload-has-proofs') && !document.getElementById('proofPicInput').disabled");
            // Retain the rendered proof markup while isolating width probes
            // from the live editor and action-dock observers.
            await page.Locator(".proof-upload-main").EvaluateAsync("main => main.replaceWith(main.cloneNode(true))");
            foreach (var fontSize in new[] { 16, 32 })
            {
                await page.EvaluateAsync("size => document.documentElement.style.fontSize = size + 'px'", fontSize);
                foreach (var condition in conditions)
                {
                    Assert.Equal("rem", condition.Unit);
                    if (condition.Name == "proof-list")
                    {
                        await AssertTrackerBoundaryAsync(page, condition, fontSize);
                        continue;
                    }
                    Assert.Equal("proof-desk", condition.Name);
                    Assert.Contains(condition.Value, new[] { 14d, 48d, 54d });
                    Assert.Equal(condition.Value == 54 ? "min" : "max", condition.Bound);
                    var threshold = condition.Value * fontSize;
                    foreach (var delta in condition.BoundaryOffsets)
                    {
                        var width = threshold + delta;
                        var diagnostics = await page.EvaluateAsync<double[]>("""
                            async probe => {
                                const main = document.querySelector('.proof-upload-main');
                                Object.assign(main.style, { boxSizing: 'content-box', width: `${probe.Width}px`,
                                    inlineSize: `${probe.Width}px`, maxWidth: 'none', maxInlineSize: 'none' });
                                await document.fonts.ready;
                                await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                                const active = probe.Threshold === 54
                                    ? getComputedStyle(main.querySelector('#biomarker-checklist')).position === 'sticky'
                                    : probe.Threshold === 48
                                        ? getComputedStyle(main.querySelector('.proof-upload-start')).gridTemplateColumns.split(' ').length === 1
                                        : getComputedStyle(main.querySelector('#uploadProofButton')).flexDirection === 'column';
                                return [parseFloat(getComputedStyle(main).width), active ? 1 : 0,
                                    Math.max(0, main.scrollWidth - main.clientWidth)];
                            }
                            """, new { Width = width, Threshold = condition.Value });
                        Assert.Equal(width, diagnostics[0], 1);
                        Assert.Equal(condition.Bound == "min" ? width >= threshold : width <= threshold, diagnostics[1] == 1);
                        Assert.True(diagnostics[2] <= 1, $"Proof desk overflowed at {width}px with {fontSize}px text.");
                    }
                }
            }
        }
        finally
        {
            await page.EvaluateAsync("""
                values => {
                    document.documentElement.style.fontSize = '';
                    ['selectedAthlete', 'biomarkerData'].forEach((key, i) => {
                        if (values[i] === null) sessionStorage.removeItem(key);
                        else sessionStorage.setItem(key, values[i]);
                    });
                }
                """, savedState);
            await page.EmulateMediaAsync(new() { ReducedMotion = wasReduced ? ReducedMotion.Reduce : ReducedMotion.NoPreference });
        }
    }

    private static async Task AssertTrackerBoundaryAsync(IPage page, ResponsiveContainerCondition condition, int fontSize)
    {
        Assert.Equal("max", condition.Bound);
        Assert.Equal(12.5d, condition.Value);
        var threshold = fontSize * condition.Value;
        var tracker = page.Locator("#biomarker-checklist");
        foreach (var delta in condition.BoundaryOffsets)
        {
            var width = threshold + delta;
            var result = await tracker.EvaluateAsync<double[]>("""
                (list, width) => {
                    const original = list.style.cssText;
                    Object.assign(list.style, { boxSizing: 'content-box', width: width + 'px', flex: 'none',
                        minWidth: '0', maxWidth: 'none', overflow: 'clip' });
                    const row = list.querySelector('.biomarker-item');
                    const stacked = getComputedStyle(row).display === 'flow-root';
                    const result = [parseFloat(getComputedStyle(list).width), stacked ? 1 : 0, list.scrollWidth - list.clientWidth];
                    list.style.cssText = original;
                    return result;
                }
                """, width);
            Assert.Equal(width, result[0], 1);
            Assert.Equal(width <= threshold, result[1] == 1);
            Assert.True(result[2] <= 1, $"Tracker overflowed at {width}px with {fontSize}px text.");
        }
    }

    [Theory]
    [InlineData(320, 200, false)]
    [InlineData(187, 100, false)]
    [InlineData(320, 200, true)]
    public async Task NarrowText_KeepsUploadAndBiomarkerWordsIntact(int width, int textPercent, bool onboarding)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 }, ReducedMotion = ReducedMotion.Reduce
        });
        await context.AddInitScriptAsync("""
            sessionStorage.setItem('biomarkerSheet', JSON.stringify({
                date: '2026-06-19', fields: { AltUL: '20 U/L', Hba1cMmolMol: '35.5 mmol/mol (IFCC)' }
            }));
            """);
        var page = await ProofReviewBrowserTests.PrepareAsync(context, onboarding, fullTracker: true);
        await page.EvaluateAsync("percent => document.documentElement.style.fontSize = percent + '%'", textPercent);
        await page.Locator("#proofPicInput").SetInputFilesAsync(await CreateProofImagesAsync(context, 1));
        await page.WaitForFunctionAsync("() => !document.getElementById('proofPicInput').disabled");
        await Assertions.Expect(page.Locator(".proof-tracker-value")).ToContainTextAsync(["20 U/L", "35.5 mmol/mol (IFCC)"]);
        await AssertWordsFitAsync(page, "#uploadProofButton .flow-action__label, .biomarker-item > span");
        Assert.True(await page.Locator(".biomarker-item").EvaluateAllAsync<bool>("""
            rows => rows.every(row => {
                const box = row.querySelector('input').getBoundingClientRect();
                const name = row.querySelector('span').getClientRects()[0];
                return box.top < name.bottom && box.bottom > name.top;
            })
            """));

        // Start at the last page, then follow the real tab order into the tracker.
        await page.Locator(onboarding ? ".proof-page-move" : ".proof-page-remove").Last.FocusAsync();
        foreach (var checkbox in await page.Locator(".biomarker-checkbox").AllAsync())
        {
            await page.Keyboard.PressAsync("Tab");
            Assert.True(await checkbox.EvaluateAsync<bool>("""
                box => {
                    const head = document.querySelector('.proof-tracker-head').getBoundingClientRect();
                    const top = Math.max(head.bottom, window.lwcPageHeaderInset(box));
                    const bottom = window.lwcPopupBottom(box);
                    const row = box.closest('label').getBoundingClientRect();
                    const target = row.height <= bottom - top ? row : box.getBoundingClientRect();
                    return box === document.activeElement && target.top >= top - 1 && target.bottom <= bottom + 1;
                }
                """), "The focused measurement should clear the tracker heading and the action bar.");
        }

        // A visible line at the edge is already reachable. The browser must not recenter it on click.
        var item = page.Locator(".biomarker-item").Nth(11);
        var point = await item.EvaluateAsync<float[]>("""
            row => {
                const name = document.createRange();
                name.selectNodeContents(row.querySelector('span'));
                const distance = name.getClientRects()[0].bottom - window.lwcPopupBottom(row) + 6;
                window.scrollBy({ top: distance, behavior: 'instant' });
                const line = name.getClientRects()[0];
                return [line.left + line.width / 2, line.top + line.height / 2, scrollY];
            }
            """);
        await page.Mouse.ClickAsync(point[0], point[1]);
        await Assertions.Expect(item.Locator("input")).ToBeCheckedAsync();
        Assert.Equal(point[2], await page.EvaluateAsync<float>("scrollY"));
    }

    private static async Task AssertWordsFitAsync(IPage page, string selector)
    {
        var brokenWords = await page.EvaluateAsync<string[]>("""
            selector => {
                const broken = [];
                for (const element of document.querySelectorAll(selector)) {
                    const bounds = element.getBoundingClientRect();
                    const walker = document.createTreeWalker(element, NodeFilter.SHOW_TEXT);
                    let text;
                    // Breaks at punctuation (Lab/report, hormone-binding) are valid;
                    // ordinary words must each fit on one line at the chosen size.
                    while (text = walker.nextNode()) for (const word of text.textContent.matchAll(/[\p{L}\p{N}]+/gu)) {
                        const range = document.createRange();
                        range.setStart(text, word.index); range.setEnd(text, word.index + word[0].length);
                        const rects = [...range.getClientRects()];
                        if (new Set(rects.map(r => Math.round(r.top))).size > 1
                            || rects.some(r => r.left < bounds.left - 1 || r.right > bounds.right + 1)) broken.push(word[0]);
                    }
                }
                return broken;
            }
            """, selector);
        Assert.Empty(brokenWords);
        await FlowActionDockBrowserTests.ExpectNoHorizontalOverflowAsync(page);
    }

    [Theory]
    [InlineData(1440, 900, 200)]
    [InlineData(195, 422, 100)]
    public async Task MixedFiles_KeepTheGoodPageAndBothReasonsClearOfTheResizingDock(int width, int height, int textPercent)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height }, ReducedMotion = ReducedMotion.Reduce
        });
        await context.AddInitScriptAsync(AthleteState);
        var page = await OpenAsync(context);
        await page.EvaluateAsync("percent => document.documentElement.style.fontSize = percent + '%'", textPercent);
        var files = await CreateProofImagesAsync(context, 2);
        var picker = page.Locator("#proofPicInput");
        await picker.SetInputFilesAsync(new FilePayload[]
        {
            files[0],
            new() { Name = "notes.txt", MimeType = "text/plain", Buffer = [1] },
            new() { Name = "broken.png", MimeType = "image/png", Buffer = [2] }
        });
        await Assertions.Expect(page.Locator("#uploadProofButton")).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator("#custom-alert")).ToBeHiddenAsync();
        var problem = page.Locator("#proofUploadError");
        await Assertions.Expect(problem).ToBeVisibleAsync();
        Assert.Equal("Some proof files were skipped because proof files must be images or PDFs.\n" +
            "Some proof files could not be processed. Please try them again as images or PDFs.", await problem.TextContentAsync());
        await page.WaitForFunctionAsync("""
            () => {
                const bar = document.querySelector('.flow-action-stack--docked')?.getBoundingClientRect();
                return document.getElementById('uploadProofButton').getBoundingClientRect().top >= 0
                    && document.getElementById('proofUploadError').getBoundingClientRect().bottom <= (bar?.top ?? innerHeight);
            }
            """);
        var original = Assert.Single(await page.EvaluateAsync<string[]>("proofPics"));
        await page.EvaluateAsync("() => { window.firstCard = document.querySelector('.proof-page-card'); }");
        await picker.SetInputFilesAsync(files[1]);
        await Assertions.Expect(page.Locator(".proof-page-card")).ToHaveCountAsync(2);
        await Assertions.Expect(problem).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#uploadProofButton")).ToHaveAttributeAsync("aria-invalid", "false");
        Assert.Equal(original, await page.EvaluateAsync<string>("proofPics[0]"));
        Assert.True(await page.EvaluateAsync<bool>("() => window.firstCard === document.querySelector('.proof-page-card')"));
    }

    [Theory]
    [InlineData("drop", false)]
    [InlineData("camera", false)]
    [InlineData("drop", true)]
    public async Task FirstProof_KeepsActionsStableAndUsesTheSharedFileValidation(string source, bool reducedMotion)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1440, Height = 900 },
            ReducedMotion = reducedMotion ? ReducedMotion.Reduce : ReducedMotion.NoPreference
        });
        await context.AddInitScriptAsync(AthleteState);
        var page = await OpenAsync(context);
        var files = await CreateProofImagesAsync(context, 1);
        if (source == "drop") await DropAsync(page, files[0]);
        else await page.Locator("#proofCameraInput").SetInputFilesAsync(files[0]);
        await page.WaitForFunctionAsync("() => document.querySelectorAll('.proof-page-card').length === 1 && !document.getElementById('proofPicInput').disabled");
        // Sample every frame while the new proof's arrival animation is active.
        var positions = await page.EvaluateAsync<double[][]>("""
            () => new Promise(resolve => {
                const samples = [];
                const sample = () => {
                    const sheet = document.querySelector('.proof-page-preview img').getBoundingClientRect();
                    samples.push(['.proof-upload-start', '#uploadProofButton', '#proofImageContainer'].flatMap(selector => {
                        const r = document.querySelector(selector).getBoundingClientRect();
                        return [r.x, r.y, r.width, r.height];
                    }).concat(sheet.left + sheet.width / 2));
                    if (samples.length < 24) requestAnimationFrame(sample); else resolve(samples);
                };
                sample();
            })
            """);
        for (var dimension = 0; dimension < positions[0].Length; dimension++)
            Assert.InRange(positions.Max(sample => sample[dimension]) - positions.Min(sample => sample[dimension]), 0, 1);
        if (reducedMotion)
        {
            Assert.Empty(await page.EvaluateAsync<string[]>("() => document.getAnimations().filter(a => a.effect?.target?.closest('.proof-upload-main')).map(a => a.playState)"));
            // Restoring motion should not scan an already visible page again.
            await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.NoPreference });
            Assert.Equal(0, await page.Locator(".proof-page-preview img").EvaluateAsync<int>("img => img.getAnimations().length"));
        }

        var original = await page.EvaluateAsync<string[]>("proofPics");
        await DropAsync(page, new() { Name = "not-a-proof.txt", MimeType = "text/plain", Buffer = "not an image"u8.ToArray() });
        await Assertions.Expect(page.Locator("#proofUploadError")).ToHaveTextAsync("Proof files must be images or PDFs.");
        await Assertions.Expect(page.Locator("#custom-alert")).ToBeHiddenAsync();
        Assert.Equal(original, await page.EvaluateAsync<string[]>("proofPics"));
        await Assertions.Expect(page.Locator("#uploadProofButton")).ToBeFocusedAsync();
        await DropAsync(page, files[0]);
        await Assertions.Expect(page.Locator(".proof-upload-notice")).ToContainTextAsync("Duplicate proof images were skipped.");
        await Assertions.Expect(page.Locator("#proofUploadError")).ToBeHiddenAsync();
        Assert.Equal(original, await page.EvaluateAsync<string[]>("proofPics"));
    }

    [Theory]
    [InlineData(1440, false)]
    [InlineData(390, true)]
    public async Task FirstFiles_DockTheDeskBeforeTheirFirstPageLands(int width, bool dark)
    {
        var phone = width < 600;
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = phone ? 844 : 900 },
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light,
            ReducedMotion = ReducedMotion.Reduce, IsMobile = phone, HasTouch = phone
        });
        await context.AddInitScriptAsync(AthleteState);
        var page = await OpenAsync(context);
        await page.EvaluateAsync("""
            () => {
                const optimize = window.optimizeImageClient;
                const gate = new Promise(resolve => window.__releaseProofPreparation = resolve);
                window.optimizeImageClient = async (...args) => { window.__proofPreparationHeld = true; await gate; return optimize(...args); };
            }
            """);
        await page.Locator("#proofPicInput").SetInputFilesAsync(await CreateProofImagesAsync(context, 2));
        await page.WaitForFunctionAsync("() => window.__proofPreparationHeld === true");
        const string layout = """
            async () => {
                // The action dock batches layout in the next frame. Sample that paint while file preparation is still held.
                await new Promise(resolve => requestAnimationFrame(resolve));
                return [document.querySelector('.proof-upload-start'), document.getElementById('proofImageContainer'), document.getElementById('biomarker-checklist')]
                    .flatMap(element => { const r = element.getBoundingClientRect(); return [r.x, r.y + scrollY, r.width]; })
                    .concat([document.documentElement.classList.contains('flow-action-dock-active') ? 1 : 0]);
            }
            """;
        var preparing = await page.EvaluateAsync<double[]>(layout);
        Assert.Equal(0, await page.Locator(".proof-page-card").CountAsync());

        await page.EvaluateAsync("window.__releaseProofPreparation()");
        await page.WaitForFunctionAsync("() => document.querySelectorAll('.proof-page-card').length === 2 && !document.getElementById('proofPicInput').disabled");
        var landed = await page.EvaluateAsync<double[]>(layout);
        // Toolbar and pages card keep their place; the tracker is already beside or below the pages.
        for (var index = 0; index < 6; index++)
            Assert.True(Math.Abs(preparing[index] - landed[index]) <= 1, $"{width}: the desk moved when the first page landed ({index}: {preparing[index]} -> {landed[index]}).");
        Assert.True(preparing[8] > 0, "The tracker should be laid out while the first files are prepared.");
        Assert.True(Math.Abs(preparing[6] - landed[6]) <= 1 && Math.Abs(preparing[8] - landed[8]) <= 1);
        if (!phone) Assert.True(Math.Abs(preparing[7] - landed[7]) <= 1, "The tracker should not move when the first page lands.");
        Assert.Equal(1, preparing[9]);
    }

    [Theory]
    [InlineData(1440, false)]
    [InlineData(390, true)]
    public async Task Desk_IsOneFlowCardWithThePortraitHeadAndBackLeadingItsFoot(int width, bool dark)
    {
        var phone = width < 600;
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = phone ? 844 : 900 },
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light,
            ReducedMotion = ReducedMotion.Reduce, IsMobile = phone, HasTouch = phone
        });
        // A one-pixel portrait the page can show without the network.
        await context.AddInitScriptAsync(AthleteState + """
            const athlete = JSON.parse(sessionStorage.getItem('selectedAthlete'));
            athlete.ProfilePicThumb = 'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==';
            sessionStorage.setItem('selectedAthlete', JSON.stringify(athlete));
            """);
        var page = await OpenAsync(context);
        await page.WaitForFunctionAsync("() => document.querySelector('.proof-upload-portrait-image')?.naturalWidth > 0");
        // [card shell | head, sheet and pages inside | portrait beside title | foot spans the card (or its column when docked) | foot closes the card | Back leads | portrait is the athlete's]
        const string card = """
            () => {
                const main = document.querySelector('.proof-upload-main');
                const box = element => element.getBoundingClientRect();
                const c = box(main), border = parseFloat(getComputedStyle(main).borderTopWidth);
                const inside = element => { const r = box(element); return r.left >= c.left - 1 && r.right <= c.right + 1 && r.top >= c.top - 1 && r.bottom <= c.bottom + 1; };
                const head = main.querySelector('.proof-upload-head');
                const portrait = box(head.querySelector('.proof-upload-portrait')), title = box(document.getElementById('character-title'));
                const foot = document.querySelector('.proof-upload-final-actions');
                const docked = foot.classList.contains('flow-action-stack--docked');
                const f = box(foot), back = box(foot.querySelector('.back-button'));
                const submit = document.getElementById('submitButton');
                const s = getComputedStyle(submit).display === 'none' ? null : box(submit);
                const surface = getComputedStyle(main).backgroundColor;
                return [
                    border >= 1 && surface !== 'rgba(0, 0, 0, 0)' ? 1 : 0,
                    [head, main.querySelector('.proof-upload-start'), document.getElementById('proofImageContainer')].filter(element => element.getClientRects().length).every(inside) ? 1 : 0,
                    portrait.right <= title.left && Math.abs((portrait.top + portrait.bottom) / 2 - (title.top + title.bottom) / 2) <= 4 ? 1 : 0,
                    // Inline, the foot closes the card edge to edge; docked on a wide window, the band keeps the card's column.
                    docked && innerWidth < 761 ? 1 : Math.abs(f.left - (c.left + (docked ? 0 : border))) <= 1.5 && Math.abs(f.right - (c.right - (docked ? 0 : border))) <= 1.5 ? 1 : 0,
                    docked ? 1 : Math.abs(f.bottom - (c.bottom - border)) <= 1.5 ? 1 : 0,
                    back.left - f.left < f.width / 4 && (!s || back.right <= s.left) ? 1 : 0,
                    document.querySelector('.proof-upload-portrait-image').currentSrc.startsWith('data:image/png') ? 1 : 0
                ];
            }
            """;
        var empty = await page.EvaluateAsync<double[]>(card);
        Assert.Equal(new double[] { 1, 1, 1, 1, 1, 1, 1 }, empty);
        await Assertions.Expect(page.Locator(".proof-upload-final-actions .back-button")).ToBeInViewportAsync(new() { Ratio = 1 });

        await page.Locator("#proofPicInput").SetInputFilesAsync(await CreateProofImagesAsync(context, 2));
        await page.WaitForFunctionAsync("() => document.querySelectorAll('.proof-page-card').length === 2 && !document.getElementById('proofPicInput').disabled");
        await page.EvaluateAsync("() => document.querySelectorAll('.biomarker-checkbox').forEach(box => box.click())");
        await page.WaitForFunctionAsync("() => getComputedStyle(document.getElementById('submitButton')).display !== 'none'");
        var desk = await page.EvaluateAsync<double[]>(card);
        Assert.Equal(new double[] { 1, 1, 1, 1, 1, 1, 1 }, desk);

        // At doubled text the caption and rocket still share the button without overlapping.
        await page.EvaluateAsync("() => document.documentElement.style.fontSize = '200%'");
        var actions = page.Locator(".proof-upload-final-actions.flow-action-stack--docked");
        await Assertions.Expect(actions).ToBeVisibleAsync();
        Assert.True(await actions.EvaluateAsync<bool>("""
            foot => {
                const box = selector => foot.querySelector(selector).getBoundingClientRect();
                const back = box('.back-button'), submit = box('#submitButton'), icon = box('#submitButton > i');
                const text = document.createRange();
                text.selectNodeContents(foot.querySelector('#submitButton .flow-action__label'));
                return Math.abs(back.top - submit.top) <= 1 && back.right < submit.left
                    && Math.abs(back.height - submit.height) <= 1 && icon.width > 0
                    && [...text.getClientRects()].every(line => line.right < icon.left)
                    && foot.getBoundingClientRect().height <= innerHeight / 5;
            }
            """), "The enlarged proof actions should leave room to read the report.");
        await page.EvaluateAsync("() => document.documentElement.style.fontSize = ''");

        if (!phone)
        {
            // A tall window puts the actions back in the card, where CSS order
            // alone would leave keyboard users travelling in the wrong direction.
            await page.SetViewportSizeAsync(width, 2200);
            await Assertions.Expect(page.Locator("main .proof-upload-final-actions")).ToBeVisibleAsync();
        }
        await page.Locator(".proof-upload-final-actions .back-button").FocusAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.Locator("#submitButton")).ToBeFocusedAsync();
    }

    [Fact]
    public async Task ShortLandscape_KeepsTheTitleInViewOutsideTheCompactGrid()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1280, Height = 400 }, ReducedMotion = ReducedMotion.Reduce
        });
        await context.AddInitScriptAsync(AthleteState);
        var page = await OpenAsync(context);
        await page.WaitForFunctionAsync("() => document.querySelector('.proof-upload-portrait-image')?.naturalWidth > 0");
        foreach (var (width, height) in new[] { (1280, 400), (568, 320) })
        {
            await page.SetViewportSizeAsync(width, height);
            await Assertions.Expect(page.Locator("#character-title")).ToBeInViewportAsync(new() { Ratio = 1 });
            Assert.True(await page.Locator(".proof-upload-portrait-image").EvaluateAsync<bool>(
                "image => image.getBoundingClientRect().height <= 64"));
        }
    }

    [Theory]
    [InlineData(320)]
    [InlineData(361)]
    [InlineData(640)]
    public async Task EnlargedActions_ReturnBelowTheTrackerWhenTooTallToDock(int width)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = width == 361 ? 480 : 320 }, ReducedMotion = ReducedMotion.Reduce
        });
        await context.AddInitScriptAsync(AthleteState);
        var page = await OpenAsync(context);
        await page.EvaluateAsync("() => document.documentElement.style.fontSize = '200%'");
        await page.Locator("#proofPicInput").SetInputFilesAsync(await CreateProofImagesAsync(context, 1));
        await page.WaitForFunctionAsync("() => document.querySelector('.proof-page-card') && !document.getElementById('proofPicInput').disabled");
        await page.EvaluateAsync("() => document.querySelectorAll('.biomarker-checkbox').forEach(box => box.click())");
        await Assertions.Expect(page.Locator("main #submitButton")).ToBeVisibleAsync();
        var tracker = (await page.Locator("#biomarker-checklist").BoundingBoxAsync())!;
        var back = page.Locator(".proof-upload-final-actions .back-button");
        Assert.True((await back.BoundingBoxAsync())!.Y >= tracker.Y + tracker.Height);
        await back.FocusAsync();
        await page.Keyboard.PressAsync("Tab");
        var submit = page.Locator("#submitButton");
        await Assertions.Expect(submit).ToBeFocusedAsync();
        await Assertions.Expect(submit).ToBeInViewportAsync(new() { Ratio = 1 });
        Assert.True(await submit.EvaluateAsync<bool>("button => button.scrollWidth <= button.clientWidth + 1"));
        await AssertWordsFitAsync(page, ".proof-upload-final-actions .flow-action__label");
    }

    [Fact]
    public async Task Drop_RespectsLoadingBusyAndModalEditingAndClearsDragFeedback()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        await context.AddInitScriptAsync(AthleteState);
        var page = await OpenAsync(context);
        var files = await CreateProofImagesAsync(context, 2);
        await page.Locator("#proofPicInput").SetInputFilesAsync(files[0]);
        await page.WaitForFunctionAsync("() => !document.getElementById('proofPicInput').disabled");
        await page.Locator(".proof-page-preview").ClickAsync();
        await DropAsync(page, files[1]);
        Assert.Single(await page.EvaluateAsync<string[]>("proofPics"));
        await Assertions.Expect(page.Locator(".proof-review-dialog")).ToHaveAttributeAsync("open", "");
        await page.Keyboard.PressAsync("Escape");

        foreach (var state in new[] { "loading", "busy", "input" })
        {
            await page.EvaluateAsync("""
                state => {
                    if (state === 'loading') document.documentElement.setAttribute('data-initial-view', 'loading');
                    else document.getElementById(state === 'busy' ? 'uploadProofButton' : 'proofPicInput').disabled = true;
                }
                """, state);
            await DropAsync(page, files[1]);
            Assert.Single(await page.EvaluateAsync<string[]>("proofPics"));
            await page.EvaluateAsync("""
                () => {
                    document.documentElement.removeAttribute('data-initial-view');
                    document.getElementById('uploadProofButton').disabled = false;
                    document.getElementById('proofPicInput').disabled = false;
                }
                """);
        }
        foreach (var ending in new[] { "dragleave", "blur", "drop" })
        {
            await page.EvaluateAsync("""
                () => {
                    window.__deskTransfer = new DataTransfer();
                    __deskTransfer.items.add(new File(['x'], 'test.txt', {type:'text/plain'}));
                    window.dispatchEvent(new DragEvent('dragenter', {dataTransfer:__deskTransfer, cancelable:true}));
                }
                """);
            await Assertions.Expect(page.Locator("body")).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("proof-desk-dragging"));
            await page.EvaluateAsync("""
                ending => {
                    if (ending === 'blur') window.dispatchEvent(new Event('blur'));
                    else {
                        if (ending === 'drop') document.getElementById('uploadProofButton').disabled = true;
                        window.dispatchEvent(new DragEvent(ending, {dataTransfer:__deskTransfer, cancelable:true}));
                        document.getElementById('uploadProofButton').disabled = false;
                    }
                }
                """, ending);
            Assert.False(await page.Locator("body").EvaluateAsync<bool>("e => e.classList.contains('proof-desk-dragging')"));
        }
        var remove = page.Locator(".proof-page-remove").First;
        await remove.FocusAsync();
        await DropAsync(page, files[1]);
        await Assertions.Expect(page.Locator(".proof-page-card")).ToHaveCountAsync(2);
        await Assertions.Expect(remove).ToBeEnabledAsync();
        await Assertions.Expect(remove).ToBeFocusedAsync();
        await page.SetViewportSizeAsync(320, 410);
        await page.WaitForFunctionAsync("""
            () => {
                const button = document.querySelector('.proof-page-remove');
                const { left, width, top, bottom } = button.getBoundingClientRect();
                return document.activeElement === button && [top + 2, bottom - 2].every(y =>
                    button.contains(document.elementFromPoint(left + width / 2, y)));
            }
            """);
    }

    private static async Task DropAsync(IPage page, FilePayload file)
    {
        var result = await page.EvaluateAsync<bool[]>("""
            file => {
                const transfer = new DataTransfer();
                transfer.items.add(new File([Uint8Array.from(atob(file.data), c => c.charCodeAt(0))], file.name, {type:file.type}));
                const over = new DragEvent('dragover', {dataTransfer:transfer, bubbles:true, cancelable:true});
                const drop = new DragEvent('drop', {dataTransfer:transfer, bubbles:true, cancelable:true});
                window.dispatchEvent(over);window.dispatchEvent(drop);
                return [over.defaultPrevented, drop.defaultPrevented];
            }
            """, new { name = file.Name, type = file.MimeType, data = Convert.ToBase64String(file.Buffer) });
        Assert.All(result, Assert.True);
    }
}
