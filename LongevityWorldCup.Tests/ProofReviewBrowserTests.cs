using System.Text.Json;
using Microsoft.Playwright;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadD)]
public sealed class ProofReviewBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData(1440, 900, 100, false)]
    [InlineData(390, 844, 100, true)]
    [InlineData(320, 680, 150, false)]
    [InlineData(320, 640, 200, false)]
    [InlineData(195, 422, 100, true)]
    public async Task Review_LongFileNamesRemainVisibleAndAccessible(int width, int height, int textPercent, bool dark)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await PrepareAsync(context, false);
        var files = await CreatePagesAsync(1);
        files[0].Name = "Comprehensive metabolic panel and complete blood count — laboratory results September 2026.png";
        await UploadAsync(page, files);
        await page.EvaluateAsync("percent => document.documentElement.style.fontSize = percent + '%'", textPercent);
        await page.Locator(".proof-page-preview").First.ClickAsync();
        await EditorReadyAsync(page);
        var title = page.Locator(".proof-review-toolbar h2");
        await Assertions.Expect(title).ToHaveTextAsync(files[0].Name);
        await Assertions.Expect(title).ToBeVisibleAsync();
        await Assertions.Expect(title).ToHaveAttributeAsync("title", files[0].Name);
        Assert.True(await title.EvaluateAsync<bool>("e => e.clientWidth > 40 && e.clientHeight >= parseFloat(getComputedStyle(e).fontSize) && e.scrollWidth <= e.clientWidth + 1 && e.scrollHeight <= e.clientHeight + 1"),
            "The full filename should fit in the editor header, including on touch screens.");
        if (height >= 680)
        {
            Assert.True(await page.Locator(".proof-review-dialog").EvaluateAsync<bool>(
                "d => d.scrollHeight <= d.clientHeight + 1 && d.scrollWidth <= d.clientWidth + 1"),
                "The filename should use the available width before pushing the report controls out of view.");
        }
        await page.Locator(".proof-review-close").FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(page.Locator(".proof-page-preview").First).ToBeFocusedAsync();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Removal_UpdatesDataAndValidationBeforeAnimationOrImmediateSubmit(bool onboarding, bool reduced)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ReducedMotion = reduced ? ReducedMotion.Reduce : ReducedMotion.NoPreference
        });
        var page = await PrepareAsync(context, onboarding);
        await UploadAsync(page, await CreatePagesAsync(2));
        // A single browser task deliberately gives the exit animation no time to
        // finish. Exercise the real submission entry point with its write mocked.
        Assert.True(await page.EvaluateAsync<bool>("""
            onboarding => {
                const expected = proofPics.slice(1);
                let submitted;
                window.submitApplicationWithRecovery = data => {
                    submitted = JSON.parse(JSON.stringify(data));
                    return new Promise(() => {});
                };
                const button = document.querySelector(onboarding ? '#nextButton' : '#submitButton');
                document.querySelector('.proof-page-remove').click();
                if (JSON.stringify(proofPics) !== JSON.stringify(expected) || button.disabled) return false;
                if (!onboarding) {
                    button.click();
                    if (!submitted || JSON.stringify(submitted.proofPics) !== JSON.stringify(expected)) return false;
                }
                // Cancelling the visual exit must leave the remaining pages intact.
                window.__remainingProofs = expected;
                for (const animation of document.getAnimations()) animation.cancel();
                return JSON.stringify(proofPics) === JSON.stringify(expected);
            }
            """, onboarding));
        await page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
        Assert.True(await page.EvaluateAsync<bool>("""
            onboarding => {
                if (JSON.stringify(proofPics) !== JSON.stringify(window.__remainingProofs)) return false;
                while (document.querySelector('.proof-page-remove')) document.querySelector('.proof-page-remove').click();
                const action = document.querySelector(onboarding ? '#nextButton' : '#submitButton');
                return proofPics.length === 0 && action.disabled
                    && window.dispatchEvent(new Event('beforeunload', { cancelable: true }));
            }
            """, onboarding));
    }

    [Fact]
    public async Task Drag_StopsAtTheLastRowAndKeepsTheHeldPageVisible()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await PrepareAsync(context, onboarding: false);
        await UploadAsync(page, await CreatePagesAsync(2));
        var original = await ReadSourcesAsync(page);
        var grid = page.Locator(".proof-page-grid");
        await grid.EvaluateAsync("e => e.scrollIntoView({block:'center', behavior:'instant'})");
        var start = await page.EvaluateAsync<double>("scrollY");
        var grip = (await page.Locator(".proof-page-move").First.BoundingBoxAsync())!;
        await page.Mouse.MoveAsync(grip.X + grip.Width / 2, grip.Y + grip.Height / 2);
        await page.Mouse.DownAsync();
        await page.Mouse.MoveAsync(300, 830);
        Assert.True(await grid.EvaluateAsync<bool>("""
            async grid => {
                await new Promise(done => requestAnimationFrame(() => requestAnimationFrame(done)));
                const held = grid.querySelector('.is-dragging').getBoundingClientRect();
                return held.bottom <= grid.getBoundingClientRect().bottom + 1 && held.bottom <= window.lwcPopupBottom(grid);
            }
            """));
        await page.Mouse.UpAsync();
        Assert.Equal(start, await page.EvaluateAsync<double>("scrollY"));
        Assert.Equal(original.Reverse(), await ReadSourcesAsync(page));
    }

    [Fact]
    public async Task ApplicationProofEditor_PhoneZoomKeepsThePageAndControlsTogether()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 160, Height = 350 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await PrepareAsync(context, onboarding: true);
        var file = (await CreatePagesAsync(1))[0];
        file.Name = "Lab.png";
        await UploadAsync(page, [file]);
        await page.Locator(".proof-page-preview").Last.PressAsync("Enter");
        await EditorReadyAsync(page);
        var editor = page.Locator(".proof-review-dialog");
        Assert.True(await editor.EvaluateAsync<bool>("""
            dialog => dialog.scrollWidth <= dialog.clientWidth + 1 && dialog.scrollHeight <= dialog.clientHeight + 1
                && [...dialog.querySelectorAll('.proof-edit-zoom button')].every(button => {
                    const rect = button.getBoundingClientRect();
                    return rect.width >= 44 && rect.height >= 44 && button.scrollWidth <= button.clientWidth + 1;
                })
            """), "The short filename, page and zoom buttons should fit without scrolling.");
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator(".proof-page-preview").Last).ToBeFocusedAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReloadWithUnsavedProofs_CanBeCancelledWithoutLosingThePages(bool onboarding)
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await PrepareAsync(context, onboarding);
        // The preview never stores real uploads. Simulate denied storage for results.
        if (!onboarding) await page.EvaluateAsync("() => { indexedDB.open = () => { throw new Error('unavailable'); }; }");
        await UploadAsync(page, await CreatePagesAsync(2));
        await page.Locator(".biomarker-checkbox").First.CheckAsync();
        var original = await ReadSourcesAsync(page);
        await page.Locator(".proof-page-preview").First.ClickAsync();
        await page.Locator(".proof-review-close").ClickAsync();
        var warned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        page.Dialog += async (_, dialog) =>
        {
            if (dialog.Type == "beforeunload")
            {
                await dialog.DismissAsync();
                warned.TrySetResult();
            }
        };
        await page.EvaluateAsync("setTimeout(() => location.reload(), 0)");
        await warned.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(original, await ReadSourcesAsync(page));
        Assert.True(await page.Locator(".biomarker-checkbox").First.IsCheckedAsync());
        Assert.True(await page.Locator(onboarding ? "#nextButton" : "#submitButton").IsEnabledAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SavedProofs_RefreshQuietlyUnlessTheHandoffWouldFail(bool navigationApi)
    {
        await using var context = await NewContextAsync(Browser, App, new());
        if (!navigationApi)
        {
            // WebKit can emit pageswap without exposing navigation details.
            await context.AddInitScriptAsync("""
                Object.defineProperty(window, 'navigation', { value: undefined });
                Object.defineProperty(PageSwapEvent.prototype, 'activation', { get: () => null });
                """);
        }
        var page = await PrepareAsync(context, onboarding: false);
        await UploadAsync(page, await CreatePagesAsync(2));
        await page.Locator(".biomarker-checkbox").First.CheckAsync();
        var original = await ReadSourcesAsync(page);
        await AssertCanCancelExitAsync(page);
        var dialogs = new List<string>();
        page.Dialog += async (_, dialog) => { dialogs.Add(dialog.Type); await dialog.AcceptAsync(); };
        await page.ReloadAsync();
        await Assertions.Expect(page.Locator(".proof-page-card")).ToHaveCountAsync(2);
        Assert.Empty(dialogs);
        Assert.Equal(original, await ReadSourcesAsync(page));
        await Assertions.Expect(page.Locator(".biomarker-checkbox").First).ToBeCheckedAsync();

        var proofUrl = page.Url;
        await page.GotoAsync("/dashboard");
        await page.WaitForFunctionAsync("() => !!window.proofRecovery");
        Assert.True(await page.EvaluateAsync<bool>("() => !sessionStorage.proofReload && !sessionStorage.proofReloadPath"));
        var copy = await page.RunAndWaitForPopupAsync(() => page.EvaluateAsync("() => void window.open('/proofs', '_blank')"));
        await copy.Locator("#proofPicInput[data-listener]").WaitForAsync(new() { State = WaitForSelectorState.Attached });
        await Assertions.Expect(copy.Locator(".proof-page-card")).ToHaveCountAsync(0);
        await copy.CloseAsync();
        await page.GotoAsync(proofUrl);
        await page.Locator("#proofPicInput[data-listener]").WaitForAsync(new() { State = WaitForSelectorState.Attached });
        await Assertions.Expect(page.Locator(".proof-page-card")).ToHaveCountAsync(0);
        await page.GoBackAsync();
        await page.WaitForFunctionAsync("() => !!window.proofRecovery");
        await page.GoBackAsync();
        await Assertions.Expect(page.Locator(".proof-page-card")).ToHaveCountAsync(2);
        Assert.Equal(original, await ReadSourcesAsync(page));
        await Assertions.Expect(page.Locator(".biomarker-checkbox").First).ToBeCheckedAsync();
        Assert.Empty(dialogs);

        await page.EvaluateAsync("""
            () => {
                const set = Storage.prototype.setItem;
                Storage.prototype.setItem = function(key, value) {
                    if (key === 'proofReload') throw new DOMException('Full', 'QuotaExceededError');
                    set.call(this, key, value);
                };
                window.restoreStorage = () => { Storage.prototype.setItem = set; };
            }
            """);
        Assert.True(await WouldWarnOnExitAsync(page));
        Assert.True(await page.EvaluateAsync<bool>("() => !sessionStorage.proofReloadPath && !sessionStorage.proofReload"));
        await page.EvaluateAsync("restoreStorage()");
        Assert.False(await WouldWarnOnExitAsync(page));
        await page.EvaluateAsync("() => { const now = Date.now(); Date.now = () => now + 3600001; }");
        Assert.True(await WouldWarnOnExitAsync(page));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CopyOpenedDuringNavigation_CannotTakeOrDiscardTheOriginalReport(bool navigationApi)
    {
        await using var context = await NewContextAsync(Browser, App, new());
        if (!navigationApi)
            await context.AddInitScriptAsync("Object.defineProperty(window, 'navigation', { value: undefined });");
        var page = await PrepareAsync(context, onboarding: false);
        await UploadAsync(page, await CreatePagesAsync(2));
        await page.Locator(".biomarker-checkbox").First.CheckAsync();
        var original = await ReadSourcesAsync(page);

        // Copy the tab storage before the dashboard has even loaded its scripts.
        await context.AddInitScriptAsync("""
            if (window.opener && sessionStorage.proofReload) window.inheritedProof = true;
            """);
        await page.AddInitScriptAsync("""
            if (location.pathname === '/dashboard' && sessionStorage.proofReload) window.open('/dashboard', '_blank');
            """);
        var copy = await page.RunAndWaitForPopupAsync(() => page.GotoAsync("/dashboard"));
        await copy.WaitForFunctionAsync("() => !!window.proofRecovery");
        Assert.True(await copy.EvaluateAsync<bool>("() => !!window.inheritedProof"));
        Assert.True(await copy.EvaluateAsync<bool>("() => !sessionStorage.proofReload && !sessionStorage.proofReloadPath"));
        // A new application discards a parked draft only if this tab owns it.
        Assert.True(await copy.EvaluateAsync<bool>("() => beginApplicationEntry()"));
        await copy.WaitForFunctionAsync("() => !sessionStorage.abandonedProofId");
        await copy.CloseAsync();

        await page.WaitForFunctionAsync("() => !!window.proofRecovery");
        await page.GoBackAsync();
        await Assertions.Expect(page.Locator(".proof-page-card")).ToHaveCountAsync(2);
        Assert.Equal(original, await ReadSourcesAsync(page));
        await Assertions.Expect(page.Locator(".biomarker-checkbox").First).ToBeCheckedAsync();
    }

    [Fact]
    public async Task RefreshDuringRemoval_RestoresOnlyThePagesStillAttached()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await PrepareAsync(context, onboarding: false);
        await UploadAsync(page, ProofReviewWorkspaceBrowserTests.CreatePages(4));
        var original = await ReadSourcesAsync(page);
        var dialogs = new List<string>();
        page.Dialog += async (_, dialog) => { dialogs.Add(dialog.Type); await dialog.AcceptAsync(); };
        await page.EvaluateAsync("""
            () => {
                // Keep the old record on disk and leave both writes unacknowledged.
                const put = IDBObjectStore.prototype.put;
                IDBObjectStore.prototype.put = function(value, key) {
                    if (this.transaction.db.name !== 'lwc-proof-keep') return put.call(this, value, key);
                    this.transaction.addEventListener('complete', event => event.stopImmediatePropagation(), { once: true });
                    return this.get(key);
                };
            }
            """);
        await page.Locator(".proof-page-remove").Nth(1).ClickAsync();
        await page.Locator(".proof-page-remove").Nth(1).ClickAsync();
        for (var i = 0; i < 2; i++)
        {
            await page.ReloadAsync();
            await Assertions.Expect(page.Locator(".proof-page-card")).ToHaveCountAsync(2);
            Assert.Equal(new[] { original[0], original[3] }, await ReadSourcesAsync(page));
            Assert.Empty(dialogs);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RemovingAllProofs_ClearsTheExitWarningUntilAnotherUpload(bool onboarding)
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await PrepareAsync(context, onboarding);
        var files = await CreatePagesAsync(1);
        await UploadAsync(page, files);
        await AssertCanCancelExitAsync(page);
        while (await page.Locator(".proof-page-remove").CountAsync() > 0)
            await page.Locator(".proof-page-remove").First.ClickAsync();
        Assert.False(await WouldWarnOnExitAsync(page));
        await UploadAsync(page, files);
        await AssertCanCancelExitAsync(page);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FreeSubmission_PreservesAnotherTabsCheckoutForItsReturn(bool onboarding)
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await PrepareAsync(context, onboarding);
        await page.EvaluateAsync("""
            async onboarding => {
                localStorage.setItem('pendingPaymentInvoicePersistent', JSON.stringify({
                    invoiceId:'upgrade-invoice', submissionId:'upgrade', submissionType:'result', accountEmail:'upgrade@example.test'
                }));
                const finish = onboarding ? finishFullApplicationSubmission : finishResultSubmission;
                await finish({paymentRequired:false}, {applicantName:'Proof Review Test', accountEmail:'free@example.test', submissionId:'free'});
            }
            """, onboarding);
        await page.Locator("#custom-alert-close").ClickAsync();
        await page.WaitForURLAsync(url => new Uri(url).AbsolutePath == "/review");
        await Assertions.Expect(page.Locator("#contactEmailPlaceholder")).ToHaveTextAsync("free@example.test");
        await Assertions.Expect(page.Locator("[data-step='payment']")).ToBeHiddenAsync();

        var checkout = await context.NewPageAsync();
        await checkout.RouteAsync("**/api/application/payment-status", route =>
            route.FulfillAsync(new() { ContentType = "application/json", Body = """{"checkedInvoice":true,"isPaid":true}""" }));
        await checkout.GotoAsync("/review?from=proof-upload");
        await Assertions.Expect(checkout.Locator("#contactEmailPlaceholder")).ToHaveTextAsync("upgrade@example.test");
        await Assertions.Expect(checkout.Locator("[data-step='payment']")).ToHaveClassAsync("is-done");
        Assert.Null(await checkout.EvaluateAsync<string?>("localStorage.getItem('pendingPaymentInvoicePersistent')"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AcceptedProofSubmission_CanContinueWithoutAnExitWarning(bool onboarding)
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await PrepareAsync(context, onboarding);
        await UploadAsync(page, await CreatePagesAsync(1));
        var dialogs = new List<string>();
        page.Dialog += async (_, dialog) => { dialogs.Add(dialog.Type); await dialog.AcceptAsync(); };
        await page.EvaluateAsync("""
            onboarding => {
                const finish = onboarding ? finishFullApplicationSubmission : finishResultSubmission;
                finish({paymentRequired:false}, {applicantName:'Proof Review Test',accountEmail:'proof@example.test',submissionId:'proof-exit-test'});
            }
            """, onboarding);
        Assert.False(await WouldWarnOnExitAsync(page));
        await page.Locator("#custom-alert-close").ClickAsync();
        await page.WaitForURLAsync(url => new Uri(url).AbsolutePath == "/review");
        Assert.Empty(dialogs);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AcceptedSubmissionWithPaymentFailure_ClearsTheExitWarningBeforeConfirmation(bool onboarding)
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await PrepareAsync(context, onboarding);
        await UploadAsync(page, await CreatePagesAsync(1));
        await page.EvaluateAsync("""
            () => {
                window.trySendApplicationSubmissionReport = async () => {};
                window.submitApplicationWithRecovery = async () => ({
                    ok: false,
                    response: new Response('Application sent, but failed to create BTCPay invoice: unavailable', {status: 502})
                });
            }
            """);
        if (onboarding)
        {
            foreach (var heading in new[] { "Final details", "Application" })
            {
                await page.Locator("#nextButton").ClickAsync();
                await page.GetByRole(AriaRole.Heading, new() { Name = heading, Exact = true }).WaitForAsync();
            }
            await page.Locator("#accountEmail").FillAsync("proof@example.test");
        }
        var dialogs = new List<string>();
        page.Dialog += async (_, dialog) => { dialogs.Add(dialog.Type); await dialog.AcceptAsync(); };
        await page.Locator(onboarding ? "#nextButton" : "#submitButton").ClickAsync();
        var received = onboarding ? "Your application was received" : "Your results were received";
        await Assertions.Expect(page.Locator("#custom-alert-message"))
            .ToHaveTextAsync($"{received}, but the payment page could not be created. We will follow up by email.");
        Assert.False(await WouldWarnOnExitAsync(page));
        await page.Locator("#custom-alert-close").ClickAsync();
        await page.WaitForURLAsync(url => new Uri(url).AbsolutePath == "/review");
        Assert.Empty(dialogs);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Removal_PreservesPageOrderAndKeepsTheWayBackWhenEmpty(bool onboarding)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = 320, Height = 844 } });
        var page = await PrepareAsync(context, onboarding);
        var files = await CreatePagesAsync(3);
        await UploadAsync(page, files);
        var original = await ReadSourcesAsync(page);
        var firstCard = (await page.Locator(".proof-page-card").First.BoundingBoxAsync())!;
        var secondCard = (await page.Locator(".proof-page-card").Nth(1).BoundingBoxAsync())!;
        Assert.InRange(Math.Abs(firstCard.Y - secondCard.Y), 0, 1);
        Assert.True(secondCard.X >= firstCard.X + firstCard.Width);
        // The removed page leaves its seat, so the page after it stays put and focus waits on the way back.
        await page.Locator(".proof-page-remove").Nth(1).ClickAsync();
        var restore = page.Locator(".proof-page-restore");
        await Assertions.Expect(restore).ToBeFocusedAsync();
        await Assertions.Expect(restore).ToHaveAccessibleNameAsync("Restore proof page 2");
        Assert.Equal(0, await page.Locator(".proof-review-dialog[open]").CountAsync());
        await page.Locator(".proof-page-remove").First.ClickAsync();
        await Assertions.Expect(restore.First).ToBeFocusedAsync();
        Assert.Equal(original.Skip(2), await ReadSourcesAsync(page));
        Assert.Equal(original.Skip(2), await page.EvaluateAsync<string[]>("proofPics"));
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Undo removal" })).ToHaveCountAsync(0);
        Assert.Equal(0, await page.Locator(".proof-review-feedback").CountAsync());

        while (await page.Locator(".proof-page-remove").CountAsync() > 0)
            await page.Locator(".proof-page-remove").First.ClickAsync();
        await Assertions.Expect(restore.Last).ToBeFocusedAsync();
        await Assertions.Expect(restore).ToHaveCountAsync(original.Length);
        Assert.Empty(await page.EvaluateAsync<string[]>("proofPics"));
        Assert.True(await page.Locator(onboarding ? "#nextButton" : "#submitButton").IsDisabledAsync());
        await UploadAsync(page, [files[0]]);
        await Assertions.Expect(restore).ToHaveCountAsync(0);
        Assert.Single(await ReadSourcesAsync(page));
        Assert.True(await page.Locator(onboarding ? "#nextButton" : "#submitButton").IsEnabledAsync());
    }

    [Theory]
    [InlineData(320, false)]
    [InlineData(390, true)]
    [InlineData(1280, false)]
    public async Task Review_PagesZoomAndKeyboardFocusStayInsideTheViewer(int width, bool dark)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 },
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light,
            ReducedMotion = ReducedMotion.Reduce
        });
        var page = await PrepareAsync(context, false);
        await UploadAsync(page, await CreatePagesAsync(3));
        var sources = await ReadSourcesAsync(page);
        await page.Locator(".proof-page-preview").First.ClickAsync();
        await EditorReadyAsync(page);
        var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Hide details", Exact = true });
        await dialog.WaitForAsync();
        if (width == 320)
        {
            await page.SetViewportSizeAsync(844, 320);
            await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
            Assert.True(await dialog.EvaluateAsync<bool>("d => d.scrollHeight <= d.clientHeight"));
            await page.EvaluateAsync("document.documentElement.style.removeProperty('font-size')");
            await page.SetViewportSizeAsync(width, 844);
        }
        var thumbs = dialog.Locator(".proof-review-thumb");
        await thumbs.First.FocusAsync();
        await page.Keyboard.PressAsync("ArrowRight");
        await Assertions.Expect(dialog.Locator("img")).ToHaveAttributeAsync("src", sources[1]);
        Assert.True(await thumbs.Nth(1).EvaluateAsync<bool>("""
            thumb => [{key:'ArrowRight', altKey:true}, {key:'End', ctrlKey:true}, {key:'Home', metaKey:true}]
                .every(keys => thumb.dispatchEvent(new KeyboardEvent('keydown', {
                    ...keys, bubbles:true, cancelable:true
                })))
            """), "The thumbnail strip must leave browser navigation shortcuts available.");
        await Assertions.Expect(thumbs.Nth(1)).ToBeFocusedAsync();
        await Assertions.Expect(thumbs.Nth(1)).ToHaveAttributeAsync("aria-current", "true");
        await page.Keyboard.PressAsync("ArrowRight");
        await EditorReadyAsync(page);
        await Assertions.Expect(dialog.Locator("img")).ToHaveAttributeAsync("src", sources[2]);
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Zoom in", Exact = true }).ClickAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Zoom in", Exact = true }).ClickAsync();
        var transform = await dialog.Locator(".proof-edit-sheet").GetAttributeAsync("style");
        await dialog.Locator(".proof-edit-stage").FocusAsync();
        await page.Keyboard.PressAsync("ArrowRight");
        await page.Keyboard.PressAsync("ArrowDown");
        Assert.NotEqual(transform, await dialog.Locator(".proof-edit-sheet").GetAttributeAsync("style"));
        Assert.Equal(sources[2], await dialog.Locator("img").GetAttributeAsync("src"));
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Fit proof page", Exact = true }).ClickAsync();
        var bounds = await dialog.BoundingBoxAsync();
        Assert.NotNull(bounds);
        Assert.InRange(bounds.X, 0, width - bounds.Width);
        Assert.InRange(bounds.Y, 0, 844 - bounds.Height);
        for (var index = 0; index < 8; index++)
        {
            await page.Keyboard.PressAsync("Tab");
            Assert.True(await dialog.EvaluateAsync<bool>("e => e.contains(document.activeElement)"));
        }
        await page.Keyboard.PressAsync("Escape");
        await page.WaitForFunctionAsync("() => !document.body.classList.contains('proof-review-open')");
        Assert.False(await dialog.IsVisibleAsync());
        // Return to the page last inspected, including after the gallery re-renders.
        await Assertions.Expect(page.Locator(".proof-page-preview").Nth(2)).ToBeFocusedAsync();
        Assert.False(await page.EvaluateAsync<bool>("document.body.classList.contains('proof-review-open')"));
        Assert.False(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth > innerWidth"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task KeyboardActivation_ReviewsAndRemovesWithoutAdvancingTheForm(bool onboarding)
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await PrepareAsync(context, onboarding);
        while (await page.Locator(".proof-page-remove").CountAsync() > 0)
            await page.Locator(".proof-page-remove").First.ClickAsync();
        await UploadAsync(page, await CreatePagesAsync(2));
        var original = await ReadSourcesAsync(page);
        await page.Locator(".proof-page-preview").First.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(page.Locator(".proof-review-dialog")).ToBeVisibleAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator(".proof-page-preview").First).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.Locator(".proof-page-remove").First).ToBeFocusedAsync();
        await page.Keyboard.DownAsync("Enter");
        await page.Keyboard.DownAsync("Enter"); // The held key now repeats on Restore.
        await page.Keyboard.UpAsync("Enter");
        await Assertions.Expect(page.Locator(".proof-page-card")).ToHaveCountAsync(1);
        Assert.Equal(0, await page.Locator(".proof-review-dialog[open]").CountAsync());
        Assert.Equal(original.Skip(1), await ReadSourcesAsync(page));
        await Assertions.Expect(page.Locator(".proof-page-restore")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.Locator(".proof-page-preview").First).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Space");
        await Assertions.Expect(page.Locator(".proof-review-dialog")).ToBeVisibleAsync();
        if (onboarding)
            Assert.Equal("5", await page.Locator("body").GetAttributeAsync("data-convergence-stage"));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task QueuedCloseEvent_PreservesNewFocusAndAReopenedReview(bool onboarding, bool reopen)
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await PrepareAsync(context, onboarding);
        await UploadAsync(page, await CreatePagesAsync(1));
        await page.Locator(".proof-page-preview").First.ClickAsync();
        await Assertions.Expect(page.Locator(".proof-review-dialog")).ToBeVisibleAsync();
        await page.EvaluateAsync("""
            reopen => {
                const dialog = document.querySelector('.proof-review-dialog');
                window.__proofCloseObserved = false;
                dialog.addEventListener('close', () => window.__proofCloseObserved = true, { once: true });
                dialog.close();
                if (reopen) document.querySelector('.proof-page-preview').click();
                else document.querySelector('.proof-page-remove').focus();
            }
            """, reopen);
        await page.WaitForFunctionAsync("() => window.__proofCloseObserved === true");
        if (reopen)
        {
            await Assertions.Expect(page.Locator(".proof-review-dialog")).ToBeVisibleAsync();
            Assert.True(await page.EvaluateAsync<bool>("() => document.body.classList.contains('proof-review-open') && document.querySelector('.proof-review-dialog').contains(document.activeElement)"));
        }
        else await Assertions.Expect(page.Locator(".proof-page-remove").First).ToBeFocusedAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RemoveTarget_TransparentCornersCatchTouchWithoutOpeningReview(bool onboarding)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, IsMobile = true, HasTouch = true,
            ReducedMotion = ReducedMotion.Reduce
        });
        var page = await PrepareAsync(context, onboarding);
        await UploadAsync(page, await CreatePagesAsync(2));
        var original = await ReadSourcesAsync(page);
        var remove = page.Locator(".proof-page-remove").Nth(1);
        await remove.ScrollIntoViewIfNeededAsync();
        Assert.True(await remove.EvaluateAsync<bool>(
            """
            button => {
                const rect = button.getBoundingClientRect();
                return [[2, 2], [rect.width - 2, 2], [2, rect.height - 2], [rect.width - 2, rect.height - 2]]
                    .every(([x, y]) => document.elementFromPoint(rect.left + x, rect.top + y)?.closest('button') === button);
            }
            """), "The complete 44px remove target must catch taps, including corners outside its round visible mark.");
        var target = (await remove.BoundingBoxAsync())!;
        await page.Touchscreen.TapAsync(target.X + 2, target.Y + 2);
        await Assertions.Expect(page.Locator(".proof-page-card")).ToHaveCountAsync(original.Length - 1);
        Assert.Equal(0, await page.Locator(".proof-review-dialog[open]").CountAsync());
        Assert.Equal(original.Where((_, i) => i != 1), await ReadSourcesAsync(page));
        await page.Locator(".proof-page-preview").First.TapAsync();
        await Assertions.Expect(page.Locator(".proof-review-dialog")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator(".proof-edit-sheet img")).ToHaveAttributeAsync("src", original[0]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReuploadAfterRemoval_AppendsThePageOnceUnderItsNewFilename(bool onboarding)
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await PrepareAsync(context, onboarding);
        var files = await CreatePagesAsync(2);
        while (await page.Locator(".proof-page-remove").CountAsync() > 0)
            await page.Locator(".proof-page-remove").First.ClickAsync();
        await UploadAsync(page, files);
        for (var cycle = 0; cycle < 3; cycle++)
        {
            var before = await ReadSourcesAsync(page);
            await page.Locator(".proof-page-remove").First.ClickAsync();
            var source = files[cycle % 2];
            var renamed = new FilePayload { Name = $"rescan-{cycle}.png", MimeType = source.MimeType, Buffer = source.Buffer };
            await UploadAsync(page, [renamed]);
            await Assertions.Expect(page.Locator(".proof-page-source").Last).ToHaveTextAsync(renamed.Name);
            var after = await ReadSourcesAsync(page);
            Assert.Equal(2, after.Length);
            Assert.Equal(before.Reverse(), after);
            Assert.Equal(after, await page.EvaluateAsync<string[]>("proofPics"));
            Assert.Equal(0, await page.Locator(".proof-review-dialog[open]").CountAsync());
        }
        var sources = await ReadSourcesAsync(page);
        Assert.Equal(2, sources.Length);
        Assert.Equal(2, sources.Distinct().Count());
        var labels = await page.Locator(".proof-page-source").AllTextContentsAsync();
        await UploadAsync(page, files);
        Assert.Equal(2, (await ReadSourcesAsync(page)).Length);
        Assert.Equal(labels, await page.Locator(".proof-page-source").AllTextContentsAsync());
        Assert.Contains("Duplicate proof images were skipped.", await page.Locator(".proof-upload-notice").InnerTextAsync());
        await UploadAsync(page, [(await CreatePagesAsync(3))[2]]);
        Assert.Equal(3, (await ReadSourcesAsync(page)).Length);
        Assert.Equal(0, await page.Locator(".proof-review-feedback").CountAsync());
    }

    [Fact]
    public async Task PreparingAFile_KeepsSubmissionDisabledEvenWhenTheChecklistChanges()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await PrepareAsync(context, false);
        var files = await CreatePagesAsync(2);
        await UploadAsync(page, [files[0]]);
        await page.EvaluateAsync("""
            () => {
                const optimize = window.optimizeImageClient;
                window.optimizeImageClient = async (...args) => {
                    await new Promise(resolve => window.__releaseProofPreparation = resolve);
                    return optimize(...args);
                };
            }
            """);
        await page.Locator("#proofPicInput").SetInputFilesAsync(files[1]);
        await page.WaitForFunctionAsync("() => typeof window.__releaseProofPreparation === 'function'");
        Assert.True(await page.Locator(".proof-preparation progress").IsVisibleAsync());
        Assert.Contains(files[1].Name, await page.Locator(".proof-preparation").InnerTextAsync());
        await page.Locator(".biomarker-checkbox").First.CheckAsync();
        Assert.True(await page.Locator("#submitButton").IsDisabledAsync());
        Assert.True(await page.Locator(".proof-page-remove").First.IsDisabledAsync());
        await page.EvaluateAsync("window.__releaseProofPreparation()");
        await page.WaitForFunctionAsync("() => !document.querySelector('#proofPicInput').disabled");
        Assert.Equal(2, (await ReadSourcesAsync(page)).Length);
        Assert.True(await page.Locator("#submitButton").IsEnabledAsync());
        Assert.Equal(0, await page.Locator(".proof-preparation").CountAsync());
    }

    [Fact]
    public async Task LeavingTheProofStepDuringPreparation_PreservesTheOtherStepsValidation()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await PrepareAsync(context, true);
        await page.EvaluateAsync("""
            () => {
                const optimize = window.optimizeImageClient;
                window.optimizeImageClient = async (...args) => {
                    await new Promise(resolve => window.__releaseProofPreparation = resolve);
                    return optimize(...args);
                };
            }
            """);
        await page.Locator("#proofPicInput").SetInputFilesAsync((await CreatePagesAsync(1))[0]);
        await page.WaitForFunctionAsync("() => typeof window.__releaseProofPreparation === 'function'");
        foreach (var heading in new[] { "Almost there", "The price of glory", "Finding your why" })
        {
            await page.Locator("#backButton").ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = heading, Exact = true }).WaitForAsync();
        }
        await page.Locator("#why").FillAsync("");
        Assert.True(await page.Locator("#nextButton").IsDisabledAsync());
        Assert.True(await WouldWarnOnExitAsync(page));
        await page.EvaluateAsync("window.__releaseProofPreparation()");
        await page.WaitForFunctionAsync("() => !document.querySelector('#proofPicInput').disabled");
        Assert.True(await page.Locator("#nextButton").IsDisabledAsync());
        await page.Locator("#why").FillAsync("To live a longer and healthier life with the people I love.");
        foreach (var heading in new[] { "The price of glory", "Almost there", "Don't trust, verify" })
        {
            await page.Locator("#nextButton").ClickAsync();
            await page.GetByRole(AriaRole.Heading, new() { Name = heading, Exact = true }).WaitForAsync();
        }
        Assert.Equal(2, await page.Locator(".proof-page-preview").CountAsync());
        Assert.True(await page.Locator("#nextButton").IsEnabledAsync());
    }

    [Fact]
    public async Task UnsupportedFiles_AreRejectedWithoutStartingPreparationOrDiscardingExistingProofs()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await PrepareAsync(context, false);
        await UploadAsync(page, await CreatePagesAsync(1));
        var original = await ReadSourcesAsync(page);
        await page.EvaluateAsync("""
            () => {
                window.__unexpectedProofPreparation = false;
                window.optimizeImageClient = async () => { window.__unexpectedProofPreparation = true; throw new Error('Unexpected optimization'); };
            }
            """);
        await UploadAsync(page, [new() { Name = "notes.txt", MimeType = "text/plain", Buffer = [1, 2, 3] }]);
        await Assertions.Expect(page.Locator("#proofUploadError")).ToHaveTextAsync("Proof files must be images or PDFs.");
        await Assertions.Expect(page.Locator("#custom-alert")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#uploadProofButton")).ToBeFocusedAsync();
        Assert.False(await page.EvaluateAsync<bool>("window.__unexpectedProofPreparation"));
        Assert.Equal(original, await ReadSourcesAsync(page));
        Assert.Equal(0, await page.Locator(".proof-preparation").CountAsync());
        Assert.True(await page.Locator("#submitButton").IsEnabledAsync());
    }

    [Fact]
    public async Task StalledPdfRenderer_ReleasesTheProofStepAndAllowsAnImageAndPdfRetry()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await PrepareAsync(context, true);
        var original = await ReadSourcesAsync(page);
        await page.Clock.InstallAsync();
        var first = new TaskCompletionSource<IRoute>(TaskCreationOptions.RunContinuationsAsynchronously);
        var retry = new TaskCompletionSource<IRoute>(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync("**/pdf.min.js*", route =>
        {
            if (!first.TrySetResult(route)) retry.TrySetResult(route);
            return Task.CompletedTask;
        });
        var report = await context.NewPageAsync();
        await report.SetContentAsync("<p>Albumin 42 g/L</p>");
        var pdf = new FilePayload { Name = "report.pdf", MimeType = "application/pdf", Buffer = await report.PdfAsync() };
        await report.CloseAsync();
        await page.Locator("#proofPicInput").SetInputFilesAsync(pdf);
        var stalled = await first.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Assertions.Expect(page.Locator("#uploadProofButton")).ToBeDisabledAsync();
        Assert.StartsWith("/js/pdf.min.js?v=", new Uri(stalled.Request.Url).PathAndQuery);

        await page.Locator("#backButton").ClickAsync();
        await page.Clock.FastForwardAsync(20_000);
        await Assertions.Expect(page.Locator("#proofPicInput")).ToBeEnabledAsync();
        await Assertions.Expect(page.Locator("#custom-alert")).ToBeHiddenAsync();
        await page.Locator("#nextButton").ClickAsync();
        var problem = page.Locator("#proofUploadError");
        await Assertions.Expect(problem).ToBeVisibleAsync();
        await Assertions.Expect(problem).ToHaveTextAsync("Some proof files could not be processed. Please try them again as images or PDFs.");
        await Assertions.Expect(page.Locator("#uploadProofButton")).ToBeFocusedAsync();
        Assert.Equal(original, await ReadSourcesAsync(page));
        await UploadAsync(page, await CreatePagesAsync(1));
        await Assertions.Expect(problem).ToBeHiddenAsync();

        await page.Locator("#proofPicInput").SetInputFilesAsync(pdf);
        var requestedAgain = await retry.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.NotEqual(stalled.Request.Url, requestedAgain.Request.Url);
        // A late failure must not invalidate the new request for the pinned renderer.
        await stalled.AbortAsync();
        // The bundled renderer must work on browsers without the newest Map methods.
        await page.EvaluateAsync("() => { delete Map.prototype.getOrInsertComputed; delete WeakMap.prototype.getOrInsertComputed; }");
        await requestedAgain.ContinueAsync();
        await Assertions.Expect(page.Locator(".proof-page-preview")).ToHaveCountAsync(original.Length + 2);
        await Assertions.Expect(page.Locator("#nextButton")).ToBeEnabledAsync();
        Assert.Equal(original, (await ReadSourcesAsync(page)).Take(original.Length));
    }

    [Fact]
    public async Task StalledPdfPage_KeepsCompletedPagesAndProcessesTheRemainingFiles()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await PrepareAsync(context, false);
        var images = await CreatePagesAsync(2);
        await UploadAsync(page, [images[0]]);
        var original = Assert.Single(await ReadSourcesAsync(page));
        await page.Clock.InstallAsync();
        await page.EvaluateAsync("""
            window.pdfjsLib = { getDocument: () => ({ promise: Promise.resolve({
                numPages: 2,
                getPage: async number => ({
                    getViewport: () => ({ width: 16, height: 16 }),
                    render({ canvasContext }) {
                        canvasContext.fillRect(0, 0, 16, 16);
                        return { promise: number === 1 ? Promise.resolve() : new Promise(done => window.finishPage = done) };
                    }
                }),
                destroy: () => new Promise(() => {})
            }) }) };
            """);
        await page.Locator("#proofPicInput").SetInputFilesAsync(new FilePayload[]
        {
            new() { Name = "report.pdf", MimeType = "application/pdf", Buffer = [1] }, images[1]
        });
        await page.WaitForFunctionAsync("() => !!window.finishPage");
        await page.Clock.FastForwardAsync(90_000);
        await Assertions.Expect(page.Locator("#proofUploadError")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#submitButton")).ToBeEnabledAsync();
        var completed = await ReadSourcesAsync(page);
        Assert.Equal(3, completed.Length);
        Assert.Equal(original, completed[0]);
        await page.EvaluateAsync("() => window.finishPage()");
        Assert.Equal(completed, await ReadSourcesAsync(page));
    }

    [Fact]
    public async Task SkippingAProtectedPdfAfterARetry_PreservesEarlierProofsAndFinishesTheSelection()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await PrepareAsync(context, false);
        var images = await CreatePagesAsync(2);
        await UploadAsync(page, [images[0]]);
        var original = Assert.Single(await ReadSourcesAsync(page));

        await page.Clock.InstallAsync();
        var dialog = await OpenProtectedPdfAsync(page, images[1]);
        var password = dialog.GetByLabel("PDF password", new() { Exact = true });
        await Assertions.Expect(password).ToBeFocusedAsync();
        await DialogKeyboardBrowserTests.AssertTabLoopAsync(password, dialog.Locator("button[type=submit]"));
        await page.SetViewportSizeAsync(320, 568);
        await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
        Assert.True(await dialog.EvaluateAsync<bool>("d => d.scrollWidth <= d.clientWidth && d.scrollHeight <= d.clientHeight"));
        Assert.Equal("hidden", await page.EvaluateAsync<string>("getComputedStyle(document.documentElement).overflowY"));
        await page.SetViewportSizeAsync(844, 320);
        Assert.True(await dialog.EvaluateAsync<bool>("d => d.scrollWidth <= d.clientWidth && d.scrollHeight <= d.clientHeight"));
        await password.FillAsync("incorrect");
        await page.Clock.FastForwardAsync(90_000);
        await Assertions.Expect(password).ToHaveValueAsync("incorrect");
        await password.PressAsync("Enter");
        await Assertions.Expect(password).ToHaveAttributeAsync("aria-invalid", "true");
        await Assertions.Expect(password).ToHaveValueAsync("");
        await password.PressAsync("Escape");
        await Assertions.Expect(dialog).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator(".proof-page-preview")).ToHaveCountAsync(2);
        await Assertions.Expect(page.Locator("#submitButton")).ToBeEnabledAsync();
        Assert.Equal(original, (await ReadSourcesAsync(page))[0]);
        await Assertions.Expect(page.Locator("#custom-alert-message")).ToBeHiddenAsync();
    }

    private static async Task<ILocator> OpenProtectedPdfAsync(IPage page, params FilePayload[] followingFiles)
    {
        // The browser suite runs offline. Exercise the PDF.js password callback, including
        // the worker's rejection, while processing real images on either side of the PDF.
        await page.EvaluateAsync("""
            window.pdfjsLib = {
                PasswordResponses: { INCORRECT_PASSWORD: 2 },
                getDocument() {
                    const task = {};
                    task.promise = new Promise((resolve, reject) => {
                        const challenge = reason => task.onPassword(answer => {
                            if (answer instanceof Error) reject(answer);
                            else queueMicrotask(() => challenge(2));
                        }, reason);
                        queueMicrotask(() => challenge(1));
                    });
                    return task;
                }
            };
            """);
        await page.Locator("#proofPicInput").SetInputFilesAsync([
            new FilePayload { Name = "protected.pdf", MimeType = "application/pdf", Buffer = [1] }, .. followingFiles
        ]);
        return page.GetByRole(AriaRole.Dialog, new() { Name = "Open protected PDF" });
    }

    internal static async Task AssertPasswordContainerBoundariesAsync(
        IBrowser browser, BrowserTestApp app, ResponsiveContainerCondition[] conditions)
    {
        Assert.Equal(2, conditions.Length);
        var narrow = Assert.Single(conditions, c => c.Bound == "max");
        var wide = Assert.Single(conditions, c => c.Bound == "min");
        Assert.Equal(320, narrow.Value);
        Assert.Equal(520, wide.Value);
        Assert.All(conditions, c =>
        {
            Assert.Null(c.Name);
            Assert.Equal("px", c.Unit);
        });

        await using var context = await NewContextAsync(browser, app, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await PrepareAsync(context, onboarding: false);
        var dialog = await OpenProtectedPdfAsync(page);
        await Assertions.Expect(dialog).ToBeVisibleAsync();
        // The two-column layout only applies on short screens.
        foreach (var height in new[] { 500, 501 })
        {
            await page.SetViewportSizeAsync(844, height);
            foreach (var condition in conditions)
            foreach (var delta in condition.BoundaryOffsets)
            {
                var width = condition.Value + delta;
                var result = await dialog.EvaluateAsync<double[]>("""
                    (dialog, width) => {
                        Object.assign(dialog.style, { boxSizing: 'content-box', width: width + 'px' });
                        const icon = dialog.querySelector('.proof-password-heading i');
                        const input = dialog.querySelector('input').getBoundingClientRect();
                        const actions = dialog.querySelector('.proof-password-actions').getBoundingClientRect();
                        return [dialog.querySelector('form').getBoundingClientRect().width,
                            getComputedStyle(icon).display === 'none' ? 1 : 0,
                            actions.left >= input.right ? 1 : 0, dialog.scrollWidth - dialog.clientWidth];
                    }
                    """, width);
                Assert.Equal(width, result[0], 1);
                Assert.Equal(width <= narrow.Value, result[1] == 1);
                Assert.Equal(height <= 500 && width >= wide.Value, result[2] == 1);
                Assert.InRange(result[3], 0, 1);
            }
        }
    }

    [Fact]
    public async Task FailedPdf_KeepsExistingPagesAndContinuesWithTheNextImage()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await PrepareAsync(context, false);
        var files = await CreatePagesAsync(2);
        await UploadAsync(page, [files[0]]);
        var original = await ReadSourcesAsync(page);
        await page.EvaluateAsync("""
            window.pdfjsLib = { getDocument: () => ({ promise: Promise.reject(new Error('Unreadable PDF')) }) };
            """);
        await UploadAsync(page, [new() { Name = "broken.pdf", MimeType = "application/pdf", Buffer = [1, 2, 3] }, files[1]]);
        await Assertions.Expect(page.Locator("#proofUploadError")).ToHaveTextAsync("Some proof files could not be processed. Please try them again as images or PDFs.");
        await Assertions.Expect(page.Locator("#custom-alert")).ToBeHiddenAsync();
        var sources = await ReadSourcesAsync(page);
        Assert.Equal(2, sources.Length);
        Assert.Equal(original[0], sources[0]);
        Assert.Equal(0, await page.Locator(".proof-preparation").CountAsync());
        Assert.True(await page.Locator("#proofPicInput").IsEnabledAsync());
        Assert.True(await page.Locator("#submitButton").IsEnabledAsync());
        await page.Locator(".proof-page-preview").Last.ClickAsync();
        await Assertions.Expect(page.Locator(".proof-edit-sheet img")).ToHaveAttributeAsync("src", sources[1]);
    }

    [Fact]
    public async Task PageLimit_AllowsAReplacementOnlyAfterAPageIsRemoved()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await PrepareAsync(context, false);
        var files = await CreatePagesAsync(38);
        await UploadAsync(page, files);
        var original = await ReadSourcesAsync(page);
        Assert.Equal(37, original.Length);
        Assert.Contains("Only the first 37", await page.Locator(".proof-upload-notice").InnerTextAsync());
        await UploadAsync(page, [files[0]]);
        await Assertions.Expect(page.Locator(".proof-upload-notice")).ToHaveTextAsync("Duplicate proof images were skipped.");
        Assert.Equal(37, (await ReadSourcesAsync(page)).Length);
        await page.Locator(".proof-page-remove").First.ClickAsync();
        await UploadAsync(page, [files[37]]);
        Assert.Equal(37, (await ReadSourcesAsync(page)).Length);
        await UploadAsync(page, [files[0]]);
        Assert.Contains("Only the first 37", await page.Locator(".proof-upload-notice").InnerTextAsync());
        await page.Locator(".proof-page-remove").Last.ClickAsync();
        await UploadAsync(page, [files[0]]);
        var sources = await ReadSourcesAsync(page);
        Assert.Equal(original.Skip(1).Append(original[0]), sources);
        Assert.Equal(sources, await page.EvaluateAsync<string[]>("proofPics"));
        Assert.True(await page.Locator("#submitButton").IsEnabledAsync());
    }

    [Fact]
    public async Task ReturningToTheProofStep_PreservesReviewStateAndDoesNotBindUploadTwice()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await PrepareAsync(context, true);
        var files = await CreatePagesAsync(2);
        await UploadAsync(page, files);
        var original = await ReadSourcesAsync(page);
        await page.Locator(".biomarker-checkbox").First.CheckAsync();
        await page.Locator(".proof-page-remove").Last.ClickAsync();
        await page.Locator("#nextButton").ClickAsync();
        await page.GetByRole(AriaRole.Heading, new() { Name = "Final details", Exact = true }).WaitForAsync();
        await page.Locator("#backButton").ClickAsync();
        await page.GetByRole(AriaRole.Heading, new() { Name = "Don't trust, verify", Exact = true }).WaitForAsync();
        Assert.True(await page.Locator(".biomarker-checkbox").First.IsCheckedAsync());
        Assert.Equal(original.SkipLast(1), await ReadSourcesAsync(page));
        await UploadAsync(page, files);
        Assert.Equal(original, await ReadSourcesAsync(page));
    }

    internal static Task EditorReadyAsync(IPage page) =>
        page.Locator(".proof-edit-sheet:not([hidden])").WaitForAsync();

    [Fact]
    public async Task SameFrameResize_KeepsTheSelectedThumbnailInView()
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        await PrepareContextAsync(context);
        var frame = await SameFrameResizeBrowserTests.OpenFrameAsync(context, "/play/proof-upload.html", 320, 660);
        await frame.WaitForFunctionAsync("() => document.querySelector('#proofPicInput')?.hasAttribute('data-listener')");
        await frame.Locator("#proofPicInput").SetInputFilesAsync(ProofReviewWorkspaceBrowserTests.CreatePages(6));
        await Assertions.Expect(frame.Locator(".proof-page-preview")).ToHaveCountAsync(6);
        await frame.Locator(".proof-page-preview").First.ClickAsync();
        var thumbs = frame.Locator(".proof-review-thumb");
        await thumbs.First.PressAsync("End");
        await Assertions.Expect(thumbs.Last).ToBeFocusedAsync();
        await Assertions.Expect(thumbs.Last).ToBeInViewportAsync(new() { Ratio = 1 });
        await thumbs.Last.EvaluateAsync("""
            async thumb => {
                await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                frameElement.width = 720;
                thumb.getBoundingClientRect();
                frameElement.width = 320;
            }
            """);
        await Assertions.Expect(thumbs.Last).ToBeInViewportAsync(new() { Ratio = 1 });
        await Assertions.Expect(thumbs.Last).ToHaveAttributeAsync("aria-current", "true");
    }

    private static async Task PrepareContextAsync(IBrowserContext context, bool fullTracker = false)
    {
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.AddInitScriptAsync(fullTracker ? ProofUploadLayoutBrowserTests.AthleteState : """
            sessionStorage.setItem('selectedAthlete', JSON.stringify({Name:'Proof Review Test',DisplayName:'Proof Review Test',Biomarkers:[]}));
            sessionStorage.setItem('biomarkerData', JSON.stringify({DateOfBirth:{Year:1980,Month:5,Day:20},Biomarkers:[{Date:'2026-09-01',AlbGL:45,GluMmolL:5.1}]}));
            """);
    }

    internal static async Task<IPage> PrepareAsync(IBrowserContext context, bool onboarding, bool fullTracker = false)
    {
        await PrepareContextAsync(context, fullTracker);
        var page = await context.NewPageAsync();
        await page.GotoAsync(onboarding ? "/apply?fake=1" : "/play/proof-upload.html", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        if (onboarding)
        {
            foreach (var heading in new[] { "Finding your why", "The price of glory", "Almost there", "Don't trust, verify" })
            {
                await WaitForFiniteAnimationsAsync(page);
                await page.Locator("#nextButton").ClickAsync();
                await page.GetByRole(AriaRole.Heading, new() { Name = heading, Exact = true }).WaitForAsync();
            }
        }
        await page.WaitForFunctionAsync("() => document.querySelector('#proofPicInput')?.hasAttribute('data-listener')");
        return page;
    }

    private static async Task UploadAsync(IPage page, FilePayload[] files)
    {
        await page.Locator("#proofPicInput").SetInputFilesAsync(files);
        await page.WaitForFunctionAsync("() => !document.querySelector('#proofPicInput').disabled");
    }

    [Fact]
    public async Task ResultUpload_DoesNotAdoptAnotherAthletesReviewEmail()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await PrepareAsync(context, onboarding: false);
        await context.RouteAsync("**/api/application/application", route => route.FulfillAsync(new()
        {
            ContentType = "application/json", Body = """{"success":true,"paymentRequired":false}"""
        }));
        await page.EvaluateAsync("""
            () => {
                athlete.MediaContact = 'press@example.test';
                localStorage.setItem('contactEmailFor:' + athlete.Name, athlete.MediaContact);
                sessionStorage.setItem('contactEmail', 'earlier@example.test');
            }
            """);
        await UploadAsync(page, await CreatePagesAsync(1));
        var request = await page.RunAndWaitForRequestAsync(() => page.Locator("#submitButton").ClickAsync(), "**/api/application/application");
        using var payload = JsonDocument.Parse(request.PostData!);
        Assert.Null(payload.RootElement.GetProperty("accountEmail").GetString());
        await page.Locator("#custom-alert-close").ClickAsync();
        await Assertions.Expect(page.Locator("#contactEmailPlaceholder")).ToHaveTextAsync("the email address you provided");
        Assert.Null(await page.EvaluateAsync<string?>("localStorage.getItem('accountEmailFor:Proof Review Test')"));
    }

    [Theory]
    [InlineData(false, 1440, 900, 413)]
    [InlineData(true, 390, 844, 413)]
    [InlineData(false, 390, 844, 503)]
    [InlineData(true, 1440, 900, 503)]
    public async Task RejectedSubmission_KeepsProofsAndRestoresTheForm(bool onboarding, int width, int height, int status)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            ReducedMotion = ReducedMotion.Reduce,
            ColorScheme = width < 500 ? ColorScheme.Dark : ColorScheme.Light
        });
        var page = await PrepareAsync(context, onboarding);
        await UploadAsync(page, await CreatePagesAsync(2));
        var original = await ReadSourcesAsync(page);
        await context.RouteAsync("**/api/application/application", route => route.FulfillAsync(new()
        {
            Status = status, ContentType = "text/html", Body = "<html>Upload rejected</html>"
        }));
        await context.RouteAsync("**/api/application/submission-status", route => route.FulfillAsync(new() { Status = 404 }));
        await context.RouteAsync("**/api/application/submission-report", route => route.FulfillAsync(new() { Status = 204 }));
        if (onboarding)
        {
            foreach (var heading in new[] { "Final details", "Application" })
            {
                await page.Locator("#nextButton").ClickAsync();
                await page.GetByRole(AriaRole.Heading, new() { Name = heading, Exact = true }).WaitForAsync();
            }
            await page.Locator("#accountEmail").FillAsync("proof@example.test");
        }
        var submit = page.Locator(onboarding ? "#nextButton" : "#submitButton");
        await submit.ClickAsync();
        var alert = page.Locator("#custom-alert-message");
        await Assertions.Expect(alert).ToBeVisibleAsync();
        if (status == 413)
        {
            await Assertions.Expect(alert).ToHaveTextAsync("These files exceed the 50 MB upload limit. Your selections are still here. Remove duplicate pages or choose smaller files, then try again.");
            Assert.True(await alert.EvaluateAsync<bool>("e => e.scrollWidth <= e.clientWidth + 1"));
        }
        await page.Locator("#custom-alert-close").ClickAsync();
        await Assertions.Expect(submit).ToBeEnabledAsync();
        await Assertions.Expect(submit).ToBeFocusedAsync();
        Assert.Equal(original, await page.EvaluateAsync<string[]>("proofPics"));
        await AssertCanCancelExitAsync(page);
        if (onboarding)
        {
            await page.Locator("#backButton").ClickAsync();
            await page.Locator("#backButton").ClickAsync();
        }
        Assert.Equal(original, await ReadSourcesAsync(page));
        await Assertions.Expect(page.Locator("#uploadProofButton")).ToBeEnabledAsync();
    }

    private static Task<string[]> ReadSourcesAsync(IPage page) => page.Locator("#proofImageContainer img").EvaluateAllAsync<string[]>("images => images.map(image => image.src)");

    private static async Task AssertCanCancelExitAsync(IPage page)
    {
        var warned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async void CancelExit(object? sender, IDialog dialog)
        {
            await dialog.DismissAsync();
            if (dialog.Type == "beforeunload") warned.TrySetResult();
        }
        page.Dialog += CancelExit;
        try
        {
            // If tab storage is unavailable the link would lose these files.
            await page.EvaluateAsync("""
                () => {
                    const set = Storage.prototype.setItem;
                    Storage.prototype.setItem = function(key, value) {
                        if (key === 'proofReload') throw new DOMException('Full', 'QuotaExceededError');
                        set.call(this, key, value);
                    };
                    window.restoreStorage = () => { Storage.prototype.setItem = set; };
                    const link = document.createElement('a');
                    link.href = '/dashboard';
                    document.body.append(link);
                    link.click();
                    link.remove();
                }
                """);
            await warned.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            page.Dialog -= CancelExit;
            await page.EvaluateAsync("restoreStorage()");
        }
    }

    private static Task<bool> WouldWarnOnExitAsync(IPage page) =>
        page.EvaluateAsync<bool>("!window.dispatchEvent(new Event('beforeunload', {cancelable:true}))");

    [Fact]
    public async Task Removal_HoldsWrappedRowAndRestoresOnceAcrossReordering()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await PrepareAsync(context, onboarding: false);
        var files = await CreatePagesAsync(5);
        files[3].Name = "Detailed synthetic laboratory report including reference ranges and explanatory notes.png";
        await UploadAsync(page, files);
        var original = await ReadSourcesAsync(page);
        var remove = page.Locator(".proof-page-remove");
        Assert.True(await remove.Nth(3).EvaluateAsync<bool>("""
            button => {
                const last = document.querySelector('.proof-page-card:last-child');
                const top = last.offsetTop;
                button.click();
                if (!last.isConnected || last.offsetTop !== top) return false;
                const restore = document.querySelector('.proof-page-restore');
                restore.dispatchEvent(new MouseEvent('click', { detail: 1, bubbles: true }));
                return button.isConnected && last.offsetTop === top;
            }
            """));
        await remove.Nth(3).ClickAsync();
        await page.Locator(".proof-page-move").First.PressAsync("End");
        await remove.First.PressAsync("Enter");
        await page.Keyboard.DownAsync("Control");
        await page.Keyboard.DownAsync("z");
        await page.Keyboard.DownAsync("z");
        await page.Keyboard.UpAsync("z");
        await page.Keyboard.UpAsync("Control");
        await Assertions.Expect(page.Locator(".proof-page-restore")).ToHaveCountAsync(1);
        await page.Keyboard.PressAsync("Control+z");
        string[] sorted = [original[1], original[2], original[4], original[3], original[0]];
        Assert.Equal(sorted, await ReadSourcesAsync(page));
        Assert.Equal(sorted, await page.EvaluateAsync<string[]>("proofPics"));
    }

    private static async Task<FilePayload[]> CreatePagesAsync(int count)
    {
        var files = new List<FilePayload>();
        for (var index = 0; index < count; index++)
        {
            using var image = new Image<Rgba32>(300, 420, new Rgba32((byte)(30 + index * 50), 110, 160));
            await using var stream = new MemoryStream();
            await image.SaveAsPngAsync(stream);
            files.Add(new() { Name = $"Lab report page {index + 1}.png", MimeType = "image/png", Buffer = stream.ToArray() });
        }
        return files.ToArray();
    }
}
