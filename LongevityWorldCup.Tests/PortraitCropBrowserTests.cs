using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed class PortraitCropBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task KeyboardCrop_IsScopedToTheCanvas_AndCancelPreservesThePortrait(bool apply)
    {
        await using var context = await ContextAsync();
        var page = await PrepareAsync(context, apply);
        var image = apply ? "cropperImage" : "changeProfileCropperImage";
        var stage = page.Locator("[data-lwc-crop-stage] cropper-canvas");
        await stage.FocusAsync();
        await Assertions.Expect(stage).ToBeFocusedAsync();
        // The square photo starts whole in the window, so zoom in before moving across it.
        var before = await DataAsync(page, image);
        await page.Keyboard.PressAsync("+");
        var zoomed = await DataAsync(page, image);
        Assert.True(zoomed[2] < before[2]);
        var zoomOut = page.GetByRole(AriaRole.Button, new() { Name = "Zoom out" });
        var slider = page.GetByRole(AriaRole.Slider, new() { Name = "Zoom" });
        var zoomIn = page.GetByRole(AriaRole.Button, new() { Name = "Zoom in" });
        foreach (var control in new[] { zoomOut, slider, zoomIn })
        {
            await page.Keyboard.PressAsync("Tab");
            await Assertions.Expect(control).ToBeFocusedAsync();
            var target = (await control.BoundingBoxAsync())!;
            Assert.True(target.Width >= 44 && target.Height >= 44);
        }
        await page.Keyboard.PressAsync("Enter");
        Assert.True((await DataAsync(page, image))[2] < zoomed[2]);
        await zoomOut.PressAsync("Enter");
        zoomed = await DataAsync(page, image);
        await stage.FocusAsync();
        await page.Keyboard.PressAsync("ArrowRight");
        var moved = await DataAsync(page, image);
        Assert.True(moved[0] > zoomed[0]);
        Assert.Equal(zoomed[2], moved[2], 4);
        await page.Keyboard.PressAsync("Delete");
        await Assertions.Expect(page.Locator("cropper-selection")).ToHaveCountAsync(1);
        var adjusted = await DataAsync(page, image);
        var cancel = page.Locator(apply ? "#cancelProfileCropButton" : "#changeProfileCancelButton");
        await cancel.FocusAsync();
        await page.Keyboard.PressAsync("ArrowRight");
        Assert.Equal(adjusted, await DataAsync(page, image));
        await cancel.ClickAsync();
        await Assertions.Expect(page.Locator(apply ? "#uploadButton" : "#changeProfilePicButton")).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator("[data-lwc-crop-stage], .lwc-crop-ambient")).ToHaveCountAsync(0);
        if (!apply) await Assertions.Expect(page.Locator("#submitButton")).ToBeDisabledAsync();
    }

    [Fact]
    public async Task EditProfile_CancelReleasesTheCropDialogBeforeItCanReopen()
    {
        await using var context = await ContextAsync();
        var page = await PrepareAsync(context, apply: false);
        var save = page.Locator("#changeProfileCropButton");
        await Assertions.Expect(save).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Shift");
        Assert.True(await page.EvaluateAsync<bool>("() => LwcMotion.enabled()"));
        // A pending display transition can leave the reopened dialog without
        // a layout box when it requests focus. Check in the same task as Cancel.
        var stillRendered = await page.Locator("#changeProfileCropperModal").EvaluateAsync<bool>("""
            dialog => {
                dialog.querySelector('#changeProfileCancelButton').click();
                return dialog.getClientRects().length !== 0;
            }
            """);
        Assert.False(stillRendered);
        await ChoosePhotoAsync(page, apply: false, 1600, 900);
        await Assertions.Expect(save).ToBeFocusedAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SavedPortrait_ReusesItsOwnPreparedPhotoAndLastSavedFraming(bool apply)
    {
        await using var context = await ContextAsync();
        var page = await PrepareAsync(context, apply);
        var image = apply ? "cropperImage" : "changeProfileCropperImage";
        var save = page.Locator(apply ? "#cropButton" : "#changeProfileCropButton");
        var portrait = page.Locator(".lwc-crop-adjust");
        await Assertions.Expect(save).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Escape");
        await page.EvaluateAsync("""
            apply => {
                const prepare = LwcUploadPhoto.prepareCrop;
                window.preparations = 0;
                LwcUploadPhoto.prepareCrop = async file => {
                    ++window.preparations;
                    const source = await prepare(file);
                    if (apply) {
                        // Another file selection while this photo prepares must never own its crop.
                        const proof = document.getElementById('proofPicInput');
                        const transfer = new DataTransfer();
                        transfer.items.add(new File(['test'], 'proof.pdf', {type:'application/pdf'}));
                        proof.files = transfer.files;
                        proof.dispatchEvent(new Event('change', {bubbles:true}));
                    }
                    return source;
                };
            }
            """, apply);
        await ChoosePhotoAsync(page, apply, 1600, 900);
        await page.EvaluateAsync("id => document.getElementById(id).cropper.setData({x:115,y:80,width:660})", image);
        var saved = await DataAsync(page, image);
        await save.ClickAsync();
        await Assertions.Expect(portrait).ToBeVisibleAsync();
        await page.EvaluateAsync("""
            () => {
                window.replayed = [];
                document.addEventListener('change', e => {
                    if (e.target.type === 'file') window.replayed.push(e.target.id);
                }, true);
            }
            """);

        async Task ReopenAsync()
        {
            await portrait.PressAsync("Enter");
            Assert.Empty(await page.EvaluateAsync<string[]>("() => window.replayed"));
            Assert.Equal(1, await page.EvaluateAsync<int>("() => window.preparations"));
            await Assertions.Expect(save).ToBeFocusedAsync();
            var actual = await DataAsync(page, image);
            for (var i = 0; i < saved.Length; i++) Assert.Equal(saved[i], actual[i], 3);
        }

        await page.SetViewportSizeAsync(844, 390);
        var preview = page.Locator(apply ? "#profileImage" : ".edit-profile-visual .illustration");
        var savedSrc = await preview.GetAttributeAsync("src");
        await ReopenAsync();
        await page.EvaluateAsync("id => document.getElementById(id).cropper.zoomBy(1.5)", image);
        await page.Keyboard.PressAsync("Escape");
        Assert.Empty(await page.Locator(".lwc-crop-flight").AllAsync());
        Assert.Equal(savedSrc, await preview.GetAttributeAsync("src"));
        await Assertions.Expect(portrait).ToBeFocusedAsync();
        await ReopenAsync();
        await page.EvaluateAsync("id => document.getElementById(id).cropper.pan(15, 10)", image);
        saved = await DataAsync(page, image);
        await save.ClickAsync();
        await Assertions.Expect(portrait).ToBeFocusedAsync();
        await ReopenAsync();

        // Moving on immediately after Cancel must win over any pending focus restoration.
        var picker = page.Locator(apply ? "#uploadButton" : "#changeProfilePicButton");
        await picker.EvaluateAsync("""
            async button => {
                document.querySelector('#cancelProfileCropButton, #changeProfileCancelButton').click();
                button.focus();
                await new Promise(requestAnimationFrame);
            }
            """);
        await Assertions.Expect(picker).ToBeFocusedAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FixedWindow_PhotoMovesBeneathItAndAlwaysCoversIt(bool apply)
    {
        await using var context = await ContextAsync();
        var page = await PrepareAsync(context, apply);
        var image = apply ? "cropperImage" : "changeProfileCropperImage";
        var window = page.Locator("[data-lwc-crop-stage] cropper-selection");
        var zoom = page.Locator("[data-lwc-crop-stage] .lwc-crop-zoom input");
        foreach (var (width, height) in new[] { (1200, 500), (500, 1200) })
        {
            await ChoosePhotoAsync(page, apply, width, height);
            var side = Math.Min(width, height);
            var start = await DataAsync(page, image);
            // The whole shorter side fills the window. A tall photo starts with the
            // window centred on its upper third line, where the head usually is.
            Assert.Equal(side, start[2], 1);
            Assert.Equal((width - side) / 2.0, start[0], 1);
            Assert.Equal(height > width ? height / 3.0 - side / 2.0 : 0, start[1], 1);
            Assert.Equal("0", await zoom.InputValueAsync());
            // The application preview slides into place after the cropper reports ready.
            if (apply) await WaitForFiniteAnimationsAsync(page, ".convergence-crop-preview");
            await window.EvaluateAsync("e => e.closest('[data-lwc-crop-stage]').scrollIntoView({ block: 'center' })");
            var frame = (await window.BoundingBoxAsync())!;
            var centreX = frame.X + frame.Width / 2;
            var centreY = frame.Y + frame.Height / 2;
            for (var round = 0; round < 3; round++)
            {
                await zoom.FillAsync("500");
                var zoomed = await DataAsync(page, image);
                Assert.True(zoomed[2] < side * .75, $"Round {round}: the slider did not zoom in ({zoomed[2]}).");
                // A drag that starts inside the window moves the photo, never the window,
                // and stops where the photo's edge meets the window.
                for (var i = 0; i < 8; i++) await DragAsync(page, centreX, centreY, 160, 160);
                var corner = await DataAsync(page, image);
                AssertCovered(corner, width, height);
                Assert.Equal(0, corner[0], 1);
                Assert.Equal(0, corner[1], 1);
                for (var i = 0; i < 8; i++) await DragAsync(page, centreX, centreY, -160, -160);
                corner = await DataAsync(page, image);
                AssertCovered(corner, width, height);
                Assert.Equal(width, corner[0] + corner[2], 1);
                Assert.Equal(height, corner[1] + corner[3], 1);
                // Zooming out at the corner keeps the photo over the whole window.
                await zoom.FillAsync("0");
                var whole = await DataAsync(page, image);
                AssertCovered(whole, width, height);
                Assert.Equal(side, whole[2], 1);
                var now = (await window.BoundingBoxAsync())!;
                Assert.True(Math.Abs(now.X - frame.X) < .5 && Math.Abs(now.Y - frame.Y) < .5 && Math.Abs(now.Width - frame.Width) < .5,
                    $"Round {round}: the window moved or resized.");
            }

            // A two-finger spread zooms in and still covers the window.
            var cdp = await context.NewCDPSessionAsync(page);
            await cdp.SendAsync("Input.dispatchTouchEvent", new() { ["type"] = "touchStart", ["touchPoints"] = new[] {
                new { x = centreX - 30, y = centreY, id = 1 }, new { x = centreX + 30, y = centreY, id = 2 } } });
            for (var step = 1; step <= 8; step++)
                await cdp.SendAsync("Input.dispatchTouchEvent", new() { ["type"] = "touchMove", ["touchPoints"] = new[] {
                    new { x = centreX - 30 - step * 10, y = centreY, id = 1 }, new { x = centreX + 30 + step * 10, y = centreY, id = 2 } } });
            await cdp.SendAsync("Input.dispatchTouchEvent", new() { ["type"] = "touchEnd", ["touchPoints"] = Array.Empty<object>() });
            await cdp.DetachAsync();
            var pinched = await DataAsync(page, image);
            AssertCovered(pinched, width, height);
            Assert.True(pinched[2] < side - 1, $"A pinch did not zoom in ({pinched[2]}).");
            Assert.NotEqual("0", await zoom.InputValueAsync());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Landing_InterruptedOrReplacedPortraitNeverStaysHidden(bool replaceSource)
    {
        await using var context = await ContextAsync();
        var page = await PrepareAsync(context, false);
        await page.Locator("#changeProfileCancelButton").ClickAsync();
        await page.EvaluateAsync("""
            async replaceSource => {
                const target = document.querySelector('.edit-profile-visual .illustration');
                target.scrollIntoView({block:'center'});
                const from = target.getBoundingClientRect();
                LwcPortraitCropper.land(from, target.src, target);
                await new Promise(r => setTimeout(r, 70));
                if (replaceSource) target.src = '/assets/logo.png';
                else LwcPortraitCropper.land(from, target.src, target);
            }
            """, replaceSource);
        await page.WaitForFunctionAsync("() => !document.querySelector('.lwc-crop-flight')");
        Assert.Equal("", await page.Locator(".edit-profile-visual .illustration").EvaluateAsync<string>("e => e.style.opacity"));
    }

    [Theory]
    [InlineData(390, 844, true, false)]
    [InlineData(390, 844, true, true)]
    [InlineData(320, 568, true, false)]
    [InlineData(252, 417, false, false)]
    [InlineData(195, 422, false, true)]
    public async Task CropDialog_ShortContentFitsWithLargeTextAndZoomSizedViewports(int width, int height, bool largeText, bool dark)
    {
        await using var context = await ContextAsync();
        var page = await PrepareAsync(context, false);
        await page.EmulateMediaAsync(new() { ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light });
        await page.SetViewportSizeAsync(width, height);
        if (largeText) await page.AddStyleTagAsync(new() { Content = "html {font-size:200% !important;}" });
        await page.EvaluateAsync("() => document.fonts.ready");
        await WaitForFiniteAnimationsAsync(page);
        var dialog = page.Locator("#changeProfileCropperModal");
        Assert.True(await dialog.EvaluateAsync<bool>("e => e.scrollHeight <= e.clientHeight + 1 && e.scrollWidth <= e.clientWidth + 1"));
        foreach (var selector in new[] { "#changeProfileCropButton", "#changeProfileCancelButton" })
        {
            var button = page.Locator(selector);
            await button.FocusAsync();
            Assert.True(await button.EvaluateAsync<bool>("""
                e => { const r=e.getBoundingClientRect(), d=e.closest('[role=dialog]').getBoundingClientRect();
                    const range=document.createRange();range.selectNodeContents(e.querySelector('.flow-action__label'));
                    return r.top>=d.top && r.bottom<=d.bottom && [...range.getClientRects()].every(t=>t.left>=r.left && t.right<=r.right && t.top>=r.top && t.bottom<=r.bottom); }
                """));
        }
    }

    [Theory]
    [InlineData(390, 844, false, false)]
    [InlineData(1440, 900, false, true)]
    [InlineData(844, 390, false, false)]
    [InlineData(844, 390, true, true)]
    [InlineData(844, 481, false, false)]
    [InlineData(320, 240, false, true)]
    [InlineData(160, 284, false, false)]
    [InlineData(844, 320, false, true, true)]
    public async Task ApplicationCrop_OpensAsADialogWithEveryCommandInViewAndKeepsTheSelectionOnResize(int width, int height, bool rotateDuringEntrance, bool dark, bool largeText = false)
    {
        await using var context = await ContextAsync();
        var page = await PrepareAsync(context, true, rotateDuringEntrance);
        await page.EmulateMediaAsync(new() { ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light });
        await page.SetViewportSizeAsync(width, height);
        if (largeText) await page.AddStyleTagAsync(new() { Content = "html {font-size:200% !important;}" });
        if (rotateDuringEntrance)
            await page.EvaluateAsync("() => { for (const animation of document.querySelector('.convergence-stage-layout').getAnimations()) animation.play(); }");
        await WaitForFiniteAnimationsAsync(page);
        await page.WaitForFunctionAsync("() => Math.abs(document.getElementById('cropperImage').cropper.getContainerData().height - document.querySelector('.convergence-crop-stage').clientHeight) <= 1");
        var before = await DataAsync(page, "cropperImage");
        // Choosing a photo opens the crop over the page: the photo, its zoom, Crop and Cancel
        // all show at once, nothing needs scrolling, and nothing behind it can be pressed.
        Assert.Equal("", await page.EvaluateAsync<string>("""
            () => {
                const problems = [];
                const stage = document.querySelector('[data-lwc-crop-stage]');
                const reachable = (element, owner = element) => {
                    const r = element.getBoundingClientRect();
                    return r.width > 0 && r.height > 0 && r.top >= -.5 && r.left >= -.5 && r.bottom <= innerHeight + .5 && r.right <= innerWidth + .5
                        && owner.contains(document.elementFromPoint(r.left + r.width / 2, r.top + r.height / 2));
                };
                if (!reachable(stage.querySelector('cropper-selection'), stage)) problems.push('the photo window is not fully in view');
                if (stage.querySelector('cropper-selection').getBoundingClientRect().width < 80) problems.push('the photo is too small to frame');
                for (const control of stage.querySelectorAll('.lwc-crop-zoom > *')) {
                    const r = control.getBoundingClientRect();
                    if (!reachable(control) || r.width < 44 || r.height < 44) problems.push('the zoom is not fully usable');
                }
                for (const id of ['cropButton', 'cancelProfileCropButton']) {
                    const button = document.getElementById(id);
                    if (!reachable(button)) problems.push(`${id} is not fully in view`);
                    if (button.getBoundingClientRect().height < 44) problems.push(`${id} is shorter than 44px`);
                    const r = button.getBoundingClientRect();
                    const label = document.createRange();
                    label.selectNodeContents(button.querySelector('.flow-action__label'));
                    if ([...label.getClientRects()].some(t => t.left < r.left || t.right > r.right || t.top < r.top || t.bottom > r.bottom))
                        problems.push(`${id} label overflows`);
                }
                const dialog = document.querySelector('#croppingPart [role="dialog"][aria-modal="true"]');
                if (!dialog) problems.push('the crop is not a modal dialog');
                else if (dialog.scrollHeight > dialog.clientHeight + 1 || dialog.scrollWidth > dialog.clientWidth + 1) problems.push('the dialog scrolls');
                if (document.activeElement?.id !== 'cropButton') problems.push('Crop does not hold focus');
                if (!document.getElementById('backButton').closest('[inert]')) problems.push('Back stays live behind the crop');
                if (getComputedStyle(document.body).overflow !== 'hidden' || getComputedStyle(document.scrollingElement).overflowY !== 'hidden')
                    problems.push('the page scrolls behind the crop');
                return problems.join('; ');
            }
            """));
        await page.SetViewportSizeAsync(844, 900);
        // A square 400px photo area returns, with the zoom slider beneath it.
        await page.WaitForFunctionAsync("() => document.getElementById('cropperImage').cropper.getContainerData().height === 448");
        var after = await DataAsync(page, "cropperImage");
        for (var i=0;i<before.Length;i++) Assert.Equal(before[i],after[i],4);
        // Escape puts the crop away and hands the page back.
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator("#croppingPart")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#uploadButton")).ToBeFocusedAsync();
        Assert.False(await page.Locator("#backButton").EvaluateAsync<bool>("e => !!e.closest('[inert]')"));
    }

    [Fact]
    public async Task ApplicationCrop_ContainsKeyboardFocusEvenAfterPressingTheBackdrop()
    {
        await using var context = await ContextAsync();
        var page = await PrepareAsync(context, true);
        await page.Locator("#cancelProfileCropButton").PressAsync("Tab");
        await Assertions.Expect(page.Locator("cropper-canvas")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Shift+Tab");
        await Assertions.Expect(page.Locator("#cancelProfileCropButton")).ToBeFocusedAsync();
        await page.Mouse.ClickAsync(3, 3);
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator("#uploadButton")).ToBeFocusedAsync();
    }

    [Fact]
    public async Task ApplicationCrop_PanningDoesNotMeasureTheBackgroundActions()
    {
        await using var context = await ContextAsync();
        var page = await PrepareAsync(context, true);
        await WaitForFiniteAnimationsAsync(page);
        Assert.Equal(0, await page.EvaluateAsync<int>("""
            async () => {
                const crop = document.getElementById('cropperImage').cropper;
                const next = document.getElementById('nextButton');
                const measure = next.getBoundingClientRect.bind(next);
                let reads = 0;
                next.getBoundingClientRect = () => { reads++; return measure(); };
                crop.zoomBy(2);
                const start = crop.getData().x;
                for (let i = 0; i < 6; i++) {
                    crop.pan(2, 0);
                    await new Promise(requestAnimationFrame);
                }
                if (crop.getData().x <= start) throw new Error('The photo did not move');
                return reads;
            }
            """));
    }

    [Fact]
    public async Task FractionalWindowOffset_ExportsTheLastColumnOfThePhoto()
    {
        await using var context = await ContextAsync();
        var page = await PrepareAsync(context, false);
        await page.SetViewportSizeAsync(768, 601);
        await ChoosePhotoAsync(page, false, 2400, 1000);
        var edge = await page.EvaluateAsync<double[]>("""
            async () => {
                const cropper = document.getElementById('changeProfileCropperImage').cropper;
                cropper.setData({x: 2160, y: 760, width: 240});
                const crop = cropper.getData();
                const canvas = await cropper.toCanvas({width: 256, height: 256});
                const pixel = canvas.getContext('2d').getImageData(255, 255, 1, 1).data;
                return [crop.x + crop.width, crop.y + crop.height, pixel[3]];
            }
            """);
        Assert.Equal(2400, edge[0], 4);
        Assert.Equal(1000, edge[1], 4);
        Assert.Equal(255, edge[2]);
    }

    private async Task<IBrowserContext> ContextAsync()
    {
        var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, HasTouch = true,
            ReducedMotion = ReducedMotion.NoPreference
        });
        await context.AddInitScriptAsync("""
            sessionStorage.setItem('selectedAthlete', JSON.stringify({Name:'Alex Morgan', DisplayName:'Alex Morgan',
                ProfilePic:'/assets/content-images/play-athlete-placeholder.jpg', Division:"Men's", Flag:'United Kingdom',
                PersonalLink:'https://example.com', MediaContact:'press@example.com', Why:'Training for a longer, healthier life.', Biomarkers:[]}));
            localStorage.setItem('selectedAthleteName','Alex Morgan');localStorage.setItem('hasApplication','true');
            """);
        return context;
    }

    private async Task<IPage> PrepareAsync(IBrowserContext context, bool apply, bool holdCardEntrance = false)
    {
        var page = await context.NewPageAsync();
        await page.GotoAsync(apply ? "/apply?fake=1" : "/edit-profile");
        await page.WaitForFunctionAsync("() => !document.documentElement.hasAttribute('data-initial-view') && window.modulesReady");
        if (apply) await page.EvaluateAsync("""
            hold => {
                currentStage = 4;
                goToStage(4);
                // Keep the first frame available while the photo decodes and the viewport rotates.
                if (hold) for (const animation of document.querySelector('.convergence-stage-layout').getAnimations()) {
                    animation.pause();
                    animation.currentTime = 0;
                }
            }
            """, holdCardEntrance);
        var bytes = await (await context.APIRequest.GetAsync("/assets/content-images/play-athlete-placeholder.jpg")).BodyAsync();
        await page.Locator(apply ? "#profilePicInput" : "#profilePicInputModal").SetInputFilesAsync(new FilePayload
        { Name = "portrait.jpg", MimeType = "image/jpeg", Buffer = bytes });
        await page.WaitForFunctionAsync("id => document.getElementById(id).cropper?.ready", apply ? "cropperImage" : "changeProfileCropperImage");
        return page;
    }

    private static async Task ChoosePhotoAsync(IPage page, bool apply, int width, int height)
    {
        var id = apply ? "cropperImage" : "changeProfileCropperImage";
        var png = await page.EvaluateAsync<string>("""
            ([width, height]) => {
                const canvas = document.createElement('canvas');
                canvas.width = width;
                canvas.height = height;
                const context = canvas.getContext('2d');
                const gradient = context.createLinearGradient(0, 0, width, height);
                gradient.addColorStop(0, '#2f6f8f');
                gradient.addColorStop(1, '#e8c07a');
                context.fillStyle = gradient;
                context.fillRect(0, 0, width, height);
                return canvas.toDataURL('image/png').split(',')[1];
            }
            """, new[] { width, height });
        await page.Locator(apply ? "#profilePicInput" : "#profilePicInputModal").SetInputFilesAsync(new FilePayload
        { Name = "photo.png", MimeType = "image/png", Buffer = Convert.FromBase64String(png) });
        await page.WaitForFunctionAsync("([id, width]) => { const cropper = document.getElementById(id).cropper; return cropper?.ready && cropper.naturalWidth === width; }",
            new object[] { id, width });
    }

    private static async Task DragAsync(IPage page, double x, double y, double dx, double dy)
    {
        await page.Mouse.MoveAsync((float)x, (float)y);
        await page.Mouse.DownAsync();
        await page.Mouse.MoveAsync((float)(x + dx), (float)(y + dy), new() { Steps = 6 });
        await page.Mouse.UpAsync();
    }

    private static void AssertCovered(double[] data, int width, int height) =>
        Assert.True(data[0] >= -.01 && data[1] >= -.01 && data[0] + data[2] <= width + .01 && data[1] + data[3] <= height + .01,
            $"The window shows beyond the photo: [{string.Join(", ", data)}] on {width}x{height}.");

    private static Task<double[]> DataAsync(IPage page, string id) => page.EvaluateAsync<double[]>(
        "id => { const d=document.getElementById(id).cropper.getData(); return [d.x,d.y,d.width,d.height]; }", id);
}
