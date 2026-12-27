using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;
using static LongevityWorldCup.Tests.FlowActionDockBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed class ApplicationReviewCelebrationBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    private const string PendingInvoice =
        """{"invoiceId":"INV-81","applicantName":"Review Athlete","accountEmail":"review@example.test","submissionType":"application","submissionId":"sub-81"}""";
    private const string CheckoutReceipt =
        """{"success":true,"paymentRequired":true,"invoiceId":"INV-81","checkoutLink":"https://pay.example.test/i/INV-81"}""";

    private static async Task SetupCheckoutAsync(IBrowserContext context, string receipt = CheckoutReceipt, string? storedLink = null)
    {
        await context.AddInitScriptAsync($$"""
            if (location.pathname === '/review' && !sessionStorage.reviewSubmission) {
                sessionStorage.reviewSubmission = JSON.stringify({kind:'application',id:'sub-81'});
                sessionStorage.pendingPaymentInvoice = localStorage.pendingPaymentInvoicePersistent =
                    JSON.stringify({ ...{{PendingInvoice}}, canResumeCheckout:true,
                        checkoutLink:{{System.Text.Json.JsonSerializer.Serialize(storedLink)}} ?? undefined });
            }
            """);
        await context.RouteAsync("**/api/application/submission-status", route =>
            route.FulfillAsync(new() { ContentType = "application/json", Body = receipt }));
    }

    [Theory]
    [InlineData(1440, 900, "light", true)]
    [InlineData(1280, 720, "dark", true)]
    [InlineData(768, 1024, "light", true)]
    [InlineData(390, 844, "dark", false)]
    [InlineData(320, 640, "light", false)]
    public async Task Review_ClosesLikeAStageCardWithTheSealOnTheBannerEdge(int width, int height, string scheme, bool titleBesideSeal)
    {
        await using var context = await NewReviewContextAsync(width, height, scheme);
        await context.AddInitScriptAsync("try { localStorage.setItem('contactEmail', 'review@example.test'); sessionStorage.setItem('reviewSubmission', JSON.stringify({kind:'application',id:'accepted-81'})); } catch (_) {}");
        // The reduced-motion halo expires even while the driver is settling the page.
        await context.AddInitScriptAsync("""
            window.__reviewHalo = new Promise(resolve => {
                const observer = new MutationObserver(() => {
                    const layers = document.querySelectorAll('.lwc-celebration.is-static');
                    const halo = layers[0]?.querySelector('.lwc-celebration-halo');
                    if (!halo) return;
                    observer.disconnect();
                    resolve([String(layers.length), getComputedStyle(halo).opacity,
                        halo.parentElement.getAttribute('aria-hidden')]);
                });
                observer.observe(document, { childList: true, subtree: true });
            });
            """);
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/review");
        await page.WaitForFunctionAsync("() => { const image = document.querySelector('.application-review-visual .illustration'); return image?.complete && image.naturalWidth > 0; }");

        var halo = await page.EvaluateAsync<string[]>("() => window.__reviewHalo").WaitAsync(TimeSpan.FromSeconds(10));
        var review = await page.EvaluateAsync<ReviewAnatomy>(
            """
            () => {
                const rect = selector => document.querySelector(selector).getBoundingClientRect();
                const near = (a, b) => Math.abs(a - b) <= 1.5;
                const panel = rect('.application-review-panel');
                const banner = rect('.application-review-visual .illustration');
                const seal = rect('.application-review-seal');
                const title = rect('.application-review-title');
                const head = document.querySelector('.application-review-head');
                const headRect = head.getBoundingClientRect();
                const headStyle = getComputedStyle(head);
                const inset = headRect.left + parseFloat(headStyle.paddingLeft);
                const end = headRect.right - parseFloat(headStyle.paddingRight);
                const steps = [...document.querySelectorAll('.application-review-trail li')].filter(li => !li.hidden);
                const stepRects = steps.map(li => li.querySelector('.application-review-step').getBoundingClientRect());
                const chip = document.getElementById('contactEmailPlaceholder');
                const chipStyle = getComputedStyle(chip);
                const primary = document.querySelector('.application-review-copy.primary');
                const foot = document.querySelector('.application-review-foot');
                const muted = document.createElement('span');
                muted.style.backgroundColor = 'var(--lwc-surface-muted)';
                document.body.append(muted);
                const mutedColor = getComputedStyle(muted).backgroundColor;
                muted.remove();
                return {
                    BannerIsTheCardTop: near(banner.top, panel.top + 1) && near(banner.left, panel.left + 1) && near(banner.right, panel.right - 1),
                    SealOnBannerEdge: near((seal.top + seal.bottom) / 2, banner.bottom) && near(seal.left, inset),
                    TitleBesideSeal: title.left >= seal.right + 8 && title.top < seal.bottom,
                    TitleUnderSeal: title.top >= seal.bottom && near(title.left, inset),
                    Steps: steps.map(li => li.dataset.step + ':' + li.className),
                    StepsOnOneRow: stepRects.every(r => Math.abs(r.top - stepRects[0].top) <= 1),
                    TrailSpansTheHead: near(stepRects[0].left, inset) && near(stepRects.at(-1).right, end),
                    TrailHidden: document.querySelector('.application-review-trail').getAttribute('aria-hidden') === 'true',
                    TitleAlign: getComputedStyle(document.querySelector('.application-review-title')).textAlign,
                    PrimaryAlign: getComputedStyle(primary).textAlign,
                    AddressInSentence: chipStyle.display === 'inline' && chipStyle.borderTopStyle === 'none' && getComputedStyle(chip, '::before').content === 'none',
                    ChipText: chip.textContent.trim(),
                    FootBackground: getComputedStyle(foot).backgroundColor,
                    MutedColor: mutedColor,
                    FootHoldsContactAndHome: !!foot.querySelector('.application-review-copy.contact') && (!!foot.querySelector('.application-review-actions .back-button') || document.querySelector('.application-review-actions').classList.contains('flow-action-stack--docked')),
                    PrimaryBackground: getComputedStyle(primary).backgroundColor,
                    PrimaryBorder: getComputedStyle(primary).borderInlineStartWidth
                };
            }
            """);

        var scenario = $"{width}x{height} {scheme}";
        Assert.True(review.BannerIsTheCardTop, $"{scenario}: the joke should run edge to edge as the card's banner.");
        Assert.True(review.SealOnBannerEdge, $"{scenario}: the seal should sit on the banner's lower edge at the card inset.");
        Assert.True(titleBesideSeal ? review.TitleBesideSeal : review.TitleUnderSeal,
            $"{scenario}: the title should sit {(titleBesideSeal ? "beside" : "under")} the seal.");
        Assert.Equal(["1", "1", "true"], halo);
        Assert.Equal(["sent:is-done", "review:is-current", "email:", "finish:"], review.Steps);
        Assert.True(review.StepsOnOneRow && review.TrailSpansTheHead, $"{scenario}: the trail should be one row spanning the head.");
        Assert.True(review.TrailHidden);
        Assert.Equal("left", review.TitleAlign);
        Assert.Equal("left", review.PrimaryAlign);
        Assert.True(review.AddressInSentence, $"{scenario}: the address should read as part of the sentence.");
        Assert.Equal("review@example.test", review.ChipText);
        Assert.Equal(review.MutedColor, review.FootBackground);
        Assert.True(review.FootHoldsContactAndHome);
        Assert.Equal("rgba(0, 0, 0, 0)", review.PrimaryBackground);
        Assert.Equal("0px", review.PrimaryBorder);
        await ExpectNoHorizontalOverflowAsync(page);
    }

    [Fact]
    public async Task Review_ShowsTheResolvedStatusImmediatelyAndOnlyAnimatesOnce()
    {
        await using var context = await NewReviewContextAsync(390, 844, "dark");
        var page = await context.NewPageAsync();
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.NoPreference });
        await page.AddInitScriptAsync("""
            window.reviewFirstFrame = new Promise(resolve => {
                const observer = new MutationObserver(() => {
                    const main = document.querySelector('.initial-view-main[aria-busy=false]');
                    if (!main) return;
                    observer.disconnect();
                    const readable = selector => {
                        const target = main.querySelector(selector);
                        if (!target) return false;
                        for (let el = target; el; el = el.parentElement) {
                            const style = getComputedStyle(el);
                            if (style.visibility !== 'visible' || Number(style.opacity) < 0.99) return false;
                        }
                        return true;
                    };
                    resolve([readable('h1'), readable('.is-current'), readable('.primary'),
                        main.querySelector('h1').textContent.includes('Result review'),
                        main.getAnimations({subtree:true}).every(a => a.effect.getTiming().iterations !== Infinity)]);
                });
                observer.observe(document, {subtree:true, attributes:true, attributeFilter:['aria-busy']});
            });
            """);
        await page.GotoAsync("/review?from=proof-upload");
        var frame = await page.EvaluateAsync<bool[]>("window.reviewFirstFrame").WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal([true, true, true, true, true], frame);
    }

    [Theory]
    [InlineData(true, "payment:is-done")]
    [InlineData(false, "payment:is-current")]
    public async Task Review_PaymentReturnAddsAPaymentStopThatSettlesWhenPaid(bool isPaid, string expected)
    {
        await using var context = await NewReviewContextAsync(1440, 900, "light");
        await SetupCheckoutAsync(context);
        await context.RouteAsync("**/api/application/payment-status", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = isPaid ? """{"checkedInvoice":true,"isPaid":true,"status":"Settled"}""" : """{"checkedInvoice":true,"isPaid":false,"status":"New"}"""
        }));
        var page = await context.NewPageAsync();
        var statusChecked = page.WaitForResponseAsync("**/api/application/payment-status");
        await NavigateAndSettleAsync(page, "/review");
        await statusChecked;

        var payment = page.Locator(".application-review-trail [data-step='payment']");
        await Assertions.Expect(payment).ToBeVisibleAsync();
        await Assertions.Expect(payment).ToHaveClassAsync(isPaid ? "is-done" : "is-current");
        var steps = await page.Locator(".application-review-trail li:not([hidden])").EvaluateAllAsync<string[]>(
            "items => items.map(li => li.dataset.step + ':' + li.className)");
        if (isPaid)
        {
            await Assertions.Expect(payment).ToHaveAttributeAsync("data-apply-crossed", "true");
            await Assertions.Expect(page.Locator(".application-review-panel")).ToHaveAttributeAsync("data-apply-crossing", "true");
        }
        Assert.Equal(["sent:is-done", expected, isPaid ? "review:is-current" : "review:", "email:", "finish:"], steps);
        await Assertions.Expect(page.Locator("#contactEmailPlaceholder")).ToHaveTextAsync("review@example.test");
        Assert.False(await page.Locator(".application-review-actions").EvaluateAsync<bool>(
            "element => element.classList.contains('flow-action-stack--docked')"));

        // An open checkout is the step to finish, not a stamped one; paid, the way back is gone.
        var checkout = page.Locator("#reviewCheckout");
        var seal = page.Locator(".application-review-seal");
        if (isPaid)
        {
            await Assertions.Expect(checkout).ToBeHiddenAsync();
            Assert.Null(await seal.GetAttributeAsync("data-state"));
            return;
        }
        await Assertions.Expect(seal).ToHaveAttributeAsync("data-state", "current");
        await page.RouteAsync("https://pay.example.test/**", route => route.FulfillAsync(new() { ContentType = "text/html", Body = "<title>checkout</title>" }));
        var checkoutOpened = page.WaitForRequestAsync("https://pay.example.test/i/INV-81");
        await checkout.ClickAsync();
        await checkoutOpened;
    }

    [Fact]
    public async Task Review_OnlyResumesTheCurrentVerifiedCheckout()
    {
        await using var context = await NewReviewContextAsync(390, 844, "light");
        await SetupCheckoutAsync(context);
        var page = await context.NewPageAsync();
        await page.Clock.InstallAsync();
        await page.AddInitScriptAsync("""
            const original = window.fetch;
            window.checks = window.receipts = 0;
            window.fetch = (url, options) => {
                if (url === '/api/application/submission-status') window.receipts++;
                if (url !== '/api/application/payment-status') return original(url, options);
                const n = ++window.checks;
                const answer = () => new Response(JSON.stringify({checkedInvoice:true,isPaid:false,
                    status:n === 5 ? 'Expired' : 'New'}), {status:n === 3 ? 503 : 200});
                if (n === 5) return new Promise(resolve => window.finishCheck = () => resolve(answer()));
                return Promise.resolve(answer());
            };
            """);
        await NavigateAndSettleAsync(page, "/review");
        var checkout = page.Locator("#reviewCheckout");
        await Assertions.Expect(checkout).ToBeVisibleAsync();
        await page.EvaluateAsync("""
            () => {
                window.writes = 0;
                const observer = new MutationObserver(records => window.writes += records.length);
                document.querySelectorAll('.application-review-seal, .application-review-trail, #reviewCheckout')
                    .forEach(el => observer.observe(el, { attributes:true, subtree:true, childList:true }));
            }
            """);
        await page.Clock.FastForwardAsync(5000);
        Assert.Equal(new[] { 2, 1, 0 }, await page.EvaluateAsync<int[]>("[checks,receipts,writes]"));
        await page.Clock.FastForwardAsync(5000);
        await Assertions.Expect(page.Locator("#review-payment-status")).ToContainTextAsync("unavailable");
        await Assertions.Expect(checkout).ToBeHiddenAsync();
        await page.Clock.FastForwardAsync(5000);
        await Assertions.Expect(checkout).ToBeVisibleAsync();
        await page.Clock.FastForwardAsync(5000);
        await page.WaitForFunctionAsync("() => typeof finishCheck === 'function'");
        await checkout.ClickAsync();
        await page.EvaluateAsync("finishCheck()");
        await Assertions.Expect(page.Locator(".application-review-body .contact a")).ToBeVisibleAsync();
        await Assertions.Expect(checkout).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator(".application-review-seal")).ToHaveAttributeAsync("data-state", "failed");
        Assert.Equal(5, await page.EvaluateAsync<int>("checks"));
    }

    [Fact]
    public async Task Review_OnlyTheAcceptedReceiptCanSupplyTheInvoiceLink()
    {
        await using var context = await NewReviewContextAsync(390, 844, "dark");
        await SetupCheckoutAsync(context, CheckoutReceipt.Replace("INV-81", "INV-82"), "https://pay.example.test/i/INV-81");
        await context.RouteAsync("**/api/application/payment-status", route => route.FulfillAsync(new()
        {
            ContentType = "application/json", Body = """{"checkedInvoice":true,"isPaid":false,"status":"New"}"""
        }));
        var page = await context.NewPageAsync();
        var receipt = page.WaitForResponseAsync("**/api/application/submission-status");
        await NavigateAndSettleAsync(page, "/review");
        await (await receipt).FinishedAsync();
        await page.WaitForFunctionAsync("() => !paymentCheckAbort");
        await Assertions.Expect(page.Locator("#reviewCheckout")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator(".application-review-seal")).ToHaveAttributeAsync("data-state", "waiting");
        Assert.False(await page.EvaluateAsync<bool>("(location.href + JSON.stringify(history.state)).includes('INV-8')"));
    }

    [Fact]
    public async Task Review_ReplacementInAnotherTabWithdrawsContinue()
    {
        await using var context = await NewReviewContextAsync(1440, 900, "dark");
        await SetupCheckoutAsync(context);
        await context.RouteAsync("**/api/application/payment-status", route => route.FulfillAsync(new()
        {
            ContentType = "application/json", Body = """{"checkedInvoice":true,"isPaid":false,"status":"New"}"""
        }));
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/review");
        var checkout = page.Locator("#reviewCheckout");
        await Assertions.Expect(checkout).ToBeVisibleAsync();
        var other = await context.NewPageAsync();
        await other.GotoAsync("/health");
        await other.EvaluateAsync("""
            localStorage.pendingPaymentInvoicePersistent = JSON.stringify({
                invoiceId:'another', submissionType:'application', submissionId:'sub-82', canResumeCheckout:true
            })
            """);
        await Assertions.Expect(checkout).ToBeHiddenAsync();
        await other.CloseAsync();
        await page.ReloadAsync();
        await page.WaitForFunctionAsync("() => paymentCheckAttempts > 0 && !paymentCheckAbort");
        await Assertions.Expect(page.Locator("[data-step='payment']")).ToHaveClassAsync("is-waiting");
        await Assertions.Expect(checkout).ToBeHiddenAsync();
        Assert.Equal("another", await page.EvaluateAsync<string>("JSON.parse(localStorage.pendingPaymentInvoicePersistent).invoiceId"));
    }

    [Fact]
    public async Task Review_AnEnlargedCheckoutLabelClearsItsIcon()
    {
        await using var context = await NewReviewContextAsync(1440, 900, "light");
        await SetupCheckoutAsync(context);
        await context.RouteAsync("**/api/application/payment-status", route => route.FulfillAsync(new()
        {
            ContentType = "application/json", Body = """{"checkedInvoice":true,"isPaid":false,"status":"New"}"""
        }));
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/review");
        await Assertions.Expect(page.Locator("#reviewCheckout")).ToBeVisibleAsync();
        await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
        await WaitForManagedActionStacksSettledAsync(page);
        Assert.True(await page.EvaluateAsync<bool>("""
            () => [...document.querySelectorAll('.application-review-actions button')].every(button => {
                const label = document.createRange();
                label.selectNodeContents(button.querySelector('span'));
                const icon = button.querySelector('i').getBoundingClientRect();
                const rects = [...label.getClientRects()];
                return rects.length === 1 && rects[0].right + 3 <= icon.left
                    && icon.right <= button.getBoundingClientRect().right;
            })
            """));
    }

    [Theory]
    [InlineData("/review", "application", "fa-trophy", "Application review")]
    [InlineData("/review?from=proof-upload", "result", "fa-ranking-star", "Result review")]
    [InlineData("/review?from=edit-profile", "edit", "fa-id-card", "Edit review")]
    public async Task Review_EachSubmissionKindEndsItsTrailWithItsOwnFinish(string route, string kind, string icon, string title)
    {
        await using var context = await NewReviewContextAsync(390, 844, "light");
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, route);

        await Assertions.Expect(page.Locator("#appReviewText")).ToHaveTextAsync(title);
        await Assertions.Expect(page.Locator(".application-review-panel")).ToHaveAttributeAsync("data-review-kind", kind);
        await Assertions.Expect(page.Locator(".application-review-trail [data-step='finish'] i")).ToHaveClassAsync($"fas {icon}");
        await Assertions.Expect(page.Locator(".application-review-trail [data-step='payment']")).ToBeHiddenAsync();
    }

    [Fact]
    public async Task Review_WithoutAnAddressEndsTheSentenceInPlainWords()
    {
        await using var context = await NewReviewContextAsync(390, 844, "dark");
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/review");

        var chip = page.Locator("#contactEmailPlaceholder");
        await Assertions.Expect(chip).ToHaveTextAsync("the email address you provided with your application");
        await Assertions.Expect(chip).ToHaveClassAsync("application-review-highlight is-fallback");
        Assert.True(await chip.EvaluateAsync<bool>("""
            element => {
                const own = getComputedStyle(element), sentence = getComputedStyle(element.parentElement);
                return own.fontWeight === sentence.fontWeight && own.color === sentence.color && own.borderTopStyle === 'none';
            }
            """));
        await ExpectNoHorizontalOverflowAsync(page);
    }

    [Theory]
    [InlineData(1440, 900, false)]
    [InlineData(390, 844, true)]
    public async Task Review_ProfileEditDoesNotInheritAnEarlierCheckout(int width, int height, bool useLegacySource)
    {
        await using var context = await NewReviewContextAsync(width, height, "light");
        var invoice = System.Text.Json.JsonSerializer.Serialize(PendingInvoice);
        await context.AddInitScriptAsync($$"""
            sessionStorage.setItem('reviewSubmission', '{"kind":"edit","id":"edit-82"}');
            sessionStorage.setItem('contactEmail', 'edit@example.test');
            localStorage.setItem('contactEmail', 'edit@example.test');
            localStorage.setItem('pendingPaymentInvoicePersistent', {{invoice}});
            """);
        if (useLegacySource)
            await context.AddInitScriptAsync("sessionStorage.setItem('came-from', 'edit-profile');");
        else
            await context.AddInitScriptAsync($"sessionStorage.setItem('pendingPaymentInvoice', {invoice});");

        var paymentChecks = 0;
        await context.RouteAsync("**/api/application/payment-status", route =>
        {
            Interlocked.Increment(ref paymentChecks);
            return route.FulfillAsync(new()
            {
                ContentType = "application/json",
                Body = """{"checkedInvoice":true,"isPaid":true,"status":"Settled"}"""
            });
        });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, useLegacySource ? "/review" : "/review?from=edit-profile");

        await Assertions.Expect(page.Locator("#appReviewText")).ToHaveTextAsync("Edit review");
        await Assertions.Expect(page.Locator("#contactEmailPlaceholder")).ToHaveTextAsync("edit@example.test");
        await Assertions.Expect(page.Locator("[data-step='payment']")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("[data-step='review']")).ToHaveClassAsync("is-current");
        Assert.Equal(0, Volatile.Read(ref paymentChecks));
        Assert.Equal(PendingInvoice, await page.EvaluateAsync<string?>("localStorage.getItem('pendingPaymentInvoicePersistent')"));
        Assert.Equal(useLegacySource ? null : PendingInvoice, await page.EvaluateAsync<string?>("sessionStorage.getItem('pendingPaymentInvoice')"));
        Assert.Equal("edit@example.test", await page.EvaluateAsync<string?>("sessionStorage.getItem('contactEmail')"));
    }

    [Theory]
    [InlineData("edit-profile", "Edit review", "application")]
    [InlineData("proof-upload", "Result review", "application")]
    [InlineData("proof-upload", "Result review", "result")]
    public async Task Review_RefreshKeepsTheHandoffSeparateFromAnotherInvoice(string source, string title, string invoiceKind)
    {
        await using var context = await NewReviewContextAsync(390, 844, "dark");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/health");
        await page.EvaluateAsync("""
            ([source, invoiceKind]) => {
                sessionStorage.setItem('came-from', source);
                sessionStorage.setItem('reviewSubmission', JSON.stringify({
                    kind: source === 'proof-upload' ? 'result' : 'edit', id: 'current'
                }));
                sessionStorage.setItem('contactEmail', 'current@example.test');
                localStorage.setItem('pendingPaymentInvoicePersistent', JSON.stringify({
                    invoiceId:'other-invoice', submissionType:invoiceKind, submissionId:'other', accountEmail:'other@example.test'
                }));
            }
            """, new[] { source, invoiceKind });
        var checks = 0;
        await page.RouteAsync("**/api/application/payment-status", route =>
        {
            Interlocked.Increment(ref checks);
            return route.FulfillAsync(new() { Status = 503 });
        });

        await NavigateAndSettleAsync(page, "/review");
        await Assertions.Expect(page.Locator("#contactEmailPlaceholder")).ToHaveTextAsync("current@example.test");
        await page.ReloadAsync();
        await Assertions.Expect(page.Locator("#appReviewText")).ToHaveTextAsync(title);
        await Assertions.Expect(page.Locator("#contactEmailPlaceholder")).ToHaveTextAsync("current@example.test");
        await Assertions.Expect(page.Locator("[data-step='payment']")).ToBeHiddenAsync();
        Assert.Null(await page.EvaluateAsync<string?>("localStorage.getItem('hasApplication')"));
        Assert.Equal("other-invoice", await page.EvaluateAsync<string>("JSON.parse(localStorage.pendingPaymentInvoicePersistent).invoiceId"));
        Assert.Equal(0, Volatile.Read(ref checks));
    }

    [Theory]
    [InlineData("edit-profile", 390)]
    [InlineData("proof-upload", 1440)]
    public async Task Review_NewApplicationChecksPaymentAfterAnInterruptedConfirmation(string previousSource, int width)
    {
        await using var context = await NewReviewContextAsync(width, 844, "light");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/health");
        // Leaving the earlier success alert before dismissing it skips its visit to /review.
        await page.EvaluateAsync("""
            ([source, invoice]) => {
                sessionStorage.setItem('came-from', source);
                sessionStorage.setItem('reviewSubmission', JSON.stringify({kind:'application', id:'sub-81'}));
                sessionStorage.setItem('pendingPaymentInvoice', invoice);
            }
            """, new[] { previousSource, PendingInvoice });
        await page.RouteAsync("**/api/application/payment-status", route => route.FulfillAsync(new()
        {
            ContentType = "application/json", Body = """{"checkedInvoice":true,"isPaid":true}"""
        }));

        await NavigateAndSettleAsync(page, "/review");
        await Assertions.Expect(page.Locator("#appReviewText")).ToHaveTextAsync("Application review");
        await Assertions.Expect(page.Locator("[data-step='payment']")).ToHaveClassAsync("is-done");
        await Assertions.Expect(page.Locator("#contactEmailPlaceholder")).ToHaveTextAsync("review@example.test");
        Assert.Null(await page.EvaluateAsync<string?>("sessionStorage.getItem('came-from')"));
        Assert.Null(await page.EvaluateAsync<string?>("sessionStorage.getItem('pendingPaymentInvoice')"));
    }

    [Theory]
    [InlineData("application", "Application review")]
    [InlineData("result", "Result review")]
    public async Task Review_RefreshAfterPaymentKeepsTheContactWithoutReopeningCheckout(string kind, string title)
    {
        await using var context = await NewReviewContextAsync(1440, 900, "light");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/health");
        await page.EvaluateAsync("""
            kind => {
                sessionStorage.setItem('pendingPaymentInvoice', JSON.stringify({
                    invoiceId:'invoice', submissionType:kind, submissionId:'submitted', accountEmail:'paid@example.test'
                }));
                sessionStorage.setItem('contactEmail', 'stale@example.test');
            }
            """, kind);
        await page.RouteAsync("**/api/application/payment-status", route => route.FulfillAsync(new()
        {
            ContentType = "application/json", Body = """{"checkedInvoice":true,"isPaid":true}"""
        }));
        await NavigateAndSettleAsync(page, "/review");
        await Assertions.Expect(page.Locator("[data-step='payment']")).ToHaveClassAsync("is-done");
        await page.ReloadAsync();
        await Assertions.Expect(page.Locator("#appReviewText")).ToHaveTextAsync(title);
        await Assertions.Expect(page.Locator("#contactEmailPlaceholder")).ToHaveTextAsync("paid@example.test");
        await Assertions.Expect(page.Locator("[data-step='payment']")).ToBeHiddenAsync();
        Assert.Null(await page.EvaluateAsync<string?>("sessionStorage.getItem('pendingPaymentInvoice')"));
        Assert.Null(await page.EvaluateAsync<string?>("localStorage.getItem('contactEmail')"));
    }

    [Fact]
    public async Task Review_ResultInvoiceWithoutAnEmailDoesNotBorrowAPreviousAddress()
    {
        await using var context = await NewReviewContextAsync(390, 844, "light");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/health");
        await page.EvaluateAsync("""
            sessionStorage.setItem('contactEmail', 'earlier@example.test');
            localStorage.setItem('contactEmail', 'other@example.test');
            localStorage.setItem('pendingPaymentInvoicePersistent', JSON.stringify({
                invoiceId:'upgrade', submissionType:'result', submissionId:'result', accountEmail:null
            }));
            """);
        await page.RouteAsync("**/api/application/payment-status", route => route.FulfillAsync(new()
        {
            ContentType = "application/json", Body = """{"checkedInvoice":true,"isPaid":true}"""
        }));
        await NavigateAndSettleAsync(page, "/review?from=proof-upload");
        await Assertions.Expect(page.Locator("[data-step='payment']")).ToHaveClassAsync("is-done");
        var contact = page.Locator("#contactEmailPlaceholder");
        await Assertions.Expect(contact).ToHaveTextAsync("the email address you provided");
        await page.ReloadAsync();
        await Assertions.Expect(contact).ToHaveTextAsync("the email address you provided");
        Assert.Equal("other@example.test", await page.EvaluateAsync<string>("localStorage.contactEmail"));
    }

    [Fact]
    public async Task Review_ReloadOfFreshTabReturnDoesNotCheckAnotherTabsInvoice()
    {
        await using var context = await NewReviewContextAsync(390, 844, "light");
        var submitter = await context.NewPageAsync();
        await submitter.GotoAsync("/health");
        await submitter.EvaluateAsync("invoice => localStorage.setItem('pendingPaymentInvoicePersistent', invoice)", PendingInvoice);

        // A checkout return in a new tab has no session receipt.
        var review = await context.NewPageAsync();
        var checks = 0;
        await review.RouteAsync("**/api/application/payment-status", route =>
        {
            Interlocked.Increment(ref checks);
            return route.FulfillAsync(new()
            {
                ContentType = "application/json", Body = """{"checkedInvoice":true,"isPaid":true}"""
            });
        });
        await NavigateAndSettleAsync(review, "/review");
        await Assertions.Expect(review.Locator("[data-step='payment']")).ToHaveClassAsync("is-done");

        await submitter.EvaluateAsync("""
            localStorage.setItem('pendingPaymentInvoicePersistent', JSON.stringify({
                invoiceId:'next-invoice', submissionType:'application', submissionId:'next', accountEmail:'next@example.test'
            }));
            localStorage.setItem('contactEmail', 'next@example.test');
            """);
        await review.ReloadAsync();
        await Assertions.Expect(review.Locator("[data-step='payment']")).ToBeHiddenAsync();
        await Assertions.Expect(review.Locator("#contactEmailPlaceholder")).ToHaveTextAsync("review@example.test");
        Assert.Equal(1, Volatile.Read(ref checks));
        Assert.Equal("next-invoice", await submitter.EvaluateAsync<string>("JSON.parse(localStorage.pendingPaymentInvoicePersistent).invoiceId"));
    }

    [Fact]
    public async Task Review_BackToAnOlderResultDoesNotPickUpTheNextSubmission()
    {
        await using var context = await NewReviewContextAsync(390, 844, "light");
        var page = await context.NewPageAsync();
        await page.RouteAsync("**/api/application/payment-status", route => route.FulfillAsync(new() { Status = 503 }));
        await page.GotoAsync("/health");
        await page.EvaluateAsync("""
            sessionStorage.setItem('reviewSubmission', JSON.stringify({kind:'result', id:'first'}));
            sessionStorage.setItem('contactEmail', 'first@example.test');
            """);
        await NavigateAndSettleAsync(page, "/review?from=proof-upload");
        await Assertions.Expect(page.Locator("#contactEmailPlaceholder")).ToHaveTextAsync("first@example.test");
        await page.GotoAsync("/health");
        await page.EvaluateAsync("""
            sessionStorage.setItem('reviewSubmission', JSON.stringify({kind:'result', id:'second'}));
            sessionStorage.setItem('contactEmail', 'second@example.test');
            sessionStorage.setItem('pendingPaymentInvoice', JSON.stringify({
                invoiceId:'next-invoice', submissionType:'result', submissionId:'second', accountEmail:'second@example.test'
            }));
            """);
        await page.GoBackAsync();
        await page.ReloadAsync();
        await Assertions.Expect(page.Locator("#contactEmailPlaceholder")).ToHaveTextAsync("the email address you provided");
        await Assertions.Expect(page.Locator("[data-step='payment']")).ToBeHiddenAsync();
        Assert.Equal("second@example.test", await page.EvaluateAsync<string>("sessionStorage.contactEmail"));
        Assert.Equal("next-invoice", await page.EvaluateAsync<string>("JSON.parse(sessionStorage.pendingPaymentInvoice).invoiceId"));
    }

    [Theory]
    [InlineData("{\"checkedInvoice\":false,\"isPaid\":true}", "is-waiting")]
    [InlineData("{\"success\":false,\"checkedInvoice\":true,\"isPaid\":true}", "is-waiting")]
    [InlineData("{\"checkedInvoice\":true,\"isPaid\":\"false\"}", "is-waiting")]
    [InlineData("{\"checkedInvoice\":true,\"isPaid\":false,\"status\":\"Processing\"}", "is-waiting")]
    // An invoice stored without its checkout has no way back to offer, so it keeps waiting.
    [InlineData("{\"checkedInvoice\":true,\"isPaid\":false,\"status\":\"New\"}", "is-waiting")]
    [InlineData("{\"checkedInvoice\":true,\"isPaid\":false,\"status\":\"Failed\"}", "is-failed")]
    [InlineData("{\"checkedInvoice\":true,\"isPaid\":false,\"status\":\"Cancelled\"}", "is-failed")]
    [InlineData("{\"checkedInvoice\":true,\"isPaid\":false,\"status\":\"Expired\"}", "is-failed")]
    [InlineData("{\"checkedInvoice\":true,\"isPaid\":true,\"status\":\"Expired\"}", "is-done")]
    [InlineData("{\"checkedInvoice\":true,\"isPaid\":true}", "is-waiting", 202)]
    public async Task Review_OnlyVerifiedPaidResponsesAdvanceTheTrail(string response, string state, int status = 200)
    {
        await using var context = await NewReviewContextAsync(390, 844, "dark");
        await context.AddInitScriptAsync($"sessionStorage.setItem('pendingPaymentInvoice', {System.Text.Json.JsonSerializer.Serialize(PendingInvoice)});");
        await context.RouteAsync("**/api/application/payment-status", route => route.FulfillAsync(new()
        {
            Status = status, ContentType = "application/json", Body = response
        }));
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/review");
        await Assertions.Expect(page.Locator("[data-step='payment']")).ToHaveClassAsync(state);
        await Assertions.Expect(page.Locator("[data-step='review']")).ToHaveClassAsync(state == "is-done" ? "is-current" : "");
        var stored = await page.EvaluateAsync<string?>("sessionStorage.getItem('pendingPaymentInvoice')");
        if (state == "is-done") Assert.Null(stored);
        else Assert.NotNull(stored);
    }

    [Fact]
    public async Task Review_AnnouncesPaymentChangesOnceAndStopsAfterVerifiedPayment()
    {
        await using var context = await NewReviewContextAsync(1440, 900, "light");
        await context.AddInitScriptAsync($"sessionStorage.setItem('pendingPaymentInvoice', {System.Text.Json.JsonSerializer.Serialize(PendingInvoice)});");
        await context.AddInitScriptAsync("""
            const originalFetch = window.fetch;
            window.paymentRequests = 0;
            window.fetch = (url, options) => {
                if (url !== '/api/application/payment-status') return originalFetch(url, options);
                const attempt = ++window.paymentRequests;
                const paid = attempt >= 4;
                return Promise.resolve(new Response(JSON.stringify({ checkedInvoice: true, isPaid: paid,
                    status: paid ? 'Settled' : 'New' }), { status: attempt <= 2 ? 503 : 200 }));
            };
            """);
        var page = await context.NewPageAsync();
        await page.Clock.InstallAsync();
        await NavigateAndSettleAsync(page, "/review");
        var status = page.Locator("#review-payment-status");
        await Assertions.Expect(status).ToContainTextAsync("unavailable");
        await status.EvaluateAsync("""
            el => {
                window.paymentAnnouncements = [];
                new MutationObserver(() => paymentAnnouncements.push(el.textContent)).observe(el, { childList: true });
            }
            """);
        await page.Clock.FastForwardAsync(5000);
        Assert.Equal(2, await page.EvaluateAsync<int>("window.paymentRequests"));
        await page.Clock.FastForwardAsync(5000);
        await Assertions.Expect(status).ToHaveTextAsync("Payment confirmation pending.");
        await page.Clock.FastForwardAsync(5000);
        await Assertions.Expect(page.Locator("[data-step='payment']")).ToHaveClassAsync("is-done");
        Assert.Equal(["Payment confirmation pending.", "Payment confirmed. Awaiting review."],
            await page.EvaluateAsync<string[]>("window.paymentAnnouncements"));
        Assert.Null(await page.EvaluateAsync<string?>("sessionStorage.getItem('pendingPaymentInvoice')"));
        await page.Clock.FastForwardAsync(120000);
        Assert.Equal(4, await page.EvaluateAsync<int>("window.paymentRequests"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Review_PageHideAbortsTheLookupAndIgnoresALatePaidResponse(bool initiallyHidden)
    {
        await using var context = await NewReviewContextAsync(390, 844, "light");
        await context.AddInitScriptAsync($$"""
            sessionStorage.setItem('pendingPaymentInvoice', {{System.Text.Json.JsonSerializer.Serialize(PendingInvoice)}});
            window.__reviewHidden = {{initiallyHidden.ToString().ToLowerInvariant()}};
            Object.defineProperty(document, 'hidden', { configurable: true, get: () => window.__reviewHidden });
            const actualFetch = window.fetch;
            window.fetch = (url, options) => {
                if (url !== '/api/application/payment-status') return actualFetch(url, options);
                window.paymentSignal = options.signal;
                return new Promise(resolve => { window.finishPaymentLookup = () => resolve(new Response(
                    '{"checkedInvoice":true,"isPaid":true,"status":"Settled"}', { headers: { 'Content-Type': 'application/json' } })); });
            };
            """);
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/review");
        if (initiallyHidden)
        {
            Assert.False(await page.EvaluateAsync<bool>("() => typeof window.finishPaymentLookup === 'function'"));
            await page.EvaluateAsync("() => { window.__reviewHidden = false; document.dispatchEvent(new Event('visibilitychange')); }");
        }
        // Cancellation requires an in-flight request. Page layout being ready
        // does not establish that the visibility-gated lookup has started.
        await page.WaitForFunctionAsync("() => typeof window.finishPaymentLookup === 'function' && window.paymentSignal?.aborted === false");
        await page.EvaluateAsync("() => { window.dispatchEvent(new PageTransitionEvent('pagehide')); window.finishPaymentLookup(); }");
        await page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(resolve))");
        Assert.True(await page.EvaluateAsync<bool>("window.paymentSignal.aborted"));
        await Assertions.Expect(page.Locator("[data-step='payment']")).ToHaveClassAsync("is-waiting");
        Assert.NotNull(await page.EvaluateAsync<string?>("sessionStorage.getItem('pendingPaymentInvoice')"));
    }

    [Theory]
    [InlineData("/review?from=proof-upload")]
    [InlineData("/review?from=edit-profile")]
    public async Task Review_ResultAndEditDoNotMarkANewApplication(string route)
    {
        await using var context = await NewReviewContextAsync(390, 844, "light");
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, route);
        Assert.Null(await page.EvaluateAsync<string?>("localStorage.getItem('hasApplication')"));
    }

    [Theory]
    [InlineData(160)]
    [InlineData(261)]
    [InlineData(270)]
    [InlineData(279)]
    [InlineData(280)]
    [InlineData(320)]
    public async Task Review_ZoomNarrowTrailKeepsEveryIconInsideTheCard(int width)
    {
        await using var context = await NewReviewContextAsync(width, 320, "dark");
        await context.AddInitScriptAsync($"sessionStorage.setItem('pendingPaymentInvoice', {System.Text.Json.JsonSerializer.Serialize(PendingInvoice)});");
        await context.RouteAsync("**/api/application/payment-status", route => route.FulfillAsync(new()
        {
            ContentType = "application/json", Body = """{"checkedInvoice":true,"isPaid":false,"status":"New"}"""
        }));
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/review");
        Assert.True(await page.EvaluateAsync<bool>("""
            () => {
                const trail = document.querySelector('.application-review-trail').getBoundingClientRect();
                const icons = [...document.querySelectorAll('.application-review-trail li:not([hidden]) .application-review-step')];
                return icons.length === 5 && icons.every(icon => {
                    const rect = icon.getBoundingClientRect();
                    return rect.left >= trail.left - 1 && rect.right <= trail.right + 1;
                });
            }
            """), $"At an effective {width}px viewport the trail must fit without clipping an icon.");
    }

    [Fact]
    public async Task Review_EnlargedTextKeepsTheSealAndPaymentTrailInsideTheCard()
    {
        await using var context = await NewReviewContextAsync(320, 640, "light");
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/review?checkout=unavailable");
        await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
        Assert.True(await page.EvaluateAsync<bool>("""
            () => {
                const inside = (el, parent) => {
                    const r = el.getBoundingClientRect(), p = parent.getBoundingClientRect();
                    return r.left >= p.left - 1 && r.right <= p.right + 1;
                };
                const trail = document.querySelector('.application-review-trail');
                const seal = document.querySelector('.application-review-seal');
                return inside(seal, seal.closest('.application-review-visual'))
                    && [...trail.querySelectorAll('li:not([hidden]) .application-review-step')].every(el => inside(el, trail))
                    && document.querySelector('#review-payment-status').clientHeight > 1;
            }
            """));
    }

    private async Task<IBrowserContext> NewReviewContextAsync(int width, int height, string scheme)
        => await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            ColorScheme = scheme == "dark" ? ColorScheme.Dark : ColorScheme.Light,
            ReducedMotion = ReducedMotion.Reduce,
            IsMobile = width < 600,
            HasTouch = width < 600
        });

    public sealed class ReviewAnatomy
    {
        public bool BannerIsTheCardTop { get; set; }
        public bool SealOnBannerEdge { get; set; }
        public bool TitleBesideSeal { get; set; }
        public bool TitleUnderSeal { get; set; }
        public string[] Steps { get; set; } = [];
        public bool StepsOnOneRow { get; set; }
        public bool TrailSpansTheHead { get; set; }
        public bool TrailHidden { get; set; }
        public string TitleAlign { get; set; } = "";
        public string PrimaryAlign { get; set; } = "";
        public bool AddressInSentence { get; set; }
        public string ChipText { get; set; } = "";
        public string FootBackground { get; set; } = "";
        public string MutedColor { get; set; } = "";
        public bool FootHoldsContactAndHome { get; set; }
        public string PrimaryBackground { get; set; } = "";
        public string PrimaryBorder { get; set; } = "";
    }
}
