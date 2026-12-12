using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed class ScrollChoreographyBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    // Isolate lifecycle cases from other page observers, using the actual served assets.
    private async Task<IPage> Fixture(IBrowserContext context, string markup, string? before = null)
    {
        var page = await context.NewPageAsync();
        await page.GotoAsync("/privacy");
        var source = await page.EvaluateAsync<string>("() => fetch(document.querySelector('script[src*=\"scroll-choreography\"]').src).then(r => r.text())");
        var css = await page.EvaluateAsync<string>("() => fetch(document.querySelector('link[href*=\"scroll-choreography\"]').href).then(r => r.text())");
        await page.GotoAsync("about:blank");
        await page.SetContentAsync("<style>body{margin:0}section{height:1000px}h2{margin:0;height:40px}button{height:44px}</style>" + markup);
        await page.AddStyleTagAsync(new() { Content = css });
        if (before is not null) await page.EvaluateAsync(before);
        await page.AddScriptTagAsync(new() { Content = source });
        return page;
    }

    private static async Task ScrollToHeldEntranceAsync(IPage page, int currentTime)
    {
        var next = page.Locator("#next");
        await Assertions.Expect(next).ToHaveCSSAsync("opacity", "0");

        // Hold the JS cleanup deadline as well as the CSS entrance while the host sends input.
        await page.Clock.InstallAsync();
        var pauseAt = DateTime.UtcNow;
        await page.Clock.SetFixedTimeAsync(pauseAt);
        await page.Clock.PauseAtAsync(pauseAt);
        await next.EvaluateAsync("""
            (element, currentTime) => {
                // Capture the real transitions as soon as the observer arms them, before another host call.
                const observer = new MutationObserver(() => {
                    if (element.getAttribute('data-lwc-enter-state') !== 'go') return;
                    observer.disconnect();
                    for (const animation of element.getAnimations()) {
                        if (animation instanceof CSSTransition &&
                            ['opacity', 'translate'].includes(animation.transitionProperty)) {
                            animation.pause();
                            animation.currentTime = currentTime;
                        }
                    }
                });
                observer.observe(element, { attributes: true, attributeFilter: ['data-lwc-enter-state'] });
                // Place the entrance just inside the bottom edge as in a short scroll.
                window.scrollTo(0, element.offsetTop - innerHeight + 60);
            }
            """, currentTime);
        await Assertions.Expect(next).ToHaveAttributeAsync("data-lwc-enter-state", "go");
    }

    [Fact]
    public async Task PageJump_ShowsTheWholeSectionWithoutWaitingForNestedEntrances()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await Fixture(context, """
            <section>First viewport</section>
            <section id="next" data-lwc-enter data-lwc-stagger><p>Story</p><p>More</p></section>
            """);
        await Assertions.Expect(page.Locator("#next [data-lwc-enter-state=wait]")).ToHaveCountAsync(2);
        var arrivals = await page.EvaluateAsync<string[]>("""
            () => new Promise(resolve => {
                const section = document.querySelector('#next');
                const observer = new MutationObserver(() => {
                    if (section.matches('[data-lwc-enter-state=wait]')) return;
                    observer.disconnect();
                    resolve([section, ...section.children].map(e => getComputedStyle(e).opacity));
                });
                observer.observe(section, { attributes: true, attributeFilter: ['data-lwc-enter-state'] });
                scrollTo(0, 900);
            })
            """);
        Assert.Equal(["1", "1", "1"], arrivals);
    }

    [Fact]
    public async Task MissingIntersectionObserver_NeverHidesContent()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await Fixture(context, "<section>First viewport</section><section data-lwc-enter id='next'>Next section</section>",
            "delete window.IntersectionObserver");
        Assert.Equal("1", await page.Locator("#next").EvaluateAsync<string>("e => getComputedStyle(e).opacity"));
        Assert.Equal(0, await page.Locator("[data-lwc-enter-state]").CountAsync());
    }

    [Fact]
    public async Task ReducedMotionAtStartup_CanChangeWithoutStrandingNewContent()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await Fixture(context, "<section>First viewport</section>");
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.NoPreference });
        await page.EvaluateAsync("document.body.insertAdjacentHTML('beforeend', '<section data-lwc-enter id=late>Late section</section>')");
        await page.Locator("#late").ScrollIntoViewIfNeededAsync();
        await Assertions.Expect(page.Locator("#late")).ToHaveCSSAsync("opacity", "1");
        await Assertions.Expect(page.Locator("#late")).Not.ToHaveAttributeAsync("data-lwc-enter-state", "wait");
    }

    [Theory]
    [InlineData("focus")]
    [InlineData("hash")]
    [InlineData("print")]
    public async Task ReaderNavigation_ReleasesBothWaitingAndArrivingContentImmediately(string action)
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await Fixture(context, "<section>First viewport</section><section data-lwc-enter id='next'><button id='target'>Target</button></section><section data-lwc-enter>Last</section>");
        await ScrollToHeldEntranceAsync(page, 100);
        var opacity = await page.Locator("#next").EvaluateAsync<double>("e => Number(getComputedStyle(e).opacity)");
        Assert.InRange(opacity, 0.001, 0.999);
        await page.EvaluateAsync("action => { if(action === 'focus') document.getElementById('target').focus(); else if(action === 'hash') { history.replaceState(null,'','#next'); dispatchEvent(new HashChangeEvent('hashchange')); } else dispatchEvent(new Event('beforeprint')); }", action);
        Assert.Equal(0, await page.Locator("[data-lwc-enter-state]").CountAsync());
        Assert.Equal("1", await page.Locator("#next").EvaluateAsync<string>("e => getComputedStyle(e).opacity"));
    }

    [Fact]
    public async Task ClickingAnArrivingLink_DoesNotMoveItBeforeClickDispatch()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await Fixture(context, "<section>First viewport</section><section data-lwc-enter id='next'><a id='target' href='#done'>Open destination</a></section><section id='done'>Destination</section>");
        await ScrollToHeldEntranceAsync(page, 10);
        Assert.InRange(await page.Locator("#next").EvaluateAsync<double>("e => Number(getComputedStyle(e).opacity)"), 0.001, 0.999);
        await page.Locator("#target").ClickAsync();
        Assert.Equal("#done", await page.EvaluateAsync<string>("location.hash"));
        Assert.Equal("1", await page.Locator("#next").EvaluateAsync<string>("e => getComputedStyle(e).opacity"));
    }

    [Fact]
    public async Task MovingARevealedElement_DoesNotReplayItsEntrance()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await Fixture(context, "<section data-lwc-enter id='first'>Already visible</section><section>Spacer</section><div id='end'></div>");
        await page.EvaluateAsync("document.getElementById('end').append(document.getElementById('first'))");
        await page.EvaluateAsync("() => new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)))");
        Assert.Equal(0, await page.Locator("#first[data-lwc-enter-state]").CountAsync());
        Assert.Equal("1", await page.Locator("#first").EvaluateAsync<string>("e => getComputedStyle(e).opacity"));
    }

    [Fact]
    public async Task AsynchronousHandoffs_UpdateOnScrollAndStayOpaqueBeforeSticking()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await Fixture(context, "<section>Spacer</section><main></main><section>Tail</section>");
        await page.EvaluateAsync("document.querySelector('main').innerHTML = '<section data-lwc-handoff id=group><h2>Heading</h2></section>'");
        await Assertions.Expect(page.Locator("#group h2")).ToHaveAttributeAsync("data-lwc-handoff-head", "");
        Assert.Equal("1", await page.Locator("#group h2").EvaluateAsync<string>("e => getComputedStyle(e).opacity"));
        await page.EvaluateAsync("window.scrollTo(0, 1940)");
        await page.WaitForFunctionAsync("parseFloat(document.querySelector('#group h2').style.getPropertyValue('--lwc-handoff')) > 0.3");
        await page.EvaluateAsync("window.scrollTo(0, 1100)");
        await page.WaitForFunctionAsync("document.querySelector('#group h2').style.getPropertyValue('--lwc-handoff') === '0.000'");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Homepage_NoScriptAndReducedMotionKeepEverySectionReadable(bool javaScript)
    {
        await using var context = await NewContextAsync(Browser, App, new() { JavaScriptEnabled = javaScript, ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        Assert.Empty(await page.Locator(".section-container").EvaluateAllAsync<string[]>(
            "elements => elements.filter(e => getComputedStyle(e).opacity !== '1').map(e => e.id)"));
        Assert.Equal(0, await page.Locator("[data-lwc-enter-state]").CountAsync());
    }

    [Theory]
    [InlineData("")]
    [InlineData(":scope > article")]
    public async Task NestedEdits_DoNotRemeasureExistingRows_AndNewRowsStillEnter(string selector)
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await Fixture(context, $"<section>Spacer</section><main data-lwc-stagger='{selector}'><article id='existing'><button>Edit</button></article></main>");
        await Assertions.Expect(page.Locator("#existing")).ToHaveAttributeAsync("data-lwc-enter-state", "wait");
        await page.EvaluateAsync("""
            () => {
                window.oldRowReads = 0;
                const row = document.getElementById('existing');
                for (const method of ['getClientRects', 'getBoundingClientRect']) {
                    const original = row[method].bind(row);
                    row[method] = (...args) => { oldRowReads++; return original(...args); };
                }
                row.querySelector('button').innerHTML = '<i>Changed icon</i> Edit';
                row.parentElement.insertAdjacentHTML('beforeend', '<article id="arrival">New row</article>');
            }
            """);
        await Assertions.Expect(page.Locator("#arrival")).ToHaveAttributeAsync("data-lwc-enter-state", "wait");
        Assert.Equal(0, await page.EvaluateAsync<int>("oldRowReads"));
        await page.Locator("#arrival").ScrollIntoViewIfNeededAsync();
        await Assertions.Expect(page.Locator("#arrival")).ToHaveCSSAsync("opacity", "1");
    }

    [Fact]
    public async Task RemovedContent_ReleasesObserversWithoutRescanningTheDocument()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await Fixture(context, "<section>Spacer</section><section data-lwc-enter id='removed'><strong data-lwc-count-in>123</strong></section>", """
            () => {
                window.choreoTargets = new Map();
                const Native = window.IntersectionObserver;
                window.IntersectionObserver = class extends Native {
                    observe(e) { if (!choreoTargets.has(this)) choreoTargets.set(this, new Set()); choreoTargets.get(this).add(e); super.observe(e); }
                    unobserve(e) { choreoTargets.get(this)?.delete(e); super.unobserve(e); }
                    disconnect() { choreoTargets.get(this)?.clear(); super.disconnect(); }
                };
            }
            """);
        Assert.True(await page.EvaluateAsync<bool>("[...choreoTargets.values()].some(s => s.size > 0)"));
        await page.EvaluateAsync("""
            () => {
                window.choreoDocumentScans = 0;
                for (const name of ['querySelector', 'querySelectorAll']) {
                    const original = document[name].bind(document);
                    document[name] = (...args) => { choreoDocumentScans++; return original(...args); };
                }
                document.getElementById('removed').remove();
                const marker = document.createElement('span'); marker.textContent = 'Unrelated update'; document.body.append(marker);
            }
            """);
        await page.EvaluateAsync("() => new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)))");
        Assert.True(await page.EvaluateAsync<bool>("[...choreoTargets.values()].every(s => s.size === 0)"));
        Assert.Equal(0, await page.EvaluateAsync<int>("choreoDocumentScans"));
    }
}
