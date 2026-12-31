using Microsoft.Playwright;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;
using static LongevityWorldCup.Tests.FlowActionDockBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed class ApplyStageLifecycleBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    private static async Task ReadyAsync(IPage page)
        => await page.WaitForFunctionAsync("() => !document.documentElement.hasAttribute('data-initial-view') && document.getElementById('nextButton')?.disabled === false");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PortraitSave_FractionalOrScaledLayoutKeepsARealSelection(bool scaled)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply?fake=1");
        await ReadyAsync(page);
        await page.EvaluateAsync("""
            scaled => {
                currentStage = 4; goToStage(4);
                // Native 110/150% browser zoom also produces fractional layout
                // bounds. Cover the coordinate mismatch deterministically here.
                const stage = document.querySelector('.convergence-crop-stage');
                if (scaled) stage.style.zoom = '.9';
                else stage.style.width = '300.5px';
            }
            """, scaled);
        var webRoot = App.Services.GetRequiredService<IWebHostEnvironment>().WebRootPath;
        await page.Locator("#profilePicInput").SetInputFilesAsync(
            Path.Combine(webRoot, "assets", "content-images", "play-athlete-placeholder.jpg"));
        await page.WaitForFunctionAsync("() => document.getElementById('cropperImage').cropper?.ready && !document.getElementById('cropButton').disabled");
        Assert.True(await page.EvaluateAsync<bool>("""
            () => {
                const cropper = document.getElementById('cropperImage').cropper;
                const before = cropper.getData();
                cropper.setData({ x: -100, y: -100, width: 1200, height: 1200 });
                const after = cropper.getData();
                return before.width > 0 && before.height > 0
                    && JSON.stringify(before) === JSON.stringify(after);
            }
            """), "A real crop must be initialized, and attempts to crop outside the image must still be rejected.");
        await page.Locator("#cropButton").ClickAsync();
        await Assertions.Expect(page.Locator("#croppingPart")).ToBeHiddenAsync();
        var dimensions = await page.EvaluateAsync<int[]>("""
            async () => { const image = new Image(); image.src = profilePic; await image.decode(); return [image.naturalWidth, image.naturalHeight]; }
            """);
        Assert.Equal(new[] { 768, 768 }, dimensions);
        Assert.False(await page.EvaluateAsync<bool>("() => applicationProfilePending"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PortraitSave_RejectsEmptyExportAndAllowsRetry(bool encodingFailure)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply?fake=1");
        await ReadyAsync(page);
        await page.EvaluateAsync("() => { currentStage = 4; goToStage(4); }");
        var before = await page.EvaluateAsync<string?>("() => profilePic");
        var webRoot = App.Services.GetRequiredService<IWebHostEnvironment>().WebRootPath;
        await page.Locator("#profilePicInput").SetInputFilesAsync(Path.Combine(webRoot, "assets", "logo.png"));
        await page.WaitForFunctionAsync("() => document.getElementById('cropperImage').cropper?.ready && !document.getElementById('cropButton').disabled");
        await page.EvaluateAsync("""
            encodingFailure => {
                const cropper = document.getElementById('cropperImage').cropper;
                const original = cropper.toCanvas;
                cropper.toCanvas = async () => {
                    cropper.toCanvas = original;
                    const canvas = document.createElement('canvas');
                    if (encodingFailure) canvas.toDataURL = () => 'data:,';
                    else canvas.width = canvas.height = 0;
                    return canvas;
                };
            }
            """, encodingFailure);
        await page.Locator("#cropButton").ClickAsync();
        await Assertions.Expect(page.Locator("#profileCropError")).ToContainTextAsync("Profile picture crop failed.");
        await Assertions.Expect(page.Locator("#custom-alert")).ToBeHiddenAsync();
        Assert.Equal(before, await page.EvaluateAsync<string?>("() => profilePic"));
        Assert.True(await page.EvaluateAsync<bool>("() => applicationProfilePending"));
        await Assertions.Expect(page.Locator("#cropButton")).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator("#nextButton")).ToBeDisabledAsync();
        await page.Locator("#cropButton").ClickAsync();
        await Assertions.Expect(page.Locator("#croppingPart")).ToBeHiddenAsync();
        Assert.StartsWith("data:image/", await page.EvaluateAsync<string>("() => profilePic"));
    }

    [Theory]
    [InlineData("unreadable.png", "image/png", "Profile picture upload failed.")]
    [InlineData("notes.txt", "text/plain", "Profile picture must be an image file.")]
    public async Task UnreadablePortrait_PreservesTheDraftAndAllowsAnotherImage(string name, string type, string reason)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply?fake=1");
        await ReadyAsync(page);
        await page.EvaluateAsync("() => { currentStage = 4; goToStage(4); }");
        const string draft = "() => JSON.stringify({profilePic, fields: [...document.querySelectorAll('#name, #division, #flag, #why, #personalLink, #mediaContact')].map(field => [field.id, field.value])})";
        var before = await page.EvaluateAsync<string>(draft);
        await page.Locator("#profilePicInput").SetInputFilesAsync(new FilePayload
        {
            Name = name, MimeType = type, Buffer = "not image bytes"u8.ToArray()
        });
        await Assertions.Expect(page.Locator("#profilePictureError")).ToContainTextAsync(reason);
        await Assertions.Expect(page.Locator("#uploadButton")).ToHaveAttributeAsync("aria-invalid", "true");
        await Assertions.Expect(page.Locator("#custom-alert")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#croppingPart")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#uploadButton")).ToBeFocusedAsync();
        Assert.Equal(before, await page.EvaluateAsync<string>(draft));
        Assert.False(await page.EvaluateAsync<bool>("() => applicationProfilePending"));
        var webRoot = App.Services.GetRequiredService<IWebHostEnvironment>().WebRootPath;
        await page.Locator("#profilePicInput").SetInputFilesAsync(Path.Combine(webRoot, "assets", "logo.png"));
        await page.WaitForFunctionAsync("() => document.getElementById('cropperImage').cropper?.ready && !document.getElementById('cropButton').disabled");
        await page.Locator("#cancelProfileCropButton").ClickAsync();
        await Assertions.Expect(page.Locator("#uploadButton")).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator("#profilePictureError")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#uploadButton")).ToHaveAttributeAsync("aria-invalid", "false");
        Assert.Equal(before, await page.EvaluateAsync<string>(draft));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    public async Task LateFileFailure_WaitsForReturnAndKeepsEveryReasonAboveTheActions(int stage)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 320, Height = 550 }, IsMobile = true, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply?fake=1");
        await ReadyAsync(page);
        var before = await page.EvaluateAsync<string>("""
            stage => {
                currentStage = stage; goToStage(stage);
                LwcUploadPhoto[stage === 4 ? 'prepareCrop' : 'read'] = () => new Promise((_, reject) => {
                    window.failRead = () => reject(new Error('decode'));
                });
                return JSON.stringify({ profilePic, proofPics });
            }
            """, stage);
        var picture = new FilePayload { Name = "broken.png", MimeType = "image/png", Buffer = [1, 2, 3] };
        if (stage == 4) await page.Locator("#profilePicInput").SetInputFilesAsync(picture);
        else await page.Locator("#proofPicInput").SetInputFilesAsync(new FilePayload[]
        {
            picture, new() { Name = "notes.txt", MimeType = "text/plain", Buffer = [4] }
        });
        await page.WaitForFunctionAsync("() => !!window.failRead");
        await page.Locator("#backButton").ClickAsync();
        await page.EvaluateAsync("() => { window.previousFocus = document.activeElement; window.failRead(); }");
        await page.WaitForFunctionAsync("() => !applicationProfilePending && !document.getElementById('proofPicInput').disabled");
        await Assertions.Expect(page.Locator("#custom-alert")).ToBeHiddenAsync();
        Assert.True(await page.EvaluateAsync<bool>("() => document.activeElement === window.previousFocus"));
        await page.Locator("#nextButton").ClickAsync();
        var feedback = page.Locator(stage == 4 ? "#profilePictureError" : "#proofUploadError");
        await Assertions.Expect(feedback).ToContainTextAsync(stage == 4 ? "upload failed" : "could not be processed");
        if (stage == 5) await Assertions.Expect(feedback).ToContainTextAsync("were skipped");
        await Assertions.Expect(page.Locator(stage == 4 ? "#uploadButton" : "#uploadProofButton")).ToBeFocusedAsync();
        await page.WaitForFunctionAsync("""
            () => {
                const error = document.querySelector('.upload-problem:not([hidden])').getBoundingClientRect();
                const bar = document.querySelector('.flow-action-stack--docked')?.getBoundingClientRect();
                return document.activeElement.getBoundingClientRect().top >= 0 && error.bottom <= (bar?.top ?? innerHeight);
            }
            """);
        Assert.Equal(before, await page.EvaluateAsync<string>("() => JSON.stringify({ profilePic, proofPics })"));
        await page.Locator("#nextButton").ClickAsync();
        await Assertions.Expect(feedback).ToBeEmptyAsync();
    }

    [Fact]
    public async Task NewerRejectedPhoto_CancelsThePendingReadButKeepsTheSavedPhoto()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply?fake=1");
        await ReadyAsync(page);
        var saved = await page.EvaluateAsync<string>("""
            () => {
                currentStage = 4; goToStage(4);
                LwcUploadPhoto.prepareCrop = file => new Promise(resolve => { window.finishRead = () => resolve(file); });
                return profilePic;
            }
            """);
        var file = page.Locator("#profilePicInput");
        var webRoot = App.Services.GetRequiredService<IWebHostEnvironment>().WebRootPath;
        await file.SetInputFilesAsync(Path.Combine(webRoot, "assets", "logo.png"));
        await Assertions.Expect(page.Locator("#nextButton")).ToBeDisabledAsync();
        await file.SetInputFilesAsync(new FilePayload { Name = "notes.txt", MimeType = "text/plain", Buffer = [1] });
        await page.EvaluateAsync("() => window.finishRead()");
        await Assertions.Expect(page.Locator("#nextButton")).ToBeEnabledAsync();
        await Assertions.Expect(page.Locator("#croppingPart")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#profilePictureError")).ToHaveTextAsync("Profile picture must be an image file.");
        Assert.Equal(saved, await page.EvaluateAsync<string>("() => profilePic"));
    }

    [Theory]
    [InlineData(1440, 900, 100)]
    [InlineData(568, 320, 200)]
    public async Task FinalStep_MarksEveryFieldThatNeedsAFixAndOpensTheFirst(int width, int height, int textPercent)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply?fake=1");
        await ReadyAsync(page);
        await page.EvaluateAsync("percent => document.documentElement.style.fontSize = percent + '%'", textPercent);
        await page.EvaluateAsync("""
            () => {
                currentStage = 7; goToStage(7);
                document.getElementById('name').value = 'A';
                document.getElementById('flag').value = '1';
                document.getElementById('why').value = 'Too short';
                document.getElementById('mediaContact').value = ' ';
                document.getElementById('personalLink').value = 'not a link';
                window.submitApplicationWithRecovery = () => { window.applicationSent = true; return new Promise(() => {}); };
            }
            """);
        await page.Locator("#nextButton").ClickAsync();
        await Assertions.Expect(page.Locator("#name")).ToBeFocusedAsync();
        await page.WaitForFunctionAsync("""
            () => {
                const field = document.getElementById('name').getBoundingClientRect();
                const error = document.getElementById('nameError').getBoundingClientRect();
                const dock = document.querySelector('.flow-action-stack--docked')?.getBoundingClientRect();
                return document.elementFromPoint(field.x + 8, field.top + 4)?.id === 'name'
                    && error.bottom <= (dock?.top ?? innerHeight);
            }
            """);
        foreach (var id in new[] { "name", "flag", "why", "personalLink", "mediaContact" })
        {
            await Assertions.Expect(page.Locator("#" + id)).ToHaveAttributeAsync("aria-invalid", "true");
            await Assertions.Expect(page.Locator($"#{id}Error")).Not.ToBeEmptyAsync();
        }
        await Assertions.Expect(page.Locator("#custom-alert")).ToBeHiddenAsync();
        await page.Locator("#name").FillAsync("Alex Example");
        await Assertions.Expect(page.Locator("#nameError")).ToBeEmptyAsync();
        await page.Locator("#flag").FillAsync("Cyberspace");
        await page.EvaluateAsync("() => { currentStage = 7; goToStage(7); }");
        await page.Locator("#nextButton").ClickAsync();
        await Assertions.Expect(page.Locator("#why")).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator("#why")).ToHaveValueAsync("Too short");
        await Assertions.Expect(page.Locator("#name")).ToHaveValueAsync("Alex Example");
        Assert.False(await page.EvaluateAsync<bool>("() => !!window.applicationSent"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PortraitCanvasExport_ObsoleteCompletionPreservesTheNewSelection(bool reject)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply?fake=1");
        await ReadyAsync(page);
        await page.EvaluateAsync("() => { currentStage = 4; goToStage(4); }");
        var before = await page.EvaluateAsync<string?>("() => profilePic");
        var webRoot = App.Services.GetRequiredService<IWebHostEnvironment>().WebRootPath;
        await page.Locator("#profilePicInput").SetInputFilesAsync(Path.Combine(webRoot, "assets", "logo.png"));
        await page.WaitForFunctionAsync("() => document.getElementById('cropperImage').cropper?.ready");
        await page.EvaluateAsync("""
            async reject => {
                const cropper = document.getElementById('cropperImage').cropper;
                const canvas = await cropper.toCanvas();
                window.oldPortraitCropper = cropper;
                cropper.toCanvas = () => new Promise((resolve, fail) => {
                    window.finishOldPortraitExport = () => reject ? fail(new Error('Old export failed')) : resolve(canvas);
                });
            }
            """, reject);
        await page.Locator("#cropButton").ClickAsync();
        await page.WaitForFunctionAsync("() => window.finishOldPortraitExport");
        await page.Locator("#profilePicInput").SetInputFilesAsync(
            Path.Combine(webRoot, "assets", "content-images", "play-athlete-placeholder.jpg"));
        await page.WaitForFunctionAsync("() => { const current = document.getElementById('cropperImage').cropper; return current?.ready && current !== window.oldPortraitCropper; }");
        await page.EvaluateAsync("() => window.finishOldPortraitExport()");
        await Assertions.Expect(page.Locator("#cropButton")).ToBeEnabledAsync();
        await Assertions.Expect(page.Locator("#croppingPart")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#custom-alert")).ToBeHiddenAsync();
        Assert.Equal(before, await page.EvaluateAsync<string?>("() => profilePic"));
        Assert.True(await page.EvaluateAsync<bool>("() => applicationProfilePending"));
        await page.Locator("#cancelProfileCropButton").ClickAsync();
    }

    [Fact]
    public async Task PortraitReadinessWhileHidden_InitializesTheSelectionWhenReturning()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply?fake=1");
        await ReadyAsync(page);
        await page.EvaluateAsync("""
            () => {
                currentStage = 4; goToStage(4);
                const prototype = customElements.get('cropper-image').prototype;
                const original = prototype.$ready;
                window.heldPortraitReady = [];
                prototype.$ready = function (callback) {
                    const ready = original.call(this, callback);
                    if (callback) return ready;
                    return new Promise((resolve, reject) => window.heldPortraitReady.push(() => ready.then(resolve, reject)));
                };
                window.releasePortraitReady = () => {
                    prototype.$ready = original;
                    for (const release of window.heldPortraitReady) release();
                };
            }
            """);
        var webRoot = App.Services.GetRequiredService<IWebHostEnvironment>().WebRootPath;
        await page.Locator("#profilePicInput").SetInputFilesAsync(
            Path.Combine(webRoot, "assets", "content-images", "play-athlete-placeholder.jpg"));
        await page.WaitForFunctionAsync("() => window.heldPortraitReady.length > 0 && document.getElementById('cropperImage').cropper");
        // The open crop keeps Back out of reach; a stage change from script still hides it.
        await page.EvaluateAsync("() => { currentStage = 3; goToStage(3); }");
        await page.WaitForFunctionAsync("() => document.querySelector('.convergence-crop-stage').clientWidth === 0");
        await page.EvaluateAsync("() => window.releasePortraitReady()");
        await page.WaitForFunctionAsync("() => document.getElementById('cropperImage').cropper.ready");
        await page.Locator("#nextButton").ClickAsync();
        await page.WaitForFunctionAsync("() => { const c = document.getElementById('cropperImage').cropper; return c.ready && !c.disabled && Math.abs(c.getContainerData().width - document.querySelector('.convergence-crop-stage').clientWidth) <= 1; }");
        Assert.True(await page.EvaluateAsync<bool>("() => { const box = document.getElementById('cropperImage').cropper.getCropBoxData(); return box.width > 0 && box.height > 0; }"),
            "Returning after readiness completed offscreen must initialize a real selection before enabling Crop.");
        var pixels = await page.EvaluateAsync<int[]>("""
            async () => {
                const canvas = await document.getElementById('cropperImage').cropper.toCanvas({ width: 64, height: 64 });
                return [canvas.width, canvas.height, canvas.getContext('2d').getImageData(32, 32, 1, 1).data[3]];
            }
            """);
        Assert.Equal(new[] { 64, 64, 255 }, pixels);
        await page.Locator("#cancelProfileCropButton").ClickAsync();
    }

    [Theory]
    [InlineData(390, 844)]
    [InlineData(568, 320)]
    public async Task PortraitCrop_NativeTouchDragCannotAlsoNavigateBackOrSwallowTheNextTap(int width, int height)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height }, HasTouch = true, IsMobile = true
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply?fake=1");
        await ReadyAsync(page);
        await page.EvaluateAsync("() => { currentStage = 4; goToStage(4); }");
        var webRoot = App.Services.GetRequiredService<IWebHostEnvironment>().WebRootPath;
        await page.Locator("#profilePicInput").SetInputFilesAsync(Path.Combine(webRoot, "assets", "content-images", "play-athlete-placeholder.jpg"));
        await page.WaitForFunctionAsync("() => document.getElementById('cropperImage').cropper?.ready");
        var stage = page.Locator(".convergence-crop-stage cropper-canvas");
        await stage.ScrollIntoViewIfNeededAsync();
        // Zoomed in, the photo has room to move beneath the window.
        await page.EvaluateAsync("() => { const cropper = document.getElementById('cropperImage').cropper; cropper.zoomTo(cropper.minScale * 2); }");
        var before = await page.EvaluateAsync<double>("() => document.getElementById('cropperImage').cropper.getData().x");
        var box = (await stage.BoundingBoxAsync())!;
        var x = box.X + box.Width / 3;
        var y = box.Y + box.Height / 2;
        var cdp = await context.NewCDPSessionAsync(page);
        await cdp.SendAsync("Input.dispatchTouchEvent", new() { ["type"] = "touchStart", ["touchPoints"] = new[] { new { x, y, id = 1 } } });
        // Release while the photo is still moving, then tap the command immediately.
        for (var step = 1; step <= 8; step++)
            await cdp.SendAsync("Input.dispatchTouchEvent", new() { ["type"] = "touchMove", ["touchPoints"] = new[] { new { x = x + step * 12, y, id = 1 } } });
        await cdp.SendAsync("Input.dispatchTouchEvent", new() { ["type"] = "touchEnd", ["touchPoints"] = Array.Empty<object>() });
        Assert.Equal(4, await page.EvaluateAsync<int>("() => currentStage"));
        Assert.True(await page.EvaluateAsync<double>("() => document.getElementById('cropperImage').cropper.getData().x") < before - 5,
            "The photo must still receive and move with the native touch drag.");
        await page.Locator("#cancelProfileCropButton").TapAsync();
        await cdp.DetachAsync();
        await Assertions.Expect(page.Locator("#croppingPart")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#uploadButton")).ToBeFocusedAsync();
    }

    [Fact]
    public async Task PortraitReplacement_DisablesCropBeforeTheNewImageInitializes()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        var errors = CapturePageErrors(page);
        await page.GotoAsync("/apply?fake=1");
        await ReadyAsync(page);
        await page.EvaluateAsync("() => { currentStage = 4; goToStage(4); }");
        var webRoot = App.Services.GetRequiredService<IWebHostEnvironment>().WebRootPath;
        await page.Locator("#profilePicInput").SetInputFilesAsync(Path.Combine(webRoot, "assets", "logo.png"));
        await page.WaitForFunctionAsync("() => document.getElementById('cropperImage').cropper?.ready && !document.getElementById('cropButton').disabled");
        await Assertions.Expect(page.Locator("#cropButton")).ToBeEnabledAsync();
        await page.EvaluateAsync("""
            () => {
                const RealCropper = window.LwcPortraitCropper;
                window.LwcPortraitCropper = class extends RealCropper {
                    constructor(image, options) {
                        const actionEnabled = !document.getElementById('cropButton').disabled;
                        super(image, options);
                        window.replacementCropInitialization = {actionEnabled, pending: !this.ready};
                    }
                };
            }
            """);
        await page.Locator("#profilePicInput").SetInputFilesAsync(Path.Combine(webRoot, "assets", "content-images", "play-athlete-placeholder.jpg"));
        await page.WaitForFunctionAsync("() => window.replacementCropInitialization");
        Assert.True(await page.EvaluateAsync<bool>("() => window.replacementCropInitialization.pending"));
        Assert.False(await page.EvaluateAsync<bool>("() => window.replacementCropInitialization.actionEnabled"),
            "Crop must be disabled before a replacement portrait starts initializing.");
        await Assertions.Expect(page.Locator("#cropButton")).ToBeEnabledAsync();
        await Assertions.Expect(page.Locator("#nextButton")).ToBeDisabledAsync();
        await page.Locator("#cancelProfileCropButton").ClickAsync();
        Assert.Empty(errors);
    }

    [Theory]
    [InlineData(761, 700, 100)]
    [InlineData(768, 700, 100)]
    [InlineData(844, 390, 100)]
    [InlineData(1024, 480, 100)]
    [InlineData(844, 390, 200)]
    [InlineData(1440, 900, 200)]
    [InlineData(700, 700, 100)]
    [InlineData(720, 700, 100)]
    [InlineData(760, 700, 100)]
    [InlineData(720, 700, 200)]
    [InlineData(160, 320, 100)]
    [InlineData(195, 422, 100)]
    [InlineData(320, 640, 200)]
    [InlineData(390, 400, 150)]
    public async Task DockedActions_KeepTheFieldEdgesOnTabletsAndShortWindows(int width, int height, int textPercent)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply?fake=1");
        await ReadyAsync(page);
        await page.EvaluateAsync("percent => document.documentElement.style.fontSize = `${percent}%`", textPercent);
        await page.EvaluateAsync("async () => { await document.fonts.ready; currentStage = 6; goToStage(6); window.LwcFlowActionDock.refreshNow(); }");
        await page.WaitForFunctionAsync("() => document.querySelector('.convergence-actions.flow-action-stack--docked')");
        var edges = await page.EvaluateAsync<double[]>("""
            () => {
                const rect = selector => document.querySelector(selector).getBoundingClientRect();
                const card = rect('.convergence-stage-layout'), dock = rect('.convergence-actions');
                const field = rect('#personalLink'), back = rect('#backButton'), next = rect('#nextButton');
                return [card.left, card.right, dock.left, dock.right, field.left, field.right,
                    back.left, next.right, back.height, next.height, dock.height, innerHeight, back.top, next.top];
            }
            """);
        if (width >= 761)
        {
            Assert.InRange(Math.Abs(edges[0] - edges[2]), 0, 1.5);
            Assert.InRange(Math.Abs(edges[1] - edges[3]), 0, 1.5);
        }
        Assert.InRange(Math.Abs(edges[4] - edges[6]), 0, 1.5);
        Assert.InRange(Math.Abs(edges[5] - edges[7]), 0, 1.5);
        Assert.InRange(Math.Abs(edges[12] - edges[13]), 0, 1.5);
        Assert.True(edges[8] >= 44 && edges[9] >= 44 && edges[10] < edges[11] / 2,
            "Both actions must stay usable without consuming the short window.");
        await page.Locator("#backButton").FocusAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.Locator("#nextButton")).ToBeFocusedAsync();
        await ExpectNoHorizontalOverflowAsync(page);
    }

    [Fact]
    public async Task FirstBanner_StartsDownloadingWhileAParserScriptIsDelayed()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/js/field-validation.js*", async route =>
        {
            await release.Task;
            await route.ContinueAsync();
        });
        await context.RouteAsync("**/assets/content-images/apply-arena*", async route =>
        {
            requested.TrySetResult();
            await route.ContinueAsync();
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply?fake=1", new() { WaitUntil = WaitUntilState.Commit });
        var started = false;
        try
        {
            await requested.Task.WaitAsync(TimeSpan.FromSeconds(3));
            started = true;
        }
        catch (TimeoutException) { }
        finally { release.TrySetResult(); }
        Assert.True(started, "The first above-the-fold banner must download before delayed parser scripts finish.");
        await ReadyAsync(page);
        await page.Locator("#illustrationImage").EvaluateAsync("image => image.decode()");
    }

    [Theory]
    [InlineData(761)]
    [InlineData(768)]
    public async Task TabletInlineActions_KeepTheSameRowAndTabOrderWhenDocking(int width)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 1100 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply?fake=1");
        await ReadyAsync(page);
        foreach (var (height, stage, docked) in new[] { (1100, 2, false), (700, 3, true), (1100, 2, false) })
        {
            await page.SetViewportSizeAsync(width, height);
            await page.EvaluateAsync("stage => { currentStage = stage; goToStage(stage); window.LwcFlowActionDock.refreshNow(); }", stage);
            await page.WaitForFunctionAsync("docked => document.querySelector('.convergence-actions').classList.contains('flow-action-stack--docked') === docked", docked);
            await page.EvaluateAsync("async () => { await document.fonts.ready; await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))); }");
            var state = await page.EvaluateAsync<double[]>("""
                () => {
                    const actions = document.querySelector('.convergence-actions');
                    const back = document.getElementById('backButton').getBoundingClientRect();
                    const next = document.getElementById('nextButton').getBoundingClientRect();
                    return [actions.firstElementChild.id === 'backButton' ? 1 : 0, back.top, next.top, back.right, next.left];
                }
                """);
            Assert.Equal(1, state[0]);
            Assert.InRange(Math.Abs(state[1] - state[2]), 0, 1);
            Assert.True(state[3] <= state[4], "Back must precede Next in the same visual row.");
            await page.Locator("#backButton").FocusAsync();
            await page.Keyboard.PressAsync("Tab");
            await Assertions.Expect(page.Locator("#nextButton")).ToBeFocusedAsync();
            await ExpectNoHorizontalOverflowAsync(page);
        }
    }

    [Fact]
    public async Task BannerIdentity_AndExternalListenersSurviveEveryStage()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply?fake=1");
        await ReadyAsync(page);
        await page.EvaluateAsync("""
            () => {
                window.savedBanner = document.getElementById('illustrationImage');
                window.bannerEvents = 0;
                savedBanner.addEventListener('review-banner', () => window.bannerEvents++);
                for (const stage of [2, 3, 4, 5, 6, 7, 6, 5, 4, 3, 2, 1, 4]) {
                    currentStage = stage; goToStage(stage);
                    document.getElementById('illustrationImage').dispatchEvent(new Event('review-banner'));
                }
            }
            """);
        Assert.True(await page.EvaluateAsync<bool>("() => savedBanner.isConnected && savedBanner === document.getElementById('illustrationImage') && bannerEvents === 13"));
        await page.RunAndWaitForFileChooserAsync(() => page.Locator("#illustrationImage").ClickAsync());
        await page.EvaluateAsync("() => { currentStage = 3; goToStage(3); window.unexpectedChooser = 0; document.getElementById('profilePicInput').addEventListener('click', () => unexpectedChooser++); }");
        await page.Locator("#illustrationImage").ClickAsync();
        Assert.Equal(0, await page.EvaluateAsync<int>("() => unexpectedChooser"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DelayedAndFailedBanners_NeverPaintThePreviousStageOrBlockNavigation(bool jpegOnly)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/assets/content-images/apply-encouragement*", async route =>
        {
            requested.TrySetResult();
            await release.Task;
            await route.ContinueAsync();
        });
        await context.RouteAsync("**/assets/content-images/apply-interview*", route => route.AbortAsync());
        var page = await context.NewPageAsync();
        if (jpegOnly)
        {
            var cdp = await context.NewCDPSessionAsync(page);
            await cdp.SendAsync("Emulation.setDisabledImageTypes", new() { ["imageTypes"] = new[] { "webp" } });
        }
        await page.GotoAsync("/apply?fake=1", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await ReadyAsync(page);
        await page.Locator("#illustrationImage").EvaluateAsync("image => image.decode()");
        // Firefox can resolve decode() for the old picture while its replacement is still loading.
        if (!jpegOnly)
            await page.Locator("#illustrationImage").EvaluateAsync("image => { image.decode = async () => { delete image.decode; }; }");
        await page.Locator("#nextButton").ClickAsync();
        try
        {
            await requested.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("hidden", await page.Locator("#illustrationImage").EvaluateAsync<string>("image => getComputedStyle(image).visibility"));
            await Assertions.Expect(page.Locator("#why")).ToBeFocusedAsync();
            await Assertions.Expect(page.Locator("#nextButton")).ToBeEnabledAsync();
            await page.Locator("#nextButton").ClickAsync();
            await page.WaitForFunctionAsync("() => document.getElementById('illustrationPicture').dataset.bannerState === 'failed'");
        }
        finally { release.TrySetResult(); }
        Assert.Equal("hidden", await page.Locator("#illustrationImage").EvaluateAsync<string>("image => getComputedStyle(image).visibility"));
        await Assertions.Expect(page.Locator("h1")).ToHaveTextAsync("The price of glory");
        await page.Locator("#nextButton").ClickAsync();
        await page.WaitForFunctionAsync("() => document.getElementById('illustrationPicture').dataset.bannerState === 'ready'");
        var revealed = await page.Locator("#illustrationImage").EvaluateAsync<string>("image => image.currentSrc");
        Assert.Contains("apply-reveal", revealed);
        if (jpegOnly) Assert.EndsWith("apply-reveal.jpg", revealed);
    }

    [Theory]
    [InlineData(390, 844, 3, 16, false, "-1280.webp")]
    [InlineData(1440, 900, 1, 16, false, "-640.webp")]
    [InlineData(360, 844, 2, 32, false, "-640.webp")]
    [InlineData(390, 844, 3, 16, true, ".jpg")]
    public async Task StageBanners_AreSizedForTheScreenAndAlreadyThereOnNext(
        int width, int height, float scale, int fontSize, bool jpegOnly, string size)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height }, DeviceScaleFactor = scale, ReducedMotion = ReducedMotion.Reduce
        });
        // Playwright routing switches the HTTP cache off; a visitor's browser keeps it.
        await context.UnrouteAllAsync(new() { Behavior = UnrouteBehavior.Wait });
        var page = await context.NewPageAsync();
        var cdp = await context.NewCDPSessionAsync(page);
        await cdp.SendAsync("Page.setFontSizes", new() { ["fontSizes"] = new { standard = fontSize } });
        // Disabled image types force no-cache requests in Chromium 161. Exercise that
        // path above. Here let the native picture selector fall through to JPEG
        // without disabling the cache whose reuse this test measures.
        if (jpegOnly)
            await page.AddInitScriptAsync("""
                new MutationObserver((_, observer) => {
                    const webp = document.querySelector('#illustrationPicture source[type="image/webp"]');
                    if (!webp) return;
                    webp.media = 'not all';
                    observer.disconnect();
                }).observe(document, { subtree: true, childList: true });
                """);
        await cdp.SendAsync("Network.enable");
        await cdp.SendAsync("Network.setBlockedURLs", new Dictionary<string, object>
        {
            ["urls"] = new[] { "*://cdnjs.cloudflare.com/*", "*://cdn.jsdelivr.net/*", "*://www.googletagmanager.com/*", "*://ipapi.co/*", "*://github.com/user-attachments/*" }
        });
        await page.GotoAsync("/apply?fake=1");
        await ReadyAsync(page);
        await page.WaitForFunctionAsync("() => document.getElementById('illustrationPicture').dataset.bannerState === 'ready'");
        Assert.EndsWith("apply-arena" + size, await page.Locator("#illustrationImage").EvaluateAsync<string>("image => image.currentSrc"));
        var banners = new[] { "apply-encouragement", "apply-interview", "apply-reveal", "apply-bloodwork", "apply-daydream", "apply-first-step" };
        for (var stage = 2; stage <= 7; stage++)
        {
            var file = banners[stage - 2] + size;
            // The next stage's banner downloads while the visitor reads the current one.
            await page.WaitForFunctionAsync("file => performance.getEntriesByType('resource').some(entry => entry.name.endsWith(file) && entry.responseEnd > 0)", file);
            // Check cache reuse directly. Elapsed time includes all of Next's layout
            // and rendering work, which can exceed a network delay on a busy runner.
            var arrival = await page.EvaluateAsync<string>("""
                async ({ stage, file }) => {
                    const image = document.getElementById('illustrationImage');
                    const started = performance.now();
                    document.getElementById('nextButton').click();
                    await new Promise(requestAnimationFrame);
                    if (currentStage !== stage || !image.currentSrc.endsWith(file)) return 'wrong banner';
                    if (!image.complete || !image.naturalWidth) return 'not available on the first frame';
                    await image.decode();
                    await new Promise(requestAnimationFrame);
                    if (performance.getEntriesByName(image.currentSrc).some(entry => entry.startTime >= started && entry.transferSize > 0))
                        return 'downloaded again';
                    return image.parentElement.dataset.bannerState;
                }
                """, new { stage, file });
            Assert.True(arrival == "ready", $"Stage {stage}'s banner on Next ({file}): {arrival}.");
        }
    }

    [Fact]
    public async Task RotatingOnStageFour_OnlyLoadsLargerBannersForThisStageAndTheNext()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 320, Height = 844 }, DeviceScaleFactor = 2, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        var largeBanners = new System.Collections.Concurrent.ConcurrentQueue<string>();
        page.Request += (_, request) =>
        {
            if (request.Url.EndsWith("-1280.webp", StringComparison.Ordinal))
                largeBanners.Enqueue(new Uri(request.Url).Segments[^1]);
        };
        await page.GotoAsync("/apply?fake=1");
        await ReadyAsync(page);
        foreach (var next in new[] { "encouragement", "interview", "reveal" })
        {
            await WaitForBannerAsync($"apply-{next}-640.webp");
            await page.Locator("#nextButton").ClickAsync();
        }
        await WaitForBannerAsync("apply-bloodwork-640.webp");
        await page.SetViewportSizeAsync(768, 844);
        await WaitForBannerAsync("apply-bloodwork-1280.webp");
        Assert.Equal(new[] { "apply-bloodwork-1280.webp", "apply-reveal-1280.webp" }, largeBanners.Distinct().Order());

        Task WaitForBannerAsync(string file) => page.WaitForFunctionAsync(
            "file => performance.getEntriesByType('resource').some(entry => entry.name.endsWith('/' + file))", file);
    }

    [Fact]
    public async Task RapidAndInterruptedEntrances_KeepControlsAndFocusStable()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.NoPreference });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply?fake=1");
        await ReadyAsync(page);
        await page.EvaluateAsync("async () => { await document.fonts.ready; currentStage = 2; goToStage(2, { focus: true }); }");
        var positions = await page.EvaluateAsync<double[][]>("""
            async () => {
                const positions = [];
                for (let frame = 0; frame < 20; frame++) {
                    const box = document.getElementById('why').getBoundingClientRect();
                    positions.push([box.left, box.top, parseFloat(getComputedStyle(document.getElementById('whyField')).opacity)]);
                    await new Promise(requestAnimationFrame);
                }
                return positions;
            }
            """);
        Assert.All(positions, box =>
        {
            Assert.InRange(Math.Abs(box[0] - positions[0][0]), 0, 0.5);
            Assert.InRange(Math.Abs(box[1] - positions[0][1]), 0, 0.5);
            Assert.Equal(1, box[2]);
        });
        await Assertions.Expect(page.Locator("#why")).ToBeFocusedAsync();
        await page.EvaluateAsync("() => { for (const stage of [3, 4, 3, 2, 1, 2]) { currentStage = stage; goToStage(stage, { focus: true }); } goToStage(2); }");
        Assert.False(await page.Locator(".convergence-stage-layout").EvaluateAsync<bool>("card => card.classList.contains('convergence-stage-enter')"));
        await page.EvaluateAsync("() => { currentStage = 1; goToStage(1, { focus: true }); }");
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
        await page.WaitForFunctionAsync("() => !document.querySelector('.convergence-stage-enter')");
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.NoPreference });
        Assert.Equal("none", await page.Locator("h1").EvaluateAsync<string>("title => getComputedStyle(title).animationName"));
        await Assertions.Expect(page.Locator("#name")).ToBeFocusedAsync();
        await page.EvaluateAsync("() => { currentStage = 3; goToStage(3); }");
        await page.WaitForFunctionAsync("() => !document.querySelector('.convergence-stage-enter')");
        await Assertions.Expect(page.Locator("#subStage3")).ToHaveAttributeAsync("aria-current", "step");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PortraitCrop_RemainsPendingAcrossBackAndLateFileReads(bool delayRead)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply?fake=1");
        await ReadyAsync(page);
        if (delayRead) await page.EvaluateAsync("""
            () => {
                const prepare = LwcUploadPhoto.prepareCrop;
                LwcUploadPhoto.prepareCrop = async file => {
                    const blob = await prepare(file);
                    await new Promise(resolve => {
                        window.releaseProfileRead = () => { window.releaseProfileRead = null; resolve(); };
                    });
                    return blob;
                };
            }
            """);
        await page.EvaluateAsync("() => { currentStage = 4; goToStage(4); }");
        var webRoot = App.Services.GetRequiredService<IWebHostEnvironment>().WebRootPath;
        await page.Locator("#profilePicInput").SetInputFilesAsync(Path.Combine(webRoot, "assets", "content-images", "play-athlete-placeholder.jpg"));
        if (delayRead) await page.WaitForFunctionAsync("() => window.releaseProfileRead");
        else await Assertions.Expect(page.Locator("#croppingPart")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#nextButton")).ToBeDisabledAsync();
        // Back stays reachable while the photo reads; the open crop keeps it out of reach.
        if (delayRead) await page.Locator("#backButton").ClickAsync();
        else await page.EvaluateAsync("() => { currentStage = 3; goToStage(3); }");
        if (delayRead) await page.EvaluateAsync("() => window.releaseProfileRead()");
        await Assertions.Expect(page.Locator("#nextButton")).ToBeEnabledAsync();
        await page.Locator("#nextButton").ClickAsync();
        await Assertions.Expect(page.Locator("#croppingPart")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#nextButton")).ToBeDisabledAsync();
        await page.WaitForFunctionAsync("() => document.querySelector('#croppingPart .cropper-crop-box')?.getBoundingClientRect().width > 0");
        await page.Locator("#cancelProfileCropButton").ClickAsync();
        await Assertions.Expect(page.Locator("#nextButton")).ToBeEnabledAsync();
        await Assertions.Expect(page.Locator("#uploadPart")).ToBeVisibleAsync();

        // Encoding may finish after Back. It must keep the saved portrait without
        // painting it over another banner or enabling an invalid identity stage.
        await page.Locator("#profilePicInput").SetInputFilesAsync(Path.Combine(webRoot, "assets", "content-images", "play-athlete-placeholder.jpg"));
        if (delayRead)
        {
            await page.WaitForFunctionAsync("() => applicationProfilePending");
            await page.WaitForFunctionAsync("() => window.releaseProfileRead");
            await page.EvaluateAsync("() => window.releaseProfileRead()");
        }
        await page.WaitForFunctionAsync("() => document.querySelector('#croppingPart .cropper-crop-box')?.getBoundingClientRect().width > 0");
        await page.WaitForFunctionAsync("async () => (await document.getElementById('cropperImage').cropper?.toCanvas())?.width > 0");
        await page.EvaluateAsync("() => { window.optimizeImageClient = raw => new Promise(resolve => { window.releaseProfileSave = () => resolve({ dataUrl: raw }); }); }");
        await page.Locator("#cropButton").ClickAsync();
        await page.WaitForFunctionAsync("() => window.releaseProfileSave");
        Assert.True(await page.EvaluateAsync<bool>("() => document.getElementById('cropperImage').cropper.disabled"));
        await page.EvaluateAsync("() => { currentStage = 1; document.getElementById('name').value = ''; goToStage(1); window.releaseProfileSave(); }");
        await page.WaitForFunctionAsync("() => !applicationProfilePending");
        await Assertions.Expect(page.Locator("#nextButton")).ToBeDisabledAsync();
        await Assertions.Expect(page.Locator("#profileImage")).ToBeHiddenAsync();
        await page.EvaluateAsync("() => { currentStage = 4; goToStage(4); }");
        await Assertions.Expect(page.Locator("#profileImage")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#nextButton")).ToBeEnabledAsync();

        // Selecting another file while the previous crop encodes makes that
        // older result obsolete. Keep the newer crop and its pending readiness.
        async Task SelectPortraitAsync()
        {
            await page.Locator("#profilePicInput").SetInputFilesAsync(Path.Combine(webRoot, "assets", "content-images", "play-athlete-placeholder.jpg"));
            if (delayRead)
            {
                await page.WaitForFunctionAsync("() => window.releaseProfileRead");
                await page.EvaluateAsync("() => window.releaseProfileRead()");
            }
            await page.WaitForFunctionAsync("async () => (await document.getElementById('cropperImage').cropper?.toCanvas())?.width > 0");
        }
        await SelectPortraitAsync();
        await page.EvaluateAsync("() => { window.releaseProfileSave = null; }");
        await page.Locator("#cropButton").ClickAsync();
        await page.WaitForFunctionAsync("() => window.releaseProfileSave");
        await SelectPortraitAsync();
        Assert.False(await page.EvaluateAsync<bool>("() => document.getElementById('cropperImage').cropper.disabled"));
        await page.EvaluateAsync("() => window.releaseProfileSave()");
        await Assertions.Expect(page.Locator("#cropButton")).ToBeEnabledAsync();
        await Assertions.Expect(page.Locator("#croppingPart")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#nextButton")).ToBeDisabledAsync();
        Assert.True(await page.EvaluateAsync<bool>("() => applicationProfilePending"));
        await page.Locator("#cancelProfileCropButton").ClickAsync();
        await Assertions.Expect(page.Locator("#nextButton")).ToBeEnabledAsync();
    }

    [Theory]
    [InlineData(160, 320)]
    [InlineData(195, 422)]
    public async Task NarrowReflow_KeepsNativeSelectionAndActionWordsWhole(int width, int height)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply?fake=1");
        await ReadyAsync(page);
        await page.Locator("#division").SelectOptionAsync("Women's");
        foreach (var stage in new[] { 1, 3, 4, 7 })
        {
            await page.EvaluateAsync("stage => { currentStage = stage; goToStage(stage); window.LwcFlowActionDock.refreshNow(); }", stage);
            await page.EvaluateAsync("async () => { await document.fonts.ready; await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))); }");
            await page.WaitForFunctionAsync("() => !document.querySelector('.convergence-actions.flow-action-stack--dock-entering')");
            var issues = await page.EvaluateAsync<string[]>("""
                () => {
                    const issues = [];
                    for (const button of document.querySelectorAll('.convergence-actions button, .convergence-upload-action button')) {
                        const box = button.getBoundingClientRect();
                        if (!box.width) continue;
                        const icon = button.querySelector('i')?.getBoundingClientRect();
                        const label = button.querySelector('.flow-action__label');
                        const walker = document.createTreeWalker(label, NodeFilter.SHOW_TEXT);
                        let node;
                        while (node = walker.nextNode()) for (const word of node.textContent.matchAll(/\S+/g)) {
                            const range = document.createRange();
                            range.setStart(node, word.index); range.setEnd(node, word.index + word[0].length);
                            const glyphs = [...range.getClientRects()];
                            if (new Set(glyphs.map(rect => Math.round(rect.top))).size > 1) issues.push('Split word: ' + word[0]);
                            if (glyphs.some(rect => rect.left < box.left - 1 || rect.right > box.right + 1)) issues.push('Clipped word: ' + word[0]);
                            if (icon && glyphs.some(rect => Math.min(rect.right, icon.right) - Math.max(rect.left, icon.left) > 1
                                && Math.min(rect.bottom, icon.bottom) - Math.max(rect.top, icon.top) > 1)) issues.push('Icon overlaps: ' + word[0]);
                        }
                    }
                    const select = document.getElementById('division');
                    if (select.getBoundingClientRect().width) {
                        const style = getComputedStyle(select), context = document.createElement('canvas').getContext('2d');
                        // Numeric variants can make style.font empty; retain the rendered font size.
                        context.font = `${style.fontStyle} ${style.fontWeight} ${style.fontSize} ${style.fontFamily}`;
                        context.letterSpacing = style.letterSpacing;
                        const available = select.clientWidth - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight) - 20;
                        if (context.measureText(select.selectedOptions[0].textContent).width > available + 1) issues.push('Native selected text is clipped');
                    }
                    return issues;
                }
                """);
            Assert.Empty(issues);
            var overflow = await page.EvaluateAsync<double>("() => document.documentElement.scrollWidth - innerWidth");
            var outside = overflow > 1 ? await page.EvaluateAsync<string>("() => JSON.stringify([...document.body.querySelectorAll('*')].filter(e => e.getBoundingClientRect().width && e.getBoundingClientRect().right > innerWidth + 1).map(e => [e.tagName, e.id, e.className, e.textContent.slice(0, 80), e.getBoundingClientRect().right]))") : "";
            Assert.True(overflow <= 1, $"Stage {stage}: {overflow}px horizontal overflow at {width}px. {outside}");
        }
    }

    [Theory]
    [InlineData(160, 320, 100)]
    [InlineData(195, 422, 100)]
    [InlineData(390, 844, 200)]
    public async Task PortraitCrop_ReflowsInsideTheAvailableStage(int width, int height, int textPercent)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1440, Height = 900 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/apply?fake=1");
        await ReadyAsync(page);
        await page.EvaluateAsync("() => { currentStage = 4; goToStage(4); }");
        var webRoot = App.Services.GetRequiredService<IWebHostEnvironment>().WebRootPath;
        await page.Locator("#profilePicInput").SetInputFilesAsync(Path.Combine(webRoot, "assets", "content-images", "play-athlete-placeholder.jpg"));
        await page.WaitForFunctionAsync("async () => (await document.getElementById('cropperImage').cropper?.toCanvas())?.width > 0");
        await page.SetViewportSizeAsync(width, height);
        await page.EvaluateAsync("percent => document.documentElement.style.fontSize = percent + '%'", textPercent);
        await page.WaitForFunctionAsync("""
            () => {
                const preview = document.querySelector('.convergence-crop-preview').getBoundingClientRect();
                const container = document.querySelector('#croppingPart .cropper-container').getBoundingClientRect();
                const crop = document.querySelector('#croppingPart .cropper-crop-box').getBoundingClientRect();
                return container.width > 0 && container.left >= preview.left - 1 && container.right <= preview.right + 1
                    && crop.width > 0 && crop.height > 0 && crop.left >= container.left - 1 && crop.right <= container.right + 1
                    && crop.top >= container.top - 1 && crop.bottom <= container.bottom + 1;
            }
            """, options: new() { Timeout = 5_000 });
        await Assertions.Expect(page.Locator("#nextButton")).ToBeDisabledAsync();
        // The open crop keeps Back out of reach; a stage change from script still hides it.
        await page.EvaluateAsync("() => { currentStage = 3; goToStage(3); }");
        await page.SetViewportSizeAsync(width + 20, height);
        await page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
        Assert.True(await page.EvaluateAsync<bool>("() => document.getElementById('cropperImage').cropper.disabled"));
        await page.Locator("#nextButton").ClickAsync();
        await page.WaitForFunctionAsync("() => { const image = document.getElementById('cropperImage'); const stage = document.querySelector('.convergence-crop-stage'); return image.cropper.ready && !image.cropper.disabled && Math.abs(image.cropper.getContainerData().width - stage.clientWidth) <= 1; }");
        await Assertions.Expect(page.Locator("#nextButton")).ToBeDisabledAsync();
        await page.WaitForFunctionAsync("() => !document.getElementById('cropButton').disabled");
        await Assertions.Expect(page.Locator("#cropButton")).ToBeFocusedAsync();
        await page.Locator("#cancelProfileCropButton").ClickAsync();
        await Assertions.Expect(page.Locator("#nextButton")).ToBeEnabledAsync();
        await ExpectNoHorizontalOverflowAsync(page);
    }
}
