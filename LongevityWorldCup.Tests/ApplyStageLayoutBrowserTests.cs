using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;
using static LongevityWorldCup.Tests.FlowActionDockBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed class ApplyStageLayoutBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData(1440, 900, 100)]
    [InlineData(1280, 720, 100)]
    [InlineData(390, 844, 100)]
    [InlineData(320, 640, 100)]
    [InlineData(1440, 900, 200)]
    public async Task StoryStages_ShowStoryAndTaskAsOneCardWithTheTaskInTheFirstScreen(int width, int height, int textPercent)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            ReducedMotion = ReducedMotion.Reduce,
            IsMobile = width < 600,
            HasTouch = width < 600
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply?fake=1");
        await page.WaitForFunctionAsync("() => document.body.dataset.convergenceStage === '1' && !document.getElementById('nextButton').disabled");
        await page.EvaluateAsync("percent => document.documentElement.style.fontSize = `${percent}%`", textPercent);
        await page.EvaluateAsync("async () => { await document.fonts.ready; await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))); }");
        await WaitForFiniteAnimationsAsync(page);
        var stageOneTitleTop = await page.Locator("h1").EvaluateAsync<double>("title => title.getBoundingClientRect().top + scrollY");

        await page.Locator("#nextButton").ClickAsync();
        await page.WaitForFunctionAsync("() => document.body.dataset.convergenceStage === '2'");
        await page.EvaluateAsync("async () => { document.documentElement.style.scrollBehavior = 'auto'; window.scrollTo(0, 0); await document.fonts.ready; window.LwcFlowActionDock?.refreshNow(); }");
        // Stage focus and docking can still change scroll/layout after the stage attribute changes.
        // Observe the completed stage before taking one geometry snapshot.
        await page.WaitForFunctionAsync("""
            () => {
                const story = document.getElementById('descriptionForm').getBoundingClientRect();
                const task = document.getElementById('inputForm').getBoundingClientRect();
                return story.height > 0 && task.height > 0 && Math.abs(task.top - story.bottom) <= 1;
            }
            """, options: new() { Timeout = 5_000 });
        await WaitForFiniteAnimationsAsync(page);

        var layout = await page.EvaluateAsync<double[]>(
            """
            () => {
                const card = document.querySelector('.convergence-stage-layout').getBoundingClientRect();
                const story = document.getElementById('descriptionForm').getBoundingClientRect();
                const task = document.getElementById('inputForm').getBoundingClientRect();
                const banner = document.getElementById('illustrationImage').getBoundingClientRect();
                const field = document.getElementById('why').getBoundingClientRect();
                const title = document.querySelector('h1').getBoundingClientRect();
                const cardStyle = getComputedStyle(document.querySelector('.convergence-stage-layout'));
                return [card.left, card.right, card.top, card.bottom, story.left, story.right, story.bottom, task.left, task.right, task.top, task.bottom,
                    banner.left, banner.right, banner.top, banner.height, field.top, innerHeight, title.top + scrollY,
                    parseFloat(cardStyle.borderTopWidth)];
            }
            """);
        var scenario = $"{width}x{height} / {textPercent}%";
        Assert.True(layout[18] >= 1, $"{scenario}: the stage card should draw one border around story and task.");
        foreach (var (left, right) in new[] { (layout[4], layout[5]), (layout[7], layout[8]), (layout[11], layout[12]) })
            Assert.True(Math.Abs(left - layout[0]) <= 2 && Math.Abs(right - layout[1]) <= 2, $"{scenario}: story, banner and task should span the one card.");
        Assert.True(Math.Abs(layout[9] - layout[6]) <= 1, $"{scenario}: the task should follow the story inside the same card (story bottom {layout[6]}, task top {layout[9]}).");
        Assert.True(Math.Abs(layout[13] - layout[2]) <= 2, $"{scenario}: the illustration should be the card's top banner.");
        Assert.True(layout[14] <= Math.Max(240, layout[16] * 0.32), $"{scenario}: the banner is too tall ({layout[14]}px).");
        if (textPercent == 100)
            Assert.True(layout[15] <= layout[16] * 0.85, $"{scenario}: the motivation field should start in the first screen ({layout[15]}px).");
        if (height > 780)
            Assert.True(Math.Abs(layout[17] - stageOneTitleTop) <= 1, $"{scenario}: the title moved between stages ({stageOneTitleTop} -> {layout[17]}).");
        await ExpectNoHorizontalOverflowAsync(page);
    }

    [Theory]
    [InlineData(320, 640)]
    [InlineData(390, 844)]
    [InlineData(1440, 900)]
    public async Task UploadStages_KeepThePortraitSquareAndButtonWordsWholeWithEnlargedText(int width, int height)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            ReducedMotion = ReducedMotion.Reduce,
            IsMobile = width < 600,
            HasTouch = width < 600
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply?fake=1");
        await page.WaitForFunctionAsync("() => !document.getElementById('nextButton').disabled");
        await page.EvaluateAsync("async () => { await document.fonts.ready; document.documentElement.style.fontSize = '200%'; }");

        for (var stage = 2; stage <= 5; stage++)
        {
            await page.Locator("#nextButton").ClickAsync();
            await page.WaitForFunctionAsync("stage => document.body.dataset.convergenceStage === String(stage)", stage);
            if (stage < 4) continue;
            await page.EvaluateAsync("async () => { window.LwcFlowActionDock?.refreshNow(); await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))); }");

            if (stage == 4)
            {
                var portrait = await page.Locator("#profileImage").BoundingBoxAsync();
                Assert.NotNull(portrait);
                Assert.True(Math.Abs(portrait.Width - portrait.Height) <= 1,
                    $"{width}px / 200%: the portrait is distorted ({portrait.Width} x {portrait.Height}).");
            }

            var buttonIssues = await page.EvaluateAsync<string[]>(
                """
                () => {
                    const issues = [];
                    for (const button of document.querySelectorAll('.convergence-upload-action .flow-action')) {
                        if (!button.getBoundingClientRect().width) continue;
                        const label = button.querySelector('.flow-action__label');
                        const icon = button.querySelector('i')?.getBoundingClientRect();
                        const walker = document.createTreeWalker(label, NodeFilter.SHOW_TEXT);
                        let node;
                        while (node = walker.nextNode()) {
                            for (const word of node.textContent.matchAll(/\S+/g)) {
                                const range = document.createRange();
                                range.setStart(node, word.index);
                                range.setEnd(node, word.index + word[0].length);
                                const rects = Array.from(range.getClientRects());
                                if (new Set(rects.map(rect => Math.round(rect.top))).size > 1)
                                    issues.push('Split word: ' + word[0]);
                                if (icon && rects.some(rect => Math.min(rect.right, icon.right) - Math.max(rect.left, icon.left) > 1
                                    && Math.min(rect.bottom, icon.bottom) - Math.max(rect.top, icon.top) > 1))
                                    issues.push('Icon overlaps: ' + word[0]);
                            }
                        }
                    }
                    return issues;
                }
                """);
            Assert.Empty(buttonIssues);
            await ExpectNoHorizontalOverflowAsync(page);
        }
    }

    internal static async Task AssertHeadshotBoundaryAsync(IPage page, ResponsiveContainerCondition condition)
    {
        Assert.Equal("min", condition.Bound);
        Assert.Equal("rem", condition.Unit);
        await NavigateAndSettleAsync(page, "/apply?fake=1");
        await page.EvaluateAsync("() => { currentStage = 4; goToStage(4); }");
        await WaitForFiniteAnimationsAsync(page);
        var upload = page.Locator("#uploadPart");
        foreach (var font in new[] { 16, 32 })
        {
            await page.EvaluateAsync("font => document.documentElement.style.fontSize = font + 'px'", font);
            foreach (var delta in condition.BoundaryOffsets)
            {
                var width = condition.Value * font + delta;
                var layout = await upload.EvaluateAsync<double[]>("""
                    async (upload, width) => {
                        upload.style.width = width + 'px';
                        await document.fonts.ready;
                        const rules = upload.querySelector('ol');
                        const [a, b, c] = [...rules.children].map(li => li.getBoundingClientRect());
                        return [upload.getBoundingClientRect().width, rules.scrollWidth - rules.clientWidth,
                            Math.max(a.top, b.top, c.top) - Math.min(a.top, b.top, c.top),
                            Math.min(b.top - a.bottom, c.top - b.bottom)];
                    }
                    """, width);
                Assert.Equal(width, layout[0], 1);
                Assert.True(layout[1] <= 1, $"Headshot rules overflow at {width}px with {font}px text.");
                if (delta >= 0)
                    Assert.True(layout[2] <= 1, $"Headshot rules must share a row at {width}px with {font}px text.");
                else
                    Assert.True(layout[3] >= 0, $"Headshot rules must stack at {width}px with {font}px text.");
            }
        }
        await page.EvaluateAsync("() => document.documentElement.style.removeProperty('font-size')");
    }

    [Theory]
    [InlineData(1440, 900, false)]
    [InlineData(1366, 768, false)]
    [InlineData(390, 844, true)]
    [InlineData(320, 640, false)]
    [InlineData(320, 640, true, 200)]
    public async Task PhotoStage_GivesThePortraitOneSeatThatTheSavedPhotoFills(int width, int height, bool dark, int textPercent = 100)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            ReducedMotion = ReducedMotion.Reduce,
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light,
            IsMobile = width < 600,
            HasTouch = width < 600
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply?fake=1");
        await page.WaitForFunctionAsync("() => !document.getElementById('nextButton').disabled");
        await page.EvaluateAsync("size => document.documentElement.style.fontSize = size + '%'", textPercent);
        await page.EvaluateAsync("() => { profilePic = null; currentStage = 3; goToStage(3); }");
        await page.Locator("#nextButton").PressAsync("Enter");
        await page.WaitForFunctionAsync("() => document.body.dataset.convergenceStage === '4'");
        var upload = page.Locator("#uploadButton");
        async Task AssertPhotoFocusAsync(ILocator trigger)
        {
            await Assertions.Expect(trigger).ToBeFocusedAsync();
            await WaitForFiniteAnimationsAsync(page);
            Assert.True(await trigger.EvaluateAsync<bool>("""
                button => {
                    const box = button.getBoundingClientRect();
                    const dock = document.querySelector('.convergence-actions').getBoundingClientRect();
                    return box.top >= 0 && box.bottom <= Math.min(innerHeight, dock.top);
                }
                """), $"{width}px: the focused photo choice must clear Back and Next.");
        }
        await AssertPhotoFocusAsync(upload);
        var banner = page.Locator(".convergence-visual");
        await banner.EvaluateAsync(
            "banner => banner.scrollIntoView({ block: 'center', behavior: 'instant' })");

        var empty = await MeasurePhotoStageAsync(page);
        Assert.True(empty.Seat.Length == 4, $"{width}px: before a photo, the banner should already hold the portrait's empty seat.");
        Assert.Equal(0, empty.Photos);
        Assert.False(empty.CardPortrait, "On the photo stage the card should not keep a second portrait seat.");

        var label = await upload.Locator(".flow-action__label").ElementHandleAsync();
        var box = await banner.BoundingBoxAsync();
        Assert.NotNull(box);
        // Use a locator action so the click waits for the banner to be stable
        // and cannot race Playwright's file chooser interception.
        var chooser = await page.RunAndWaitForFileChooserAsync(() => banner.ClickAsync(new()
        {
            Position = new()
            {
                X = (float)(empty.Seat[0] + empty.Seat[2] / 2) - box.X,
                Y = (float)(empty.Seat[1] + empty.Seat[3] / 2) - box.Y
            }
        }));
        var webRoot = App.Services.GetRequiredService<IWebHostEnvironment>().WebRootPath;
        var file = Path.Combine(webRoot, "assets", "content-images", "play-athlete-placeholder.jpg");
        await chooser.SetFilesAsync(file);
        await page.WaitForFunctionAsync("() => document.getElementById('cropperImage').cropper?.ready && !document.getElementById('cropButton').disabled");
        await page.Locator("#cropButton").ClickAsync();
        await page.WaitForFunctionAsync("() => document.body.classList.contains('convergence-has-portrait') && !applicationProfilePending");
        await Assertions.Expect(page.Locator("#croppingPart")).ToBeHiddenAsync();
        await Assertions.Expect(upload).ToHaveTextAsync("Change profile picture");
        Assert.True(await label!.EvaluateAsync<bool>("node => node.isConnected"), "Keep the original upload label in place.");

        var saved = await MeasurePhotoStageAsync(page);
        Assert.Empty(saved.Seat);
        Assert.True(saved.Photos == 1, $"{width}px: the saved photo should show once on the photo stage, not {saved.Photos} times.");
        Assert.False(saved.CardPortrait);
        for (var i = 0; i < 4; i++)
            Assert.True(Math.Abs(saved.Portrait[i] - empty.Seat[i]) <= 1,
                $"{width}px: the photo should land in the seat ({string.Join(", ", empty.Seat)} vs {string.Join(", ", saved.Portrait)}).");
        Assert.True(Math.Abs(saved.TitleTop - empty.TitleTop) <= 0.5,
            $"{width}px: the title moved {saved.TitleTop - empty.TitleTop}px when the photo landed.");
        Assert.True(Math.Abs(saved.ChoiceTop - empty.ChoiceTop) <= 0.5,
            $"{width}px: the photo choice moved {saved.ChoiceTop - empty.ChoiceTop}px when the photo landed.");
        Assert.Equal(empty.ChoiceHeight, saved.ChoiceHeight, 1);
        await ExpectNoHorizontalOverflowAsync(page);

        // Escape returns to the saved portrait, even when the chooser is offscreen.
        var adjust = page.Locator(".lwc-crop-adjust");
        await adjust.ClickAsync();
        await page.WaitForFunctionAsync("() => document.getElementById('cropperImage').cropper?.ready");
        await Assertions.Expect(page.Locator("#cropButton")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Escape");
        await AssertPhotoFocusAsync(adjust);

        // Outside the portrait the banner remains a separate way to choose a new photo.
        var replacement = await page.RunAndWaitForFileChooserAsync(() => banner.ClickAsync(new()
        {
            Position = new() { X = box.Width - 32, Y = box.Height / 2 }
        }));
        Assert.Equal("profilePicInput", await replacement.Element.GetAttributeAsync("id"));
        await replacement.SetFilesAsync(Array.Empty<string>());
        await Assertions.Expect(adjust).ToBeVisibleAsync();

        // From the next step on, the card carries the portrait again.
        await page.Locator("#nextButton").ClickAsync();
        await page.WaitForFunctionAsync("() => document.body.dataset.convergenceStage === '5'");
        var portrait = page.Locator(".apply-card-portrait img");
        await Assertions.Expect(portrait).ToBeVisibleAsync();
        Assert.Equal(await page.EvaluateAsync<string>("() => profilePic"), await portrait.GetAttributeAsync("src"));
    }

    public sealed class PhotoStage
    {
        public double[] Seat { get; set; } = [];
        public double[] Portrait { get; set; } = [];
        public int Photos { get; set; }
        public bool CardPortrait { get; set; }
        public double TitleTop { get; set; }
        public double ChoiceTop { get; set; }
        public double ChoiceHeight { get; set; }
    }

    private static Task<PhotoStage> MeasurePhotoStageAsync(IPage page) => page.EvaluateAsync<PhotoStage>(
        """
        () => {
            const shown = element => {
                const box = element.getBoundingClientRect();
                return box.width > 0 && box.height > 0 && getComputedStyle(element).visibility !== 'hidden';
            };
            const visual = document.querySelector('.convergence-visual');
            const seat = getComputedStyle(visual, '::before');
            let seatBox = [];
            if (seat.content !== 'none' && seat.display !== 'none') {
                const box = visual.getBoundingClientRect(), size = parseFloat(seat.height);
                const bottom = box.bottom - parseFloat(seat.bottom);
                seatBox = [box.left + parseFloat(seat.left), bottom - size, parseFloat(seat.width), size];
            }
            const image = document.getElementById('profileImage');
            const imageBox = image.getBoundingClientRect();
            const photo = profilePic;
            return {
                Seat: seatBox,
                Portrait: shown(image) ? [imageBox.left, imageBox.top, imageBox.width, imageBox.height] : [],
                Photos: photo ? [...document.images].filter(img => img.getAttribute('src') === photo && shown(img)).length : 0,
                CardPortrait: shown(document.querySelector('.apply-card-portrait')),
                TitleTop: document.getElementById('applicationStageTitle').getBoundingClientRect().top + scrollY,
                ChoiceTop: document.getElementById('uploadButton').getBoundingClientRect().top + scrollY,
                ChoiceHeight: document.getElementById('uploadButton').getBoundingClientRect().height
            };
        }
        """);
}
