using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadC)]
public sealed class AnimationTapBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    private Task<IBrowserContext> ContextAsync(bool phone = true) => NewContextAsync(Browser, App, new()
    {
        ViewportSize = new() { Width = phone ? 390 : 1440, Height = phone ? 844 : 900 },
        HasTouch = phone, IsMobile = phone, ReducedMotion = ReducedMotion.NoPreference
    });

    [Theory]
    [InlineData("header .site-menu-toggle", "#site-menu a[href='/history']", 110, false)]
    [InlineData("header .site-menu-toggle", "#site-menu a[href='/history']", 110, true)]
    [InlineData(".sidebar-toggle", "#leaderboardFilters label:has(input[value=pheno])", 111, false)]
    [InlineData("#leaderboardTitle [data-lwc-share]", ".lwc-share.is-sheet .lwc-share__copy", 100, false)]
    [InlineData(null, "#custom-alert-close", 109, false)]
    public async Task OpeningSheet_PreservesFirstPressAndCompletes(string? trigger, string control, int elapsed, bool cancel)
    {
        await using var context = await ContextAsync();
        await context.AddInitScriptAsync("Object.defineProperty(navigator, 'share', { value: undefined })");
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/leaderboard");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await page.Keyboard.PressAsync("Shift");
        var cdp = await FreezeAsync(page);
        if (trigger is null) await page.EvaluateAsync("() => { customAlert('Saved'); }");
        else await page.Locator(trigger).First.EvaluateAsync("el => el.click()");
        var target = page.Locator(control);
        await SeekAsync(target, elapsed);
        await PressAsync(target, cdp, cancel: cancel);
    }

    [Theory]
    [InlineData("/select-athlete", "playAthleteInput", "Test", 58, true)]
    [InlineData("/select-athlete", "playAthleteInput", "Test", 58, false)]
    [InlineData("/apply", "flag", "Au", 36, true)]
    public async Task MovingSuggestions_SelectThePressedOption(string path, string id, string query, int elapsed, bool phone)
    {
        await using var context = await ContextAsync(phone);
        var page = await AutocompleteInteractionBrowserTests.PrepareAsync(context, path);
        var input = page.Locator("#" + id);
        await page.Keyboard.PressAsync("Shift");
        await input.FocusAsync();
        await WaitForFiniteAnimationsAsync(page);
        var cdp = await FreezeAsync(page);
        await input.FillAsync(query);
        var target = page.Locator($"#{id}-autocomplete-list [role=option]").First;
        await SeekAsync(target, elapsed);
        var expected = id == "flag" ? await target.GetAttributeAsync("data-value") : "Test Athlete One";
        Assert.NotNull(expected);
        await PressAsync(target, cdp, activate: true, mouse: !phone);
        await Assertions.Expect(input).ToHaveValueAsync(expected);
    }

    [Theory]
    [InlineData("#joinStartAmateurBtn")]
    [InlineData("#joinGoProButton")]
    public async Task JoinEntrance_KeepsThePressedTrackUnderThePointer(string selector)
    {
        await using var context = await ContextAsync(phone: false);
        var page = await context.NewPageAsync();
        var cdp = await FreezeAsync(page);
        await NavigateAndSettleAsync(page, "/join");
        var target = page.Locator(selector);
        await Assertions.Expect(target).ToBeEnabledAsync();
        await SeekAsync(target, 38);
        await PressAsync(target, cdp, mouse: true);
    }

    [Theory]
    [InlineData("/leaderboard?group=flags", false, true, null)]
    [InlineData("/leaderboard?group=flags", true, true, null)]
    [InlineData("/leaderboard?group=flags", false, false, null)]
    [InlineData("/leaderboard?group=flags", false, false, "left")]
    [InlineData("/join", false, true, null)]
    [InlineData("/join", false, false, null)]
    [InlineData("/join", false, false, "bottom")]
    public async Task ExpandingOrFoldingDetails_DoesNotMoveTheNextControl(string path, bool closing, bool phone, string? edge)
    {
        await using var context = await ContextAsync(phone);
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, path);
        await page.Keyboard.PressAsync("Shift");
        var join = path == "/join";
        if (!join) await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        var details = page.Locator(join ? ".play-join-biomarkers details:visible" : ".flag-team").First;
        var target = join ? page.Locator(phone ? ".play-join-card--pro a[href='/leaderboard']" : "#joinStartAmateurBtn")
            : page.Locator(".flag-team summary").Nth(1);
        await details.EvaluateAsync("d => scrollBy({top: d.getBoundingClientRect().top - 215, behavior: 'instant'})");
        if (closing)
        {
            await details.Locator("summary").ClickAsync();
            await WaitForFiniteAnimationsAsync(page);
        }
        var cdp = await FreezeAsync(page);
        // The layout must already have its final height on the first frame,
        // even while the portraits and list items continue to animate.
        var heights = await details.EvaluateAsync<int[]>("""
            async d => {
                const before = d.offsetHeight;
                d.querySelector('summary').click();
                await new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)));
                window.entrance = d.getAnimations({subtree: true});
                return [before, d.offsetHeight];
            }
            """);
        // At 900px tall the expanded track can put Start below the Back bar.
        // Bring it into view before the press, with the animation clock still stopped.
        if (join && !phone) await target.EvaluateAsync("b => b.scrollIntoView({ block: 'center', behavior: 'instant' })");
        await PressAsync(target, cdp, edge: edge, mouse: !phone);
        Assert.True(closing ? heights[0] - heights[1] > 40 : heights[1] - heights[0] > 40);
        Assert.Equal(heights[1], await details.EvaluateAsync<int>("d => d.offsetHeight"));
        Assert.Equal(!closing, await details.EvaluateAsync<bool>("d => d.open"));
    }

    [Theory]
    [InlineData(true, "#newGameBtn")]
    [InlineData(false, "#newGameBtn")]
    [InlineData(true, ".lwc-share.is-sheet .lwc-share__copy")]
    [InlineData(true, "#custom-alert-close")]
    public async Task WideButton_PressFeedbackDoesNotShrinkAwayFromThePointer(bool phone, string selector)
    {
        await using var context = await ContextAsync(phone);
        await context.AddInitScriptAsync("Object.defineProperty(navigator, 'share', { value: undefined })");
        var page = await context.NewPageAsync();
        if (selector == "#newGameBtn")
        {
            await NavigateAndSettleAsync(page, "/play");
            await page.WaitForFunctionAsync("""
                () => document.documentElement.classList.contains('play-route-ready')
                    && !document.body.matches('.play-start-preintro, .play-start-intro')
                """);
        }
        else
        {
            await NavigateAndSettleAsync(page, "/leaderboard");
            await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
            if (selector == "#custom-alert-close") await page.EvaluateAsync("() => { customAlert('Saved'); }");
            else await page.Locator("#leaderboardTitle [data-lwc-share]").First.ClickAsync();
        }
        await WaitForFiniteAnimationsAsync(page);
        var target = page.Locator(selector);
        await PressAsync(target, edge: "left", mouse: !phone);
    }

    // Stop the browser animation clock only to put the real entrance at a
    // repeatable frame. Let it run at normal speed for the entire held press.
    private static async Task<ICDPSession> FreezeAsync(IPage page)
    {
        var cdp = await page.Context.NewCDPSessionAsync(page);
        await cdp.SendAsync("Animation.enable");
        await cdp.SendAsync("Animation.setPlaybackRate", new() { ["playbackRate"] = 0 });
        return cdp;
    }

    private static async Task SeekAsync(ILocator target, int elapsed)
    {
        await target.EvaluateAsync("""
            async (el, elapsed) => {
                await new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)));
                window.entrance = document.getAnimations().filter(a =>
                    a.playState === 'running' && Number.isFinite(a.effect.getComputedTiming().endTime));
                for (const a of window.entrance) a.currentTime = elapsed;
            }
            """, elapsed);
    }

    private static async Task PressAsync(ILocator target, ICDPSession? cdp = null, bool cancel = false,
        bool activate = false, string? edge = null, bool mouse = false)
    {
        var page = target.Page;
        var frozen = cdp is not null;
        cdp ??= await page.Context.NewCDPSessionAsync(page);
        var point = await target.EvaluateAsync<float[]>("""
            (el, {edge, activate}) => {
                const r = el.getBoundingClientRect();
                const x = Math.round(r.left + (edge === 'left' ? 3 : r.width / 2));
                const y = Math.round(edge === 'bottom' ? r.bottom - 2 : r.top + r.height / 2);
                if (!el.contains(document.elementFromPoint(x, y))) throw Error('Invalid press point ' + [x, y]);
                window.clicks = [];
                window.addEventListener('click', e => {
                    window.clicks.push(el.contains(e.target));
                    if (!activate) { e.preventDefault(); e.stopImmediatePropagation(); }
                }, true);
                return [x, y];
            }
            """, new { edge, activate });
        if (mouse)
        {
            await page.Mouse.MoveAsync(point[0], point[1]);
            await page.Mouse.DownAsync();
        }
        else
        {
            await cdp.SendAsync("Input.dispatchTouchEvent", new()
            {
                ["type"] = "touchStart", ["touchPoints"] = new[] { new { x = point[0], y = point[1], id = 1 } }
            });
        }
        if (edge != null && !mouse) await Assertions.Expect(target).ToHaveAttributeAsync("data-lwc-pressed", "control");
        if (frozen) await cdp.SendAsync("Animation.setPlaybackRate", new() { ["playbackRate"] = 1 });
        var held = await target.EvaluateAsync<bool>("""
            async (el, [x, y]) => {
                await Promise.allSettled(document.getAnimations()
                    .filter(a => a.playState === 'running' && Number.isFinite(a.effect.getComputedTiming().endTime))
                    .map(a => a.finished));
                return el.contains(document.elementFromPoint(x, y));
            }
            """, point);
        if (mouse) await page.Mouse.UpAsync();
        else await cdp.SendAsync("Input.dispatchTouchEvent", new()
        {
            ["type"] = cancel ? "touchCancel" : "touchEnd", ["touchPoints"] = Array.Empty<object>()
        });
        await cdp.DetachAsync();
        Assert.True(held, $"{target} left the press at ({point[0]}, {point[1]}).");
        if (!activate)
            Assert.Equal(cancel ? Array.Empty<bool>() : [true], await page.EvaluateAsync<bool[]>("window.clicks"));
        if (frozen) await page.WaitForFunctionAsync("() => window.entrance.every(a => ['idle', 'finished'].includes(a.playState))");
    }
}
