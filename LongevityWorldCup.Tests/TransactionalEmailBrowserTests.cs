using LongevityWorldCup.Website.Business;
using Microsoft.Playwright;
using System.Text.RegularExpressions;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;
using static LongevityWorldCup.Tests.FlowActionDockBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed class TransactionalEmailBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData(1440, "outlook")]
    [InlineData(390, "inline-only")]
    [InlineData(320, "inline-only")]
    [InlineData(320, "inline-enlarged-text")]
    [InlineData(160, "inline-only")]
    [InlineData(320, "enlarged-text")]
    [InlineData(195, "zoom-reflow")]
    [InlineData(160, "zoom-reflow")]
    [InlineData(320, "no-css")]
    [InlineData(390, "no-css-dark")]
    public async Task EmailFallbacks_KeepContentAndActionsReadable(int width, string mode)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 },
            ColorScheme = mode.EndsWith("-dark", StringComparison.Ordinal) ? ColorScheme.Dark : ColorScheme.Light,
            ReducedMotion = ReducedMotion.Reduce
        });
        await context.RouteAsync("https://**/*", route => route.AbortAsync());
        var page = await context.NewPageAsync();
        foreach (var (name, original) in TransactionalEmailFamilyTests.AthleteEmails())
        {
            var html = mode is "enlarged-text" or "zoom-reflow" ? original : Regex.Replace(original, "<style>.*?</style>", "", RegexOptions.Singleline);
            var noCss = mode.StartsWith("no-css", StringComparison.Ordinal);
            if (noCss)
                html = Regex.Replace(html, " style=\"[^\"]*\"", "");
            if (mode == "outlook")
            {
                // Materialize MSO-only markup and remove unsupported table width CSS.
                // This checks the fallback contract; Chromium is not the Word rendering engine.
                Assert.Contains("<!--[if mso]><table role=\"presentation\" width=\"560\"", html);
                if (html.Contains("class=\"lwc-email-action-link\"", StringComparison.Ordinal))
                    Assert.Contains("mso-padding-alt:16px 20px", html);
                html = Regex.Replace(html, @"<!--\[if mso\]>(.*?)<!\[endif\]-->", "$1", RegexOptions.Singleline);
                html = html.Replace("max-width:560px;", "").Replace("table-layout:fixed;", "");
            }
            await page.SetContentAsync(html);
            if (mode is "enlarged-text" or "inline-enlarged-text")
                await page.EvaluateAsync("() => { for (const e of document.querySelectorAll('h1,p,a,span,td')) { const size=parseFloat(getComputedStyle(e).fontSize); e.dataset.textSize=size; } for (const e of document.querySelectorAll('[data-text-size]')) e.style.setProperty('font-size', (+e.dataset.textSize*2)+'px','important'); }");
            await ExpectNoHorizontalOverflowAsync(page);
            if (name == "application" && mode.EndsWith("enlarged-text", StringComparison.Ordinal))
            {
                var offset = await page.EvaluateAsync<double>("""
                    () => {
                        const top = selector => {
                            const range = document.createRange();
                            range.selectNodeContents(document.querySelector(selector));
                            return range.getClientRects()[0].top;
                        };
                        return Math.abs(top('.lwc-email-reply-mark') - top('.lwc-email-reply'));
                    }
                    """);
                Assert.True(offset <= 5, $"The envelope should align with the first reply line, offset was {offset}px.");
            }
            if (mode == "outlook")
                Assert.InRange(await page.Locator(".lwc-email-shell").EvaluateAsync<double>("e => e.getBoundingClientRect().width"), 559, 561);

            var clipped = await page.EvaluateAsync<string[]>(
                """
                () => {
                    const bad=[];
                    const walker=document.createTreeWalker(document.body,NodeFilter.SHOW_TEXT);
                    for(let n; n=walker.nextNode();) {
                        if(!n.textContent.trim() || ['STYLE','SCRIPT'].includes(n.parentElement.tagName)) continue;
                        const range=document.createRange(); range.selectNodeContents(n);
                        for(const r of range.getClientRects()) if(r.left < -1 || r.right > innerWidth+1) bad.push(n.textContent.trim());
                    }
                    return bad;
                }
                """);
            Assert.True(clipped.Length == 0, $"{name}, {mode}: clipped glyphs: {string.Join(" | ", clipped)}");
            if (noCss)
            {
                Assert.Equal("rgb(16, 24, 32)", await page.Locator(".lwc-email-masthead").EvaluateAsync<string>("e => getComputedStyle(e).backgroundColor"));
                Assert.Equal("rgb(255, 255, 255)", await page.Locator(".lwc-email-headline font").EvaluateAsync<string>("e => getComputedStyle(e).color"));
                Assert.Equal("rgb(23, 33, 43)", await page.Locator(".lwc-email-copy").First.EvaluateAsync<string>("e => getComputedStyle(e).color"));
                foreach (var link in await page.Locator("a[href]").AllAsync())
                {
                    var action = await link.EvaluateAsync<bool>("e => e.classList.contains('lwc-email-action-link')");
                    Assert.Equal(action ? "rgb(255, 255, 255)" : "rgb(8, 118, 133)",
                        await link.EvaluateAsync<string>("e => getComputedStyle(e.querySelector('font') || e).color"));
                }
            }
            if (name.StartsWith("lmx-") && name is not "lmx-confirmation" and not "lmx-access")
            {
                var stop = page.GetByRole(AriaRole.Link, new() { Name = "Stop Challenge reminder emails" });
                Assert.Equal(TransactionalEmailFamilyTests.StopUrl, await stop.GetAttributeAsync("href"));
                if (!noCss)
                    Assert.True((await stop.BoundingBoxAsync())!.Height >= 44);
            }
        }
    }

    [Fact]
    public async Task WithoutCss_LongParticipantNamesStayIntactAndFitThePhone()
    {
        await using var context = await Browser.NewContextAsync(new() { ViewportSize = new() { Width = 320, Height = 844 } });
        await context.RouteAsync("**/*", route => route.AbortAsync());
        var page = await context.NewPageAsync();
        var name = new string('W', 70) + "Éva & 李";
        const string url = "https://example.test/challenge?token=test";
        var digest = new LongevitymaxxingDiscussionDigest(1, 0,
            [new(LongevitymaxxingDiscussionActivityKind.Mention, 2, "2026-10-19", 1, [name])], ["n1"]);
        foreach (var html in new[]
        {
            TransactionalEmailFamilyTests.Submission(name).Html,
            SmtpLongevitymaxxingEmailSender.BuildAccessLinkEmailContent(name, url).HtmlBody,
            SmtpLongevitymaxxingEmailSender.BuildDailyReminderEmailContent(
                TransactionalEmailFamilyTests.Reminder(digest: digest), url, TransactionalEmailFamilyTests.StopUrl).HtmlBody
        })
        {
            var withoutStyles = Regex.Replace(html, "<style>.*?</style>", "", RegexOptions.Singleline);
            await page.SetContentAsync(Regex.Replace(withoutStyles, " style=\"[^\"]*\"", ""));
            Assert.Contains(name, await page.Locator("body").TextContentAsync());
            await ExpectNoHorizontalOverflowAsync(page);
        }
    }

    [Theory]
    [InlineData(1280, false)]
    [InlineData(390, false)]
    [InlineData(390, true)]
    [InlineData(320, true)]
    public async Task AthleteEmails_FitOneCenteredCardWithAFullWidthAction(int width, bool dark)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 900 },
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light,
            IsMobile = width < 600,
            HasTouch = width < 600
        });
        await context.RouteAsync("https://longevityworldcup.com/**", route => route.AbortAsync());
        var page = await context.NewPageAsync();

        foreach (var (name, html) in TransactionalEmailFamilyTests.AthleteEmails())
        {
            await page.SetContentAsync(html);
            await ExpectNoHorizontalOverflowAsync(page);

            var layout = await page.EvaluateAsync<double[]>(
                """
                () => {
                    const card = document.querySelector('.lwc-email-card').getBoundingClientRect();
                    const head = document.querySelector('.lwc-email-masthead').getBoundingClientRect();
                    const action = document.querySelector('.lwc-email-action-link, .lwc-email-notice-cell')?.getBoundingClientRect();
                    const style = getComputedStyle(document.querySelector('.lwc-email-card'));
                    const pad = parseFloat(style.paddingLeft) + parseFloat(style.paddingRight);
                    const headline = parseFloat(getComputedStyle(document.querySelector('.lwc-email-masthead .lwc-email-headline')).fontSize);
                    return [card.width, card.left, window.innerWidth - card.right, head.width,
                        action ? action.width : -1, action ? action.height : -1, card.width - pad, headline];
                }
                """);
            var (cardWidth, left, right, headWidth, actionWidth, actionHeight, contentWidth, headline) =
                (layout[0], layout[1], layout[2], layout[3], layout[4], layout[5], layout[6], layout[7]);

            Assert.True(cardWidth <= 561, $"{name}: the card should stay at most 560px wide, was {cardWidth}.");
            Assert.True(Math.Abs(left - right) <= 1, $"{name}: the card should be centred ({left} vs {right}).");
            Assert.True(Math.Abs(headWidth - cardWidth) <= 1, $"{name}: the masthead should span the card.");
            Assert.True(headline >= 24, $"{name}: the headline should lead the message, was {headline}px.");
            if (name == "application")
            {
                var crest = page.Locator(".lwc-email-crest");
                Assert.True(await crest.EvaluateAsync<bool>("img => img.complete && !img.naturalWidth && !img.offsetWidth && !img.offsetHeight"),
                    "A blocked crest should leave no image box beside the brand.");
                var brand = page.Locator(".lwc-email-masthead .lwc-email-signoff");
                Assert.True(await brand.IsVisibleAsync());
                Assert.Equal("Longevity World Cup", await brand.InnerTextAsync());
            }
            if (name == "lmx-daily" && width == 390)
            {
                var action = page.Locator(".lwc-email-action-link");
                Assert.Contains("Check in for 2026-10-20", await action.InnerTextAsync());
                Assert.True(await action.EvaluateAsync<bool>("""
                    link => {
                        const range = document.createRange();
                        range.selectNodeContents(link);
                        return range.getBoundingClientRect().height <= parseFloat(getComputedStyle(link).lineHeight);
                    }
                    """), "The check-in date should fit on the same line as the action.");
            }
            if (name != "change-request")
            {
                Assert.True(actionWidth >= contentWidth - 2, $"{name}: the main step should span the card ({actionWidth} of {contentWidth}).");
                Assert.True(actionHeight >= 44, $"{name}: the main step should be a comfortable tap target, was {actionHeight}px.");
            }
            if (width < 600)
                Assert.True(cardWidth >= width - 20, $"{name}: phones should give the card nearly the full width, was {cardWidth}.");
        }
    }

    [Fact]
    public async Task CheckoutLink_IncludesTheButtonsLowerEdge()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 },
            ReducedMotion = ReducedMotion.Reduce
        });
        await context.RouteAsync("https://**/*", route => route.AbortAsync());
        var page = await context.NewPageAsync();
        await page.SetContentAsync(TransactionalEmailFamilyTests.Submission(checkoutLink: TransactionalEmailFamilyTests.CheckoutUrl, isPro: true).Html);

        var button = page.Locator(".lwc-email-action-cell");
        await button.ScrollIntoViewIfNeededAsync();
        var target = await button.EvaluateAsync<string?>("""
            cell => {
                const bounds = cell.getBoundingClientRect();
                return document.elementFromPoint(bounds.left + bounds.width / 2, bounds.bottom - 1)?.closest('a')?.href;
            }
            """);
        Assert.Equal(TransactionalEmailFamilyTests.CheckoutUrl, target);
    }

    [Theory]
    [InlineData(false, false, "rgb(255, 255, 255)", "rgb(23, 33, 43)", "rgb(243, 245, 247)")]
    [InlineData(true, false, "rgb(23, 33, 43)", "rgb(230, 237, 243)", "rgb(13, 20, 27)")]
    [InlineData(true, true, "rgb(23, 33, 43)", "rgb(230, 237, 243)", "rgb(13, 20, 27)")]
    public async Task AthleteEmails_FollowTheReadersColorScheme(bool dark, bool filterMotion, string card, string ink, string canvas)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 600, Height = 900 },
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light
        });
        await context.RouteAsync("https://longevityworldcup.com/**", route => route.AbortAsync());
        var page = await context.NewPageAsync();
        await page.SetContentAsync(TransactionalEmailFamilyTests.Submission(checkoutLink: TransactionalEmailFamilyTests.CheckoutUrl, isPro: true).Html);
        if (filterMotion)
            await page.EvaluateAsync("() => { for (const style of document.querySelectorAll('style')) if (style.textContent.includes('@keyframes')) style.remove(); }");

        var colors = await page.EvaluateAsync<string[]>(
            """
            () => [
                getComputedStyle(document.querySelector('.lwc-email-card')).backgroundColor,
                getComputedStyle(document.querySelector('.lwc-email-copy')).color,
                getComputedStyle(document.querySelector('.lwc-email-canvas')).backgroundColor,
                getComputedStyle(document.querySelector('.lwc-email-masthead')).backgroundColor,
                getComputedStyle(document.querySelector('.lwc-email-action-cell')).backgroundColor,
                getComputedStyle(document.querySelector('.lwc-email-action-link')).color,
                getComputedStyle(document.querySelector('.lwc-email-closing')).backgroundColor
            ]
            """);

        Assert.Equal(card, colors[0]);
        Assert.Equal(ink, colors[1]);
        Assert.Equal(canvas, colors[2]);
        Assert.Equal("rgb(16, 24, 32)", colors[3]);
        Assert.Equal("rgb(8, 118, 133)", colors[4]);
        Assert.Equal("rgb(255, 255, 255)", colors[5]);
        Assert.Equal(dark ? "rgb(32, 45, 56)" : "rgb(238, 242, 245)", colors[6]);
    }
}
