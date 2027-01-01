using Microsoft.Playwright;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;
using static LongevityWorldCup.Tests.FlowActionDockBrowserTests;

namespace LongevityWorldCup.Tests;

// Proof handling reads as one document workspace in both flows: a card of page tiles
// with a header band and notice footer, a tracker card in the same shape, and a viewer
// whose filmstrip reaches every page.
[Collection(BrowserTestCollections.WorkloadB)]
public sealed class ProofReviewWorkspaceBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData(false, 1440, false)]
    [InlineData(false, 390, true)]
    [InlineData(true, 1440, true)]
    [InlineData(true, 320, false)]
    public async Task Pages_AreOneCardWithAHeaderBandPaperTilesAndANoticeFooter(bool onboarding, int width, bool dark)
    {
        await using var context = await CreateContextAsync(width, dark);
        var page = await ProofReviewBrowserTests.PrepareAsync(context, onboarding);
        await ClearSampleAsync(page);
        var files = CreatePages(3);
        await UploadAsync(page, files);
        await page.Locator(".proof-page-remove").Nth(1).ClickAsync();
        await Assertions.Expect(page.Locator(".proof-review-feedback")).ToHaveCountAsync(0);
        await UploadAsync(page, [files[0]]);
        await Assertions.Expect(page.Locator(".proof-upload-notice")).ToHaveTextAsync("Duplicate proof images were skipped.");

        var layout = await page.EvaluateAsync<double[]>(
            """
            async () => {
                const card = document.getElementById('proofImageContainer');
                // Bring the card's end above the action dock, where the footer rests in place.
                const dock = parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--flow-action-dock-height')) || 0;
                scrollBy(0, card.getBoundingClientRect().bottom - (innerHeight - dock) + 8);
                await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                const cardStyle = getComputedStyle(card);
                const head = card.querySelector(':scope > .proof-review-head');
                const headStyle = getComputedStyle(head);
                const box = card.getBoundingClientRect();
                const band = head.getBoundingClientRect();
                const footer = card.querySelector(':scope > .proof-review-feedback').getBoundingClientRect();
                const sheets = [...card.querySelectorAll('.proof-page-preview')].map(preview => {
                    const mat = preview.getBoundingClientRect();
                    const sheet = preview.querySelector('img').getBoundingClientRect();
                    return Math.min(sheet.left - mat.left, mat.right - sheet.right, sheet.top - mat.top, mat.bottom - sheet.bottom);
                });
                return [
                    parseFloat(cardStyle.borderTopWidth),
                    parseFloat(cardStyle.borderTopLeftRadius),
                    headStyle.backgroundColor !== cardStyle.backgroundColor ? 1 : 0,
                    headStyle.textTransform === 'uppercase' || getComputedStyle(head.querySelector('.proof-review-heading')).textTransform === 'uppercase' ? 1 : 0,
                    band.top - box.top,
                    box.width - band.width,
                    box.bottom - footer.bottom,
                    Math.min(...sheets),
                    Math.max(...[...card.querySelectorAll('.proof-page-preview')].map(preview => {
                        const mat = preview.getBoundingClientRect();
                        const sheet = preview.querySelector('img').getBoundingClientRect();
                        return sheet.top - mat.top;
                    }))
                ];
            }
            """);
        var scenario = $"{(onboarding ? "apply" : "proofs")} {width}";
        Assert.True(layout[0] >= 1 && layout[1] >= 8, $"{scenario}: the proof pages should sit in one bordered, rounded card.");
        Assert.True(layout[2] == 1 && layout[3] == 1, $"{scenario}: the page count should be a tinted, uppercase header band.");
        Assert.InRange(layout[4], 0, 2);
        Assert.InRange(layout[5], 0, 3);
        Assert.InRange(layout[6], 0, 2);
        Assert.True(layout[7] >= 0, $"{scenario}: every page should be shown whole on its mat.");
        Assert.True(layout[8] >= 6, $"{scenario}: pages should rest on a visible mat, not fill the tile edge to edge ({layout[8]}px).");
        await ExpectNoHorizontalOverflowAsync(page);
    }

    [Theory]
    [InlineData(false, 390, 844, true)]
    [InlineData(false, 1440, 900, false)]
    [InlineData(true, 390, 844, false)]
    [InlineData(true, 1440, 900, true)]
    [InlineData(false, 844, 390, false)]
    [InlineData(true, 844, 390, true)]
    public async Task Status_StaysInViewWhileTheCardsRunPastTheScreen(bool onboarding, int width, int height, bool dark)
    {
        await using var context = await CreateContextAsync(width, dark, height);
        var page = await ProofReviewBrowserTests.PrepareAsync(context, onboarding, fullTracker: true);
        await ClearSampleAsync(page);
        var files = CreatePages(8);
        await UploadAsync(page, files);
        var scenario = $"{(onboarding ? "apply" : "proofs")} {width}";

        // A duplicate-file notice stays readable while the grid extends below the screen.
        await UploadAsync(page, [files[0]]);
        await page.Locator(".proof-review-head").EvaluateAsync("head => head.scrollIntoView({ block: 'start' })");
        Assert.True(await page.Locator(".proof-upload-notice").EvaluateAsync<bool>("""
            notice => {
                const card = document.getElementById('proofImageContainer').getBoundingClientRect();
                const dock = parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--flow-action-dock-height')) || 0;
                const rect = notice.getBoundingClientRect();
                return card.bottom > innerHeight - dock + 1 && rect.top >= 0 && rect.bottom <= innerHeight - dock + 1
                    && notice.contains(document.elementFromPoint(rect.x + rect.width / 2, rect.y + rect.height / 2));
            }
            """), $"{scenario}: the upload notice should rest above the action dock while the pages run past it.");

        // Tab into the grid while the duplicate notice is on screen.
        await page.Locator("#uploadProofButton").FocusAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.Locator(".proof-page-preview").First).ToBeFocusedAsync();
        Assert.True(await page.Locator(".proof-page-card").First.EvaluateAsync<bool>("""
            card => {
                const top = window.lwcPageHeaderInset(card);
                const bottom = Math.min(window.lwcPopupBottom(card),
                    document.querySelector('.proof-review-feedback').getBoundingClientRect().top);
                const tile = card.getBoundingClientRect();
                const target = tile.height + 16 <= bottom - top ? tile : document.activeElement.getBoundingClientRect();
                return target.top >= top - 1 && target.bottom <= bottom + 1;
            }
            """), $"{scenario}: the focused preview and its caption should clear the notice whenever they fit.");

        // Confirm the tracker's last item: its band and meter stay on screen above the items.
        await page.Locator("#biomarker-checklist .biomarker-checkbox").Last.CheckAsync();
        Assert.True(await page.Locator("#biomarker-checklist .proof-tracker-head").EvaluateAsync<bool>("""
            head => {
                const rect = head.getBoundingClientRect();
                const top = document.querySelector('#site-sticky-progress.visible')?.getBoundingClientRect().bottom ?? 0;
                const fill = head.querySelector('.proof-tracker-meter > span').getBoundingClientRect();
                return rect.top >= top - 0.5 && rect.bottom <= innerHeight && fill.width > 0
                    && head.contains(document.elementFromPoint(rect.x + 24, rect.y + rect.height / 2));
            }
            """), $"{scenario}: the tracker band and its meter should stay in view while its items scroll.");
        await ExpectNoHorizontalOverflowAsync(page);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Tracker_WaitsForAnInspectablePageAndKeepsItDuringPreparation(bool onboarding)
    {
        await using var context = await CreateContextAsync(390, dark: false);
        var page = await ProofReviewBrowserTests.PrepareAsync(context, onboarding);
        await ClearSampleAsync(page);
        await page.EvaluateAsync("""
            () => {
                const optimize = window.optimizeImageClient;
                window.optimizeImageClient = async (...args) => {
                    await new Promise(resolve => window.releaseProofFile = resolve);
                    window.releaseProofFile = null;
                    return optimize(...args);
                };
            }
            """);
        var input = page.Locator("#proofPicInput");
        var tracker = page.Locator("#biomarker-checklist");
        var checkbox = tracker.Locator(".biomarker-checkbox").First;
        await input.SetInputFilesAsync(CreatePages(2));
        await page.WaitForFunctionAsync("() => typeof window.releaseProofFile === 'function'");
        await Assertions.Expect(tracker).ToBeVisibleAsync();
        await Assertions.Expect(checkbox).ToBeDisabledAsync();
        await tracker.Locator(".biomarker-item").First.EvaluateAsync("label => label.click()");
        await Assertions.Expect(checkbox).Not.ToBeCheckedAsync();
        await Assertions.Expect(page.Locator(".proof-page-pending")).ToHaveCountAsync(2);

        await page.EvaluateAsync("window.releaseProofFile()");
        var preview = page.Locator(".proof-page-preview").First;
        await Assertions.Expect(preview).ToBeEnabledAsync();
        await Assertions.Expect(input).ToBeDisabledAsync();
        await checkbox.CheckAsync();
        await preview.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        var viewer = page.Locator("dialog.lwc-viewer[open]");
        await Assertions.Expect(viewer).ToBeVisibleAsync();
        await page.WaitForFunctionAsync("() => document.querySelector('.lwc-viewer-picture')?.naturalWidth > 0");
        Assert.True(await viewer.EvaluateAsync<bool>("e => e.scrollWidth <= e.clientWidth + 1 && e.scrollHeight <= e.clientHeight + 1"),
            "The first inspection should fit the whole sheet before the athlete chooses to zoom.");
        await page.EvaluateAsync("window.firstReadyPreview = document.querySelector('.proof-page-preview')");
        await page.EvaluateAsync("window.releaseProofFile()");
        await Assertions.Expect(input).ToBeEnabledAsync();
        await Assertions.Expect(page.Locator(".proof-page-card")).ToHaveCountAsync(2);
        Assert.True(await preview.EvaluateAsync<bool>("p => p === window.firstReadyPreview"));
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(viewer).ToHaveCountAsync(0);
        await Assertions.Expect(preview).ToBeFocusedAsync();
        await Assertions.Expect(checkbox).ToBeCheckedAsync();
        await preview.PressAsync("Enter");
        await ProofReviewBrowserTests.EditorReadyAsync(page);
        await page.Keyboard.PressAsync("Escape");

        var remove = page.Locator(".proof-page-remove");
        await remove.Last.ClickAsync();
        await Assertions.Expect(checkbox).ToBeCheckedAsync();
        await remove.First.ClickAsync();
        await Assertions.Expect(checkbox).ToBeDisabledAsync();
        await Assertions.Expect(checkbox).Not.ToBeCheckedAsync();
        await input.SetInputFilesAsync(CreatePages(3)[2]);
        await page.WaitForFunctionAsync("() => typeof window.releaseProofFile === 'function'");
        await page.EvaluateAsync("window.releaseProofFile()");
        await Assertions.Expect(checkbox).ToBeEnabledAsync();
        await Assertions.Expect(checkbox).Not.ToBeCheckedAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FileError_AfterAPageArrivesWaitsForInspectionToClose(bool onboarding)
    {
        await using var context = await CreateContextAsync(390, dark: true);
        var page = await ProofReviewBrowserTests.PrepareAsync(context, onboarding);
        await ClearSampleAsync(page);
        await page.EvaluateAsync("""
            () => {
                const read = File.prototype.arrayBuffer;
                File.prototype.arrayBuffer = async function () {
                    if (this.name === 'Unreadable scan.jpg') await new Promise(resolve => window.releaseScan = resolve);
                    return read.call(this);
                };
            }
            """);
        var input = page.Locator("#proofPicInput");
        await input.SetInputFilesAsync([CreatePages(1)[0],
            new FilePayload { Name = "Unreadable scan.jpg", MimeType = "image/jpeg", Buffer = "Invalid JPEG"u8.ToArray() }]);
        await page.WaitForFunctionAsync("() => typeof window.releaseScan === 'function'");
        await page.Locator(".proof-page-preview").First.ClickAsync();
        var viewer = page.Locator("dialog.lwc-viewer[open]");
        await Assertions.Expect(viewer).ToBeVisibleAsync();
        await page.EvaluateAsync("window.releaseScan()");
        await Assertions.Expect(input).ToBeEnabledAsync();
        await Assertions.Expect(page.Locator("#custom-alert")).ToBeHiddenAsync();
        await viewer.GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true }).ClickAsync();
        await Assertions.Expect(page.Locator("#proofUploadError")).ToContainTextAsync("could not be processed");
        await Assertions.Expect(page.Locator("#custom-alert")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#uploadProofButton")).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator(".proof-page-card")).ToHaveCountAsync(1);
    }

    [Fact]
    public async Task Preparation_SitsInTheHeaderBandAndHoldsAPlaceForEachPendingFile()
    {
        await using var context = await CreateContextAsync(1280, dark: false);
        var page = await ProofReviewBrowserTests.PrepareAsync(context, onboarding: false);
        var files = CreatePages(3);
        await UploadAsync(page, [files[0]]);
        await page.EvaluateAsync("""
            () => {
                const optimize = window.optimizeImageClient;
                window.optimizeImageClient = async (...args) => {
                    await new Promise(resolve => window.__releaseProofPreparation = resolve);
                    window.__releaseProofPreparation = null;
                    return optimize(...args);
                };
            }
            """);
        await page.Locator("#proofPicInput").SetInputFilesAsync(files[1..]);
        await page.WaitForFunctionAsync("() => typeof window.__releaseProofPreparation === 'function'");

        Assert.Equal(1, await page.Locator(".proof-review-head .proof-preparation progress").CountAsync());
        await Assertions.Expect(page.Locator(".proof-page-grid > .proof-page-pending")).ToHaveCountAsync(2);
        Assert.Equal(1, await page.Locator(".proof-page-card").CountAsync());
        var pendingWidth = (await page.Locator(".proof-page-pending").First.BoundingBoxAsync())!.Width;
        var tileWidth = (await page.Locator(".proof-page-card").First.BoundingBoxAsync())!.Width;
        Assert.InRange(Math.Abs(pendingWidth - tileWidth), 0, 1);

        await page.EvaluateAsync("window.__releaseProofPreparation()");
        await page.WaitForFunctionAsync("() => typeof window.__releaseProofPreparation === 'function'");
        await Assertions.Expect(page.Locator(".proof-page-pending")).ToHaveCountAsync(1);
        await page.EvaluateAsync("window.__releaseProofPreparation()");
        await page.WaitForFunctionAsync("() => !document.querySelector('#proofPicInput').disabled");
        await Assertions.Expect(page.Locator(".proof-page-pending")).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator(".proof-page-card")).ToHaveCountAsync(3);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task Tracker_GroupsTheReportDetailsAndFillsItsBandAsItemsAreConfirmed(bool onboarding, bool dark)
    {
        await using var context = await CreateContextAsync(390, dark);
        var page = await ProofReviewBrowserTests.PrepareAsync(context, onboarding);
        await UploadAsync(page, CreatePages(1));
        var tracker = page.Locator("#biomarker-checklist");

        await Assertions.Expect(tracker.Locator(".proof-tracker-head h4")).ToHaveTextAsync("Proof tracker");
        var groups = tracker.Locator(".proof-tracker-group");
        await Assertions.Expect(groups).ToHaveCountAsync(2);
        var names = ".biomarker-item > span:not(.proof-tracker-value)";
        await Assertions.Expect(groups.First.Locator(names)).ToHaveTextAsync(["Collection date", "Lab/report source"]);
        await Assertions.Expect(groups.Last.Locator(names)).ToHaveTextAsync(["Albumin", "Glucose"]);
        // The draw date closes its row; only what was entered is shown.
        await Assertions.Expect(groups.First.Locator(".proof-tracker-value")).ToHaveCountAsync(1);
        Assert.Equal(0, await FillFractionAsync(page));

        var boxes = tracker.Locator(".biomarker-checkbox");
        await boxes.Nth(0).CheckAsync();
        await boxes.Nth(2).CheckAsync();
        Assert.InRange(await FillFractionAsync(page), 0.45, 0.55);
        var checkedRow = await tracker.Locator(".biomarker-item").Nth(0).EvaluateAsync<string>("e => getComputedStyle(e).backgroundColor");
        var openRow = await tracker.Locator(".biomarker-item").Nth(1).EvaluateAsync<string>("e => getComputedStyle(e).backgroundColor");
        Assert.NotEqual(openRow, checkedRow);
        await Assertions.Expect(tracker).Not.ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-complete"));

        await boxes.Nth(1).CheckAsync();
        await boxes.Nth(3).CheckAsync();
        Assert.InRange(await FillFractionAsync(page), 0.99, 1.01);
        await Assertions.Expect(tracker).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-complete"));
        await boxes.Nth(3).UncheckAsync();
        await Assertions.Expect(tracker).Not.ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-complete"));

        // Normal motion should still confirm a keyboard toggle without measuring
        // the checkbox for a second effect or replacing the focused input.
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.NoPreference });
        await boxes.Last.FocusAsync();
        await boxes.Last.EvaluateAsync("""
            box => {
                const measure = box.getBoundingClientRect.bind(box);
                box.geometryReads = 0;
                box.getBoundingClientRect = () => { box.geometryReads++; return measure(); };
            }
            """);
        await page.Keyboard.PressAsync("Space");
        Assert.True(await page.EvaluateAsync<bool>("window.LwcMotion.enabled()"));
        await Assertions.Expect(boxes.Last).ToBeCheckedAsync();
        await Assertions.Expect(boxes.Last).ToBeFocusedAsync();
        Assert.Equal(0, await boxes.Last.EvaluateAsync<int>("box => box.geometryReads"));

        // On /apply the tracker continues the pages panel, so its rounded corners are at the bottom.
        var shape = await tracker.EvaluateAsync<double[]>(
            "e => { const s = getComputedStyle(e); return [parseFloat(s.borderBottomLeftRadius), parseFloat(s.borderTopWidth), parseFloat(s.borderLeftWidth)]; }");
        Assert.True(shape[0] >= 8 && shape[1] >= 1 && Math.Abs(shape[1] - shape[2]) < 0.5,
            "The tracker should be the same evenly bordered card as the proof pages, not a railed note.");
        await ExpectNoHorizontalOverflowAsync(page);
    }

    // On /apply the tracker spans the stage card. Once pages arrive it continues their panel
    // as one sheet, and its items share the card's width in as many columns as stay readable.
    // Every box is a square and every row a 44px target.
    [Theory]
    [InlineData(1440, 900, false, 2)]
    [InlineData(768, 1024, true, 2)]
    [InlineData(390, 844, false, 1)]
    [InlineData(320, 640, true, 1)]
    public async Task Apply_PagesAndTrackerFormOneSheetWithTheTrackerAcrossTheCard(int width, int height, bool dark, int columns)
    {
        await using var context = await CreateContextAsync(width, dark, height);
        var page = await ProofReviewBrowserTests.PrepareAsync(context, onboarding: true, fullTracker: true);
        await ClearSampleAsync(page);
        // Leaving the step closes the sample's seat.
        await page.Locator("#backButton").ClickAsync();
        await page.Locator("#nextButton").ClickAsync();
        await page.GetByRole(AriaRole.Heading, new() { Name = "Don't trust, verify", Exact = true }).WaitForAsync();
        var scenario = $"{width}x{height}";

        var alone = await MeasureProofSheetAsync(page);
        Assert.False(alone.PagesShown);
        Assert.True(alone.TrackerTopRadius >= 8, $"{scenario}: without pages the tracker should keep its own rounded top.");

        await UploadAsync(page, CreatePages(2));
        var sheet = await MeasureProofSheetAsync(page);
        Assert.True(sheet.PagesShown);
        Assert.True(Math.Abs(sheet.Seam) <= 0.5, $"{scenario}: the tracker should continue the pages panel, not sit {sheet.Seam}px below it.");
        Assert.Equal(0, sheet.PagesBottomRadius);
        Assert.Equal(0, sheet.PagesBottomBorder);
        Assert.Equal(0, sheet.TrackerTopRadius);
        Assert.True(sheet.TrackerBottomRadius >= 8, $"{scenario}: the sheet should close with rounded corners.");
        Assert.True(sheet.EdgeDelta < 1, $"{scenario}: pages and tracker should share both edges ({sheet.EdgeDelta}px apart).");

        Assert.Equal(22, sheet.Markers);
        Assert.Equal(columns, sheet.Columns);
        Assert.Equal((sheet.Markers + columns - 1) / columns, sheet.MarkerRows);
        Assert.True(sheet.LargestBoxSide <= 24 && sheet.BoxSkew < 1,
            $"{scenario}: every tracker box should be a small square, not a {sheet.LargestBoxSide}px bar.");
        Assert.True(sheet.ShortestRow >= 44, $"{scenario}: every tracker row should stay a 44px target ({sheet.ShortestRow}px).");
        Assert.Equal(0, sheet.Clipped);

        while (await page.Locator(".proof-page-remove").CountAsync() > 0)
            await page.Locator(".proof-page-remove").First.ClickAsync();
        // The seats keep the way back, so the sheet holds together at zero pages.
        var emptied = await MeasureProofSheetAsync(page);
        Assert.True(emptied.PagesShown);
        Assert.True(Math.Abs(emptied.Seam) <= 0.5, $"{scenario}: the tracker should still continue the seats, not sit {emptied.Seam}px below them.");
        await ExpectNoHorizontalOverflowAsync(page);
    }

    public sealed class ProofSheet
    {
        public bool PagesShown { get; set; }
        public double Seam { get; set; }
        public double PagesBottomRadius { get; set; }
        public double PagesBottomBorder { get; set; }
        public double TrackerTopRadius { get; set; }
        public double TrackerBottomRadius { get; set; }
        public double EdgeDelta { get; set; }
        public int Markers { get; set; }
        public int Columns { get; set; }
        public int MarkerRows { get; set; }
        public double LargestBoxSide { get; set; }
        public double BoxSkew { get; set; }
        public double ShortestRow { get; set; }
        public int Clipped { get; set; }
    }

    private static Task<ProofSheet> MeasureProofSheetAsync(IPage page) => page.EvaluateAsync<ProofSheet>(
        """
        () => {
            const pages = document.getElementById('proofImageContainer');
            const tracker = document.getElementById('biomarker-checklist');
            const p = pages.getBoundingClientRect(), t = tracker.getBoundingClientRect();
            const ps = getComputedStyle(pages), ts = getComputedStyle(tracker);
            const items = [...tracker.querySelectorAll('.biomarker-item')];
            const markers = [...tracker.querySelectorAll('.proof-tracker-group:not(.proof-tracker-group--context) .biomarker-item')]
                .map(item => item.getBoundingClientRect());
            const boxes = [...tracker.querySelectorAll('.biomarker-checkbox')].map(box => box.getBoundingClientRect());
            return {
                PagesShown: ps.display !== 'none' && p.height > 0,
                Seam: t.top - p.bottom,
                PagesBottomRadius: parseFloat(ps.borderBottomLeftRadius),
                PagesBottomBorder: parseFloat(ps.borderBottomWidth),
                TrackerTopRadius: parseFloat(ts.borderTopLeftRadius),
                TrackerBottomRadius: parseFloat(ts.borderBottomLeftRadius),
                EdgeDelta: Math.abs(p.left - t.left) + Math.abs(p.right - t.right),
                Markers: markers.length,
                Columns: new Set(markers.map(rect => Math.round(rect.left))).size,
                MarkerRows: new Set(markers.map(rect => Math.round(rect.top))).size,
                LargestBoxSide: Math.max(...boxes.flatMap(rect => [rect.width, rect.height])),
                BoxSkew: Math.max(...boxes.map(rect => Math.abs(rect.width - rect.height))),
                ShortestRow: Math.min(...items.map(item => item.getBoundingClientRect().height)),
                Clipped: items.filter(item => {
                    const label = item.querySelector('span');
                    return label.scrollWidth > label.clientWidth + 1 || item.getBoundingClientRect().right > t.right + 0.5;
                }).length
            };
        }
        """);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Viewer_KeepsTheSelectedPageInViewAcrossLongTitlesAndRemoval(bool onboarding)
    {
        await using var context = await CreateContextAsync(320, dark: true, height: 640);
        var page = await ProofReviewBrowserTests.PrepareAsync(context, onboarding);
        await ClearSampleAsync(page);
        var files = CreatePages(6);
        files[^1].Name = "Laboratory report, chemistry and full blood count, collection June 19, 2026, supplemental values and reference ranges, specimen 06.png";
        await UploadAsync(page, files);
        await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
        await page.Locator(".proof-page-preview").First.PressAsync("Enter");
        await ProofReviewBrowserTests.EditorReadyAsync(page);
        Assert.True(await page.Locator(".proof-review-dialog").EvaluateAsync<bool>(
            "d => d.scrollHeight <= d.clientHeight + 1 && d.scrollWidth <= d.clientWidth + 1"),
            "A short filename should leave room for the whole editor.");
        var thumbs = page.Locator(".proof-review-thumb");
        await thumbs.First.PressAsync("End");
        await Assertions.Expect(page.Locator(".proof-review-toolbar h2")).ToHaveTextAsync(files[^1].Name);
        await ProofReviewBrowserTests.EditorReadyAsync(page);
        var report = (await page.Locator(".proof-edit-sheet img").BoundingBoxAsync())!;
        Assert.True(report.Height > (await thumbs.Last.BoundingBoxAsync())!.Height,
            "A wrapped filename should not shrink the report below thumbnail size.");
        await ExpectVisibleFocusAsync(thumbs.Last);

        await page.Keyboard.PressAsync("Escape");
        await ExpectVisibleFocusAsync(page.Locator(".proof-page-preview").Last);
        await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.PressAsync("Enter");
        var remove = page.Locator(".proof-page-remove");
        await Assertions.Expect(remove).ToHaveCountAsync(5);
        await ExpectVisibleFocusAsync(page.Locator(".proof-page-restore"));

        static async Task ExpectVisibleFocusAsync(ILocator control)
        {
            await Assertions.Expect(control).ToBeFocusedAsync();
            Assert.True(await control.EvaluateAsync<bool>("""
                e => {
                    const r = e.getBoundingClientRect();
                    return e.contains(document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2));
                }
                """), "The selected proof control must be visible, clear of the header and action dock.");
        }
    }

    [Theory]
    [InlineData(1440, false)]
    [InlineData(390, true)]
    [InlineData(320, false)]
    public async Task Viewer_FilmstripReachesEveryPageAndTheCountSitsInTheTitleBar(int width, bool dark)
    {
        await using var context = await CreateContextAsync(width, dark);
        var page = await ProofReviewBrowserTests.PrepareAsync(context, onboarding: false);
        await UploadAsync(page, CreatePages(4));
        var sources = await page.Locator("#proofImageContainer img").EvaluateAllAsync<string[]>("images => images.map(image => image.src)");
        await page.Locator(".proof-page-preview").First.ClickAsync();
        await ProofReviewBrowserTests.EditorReadyAsync(page);
        var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Hide details", Exact = true });
        await dialog.WaitForAsync();

        await Assertions.Expect(dialog.Locator(".proof-review-toolbar .proof-review-position")).ToHaveTextAsync("1 / 4");
        var thumbs = dialog.Locator(".proof-review-filmstrip .proof-review-thumb");
        await Assertions.Expect(thumbs).ToHaveCountAsync(4);
        await Assertions.Expect(thumbs.First).ToHaveAttributeAsync("aria-current", "true");
        await thumbs.Nth(3).ClickAsync();
        Assert.Equal(sources[3], await dialog.Locator(".proof-edit-sheet img").GetAttributeAsync("src"));
        await Assertions.Expect(dialog.Locator(".proof-review-position")).ToHaveTextAsync("4 / 4");
        await Assertions.Expect(thumbs.Nth(3)).ToHaveAttributeAsync("aria-current", "true");
        Assert.Equal(1, await dialog.Locator("[aria-current='true']").CountAsync());
        await page.Keyboard.PressAsync("ArrowLeft");
        await Assertions.Expect(thumbs.Nth(2)).ToHaveAttributeAsync("aria-current", "true");

        var geometry = await dialog.EvaluateAsync<double[]>(
            """
            dialog => {
                const rect = selector => dialog.querySelector(selector).getBoundingClientRect();
                const box = dialog.getBoundingClientRect();
                const thumbs = [...dialog.querySelectorAll('.proof-review-thumb')].map(t => t.getBoundingClientRect());
                return [Math.min(...thumbs.map(t => t.height)), Math.min(...thumbs.map(t => t.left)) - box.left,
                    box.right - Math.max(...thumbs.map(t => t.right))];
            }
            """);
        Assert.True(geometry[0] >= 44, "Every thumbnail should be a 44px target.");
        Assert.True(geometry[1] >= 0 && geometry[2] >= 0, "The filmstrip should stay inside the viewer.");
        Assert.False(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth > innerWidth"));

        await page.Keyboard.PressAsync("Escape");
        while (await page.Locator(".proof-page-remove").CountAsync() > 1)
            await page.Locator(".proof-page-remove").First.ClickAsync();
        await page.Locator(".proof-page-preview").First.ClickAsync();
        await ProofReviewBrowserTests.EditorReadyAsync(page);
        await Assertions.Expect(dialog.Locator(".proof-review-filmstrip")).ToBeHiddenAsync();
        await Assertions.Expect(dialog.Locator(".proof-review-position")).ToHaveTextAsync("1 / 1");
    }

    private async Task<IBrowserContext> CreateContextAsync(int width, bool dark, int height = 844) =>
        await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light,
            ReducedMotion = ReducedMotion.Reduce,
            IsMobile = width < 600 || height < 480,
            HasTouch = width < 600 || height < 480
        });

    private static Task<double> FillFractionAsync(IPage page) => page.EvaluateAsync<double>(
        """
        () => {
            const meter = document.querySelector('#biomarker-checklist .proof-tracker-meter');
            return meter.firstElementChild.getBoundingClientRect().width / meter.getBoundingClientRect().width;
        }
        """);

    private static async Task ClearSampleAsync(IPage page)
    {
        // Fake onboarding starts with a tiny sample proof.
        while (await page.Locator(".proof-page-remove").CountAsync() > 0)
            await page.Locator(".proof-page-remove").First.ClickAsync();
    }

    internal static async Task UploadAsync(IPage page, FilePayload[] files)
    {
        // The document can finish loading before draft restoration attaches the change handler.
        var picker = page.Locator("#proofPicInput[data-listener]");
        await picker.SetInputFilesAsync(files);
        await Assertions.Expect(picker).ToBeEnabledAsync();
    }

    // Portrait report pages, distinct so duplicate detection keeps each one.
    internal static FilePayload[] CreatePages(int count)
    {
        var files = new FilePayload[count];
        for (var index = 0; index < count; index++)
        {
            using var image = new Image<Rgba32>(300, 420, new Rgba32((byte)(40 + index * 40), 120, 170));
            using var stream = new MemoryStream();
            image.SaveAsPng(stream);
            files[index] = new() { Name = $"Report page {index + 1}.png", MimeType = "image/png", Buffer = stream.ToArray() };
        }
        return files;
    }
}
