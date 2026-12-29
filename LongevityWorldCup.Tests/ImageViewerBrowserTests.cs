using Microsoft.Playwright;
using System.Text.RegularExpressions;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadC)]
public sealed class ImageViewerBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture) : BrowserIntegrationTest(browserFixture, appFixture)
{
    private async Task<IPage> OpenDocumentAsync(IBrowserContext context, string path = "/history")
    {
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var baseline = Environment.GetEnvironmentVariable("LWC_VIEWER_BASELINE_DIR");
        if (!string.IsNullOrEmpty(baseline))
        {
            await context.RouteAsync("**/js/image-viewer.js?*", route => route.FulfillAsync(new() { ContentType = "application/javascript", Path = Path.Combine(baseline, "before-image-viewer.js") }));
            await context.RouteAsync("**/css/image-viewer.css?*", route => route.FulfillAsync(new() { ContentType = "text/css", Path = Path.Combine(baseline, "before-image-viewer.css") }));
        }
        await context.RouteAsync("https://github.com/user-attachments/assets/**", async route =>
        {
            var assets = Environment.GetEnvironmentVariable("LWC_VIEWER_DOCUMENT_IMAGES");
            var file = assets is null ? null : Path.Combine(assets, new Uri(route.Request.Url).Segments.Last());
            if (file is not null) Assert.True(File.Exists(file), $"Missing real capture image: {file}");
            if (file is not null && File.Exists(file))
                await route.FulfillAsync(new() { ContentType = "image/png", Path = file });
            else
                await route.FulfillAsync(new() { ContentType = "image/svg+xml", Body = "<svg xmlns='http://www.w3.org/2000/svg' width='1200' height='800'><rect width='1200' height='800' fill='#e8efe9'/><text x='100' y='400' font-size='50'>Synthetic viewer regression fixture</text></svg>" });
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync(path, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync("() => !!window.LwcImageViewer");
        var image = page.Locator(".documentation-document img[data-lwc-viewable]:visible").First;
        await page.EvaluateAsync("() => document.fonts.ready");
        await ScrollToAndDecodeImageAsync(image);
        return page;
    }

    [Fact]
    public async Task PictureTap_DoesNotDismiss_AndDoubleTapZooms()
    {
        await using var context = await Browser.NewContextAsync(new() { BaseURL = App.BaseAddress.ToString() });
        var page = await OpenDocumentAsync(context);
        await page.Locator("img[data-lwc-viewable]:visible").First.ClickAsync();
        var viewer = page.Locator("dialog.lwc-viewer");
        await Assertions.Expect(viewer).ToHaveAttributeAsync("data-state", "open");
        await viewer.Locator(".lwc-viewer-picture").ClickAsync();
        await page.WaitForTimeoutAsync(650);
        await Assertions.Expect(viewer).ToBeVisibleAsync();
        await viewer.Locator(".lwc-viewer-picture").DblClickAsync();
        await Assertions.Expect(viewer).ToHaveAttributeAsync("data-zoomed", "");
    }

    [Theory]
    [InlineData(1440, 0, "End")]
    [InlineData(390, 1, "ArrowRight")]
    public async Task HistoryReader_CloseReturnsToTheSelectedPrint(int width, int from, string key)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), ViewportSize = new() { Width = width, Height = 844 }
        });
        var page = await OpenDocumentAsync(context, "/history");
        var prints = page.Locator(".history-evidence-card > img");
        var opening = prints.Nth(from);
        var target = key == "End" ? prints.Last : prints.Nth(from + 1);
        await opening.FocusAsync();
        await opening.EvaluateAsync("e => e.scrollIntoView({block:'center', inline:'nearest', behavior:'instant'})");
        var readingPosition = await page.EvaluateAsync<double>("scrollY");
        var reader = page.Locator("dialog.lwc-viewer");
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(reader).ToHaveAttributeAsync("data-state", "open");
        // Browser shortcuts must leave the original print selected.
        var consumed = await reader.EvaluateAsync<string[]>("""
            dialog => [
                {key: 'ArrowRight', altKey: true}, {key: 'End', ctrlKey: true},
                {key: '=', ctrlKey: true}, {key: '0', metaKey: true}
            ].filter(keys => !dialog.dispatchEvent(new KeyboardEvent('keydown', {
                ...keys, bubbles: true, cancelable: true
            }))).map(keys => keys.key)
            """);
        Assert.Empty(consumed);
        await Assertions.Expect(reader.Locator(".lwc-viewer-picture")).ToHaveAttributeAsync("alt", (await opening.GetAttributeAsync("alt"))!);
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(reader).ToBeHiddenAsync();
        await Assertions.Expect(opening).ToBeFocusedAsync();
        Assert.Equal(readingPosition, await page.EvaluateAsync<double>("scrollY"));

        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(reader).ToHaveAttributeAsync("data-state", "open");
        await page.Keyboard.PressAsync(key);
        await Assertions.Expect(reader.Locator(".lwc-viewer-picture")).ToHaveAttributeAsync("alt", (await target.GetAttributeAsync("alt"))!);
        await Assertions.Expect(reader).ToHaveAttributeAsync("data-state", "open");
        await page.EvaluateAsync("history.back()");
        await Assertions.Expect(reader).ToBeHiddenAsync();
        await Assertions.Expect(target).ToBeFocusedAsync();
        Assert.True(await target.EvaluateAsync<bool>("""
            e => {
                const r = e.getBoundingClientRect(), strip = e.closest('.history-evidence').getBoundingClientRect();
                return r.top >= 0 && r.bottom <= innerHeight && r.left >= Math.max(0, strip.left) - 1
                    && r.right <= Math.min(innerWidth, strip.right) + 1;
            }
            """));
    }

    [Fact]
    public async Task HistoryReader_KeepsTheFocusedPrintInViewAfterPinchZoom()
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), IsMobile = true, HasTouch = true,
            ViewportSize = new() { Width = 390, Height = 844 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await OpenDocumentAsync(context);
        var prints = page.Locator(".history-evidence[data-count='2']").First.Locator("img");
        var session = await context.NewCDPSessionAsync(page);
        await prints.Last.FocusAsync();
        await session.SendAsync("Emulation.setPageScaleFactor", new() { ["pageScaleFactor"] = 2 });

        // A print can be wider than the magnified view. Show as much as fits.
        Task FocusInViewAsync() => page.WaitForFunctionAsync("""
            () => {
                const r = document.activeElement.getBoundingClientRect(), v = visualViewport;
                const width = Math.min(r.right, v.offsetLeft + v.width) - Math.max(r.left, v.offsetLeft);
                const height = Math.min(r.bottom, v.offsetTop + v.height) - Math.max(r.top, v.offsetTop);
                return v.scale >= 1.9 && r.width && r.height && width >= Math.min(r.width, v.width) - 1
                    && height >= Math.min(r.height, v.height) - 1;
            }
            """);
        await page.Keyboard.PressAsync("Shift+Tab");
        await Assertions.Expect(prints.First).ToBeFocusedAsync();
        await FocusInViewAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(prints.Last).ToBeFocusedAsync();
        await FocusInViewAsync();

        await page.Keyboard.PressAsync("Enter");
        var reader = page.Locator("dialog.lwc-viewer");
        await Assertions.Expect(reader).ToHaveAttributeAsync("data-state", "open");
        await Assertions.Expect(reader.Locator(".lwc-viewer-close")).ToBeFocusedAsync();
        Assert.True(await reader.EvaluateAsync<bool>("""
            e => {
                const v = visualViewport;
                return [...e.querySelectorAll('.lwc-viewer-picture, .lwc-viewer-button')].every(el => {
                    const r = el.getBoundingClientRect();
                    return r.width >= 44 && r.height >= 44 && r.left >= v.offsetLeft && r.top >= v.offsetTop
                        && r.right <= v.offsetLeft + v.width && r.bottom <= v.offsetTop + v.height;
                });
            }
            """));

        // Tap in the visible window, without locator auto-scrolling the page.
        var point = await reader.Locator(".lwc-viewer-prev").EvaluateAsync<float[]>("""
            e => {
                const r = e.getBoundingClientRect(), v = visualViewport;
                return [r.left + r.width / 2 - v.offsetLeft, r.top + r.height / 2 - v.offsetTop];
            }
            """);
        await page.Touchscreen.TapAsync(point[0], point[1]);
        await Assertions.Expect(reader.Locator(".lwc-viewer-picture")).ToHaveAttributeAsync("alt", (await prints.First.GetAttributeAsync("alt"))!);

        // Zooming again turns the toolbar into a scrollable row without a focus change.
        await reader.Locator(".lwc-viewer-stage").FocusAsync();
        await page.Keyboard.PressAsync("Shift+Tab");
        var next = reader.Locator(".lwc-viewer-next");
        await Assertions.Expect(next).ToBeFocusedAsync();
        await session.SendAsync("Emulation.setPageScaleFactor", new() { ["pageScaleFactor"] = 3 });
        await page.WaitForFunctionAsync("() => visualViewport.scale > 2.9");
        await FocusInViewAsync();
        await Assertions.Expect(next).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(prints.First).ToBeFocusedAsync();
        await FocusInViewAsync();
    }

    [Fact]
    public async Task HistoryEvidence_OptionalMotionApisCanBeAbsent()
    {
        await using var context = await Browser.NewContextAsync(new() { BaseURL = App.BaseAddress.ToString() });
        await context.AddInitScriptAsync("""
            window.historyPageErrors = [];
            window.addEventListener('error', event => { if (event.error) window.historyPageErrors.push(event.message); });
            delete Element.prototype.animate;
            delete Element.prototype.getAnimations;
            delete window.IntersectionObserver;
            """);
        var page = await OpenDocumentAsync(context, "/history");
        var pair = page.Locator(".history-evidence").Filter(new() { Has = page.GetByAltText("Relative Leaderboard", new() { Exact = true }) });
        await Assertions.Expect(pair).ToHaveClassAsync(new Regex(@"\bis-settled\b"));
        var relative = pair.GetByRole(AriaRole.Button, new() { Name = "Relative Leaderboard", Exact = true });
        var absolute = pair.GetByRole(AriaRole.Button, new() { Name = "Absolute Leaderboard", Exact = true });
        await relative.ClickAsync();
        var reader = page.Locator("dialog.lwc-viewer");
        await Assertions.Expect(reader).ToHaveAttributeAsync("data-state", "open");
        await page.Keyboard.PressAsync("ArrowRight");
        await Assertions.Expect(reader.Locator(".lwc-viewer-picture")).ToHaveAttributeAsync("alt", "Absolute Leaderboard");
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(reader).ToBeHiddenAsync();
        await Assertions.Expect(absolute).ToBeFocusedAsync();
        Assert.Empty(await page.EvaluateAsync<string[]>("window.historyPageErrors"));

        await page.EmulateMediaAsync(new() { Media = Media.Print });
        var whole = await page.Locator(".history-evidence-card > img").EvaluateAllAsync<bool>("""
            async images => {
                await Promise.all(images.map(i => i.decode()));
                return images.length > 0 && images.every(i => {
                    const r = i.getBoundingClientRect(), ratio = i.naturalWidth / i.naturalHeight;
                    return Math.abs(r.width / r.height / ratio - 1) < .01 && getComputedStyle(i.parentElement).transform === 'none';
                });
            }
            """);
        Assert.True(whole);
    }

    [Fact]
    public async Task HistoryEvidence_FocusSettlesAnActiveDealAndReducedMotionKeepsPrintsStill()
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), ViewportSize = new() { Width = 1440, Height = 900 },
            ReducedMotion = ReducedMotion.NoPreference
        });
        await context.AddInitScriptAsync("""
            document.addEventListener('animationstart', event => {
                const strip = event.target.closest('.history-evidence[data-count="2"]');
                if (!strip || event.animationName !== 'history-print-deal' || window.focusedPrintOpacity !== undefined) return;
                const card = strip.lastElementChild;
                card.querySelector('img').focus({preventScroll:true});
                window.focusedPrintOpacity = getComputedStyle(card).opacity;
            });
            """);
        var page = await OpenDocumentAsync(context, "/history");
        var pair = page.Locator(".history-evidence[data-count='2']").First;
        // Enter at the bottom edge. Jumping to the middle of the screen
        // intentionally skips the deal and shows the finished prints.
        await pair.EvaluateAsync("e => scrollBy({ top: e.getBoundingClientRect().top - innerHeight + 32, behavior: 'instant' })");
        await page.WaitForFunctionAsync("() => window.focusedPrintOpacity !== undefined");
        Assert.Equal("1", await page.EvaluateAsync<string>("window.focusedPrintOpacity"));
        await page.ReloadAsync();
        await Assertions.Expect(page.Locator(".history-evidence:not(.is-settled)")).ToHaveCountAsync(0);
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
        var card = pair.Locator(".history-evidence-card").First;
        await card.HoverAsync();
        Assert.Equal("none", await card.EvaluateAsync<string>("e => getComputedStyle(e).transform"));
    }

    [Theory]
    [InlineData(390, false)]
    [InlineData(1440, true)]
    public async Task FirstFrame_CanDismissAndRestoreTheSourceWhileTheFlightIsPaused(int width, bool keyboard)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), ViewportSize = new() { Width = width, Height = width == 390 ? 844 : 900 },
            ReducedMotion = ReducedMotion.NoPreference
        });
        var page = await OpenDocumentAsync(context);
        var source = page.Locator(".history-evidence-card > img").First;
        await source.FocusAsync();
        var scroll = await page.EvaluateAsync<double>("scrollY");
        await source.EvaluateAsync("""
            e => {
                e.click();
                const dialog = document.querySelector('.lwc-viewer');
                for (const animation of dialog.getAnimations({subtree:true})) {
                    animation.pause();
                    animation.currentTime = 0;
                }
            }
            """);
        var viewer = page.Locator("dialog.lwc-viewer");
        var close = viewer.GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true });
        await Assertions.Expect(close).ToBeFocusedAsync();
        Assert.True(await close.EvaluateAsync<bool>("""
            b => {
                const rect = b.getBoundingClientRect();
                return getComputedStyle(b).opacity === '1' && b.contains(document.elementFromPoint(
                    rect.left + rect.width / 2, rect.top + rect.height / 2));
            }
            """), "Close must be fully visible and receive pointer input on the first frame.");
        if (keyboard) await page.Keyboard.PressAsync("Escape");
        else await close.ClickAsync();
        await Assertions.Expect(viewer).ToBeHiddenAsync();
        await Assertions.Expect(source).ToBeFocusedAsync();
        Assert.Equal(scroll, await page.EvaluateAsync<double>("scrollY"));
        Assert.Equal(0, await page.Locator("[data-lwc-view-away]").CountAsync());
        await page.GoForwardAsync();
        await Assertions.Expect(viewer).ToHaveAttributeAsync("data-state", "open");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BackDuringAnimation_ClosesAndReturnsFocus(bool duringNavigation)
    {
        await using var context = await Browser.NewContextAsync(new() { BaseURL = App.BaseAddress.ToString() });
        var page = await OpenDocumentAsync(context);
        await page.EvaluateAsync("() => { window.viewerSource = document.querySelector('img[data-lwc-viewable]'); window.viewerSource.click(); }");
        if (duringNavigation)
        {
            await Assertions.Expect(page.Locator("dialog.lwc-viewer")).ToHaveAttributeAsync("data-state", "open");
            await page.Keyboard.PressAsync("ArrowRight");
        }
        await page.EvaluateAsync("history.back()");
        await Assertions.Expect(page.Locator("dialog.lwc-viewer")).ToBeHiddenAsync();
        Assert.True(await page.EvaluateAsync<bool>("() => document.activeElement.matches('img[data-lwc-viewable]')"));
        Assert.Equal(0, await page.Locator("[data-lwc-view-away]").CountAsync());
    }

    [Theory]
    [InlineData("/about", 1440, 900, ColorScheme.Light)]
    [InlineData("/about", 1440, 900, ColorScheme.Dark)]
    [InlineData("/about", 390, 844, ColorScheme.Light)]
    [InlineData("/about", 390, 844, ColorScheme.Dark)]
    [InlineData("/history", 1440, 900, ColorScheme.Light)]
    [InlineData("/history", 1440, 900, ColorScheme.Dark)]
    [InlineData("/history", 390, 844, ColorScheme.Light)]
    [InlineData("/history", 390, 844, ColorScheme.Dark)]
    public async Task DocumentViewer_CaptureMatchedStates(string path, int width, int height, ColorScheme theme)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), ViewportSize = new() { Width = width, Height = height }, ColorScheme = theme
        });
        var page = await OpenDocumentAsync(context, path);
        var directory = Environment.GetEnvironmentVariable("LWC_VIEWER_CAPTURE_DIR");
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
            await page.ScreenshotAsync(new() { Path = Path.Combine(directory, $"{path.Trim('/')}-{width}-{theme}-page.png") });
        }
        await page.Locator("img[data-lwc-viewable]:visible").First.ClickAsync();
        var viewer = page.Locator("dialog.lwc-viewer");
        await Assertions.Expect(viewer).ToHaveAttributeAsync("data-state", "open");
        await page.EvaluateAsync("async () => { await document.querySelector('.lwc-viewer-picture').decode(); }").WaitAsync(TimeSpan.FromSeconds(10));
        await WaitForFiniteAnimationsAsync(page, ".lwc-viewer, .lwc-viewer *");
        if (!string.IsNullOrEmpty(directory))
            await page.ScreenshotAsync(new() { Path = Path.Combine(directory, $"{path.Trim('/')}-{width}-{theme}-open.png") });
        var overflow = await viewer.EvaluateAsync<bool>("e => e.scrollWidth > e.clientWidth || e.scrollHeight > e.clientHeight");
        Assert.False(overflow);
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(viewer).ToBeHiddenAsync();
    }

    [Theory]
    [InlineData(320, 568, ColorScheme.Light)]
    [InlineData(768, 1024, ColorScheme.Dark)]
    [InlineData(844, 390, ColorScheme.Light)]
    [InlineData(195, 422, ColorScheme.Dark)]
    public async Task ReaderControls_FitWithLargeTextAndStayInTheFocusLoop(int width, int height, ColorScheme theme)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), ViewportSize = new() { Width = width, Height = height },
            ColorScheme = theme, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await OpenDocumentAsync(context);
        await page.EvaluateAsync("document.documentElement.style.fontSize='200%'");
        await page.Locator("img[data-lwc-viewable]:visible").First.ClickAsync();
        var viewer = page.Locator("dialog.lwc-viewer");
        await Assertions.Expect(viewer).ToHaveAttributeAsync("data-state", "open");
        var issues = await viewer.EvaluateAsync<string[]>("""
            viewer => {
                const issues=[];
                const elements=[...viewer.querySelectorAll('button,.lwc-viewer-stage')].filter(e=>e.checkVisibility()&&!e.closest('[hidden]'));
                for (let i=0;i<elements.length;i++) {
                    const a=elements[i].getBoundingClientRect();
                    if(a.left<0||a.top<0||a.right>innerWidth+1||a.bottom>innerHeight+1) issues.push(elements[i].className+' outside viewport');
                    if(elements[i].tagName==='BUTTON'&&(a.width<46||a.height<46)) issues.push('small touch target');
                    for(let j=i+1;j<elements.length;j++) {
                        const b=elements[j].getBoundingClientRect();
                        if(a.left<b.right&&a.right>b.left&&a.top<b.bottom&&a.bottom>b.top) issues.push(elements[i].className+' overlaps '+elements[j].className);
                    }
                }
                if(viewer.scrollWidth>viewer.clientWidth||viewer.scrollHeight>viewer.clientHeight) issues.push('dialog overflows');
                return issues;
            }
            """);
        Assert.Empty(issues);
        Assert.Empty(await viewer.EvaluateAsync<string[]>("e=>e.getAnimations({subtree:true}).map(a=>a.constructor.name)"));
        for (var i = 0; i < 12; i++)
        {
            await page.Keyboard.PressAsync(i % 2 == 0 ? "Tab" : "Shift+Tab");
            Assert.True(await viewer.EvaluateAsync<bool>("e=>e.contains(document.activeElement)"));
        }
        var scroll = await page.EvaluateAsync<double>("scrollY");
        await viewer.Locator(".lwc-viewer-stage").FocusAsync();
        foreach (var key in new[] { "PageDown", "PageUp", "Space", "ArrowDown" }) await page.Keyboard.PressAsync(key);
        Assert.Equal(scroll, await page.EvaluateAsync<double>("scrollY"));
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(viewer).ToBeHiddenAsync();
        Assert.Equal(scroll, await page.EvaluateAsync<double>("scrollY"));
    }

    [Fact]
    public async Task ReaderLimits_KeepKeyboardFocusAndReturnToTheVisiblePrintAfterRotation()
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), ViewportSize = new() { Width = 390, Height = 844 },
            ReducedMotion = ReducedMotion.Reduce
        });
        var page = await OpenDocumentAsync(context);
        var print = page.Locator(".history-evidence-card > img").First;
        var viewer = page.Locator("dialog.lwc-viewer");
        await print.PressAsync("Enter");
        await Assertions.Expect(viewer).ToHaveAttributeAsync("data-state", "open");
        var next = viewer.Locator(".lwc-viewer-next");
        var zoomIn = viewer.Locator(".lwc-viewer-zoom-in");
        await next.PressAsync("End");
        await Assertions.Expect(next).ToBeDisabledAsync();
        // Until the lazy image arrives, Previous is the last enabled button.
        await Assertions.Expect(zoomIn).ToBeEnabledAsync();
        await page.Keyboard.PressAsync("Shift+Tab");
        await Assertions.Expect(zoomIn).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Home");
        await Assertions.Expect(viewer.Locator(".lwc-viewer-prev")).ToBeDisabledAsync();
        await Assertions.Expect(zoomIn).ToBeEnabledAsync();
        await zoomIn.PressAsync("Enter");
        await viewer.Locator(".lwc-viewer-zoom-out").PressAsync("Enter");
        await Assertions.Expect(viewer.Locator(".lwc-viewer-stage")).ToBeFocusedAsync();
        await page.SetViewportSizeAsync(320, 410);
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(print).ToBeFocusedAsync();
        await Assertions.Expect(print).ToBeInViewportAsync(new() { Ratio = 0.99f });
    }

    [Fact]
    public async Task ReturningOrHoldingAShortDrag_KeepsTheReaderOnTheSameImage()
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), ViewportSize = new() { Width = 390, Height = 844 },
            HasTouch = true, IsMobile = true, ReducedMotion = ReducedMotion.NoPreference
        });
        var page = await OpenDocumentAsync(context);
        var prints = page.Locator(".history-evidence-card > img");
        var count = await prints.CountAsync();
        await prints.First.TapAsync();
        var viewer = page.Locator("dialog.lwc-viewer");
        await Assertions.Expect(viewer).ToHaveAttributeAsync("data-state", "open");
        var cdp = await context.NewCDPSessionAsync(page);
        // Explicit input timestamps distinguish a quick reversal from a stationary hold.
        var time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000d;
        foreach (var horizontal in new[] { true, false })
        foreach (var returned in new[] { true, false })
        {
            async Task Touch(string type, int distance, double after)
            {
                time += after;
                await cdp.SendAsync("Input.dispatchTouchEvent", new()
                {
                    ["type"] = type, ["timestamp"] = time,
                    ["touchPoints"] = type == "touchEnd" ? Array.Empty<object>() :
                        new object[] { new { id = 1, x = 220 - (horizontal ? distance : 0), y = 400 + (horizontal ? 0 : distance) } }
                });
            }
            await Touch("touchStart", 0, 0);
            await Touch("touchMove", returned ? 120 : 28, .014);
            if (returned) await Touch("touchMove", 7, .014);
            await Touch("touchEnd", 0, returned ? .005 : .5);
            await WaitForFiniteAnimationsAsync(page, ".lwc-viewer, .lwc-viewer *");
            await Assertions.Expect(viewer).ToHaveAttributeAsync("data-state", "open");
            await Assertions.Expect(viewer).ToHaveAttributeAsync("aria-label", $"Image 1 of {count}");
            await Assertions.Expect(viewer.Locator(".lwc-viewer-ghost:not([hidden])")).ToHaveCountAsync(0);
        }
    }

    [Fact]
    public async Task TouchPinchPanSwipeAndFlick_KeepOneReaderAndRestoreTheSelectedSource()
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), ViewportSize = new() { Width = 390, Height = 844 },
            IsMobile = true, HasTouch = true, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await OpenDocumentAsync(context);
        var prints = page.Locator(".history-evidence-card > img");
        var count = await prints.CountAsync();
        await prints.First.TapAsync();
        var viewer = page.Locator("dialog.lwc-viewer");
        await Assertions.Expect(viewer).ToHaveAttributeAsync("data-state", "open");
        var cdp = await context.NewCDPSessionAsync(page);
        async Task Touch(string type, params (int X, int Y, int Id)[] points)
        {
            await cdp.SendAsync("Input.dispatchTouchEvent", new() { ["type"] = type,
                ["touchPoints"] = points.Select(p => new { x = p.X, y = p.Y, id = p.Id }).ToArray() });
            // Keep separate physical gestures apart: instantaneous CDP streams
            // suppress the following compatibility click in Chromium.
            await page.WaitForTimeoutAsync(80);
        }
        await Touch("touchStart", (140, 400, 0), (250, 400, 1));
        await Touch("touchMove", (70, 400, 0), (320, 400, 1));
        await Touch("touchEnd");
        await Assertions.Expect(viewer).ToHaveAttributeAsync("data-zoomed", "");
        var beforePan = await viewer.Locator("img").GetAttributeAsync("style");
        var announcement = await viewer.Locator(".lwc-viewer-zoom-status").EvaluateHandleAsync("e => e.firstChild");
        await Touch("touchStart", (220, 400, 0));
        await Touch("touchMove", (120, 450, 0));
        await Touch("touchEnd");
        Assert.NotEqual(beforePan, await viewer.Locator("img").GetAttributeAsync("style"));
        Assert.True(await announcement.EvaluateAsync<bool>("node => node.isConnected"), "A pan at constant zoom must preserve the live announcement.");
        await viewer.Locator(".lwc-viewer-zoom-fit").TapAsync();
        await Assertions.Expect(viewer).Not.ToHaveAttributeAsync("data-zoomed", "");
        await Touch("touchStart", (300, 400, 0));
        await Touch("touchMove", (80, 400, 0));
        await Touch("touchEnd");
        await Assertions.Expect(viewer.Locator(".lwc-viewer-position")).ToHaveTextAsync($"Image 2 of {count}");
        await Touch("touchStart", (190, 400, 0));
        await Touch("touchMove", (190, 600, 0));
        await Touch("touchCancel");
        await Assertions.Expect(viewer).ToBeVisibleAsync();
        await Assertions.Expect(viewer).Not.ToHaveAttributeAsync("data-zoomed", "");
        await Touch("touchStart", (190, 400, 0));
        await Touch("touchMove", (190, 650, 0));
        await Touch("touchEnd");
        await Assertions.Expect(viewer).ToBeHiddenAsync();
        Assert.Equal(1, await page.Locator("dialog.lwc-viewer").CountAsync());
        Assert.True(await page.EvaluateAsync<bool>("document.activeElement === document.querySelectorAll('img[data-lwc-viewable]')[1]"));
    }

    [Theory]
    [InlineData(320, 568, ColorScheme.Light)]
    [InlineData(320, 568, ColorScheme.Dark)]
    [InlineData(844, 390, ColorScheme.Light)]
    [InlineData(844, 390, ColorScheme.Dark)]
    [InlineData(195, 422, ColorScheme.Light)]
    [InlineData(195, 422, ColorScheme.Dark)]
    [InlineData(844, 320, ColorScheme.Dark)]
    [InlineData(195, 422, ColorScheme.Dark, true)]
    public async Task ReaderError_EnlargedTextKeepsRecoveryReachable(int width, int height, ColorScheme theme, bool gallery = false)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), ViewportSize = new() { Width = width, Height = height },
            ColorScheme = theme, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await OpenDocumentAsync(context);
        await page.EvaluateAsync("""
            gallery => {
                document.documentElement.style.fontSize = '200%';
                const images = [...document.querySelectorAll('img[data-lwc-viewable]')].slice(0, gallery ? 2 : 1);
                images[0].dataset.lwcViewSrc = '/viewer-missing-image.png';
                return window.LwcImageViewer.open(images[0], { kind: 'proof', images });
            }
            """, gallery);
        var viewer = page.Locator(".lwc-viewer");
        await Assertions.Expect(viewer).ToHaveAttributeAsync("data-image-state", "error");
        var panel = viewer.Locator(".lwc-viewer-feedback");
        Assert.True(await panel.EvaluateAsync<bool>("e=>e.scrollWidth<=e.clientWidth+1"));
        if (width >= 320) Assert.True(await panel.EvaluateAsync<bool>("e=>e.scrollHeight<=e.clientHeight+1"));
        var retry = viewer.Locator(".lwc-viewer-retry");
        await retry.FocusAsync();
        await retry.ScrollIntoViewIfNeededAsync();
        Assert.True(await retry.EvaluateAsync<bool>("e=>{const r=e.getBoundingClientRect();return r.top>=0&&r.bottom<=innerHeight&&r.width>=46&&r.height>=46;}"));
        var explanation = panel.GetByRole(AriaRole.Status);
        if (width >= 320)
            Assert.True(await explanation.EvaluateAsync<bool>("e => e.scrollHeight <= e.clientHeight + 1"));
        else
        {
            // The toolbar can wrap into a second row. Keep Retry in sight at
            // both ends of the explanation without moving the underlying page.
            var scroll = await page.EvaluateAsync<double>("scrollY");
            foreach (var key in new[] { "PageDown", "PageUp" })
            {
                var before = await explanation.EvaluateAsync<int>("e => Math.round(e.scrollTop)");
                await page.Keyboard.PressAsync(key);
                var after = await explanation.EvaluateAsync<int>("e => Math.round(e.scrollTop)");
                Assert.True(key == "PageDown" ? after > before : after < before);
                await Assertions.Expect(retry).ToBeFocusedAsync();
                Assert.True(await retry.EvaluateAsync<bool>("""
                    e => {
                        const r = e.getBoundingClientRect();
                        return [r.top + 2, r.bottom - 2].every(y => e.contains(document.elementFromPoint(r.x + r.width / 2, y)));
                    }
                    """));
            }
            Assert.Equal(scroll, await page.EvaluateAsync<double>("scrollY"));
        }
        if (Environment.GetEnvironmentVariable("LWC_VIEWER_CAPTURE_DIR") is { Length: > 0 } directory)
            await page.ScreenshotAsync(new() { Path = Path.Combine(directory, $"text-200-error-{width}-{theme}{(gallery ? "-gallery" : "")}.png") });
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(viewer).ToBeHiddenAsync();
    }

    [Fact]
    public async Task NativeBrowserZoom_ReflowsTheReaderAtTwoHundredPercent()
    {
        // A private Chromium extension exercises real browser zoom. CSS zoom,
        // viewport resizing and device emulation do not verify this behavior.
        var temporary = Directory.CreateTempSubdirectory("lwc-viewer-zoom-");
        try
        {
            var extension = Path.Combine(temporary.FullName, "extension");
            Directory.CreateDirectory(extension);
            await File.WriteAllTextAsync(Path.Combine(extension, "manifest.json"), """
                {"manifest_version":3,"name":"Local viewer zoom verification","version":"1.0","permissions":["tabs"],"background":{"service_worker":"background.js"}}
                """);
            await File.WriteAllTextAsync(Path.Combine(extension, "background.js"), "chrome.runtime.onInstalled.addListener(() => {});");
            await File.WriteAllTextAsync(Path.Combine(extension, "control.html"), "<!doctype html><title>Local zoom control</title>");
            using var playwright = await Playwright.CreateAsync();
            await using var context = await playwright.Chromium.LaunchPersistentContextAsync(Path.Combine(temporary.FullName, "profile"), new()
            {
                Channel = "chromium", Headless = true, BaseURL = App.BaseAddress.ToString(),
                ViewportSize = new() { Width = 1440, Height = 900 }, ReducedMotion = ReducedMotion.Reduce,
                Args = [$"--disable-extensions-except={extension}", $"--load-extension={extension}", "--disable-features=OverlayScrollbar,FluentOverlayScrollbar"]
            });
            var page = await OpenDocumentAsync(context);
            var cdp = await context.NewCDPSessionAsync(page);
            var extensionId = "";
            for (var attempt = 0; attempt < 40 && extensionId.Length == 0; attempt++)
            {
                var targets = await cdp.SendAsync("Target.getTargets");
                extensionId = Regex.Match(targets?.ToString() ?? "", @"chrome-extension://([a-p]+)/background.js").Groups[1].Value;
                if (extensionId.Length == 0) await Task.Delay(100);
            }
            Assert.NotEmpty(extensionId);
            var control = await context.NewPageAsync();
            await control.GotoAsync($"chrome-extension://{extensionId}/control.html");
            foreach (var width in new[] { 1440, 390 })
            foreach (var theme in new[] { ColorScheme.Light, ColorScheme.Dark })
            {
                await page.SetViewportSizeAsync(width, width == 1440 ? 900 : 844);
                await page.EmulateMediaAsync(new() { ColorScheme = theme });
                var zoom = await control.EvaluateAsync<double>("""
                    async url => {
                        const tab = (await chrome.tabs.query({})).find(t => t.url === url);
                        await chrome.tabs.setZoomSettings(tab.id, {mode:'automatic', scope:'per-tab'});
                        await chrome.tabs.setZoom(tab.id, 2);
                        return await chrome.tabs.getZoom(tab.id);
                    }
                    """, page.Url);
                Assert.Equal(2, zoom);
                await page.WaitForFunctionAsync("width => Math.abs(innerWidth - width / 2) <= 1 && devicePixelRatio === 2", width);
                Assert.InRange(await page.EvaluateAsync<int>("innerWidth"), width / 2 - 1, width / 2 + 1);
                Assert.Equal(2, await page.EvaluateAsync<double>("devicePixelRatio"));
                await page.Locator("img[data-lwc-viewable]:visible").First.ClickAsync();
                var viewer = page.Locator("dialog.lwc-viewer");
                await Assertions.Expect(viewer).ToHaveAttributeAsync("data-state", "open");
                await Assertions.Expect(viewer).ToHaveAttributeAsync("data-image-state", "ready");
                Assert.True(await viewer.EvaluateAsync<bool>("""
                    e => e.scrollWidth === e.clientWidth && e.scrollHeight === e.clientHeight &&
                        [...e.querySelectorAll('button')].filter(b=>b.checkVisibility()&&!b.closest('[hidden]')).every(b=>{
                            const r=b.getBoundingClientRect(); return r.left>=0&&r.top>=0&&r.right<=innerWidth+1&&r.bottom<=innerHeight+1&&r.width>=46&&r.height>=46;
                        })
                    """));
                var directory = Environment.GetEnvironmentVariable("LWC_VIEWER_CAPTURE_DIR");
                if (!string.IsNullOrEmpty(directory))
                    {
                    var screenshot = await cdp.SendAsync("Page.captureScreenshot", new() { ["format"] = "png", ["captureBeyondViewport"] = false });
                    await File.WriteAllBytesAsync(Path.Combine(directory, $"native-zoom-200-{width}-{theme}.png"), Convert.FromBase64String(screenshot!.Value.GetProperty("data").GetString()!));
                }
                await page.Keyboard.PressAsync("Escape");
                await Assertions.Expect(viewer).ToBeHiddenAsync();
                await page.EvaluateAsync("() => { const image=document.querySelector('img[data-lwc-viewable]'); image.dataset.lwcViewSrc='/viewer-missing-image.png'; window.LwcImageViewer.open(image,{kind:'proof'}); }");
                await Assertions.Expect(viewer).ToHaveAttributeAsync("data-image-state", "error");
                var feedback = viewer.Locator(".lwc-viewer-feedback");
                Assert.True(await feedback.EvaluateAsync<bool>("e=>e.scrollHeight<=e.clientHeight+1 && e.scrollWidth<=e.clientWidth+1"));
                await Assertions.Expect(viewer.Locator(".lwc-viewer-retry")).ToBeVisibleAsync();
                if (!string.IsNullOrEmpty(directory))
                {
                    var screenshot = await cdp.SendAsync("Page.captureScreenshot", new() { ["format"] = "png", ["captureBeyondViewport"] = false });
                    await File.WriteAllBytesAsync(Path.Combine(directory, $"native-zoom-200-error-{width}-{theme}.png"), Convert.FromBase64String(screenshot!.Value.GetProperty("data").GetString()!));
                }
                await page.Keyboard.PressAsync("Escape");
                await Assertions.Expect(viewer).ToBeHiddenAsync();
                await page.EvaluateAsync("delete document.querySelector('img[data-lwc-viewable]').dataset.lwcViewSrc");
                await control.EvaluateAsync("async url => { const tab=(await chrome.tabs.query({})).find(t=>t.url===url); await chrome.tabs.setZoom(tab.id,1); }", page.Url);
                await page.WaitForFunctionAsync("width => Math.abs(innerWidth - width) <= 1 && devicePixelRatio === 1", width);
            }
        }
        finally
        {
            Assert.StartsWith(Path.GetFullPath(Path.GetTempPath()), Path.GetFullPath(temporary.FullName));
            temporary.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(1440, 900, ColorScheme.Light)]
    [InlineData(1440, 900, ColorScheme.Dark)]
    [InlineData(390, 844, ColorScheme.Light)]
    [InlineData(390, 844, ColorScheme.Dark)]
    public async Task AthleteAndQrEntrypoints_KeepLoadedImagesAndReturnFocus(int width, int height, ColorScheme theme)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), ViewportSize = new() { Width = width, Height = height },
            ColorScheme = theme, ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var baseline = Environment.GetEnvironmentVariable("LWC_VIEWER_BASELINE_DIR");
        if (!string.IsNullOrEmpty(baseline))
        {
            foreach (var name in new[] { "image-viewer", "leaderboard-page" })
                await context.RouteAsync($"**/js/{name}.js?*", route => route.FulfillAsync(new() { ContentType = "application/javascript", Path = Path.Combine(baseline, $"before-{name}.js") }));
            foreach (var name in new[] { "image-viewer", "leaderboard-content" })
                await context.RouteAsync($"**/css/{name}.css?*", route => route.FulfillAsync(new() { ContentType = "text/css", Path = Path.Combine(baseline, $"before-{name}.css") }));
            var markup = await File.ReadAllTextAsync(Path.Combine(baseline, "before-athlete-viewer.html"));
            await context.AddInitScriptAsync("document.addEventListener('DOMContentLoaded',()=>document.querySelector('#detailsModal')?.insertAdjacentHTML('beforeend'," + System.Text.Json.JsonSerializer.Serialize(markup) + ")); ");
        }
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/christopher-yamba", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync("() => document.querySelector('#detailsModal .modal-content')?.dataset.athleteSlug === 'christopher-yamba' && !document.querySelector('#detailsModal .modal-content').classList.contains('is-loading')");
        foreach (var kind in new[] { "portrait", "proof" })
        {
            var source = page.Locator(kind == "portrait" ? "#modalProfilePic" : "#proofsGallery img").Nth(kind == "proof" ? 1 : 0);
            await page.EvaluateAsync("() => document.fonts.ready");
            await ScrollToAndDecodeImageAsync(source);
            await source.ClickAsync();
            var viewer = page.Locator(baseline is null ? "dialog.lwc-viewer" : "#athleteImageViewer");
            await Assertions.Expect(viewer).ToHaveAttributeAsync("data-image-state", "ready");
            if (baseline is null) await Assertions.Expect(viewer).ToHaveAttributeAsync("data-state", "open");
            await DecodeViewerImageAsync(viewer);
            if (kind == "proof") await viewer.GetByRole(AriaRole.Button, new() { Name = "Fit proof to viewer", Exact = true }).ClickAsync();
            await CaptureAsync($"athlete-{kind}-{width}-{theme}.png");
            Assert.True(await viewer.EvaluateAsync<bool>("e=>e.scrollWidth<=e.clientWidth+1 && e.scrollHeight<=e.clientHeight+1"));
            await page.Keyboard.PressAsync("Escape");
            await Assertions.Expect(viewer).ToBeHiddenAsync();
            await Assertions.Expect(source).ToBeFocusedAsync();
        }
        await page.GotoAsync("/");
        var qr = page.Locator("img.qr-code-img");
        await page.EvaluateAsync("() => document.fonts.ready");
        await ScrollToAndDecodeImageAsync(qr);
        await qr.ClickAsync();
        var qrViewer = page.Locator("dialog.lwc-viewer");
        await Assertions.Expect(qrViewer).ToHaveAttributeAsync("data-state", "open");
        await DecodeViewerImageAsync(qrViewer);
        await CaptureAsync($"donation-qr-{width}-{theme}.png");
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(qrViewer).ToBeHiddenAsync();
        await Assertions.Expect(qr).ToBeFocusedAsync();

        async Task CaptureAsync(string name)
        {
            if (Environment.GetEnvironmentVariable("LWC_VIEWER_CAPTURE_DIR") is not { Length: > 0 } directory) return;
            Directory.CreateDirectory(directory);
            await WaitForFiniteAnimationsAsync(page, ".lwc-viewer, .lwc-viewer *");
            await page.ScreenshotAsync(new() { Path = Path.Combine(directory, name) });
        }
    }

    [Theory]
    [InlineData(1440, 900)]
    [InlineData(390, 844)]
    public async Task AthletePortrait_FlightLeavesAndLandsInItsRoundFrame(int width, int height)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), ViewportSize = new() { Width = width, Height = height },
            ReducedMotion = ReducedMotion.NoPreference
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        // Holds the picture's flight on one end and reads the window of it that shows.
        await context.AddInitScriptAsync("""
            window.holdFlight = atEnd => {
                const picture = document.querySelector('dialog.lwc-viewer .lwc-viewer-picture');
                const flight = picture.getAnimations().filter(a => a.effect.getKeyframes().some(k => k.transform));
                if (!flight.length) return [];
                flight.forEach(a => { a.pause(); a.currentTime = atEnd ? a.effect.getComputedTiming().endTime : 0; });
                const box = picture.getBoundingClientRect(), z = box.width / picture.offsetWidth;
                const clip = getComputedStyle(picture).clipPath.match(/^inset\(([^)]*?)(?:\s+round\s+([\d.]+)px)?\)$/);
                const [t = 0, r = t, b = t, l = r] = clip ? clip[1].trim().split(/\s+/).map(parseFloat) : [];
                const shape = [box.left + l * z, box.top + t * z, box.right - r * z, box.bottom - b * z, parseFloat(clip?.[2] ?? '0') * z];
                flight.forEach(a => a.play());
                return shape;
            };
            """);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/christopher-yamba", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync("() => document.querySelector('#detailsModal .modal-content')?.dataset.athleteSlug === 'christopher-yamba' && !document.querySelector('#detailsModal .modal-content').classList.contains('is-loading')");
        var portrait = page.Locator("#modalProfilePic");
        await page.EvaluateAsync("() => document.fonts.ready");
        await ScrollToAndDecodeImageAsync(portrait);
        var frame = await portrait.EvaluateAsync<double[]>("""
            e => {
                const s = getComputedStyle(e), r = e.getBoundingClientRect();
                const inset = side => parseFloat(s[`border${side}Width`]) + parseFloat(s[`padding${side}`]);
                return [r.left + inset('Left'), r.top + inset('Top'), r.right - inset('Right'), r.bottom - inset('Bottom')];
            }
            """);
        var viewer = page.Locator("dialog.lwc-viewer");

        AssertRoundFrame(await portrait.EvaluateAsync<double[]>("e => { e.click(); return window.holdFlight(false); }"));
        await Assertions.Expect(viewer).ToHaveAttributeAsync("data-state", "open");
        // The return flight can finish before the Escape command returns to the test runner.
        await viewer.EvaluateAsync("""
            dialog => {
                window.landingFrame = [];
                const observer = new MutationObserver(() => {
                    if (dialog.dataset.state !== 'closing') return;
                    observer.disconnect();
                    window.landingFrame = window.holdFlight(true);
                });
                observer.observe(dialog, { attributeFilter: ['data-state'] });
            }
            """);
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(viewer).ToBeHiddenAsync();
        AssertRoundFrame(await page.EvaluateAsync<double[]>("() => window.landingFrame"));

        void AssertRoundFrame(double[] shape)
        {
            Assert.Equal(5, shape.Length);
            for (var edge = 0; edge < 4; edge++) Assert.InRange(shape[edge], frame[edge] - 1, frame[edge] + 1);
            Assert.True(shape[4] >= (frame[2] - frame[0]) / 2 - 1, $"The flight's corner is {shape[4]}px, not round.");
        }
    }

    [Fact]
    public async Task HistoryEvidence_ResizeKeepsTheFocusedPrintInsideTheStripAndPage()
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), ViewportSize = new() { Width = 1440, Height = 900 },
            ReducedMotion = ReducedMotion.Reduce
        });
        var page = await OpenDocumentAsync(context);
        var prints = page.Locator(".history-evidence[data-count='2']").First.Locator("img");
        await prints.First.PressAsync("Tab");
        var second = prints.Nth(1);
        await Assertions.Expect(second).ToBeFocusedAsync();
        await page.SetViewportSizeAsync(1440, 390);
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        await Assertions.Expect(second).ToBeInViewportAsync(new() { Ratio = 0.99f });
        await page.SetViewportSizeAsync(390, 530);
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        await Assertions.Expect(second).ToBeFocusedAsync();
        await Assertions.Expect(second).ToBeInViewportAsync(new() { Ratio = 0.99f });
        Assert.True(await second.EvaluateAsync<bool>("el => el.parentElement.getBoundingClientRect().bottom <= innerHeight - 3"),
            "The focus ring around the print must remain visible.");
        await page.Keyboard.PressAsync("Shift+Tab");
        await Assertions.Expect(prints.First).ToBeFocusedAsync();
        await Assertions.Expect(prints.First).ToBeInViewportAsync(new() { Ratio = 0.99f });
    }

    private static Task DecodeViewerImageAsync(ILocator viewer) =>
        viewer.Locator("img").EvaluateAsync(
            """
            async image => {
                // The viewer can replace a loaded preview while decode is pending.
                while (true) {
                    const source = image.src;
                    try {
                        await image.decode();
                        return;
                    } catch (error) {
                        if (image.src === source) throw error;
                    }
                }
            }
            """).WaitAsync(TimeSpan.FromSeconds(10));
}
