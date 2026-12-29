using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;
using static LongevityWorldCup.Tests.FlowActionDockBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed class DocumentationMotionBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData("/about")]
    [InlineData("/history")]
    [InlineData("/ruleset")]
    [InlineData("/privacy")]
    public async Task HeadingsAndClosingLinks_AreVisibleBeforeScrolling(string path)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 },
            ReducedMotion = ReducedMotion.NoPreference
        });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, path);
        var landmarks = page.Locator(".documentation-document h2, .documentation-next");
        Assert.NotEmpty(await landmarks.AllAsync());
        var hidden = await landmarks.EvaluateAllAsync<string[]>(
            """
            elements => elements.filter(el => {
                for (let node = el; node; node = node.parentElement) {
                    if (Number(getComputedStyle(node).opacity) < 1) return true;
                }
                return false;
            }).map(el => el.id || el.className)
            """);
        Assert.Empty(hidden);
    }

    [Theory]
    [InlineData("/ruleset", "#point-system-ranking-body > ul")]
    [InlineData("/privacy", ".documentation-document > ul")]
    public async Task ReadingList_BelowTheFoldHasItsTextAndStopsOnFirstPaint(string path, string selector)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 },
            ReducedMotion = ReducedMotion.NoPreference
        });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, path);
        Assert.True(await page.Locator(selector).EvaluateAsync<bool>("""
            list => list.getBoundingClientRect().top > innerHeight &&
                getComputedStyle(list).opacity === '1' &&
                [...list.children].every(item => {
                    const stop = getComputedStyle(item, '::before');
                    return stop.content !== 'none' && stop.transform === 'none';
                })
            """), "The list and its markers should already be visible before scrolling.");
    }

    [Fact]
    public async Task Rules_InitializeOnceReverseFoldsAndKeepTheirAccessibleState()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.NoPreference });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/ruleset");
        await page.EvaluateAsync("document.dispatchEvent(new Event('DOMContentLoaded'))");
        Assert.Equal(5, await page.Locator(".ruleset-rule-toggle").CountAsync());
        var rule = page.Locator(".ruleset-rule").First;
        var toggle = rule.Locator(".ruleset-rule-toggle");
        var body = rule.Locator(".ruleset-rule-body");
        var heading = rule.Locator("h2");
        Assert.Equal(await heading.GetAttributeAsync("id"), await toggle.GetAttributeAsync("aria-labelledby"));
        await toggle.FocusAsync();
        // Hold the close halfway through so Space always reverses a moving fold.
        await rule.EvaluateAsync("""
            rule => rule.addEventListener('click', () => {
                const body = rule.querySelector('.ruleset-rule-body');
                const fold = body.getAnimations().find(a => a.id === 'documentation-fold');
                if (!fold) return;
                fold.pause();
                fold.currentTime = fold.effect.getComputedTiming().duration / 2;
            }, { once: true })
            """);
        await page.Keyboard.PressAsync("Enter");
        Assert.Equal("false", await toggle.GetAttributeAsync("aria-expanded"));
        Assert.True(await body.EvaluateAsync<bool>("e => { const opacity = Number(getComputedStyle(e).opacity); return opacity > 0 && opacity < 1; }"),
            "The rule should be partway through closing before it is reopened.");
        await page.Keyboard.PressAsync("Space");
        await WaitForFoldsAsync(page);
        Assert.Equal("true", await toggle.GetAttributeAsync("aria-expanded"));
        Assert.Null(await body.GetAttributeAsync("hidden"));
        Assert.Equal("1", await body.EvaluateAsync<string>("e => getComputedStyle(e).opacity"));
        Assert.True(await toggle.EvaluateAsync<bool>("e => e === document.activeElement"));
    }

    [Fact]
    public async Task MotionPreferenceChange_SettlesFoldsAndPreservesTheClosedRule()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/ruleset");
        await page.Locator(".ruleset-rule-toggle").First.ClickAsync();
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
        await WaitForFoldsAsync(page);
        Assert.Equal("until-found", await page.Locator(".ruleset-rule-body").First.GetAttributeAsync("hidden"));
        Assert.Equal(0, await page.EvaluateAsync<int>("document.getAnimations().filter(a => a.id === 'documentation-fold').length"));
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.NoPreference });
        Assert.Equal("until-found", await page.Locator(".ruleset-rule-body").First.GetAttributeAsync("hidden"));
    }

    [Fact]
    public async Task Print_ExposesEveryFoldWithoutChangingScreenState()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/ruleset");
        await page.Locator(".ruleset-rule-toggle").First.ClickAsync();
        await page.EmulateMediaAsync(new() { Media = Media.Print });
        var hidden = await page.Locator(".ruleset-rule-body,.ruleset-faq-answer").EvaluateAllAsync<string[]>(
            "elements => elements.filter(e => getComputedStyle(e).contentVisibility === 'hidden' || getComputedStyle(e).display === 'none').map(e => e.id)");
        Assert.Empty(hidden);
        await page.EmulateMediaAsync(new() { Media = Media.Screen });
        Assert.Equal("until-found", await page.Locator(".ruleset-rule-body").First.GetAttributeAsync("hidden"));
    }

    [Fact]
    public async Task NativeFragment_ReopensFoldedRuleAndKeepsToggleSynchronized()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/ruleset");
        var toggle = page.Locator(".ruleset-rule-toggle").First;
        await toggle.ClickAsync();
        await page.EvaluateAsync("() => { window.matchCount = 0; document.addEventListener('beforematch', () => window.matchCount++); location.hash = document.querySelector('.ruleset-rule-body').id; }");
        await page.WaitForFunctionAsync("() => window.matchCount > 0");
        Assert.Equal("true", await toggle.GetAttributeAsync("aria-expanded"));
        Assert.Null(await page.Locator(".ruleset-rule-body").First.GetAttributeAsync("hidden"));
    }

    [Fact]
    public async Task SmoothJump_YieldsToReaderAndPreservesHistoryState()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await context.NewPageAsync();
        await page.Clock.InstallAsync();
        await NavigateAndSettleAsync(page, "/history");
        await PauseBrowserClockAsync(page);
        await page.EvaluateAsync("history.replaceState({returnTo:'reader'}, '', location.href)");
        await page.Locator(".documentation-nav a[href^='#']").Last.EvaluateAsync("e => e.click()");
        // Interrupt a moving jump, even if the test host stalls between browser calls.
        await page.Clock.FastForwardAsync(100);
        var stopped = await page.EvaluateAsync<double>("() => { window.dispatchEvent(new Event('touchstart')); return scrollY; }");
        Assert.True(stopped > 30);
        await page.Clock.FastForwardAsync(1000);
        Assert.InRange(Math.Abs(await page.EvaluateAsync<double>("scrollY") - stopped), 0, 1);
        Assert.Equal("reader", await page.EvaluateAsync<string>("history.state.returnTo"));
        Assert.Equal(0, await page.Locator(".is-arriving").CountAsync());
    }

    [Fact]
    public async Task BackToSectionLink_KeepsTheLaterReadingPositionAfterFontsSettle()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }
        });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/ruleset#the-macleod-amendment");
        await Assertions.Expect(page.Locator("#the-macleod-amendment")).ToBeInViewportAsync();

        var historyLink = page.Locator("#where-to-go-next + ul a[href='/history']");
        await historyLink.ClickAsync();
        await page.WaitForURLAsync("**/history");

        // On a slow connection the browser can restore the reader's position before fonts settle.
        await page.AddInitScriptAsync("""
            Object.defineProperty(document.fonts, "ready", {
                configurable: true,
                value: new Promise(resolve => window.finishFonts = resolve)
            });
            """);
        await page.GoBackAsync();
        await Assertions.Expect(historyLink).ToBeInViewportAsync();
        await page.EvaluateAsync("""
            async () => {
                delete document.fonts.ready;
                window.finishFonts(await document.fonts.ready);
                await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
            }
            """);

        Assert.Equal("#the-macleod-amendment", new Uri(page.Url).Fragment);
        await Assertions.Expect(historyLink).ToBeInViewportAsync();
    }

    [Fact]
    public async Task History_DatesAndStandingsAreVisibleBeforeScrollAndOnRestore()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/history");
        var results = page.Locator(".documentation-timeline-heading, .documentation-standings, .documentation-standings tbody tr");
        Task<bool> VisibleAsync() => results.EvaluateAllAsync<bool>(
            "elements => elements.length > 0 && elements.every(e => getComputedStyle(e).opacity === '1')");
        Assert.True(await VisibleAsync());
        await page.EvaluateAsync("""
            () => {
                scrollTo({ top: document.body.scrollHeight / 2, behavior: 'instant' });
                dispatchEvent(new PageTransitionEvent('pageshow', { persisted: true }));
            }
            """);
        Assert.True(await VisibleAsync());
    }

    [Fact]
    public async Task ClosingContents_ImmediatelyLeavesKeyboardOrder()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = 390, Height = 844 } });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/privacy");
        var toggle = page.Locator(".documentation-nav-toggle");
        // As on WebKit, deliver a click without focusing the button first.
        await toggle.EvaluateAsync("button => button.click()");
        await Assertions.Expect(toggle).ToBeFocusedAsync();
        var articleY = await page.EvaluateAsync<double>("() => scrollY");
        await page.Keyboard.PressAsync("PageDown");
        await Assertions.Expect(page.Locator(".documentation-nav-links a").Last).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("PageUp");
        await Assertions.Expect(page.Locator(".documentation-nav-links a").First).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("End");
        await Assertions.Expect(page.Locator(".documentation-nav-links a").Last).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Home");
        await Assertions.Expect(page.Locator(".documentation-nav-links a").First).ToBeFocusedAsync();
        Assert.Equal(articleY, await page.EvaluateAsync<double>("() => scrollY"));
        await page.Keyboard.PressAsync("Escape");
        Assert.Equal("false", await toggle.GetAttributeAsync("aria-expanded"));
        Assert.True(await toggle.EvaluateAsync<bool>("e => document.activeElement === e"));
        Assert.True(await page.Locator(".documentation-nav-links").EvaluateAsync<bool>("e => e.inert"));
        await page.SetViewportSizeAsync(1440, 900);
        await page.WaitForFunctionAsync("() => !document.querySelector('.documentation-nav-links').inert");
    }

    [Fact]
    public async Task MissingBeforematchSupport_LeavesAllRulesAndAnswersReadable()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        await context.AddInitScriptAsync("delete HTMLElement.prototype.onbeforematch");
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/ruleset");
        Assert.Equal(0, await page.Locator(".ruleset-rule-toggle,.ruleset-faq-toggle,.ruleset-rule-body[hidden],.ruleset-faq-answer[hidden]").CountAsync());
    }

    [Theory]
    [InlineData("/ruleset")]
    [InlineData("/privacy")]
    [InlineData("/about")]
    public async Task ShortContentsSheet_FitsWithoutAnUnnecessaryScrollbar(string path)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 },
            ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, path);
        await page.Locator(".documentation-nav-toggle").ClickAsync();
        Assert.True(await page.Locator(".documentation-nav-links").EvaluateAsync<bool>(
            "e => e.scrollHeight <= e.clientHeight + 1 && e.scrollWidth <= e.clientWidth + 1 && e.getBoundingClientRect().bottom < innerHeight"),
            $"{path}: the short contents list should fit its available viewport without a scrollbar.");
    }

    private static Task WaitForFoldsAsync(IPage page) => page.WaitForFunctionAsync(
        "() => document.getAnimations().every(a => a.id !== 'documentation-fold')");
}
