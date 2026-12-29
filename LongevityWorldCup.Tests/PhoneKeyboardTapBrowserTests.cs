using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;
using static LongevityWorldCup.Tests.PhonePopupBottomBrowserTests;
using static LongevityWorldCup.Tests.StickyHeaderPopupBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadC)]
public sealed class PhoneKeyboardTapBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    private Task<IBrowserContext> PhoneAsync() => NewContextAsync(Browser, App, new()
    {
        ViewportSize = new() { Width = 390, Height = 844 }, HasTouch = true, IsMobile = true,
        ReducedMotion = ReducedMotion.Reduce
    });

    [Fact]
    public async Task AthleteFinder_ResizeFollowsOnlyTheKeyboardSelection()
    {
        await using var context = await PhoneAsync();
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/athlete/michael-lustgarten");
        var opener = page.Locator(".modal-content > .athlete-steps .athlete-find");
        await opener.PressAsync("Enter");
        var input = page.Locator("#athleteFinderSearch");
        await Assertions.Expect(input).ToBeFocusedAsync();
        for (var i = 0; i < 15; i++) await page.Keyboard.PressAsync("ArrowDown");
        await AssertSuggestionSurvivesResizeAsync(input, page.Locator("#athleteFinderList"));

        // Reflow multi-line names back to one line while the highlight is deep in the directory.
        await page.SetViewportSizeAsync(320, 640);
        await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        for (var i = 0; i < 15; i++) await page.Keyboard.PressAsync("ArrowDown");
        var active = page.Locator("#" + await input.GetAttributeAsync("aria-activedescendant"));
        await page.SetViewportSizeAsync(844, 390);
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        await Assertions.Expect(input).ToBeFocusedAsync();
        await Assertions.Expect(active).ToBeInViewportAsync(new() { Ratio = 1 });
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(opener).ToBeFocusedAsync();
    }

    internal static async Task AssertSuggestionSurvivesResizeAsync(ILocator input, ILocator list)
    {
        var page = input.Page;
        var id = await input.GetAttributeAsync("aria-activedescendant");
        Assert.False(string.IsNullOrEmpty(id));
        var active = list.Locator($"[id='{id}']");
        await Assertions.Expect(active).ToBeInViewportAsync(new() { Ratio = 0.99f });
        await AssertAboveKeyboardAsync(input, active);
        await page.SetViewportSizeAsync(390, 390);
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        await Assertions.Expect(input).ToBeFocusedAsync();
        await Assertions.Expect(input).ToHaveAttributeAsync("aria-activedescendant", id!);
        await Assertions.Expect(active).ToBeInViewportAsync(new() { Ratio = 0.99f });
        await Assertions.Expect(input).ToBeInViewportAsync(new() { Ratio = 0.99f });

        // The field still owns focus while the reader browses other results.
        Assert.True(await list.EvaluateAsync<bool>("e => e.scrollTop > 0"));
        await list.EvaluateAsync("e => e.scrollTop = 0");
        await page.SetViewportSizeAsync(390, 350);
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        Assert.Equal(0, await list.EvaluateAsync<double>("e => e.scrollTop"));
        await Assertions.Expect(input).ToHaveAttributeAsync("aria-activedescendant", id!);
        await page.Keyboard.PressAsync("ArrowDown");
        var next = await input.GetAttributeAsync("aria-activedescendant");
        Assert.NotEqual(id, next);
        await Assertions.Expect(list.Locator($"[id='{next}']")).ToBeInViewportAsync(new() { Ratio = 0.99f });
    }

    internal static async Task AssertAboveKeyboardAsync(ILocator input, ILocator? option = null, int height = 310)
    {
        // A soft keyboard can leave both the layout viewport and vh unchanged.
        var page = input.Page;
        await SetKeyboardViewportAsync(page, height);
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        await Assertions.Expect(input).ToBeFocusedAsync();
        foreach (var item in option is null ? new[] { input } : new[] { input, option })
        {
            await Assertions.Expect(item).ToBeInViewportAsync(new() { Ratio = 0.99f });
            Assert.True(await item.EvaluateAsync<bool>("""
                el => {
                    const r = el.getBoundingClientRect();
                    const hit = y => el.contains(document.elementFromPoint(r.x + r.width / 2, y));
                    return r.bottom <= visualViewport.height + 1 && hit(r.top + 3) && hit(r.bottom - 3);
                }
                """), $"Keyboard or header covers {item}");
        }
        await page.EvaluateAsync("""
            () => {
                delete visualViewport.height;
                delete visualViewport.offsetTop;
                visualViewport.dispatchEvent(new Event('resize'));
            }
            """);
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
    }

    [Fact]
    public async Task SingleMatch_ClosingKeyboardDoesNotTurnRankTapIntoSort()
    {
        await using var context = await PhoneAsync();
        var page = await SearchAsync(context);
        var rank = page.Locator("tr[data-athlete-name='Michael Lustgarten'] .rank-td");
        await PositionAsync(rank, 168);
        await TapAcrossResizeAsync(rank);
        var preview = page.Locator("#leaderboard-peek .lb-peek-top");
        await Assertions.Expect(preview).ToBeVisibleAsync();
        await Assertions.Expect(preview).ToHaveAttributeAsync("href", new Uri(App.BaseAddress, "/athlete/michael-lustgarten").AbsoluteUri);
        await Assertions.Expect(page.Locator("#athleteSearch")).ToHaveValueAsync("lustgarten");
    }

    [Theory]
    [InlineData(".sidebar-toggle", "#leaderboardFilters label:has(input[value=pheno])")]
    [InlineData("#leaderboardTitle [data-lwc-share]", ".lwc-share.is-sheet .lwc-share__destination")]
    [InlineData(".site-menu-toggle:visible", ".site-menu-panel a[href='/history']")]
    public async Task SheetOpenedFromSearch_ReceivesItsFirstTapAsKeyboardCloses(string opener, string item)
    {
        await using var context = await PhoneAsync();
        await context.AddInitScriptAsync("Object.defineProperty(navigator, 'share', {value: undefined});");
        var page = await SearchAsync(context);
        await page.Locator(opener).First.TapAsync();
        var target = page.Locator(item).First;
        await Assertions.Expect(target).ToBeVisibleAsync();
        await ExpectClickAcrossResizeAsync(target);
    }

    private static async Task<IPage> SearchAsync(IBrowserContext context)
    {
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/leaderboard");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await page.Locator("#athleteSearch").FillAsync("lustgarten");
        await Assertions.Expect(page.Locator("tbody tr[data-athlete-name]:visible")).ToHaveCountAsync(1);
        await page.SetViewportSizeAsync(390, 440);
        return page;
    }

    [Theory]
    [InlineData("/apply", "flag", "a", true)]
    [InlineData("/edit-profile", "flagDisplayInput", "a", false)]
    [InlineData("/select-athlete", "playAthleteInput", "Test", false)]
    public async Task SuggestionTap_ChoosesTheOriginalRowWhenKeyboardCloses(string path, string id, string query, bool visualOnly)
    {
        await using var context = await PhoneAsync();
        var page = await AutocompleteInteractionBrowserTests.PrepareAsync(context, path);
        var input = page.Locator("#" + id);
        await input.FillAsync(query);
        var option = page.Locator($"#{id}-autocomplete-list [role=option]").First;
        await Assertions.Expect(option).ToBeVisibleAsync();
        if (visualOnly) await SetKeyboardViewportAsync(page, 440);
        else await page.SetViewportSizeAsync(390, 440);
        await PositionAsync(input, 235);
        var expected = path == "/select-athlete" ? "Test Athlete One" : await option.GetAttributeAsync("data-value");
        Assert.NotNull(expected);
        await TapAcrossResizeAsync(option, visualOnly: visualOnly);
        await Assertions.Expect(input).ToHaveValueAsync(expected);
    }

    [Theory]
    [InlineData(320, false)]
    [InlineData(390, true)]
    public async Task AthleteSearch_WithMotion_PortraitDoesNotMoveThePressedControl(int width, bool back)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 }, HasTouch = true, IsMobile = true,
            ReducedMotion = ReducedMotion.NoPreference
        });
        var page = await AutocompleteInteractionBrowserTests.PrepareAsync(context, "/select-athlete");
        var input = page.Locator("#playAthleteInput");
        await input.FillAsync("Test");
        await page.SetViewportSizeAsync(width, 440);
        var option = page.Locator("#playAthleteInput-autocomplete-list [role=option]").First;
        await Assertions.Expect(option).ToBeVisibleAsync();
        await page.EvaluateAsync("""
            () => Promise.allSettled(document.querySelector('.play-athlete-panel').getAnimations({ subtree: true })
                .filter(a => Number.isFinite(a.effect.getComputedTiming().endTime)).map(a => a.finished))
            """);
        if (back) await ExpectClickAcrossResizeAsync(page.Locator("#playSelectionBackBtn"));
        else
        {
            await TapAcrossResizeAsync(option);
            await Assertions.Expect(input).ToHaveValueAsync("Test Athlete One");
        }
    }

    [Fact]
    public async Task KeyboardOpening_DoesNotSelectADifferentAthlete()
    {
        await using var context = await PhoneAsync();
        var page = await AutocompleteInteractionBrowserTests.PrepareAsync(context, "/select-athlete");
        var input = page.Locator("#playAthleteInput");
        await input.FillAsync("Test");
        await TapAcrossResizeAsync(page.Locator("#playAthleteInput-autocomplete-list [role=option]").First, 440);
        await Assertions.Expect(input).ToHaveValueAsync("Test Athlete One");
    }

    [Theory]
    [InlineData("/longevitymaxxing", "lmxSignupTimeZoneSearch", "america")]
    [InlineData("/apply", "flag", "")]
    [InlineData("/edit-profile", "flagDisplayInput", "")]
    [InlineData("/select-athlete", "playAthleteInput", "a")]
    public async Task SuggestionResize_PreservesManualScrollUntilKeyboardNavigationResumes(string path, string id, string query)
    {
        await using var context = await PhoneAsync();
        // Use the full athlete directory so the five matches overflow a short popup.
        var page = path == "/select-athlete"
            ? await context.NewPageAsync()
            : await AutocompleteInteractionBrowserTests.PrepareAsync(context, path);
        if (path == "/select-athlete") await NavigateAndSettleAsync(page, path);
        if (path == "/longevitymaxxing") await page.Locator("#lmxSignupTimeZoneButton").TapAsync();

        var input = page.Locator("#" + id);
        await input.FillAsync(query);
        var list = page.Locator("#" + await input.GetAttributeAsync("aria-controls"));
        var options = list.GetByRole(AriaRole.Option);
        await options.First.WaitForAsync();
        var height = path == "/select-athlete" ? 300 : 410;
        await SetKeyboardViewportAsync(page, height);

        // Wrap to the last row. It should stay visible as the keyboard takes more space.
        await input.PressAsync("ArrowUp");
        var last = await options.Last.GetAttributeAsync("id");
        await Assertions.Expect(input).ToHaveAttributeAsync("aria-activedescendant", last!);
        await SetKeyboardViewportAsync(page, height - 85);
        await Assertions.Expect(input).ToHaveAttributeAsync("aria-activedescendant", last!);
        await Assertions.Expect(options.Last).ToBeInViewportAsync(new() { Ratio = 1 });

        await SetKeyboardViewportAsync(page, height);
        await input.PressAsync("ArrowDown");
        var first = await options.First.GetAttributeAsync("id");
        await Assertions.Expect(input).ToHaveAttributeAsync("aria-activedescendant", first!);

        // Scroll without a held pointer. The list itself must keep the reader's place.
        var offset = await list.EvaluateAsync<int>("el => { el.scrollTop = 120; return el.scrollTop; }");
        Assert.True(offset > 0, "The list must be long enough to scroll.");
        await SetKeyboardViewportAsync(page, height - 40);
        Assert.Equal(offset, await list.EvaluateAsync<int>("el => el.scrollTop"));
        await Assertions.Expect(input).ToHaveAttributeAsync("aria-activedescendant", first!);
        await input.PressAsync("ArrowDown");
        await Assertions.Expect(input).ToHaveAttributeAsync("aria-activedescendant", (await options.Nth(1).GetAttributeAsync("id"))!);
        await Assertions.Expect(options.Nth(1)).ToBeInViewportAsync(new() { Ratio = 1 });
        await Assertions.Expect(input).ToBeFocusedAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ScrolledTimezone_DoesNotJumpToTheActiveOptionUnderAFinger(bool cancel)
    {
        await using var context = await PhoneAsync();
        var page = await AutocompleteInteractionBrowserTests.PrepareAsync(context, "/longevitymaxxing");
        await page.Locator("#lmxSignupTimeZoneButton").TapAsync();
        await page.Locator("#lmxSignupTimeZoneSearch").FillAsync("america");
        // Below the list's natural height, cancel must release the size constraint.
        await SetKeyboardViewportAsync(page, cancel ? 320 : 440);
        var option = page.Locator("#lmxSignupTimeZoneList [role=option]").Nth(7);
        await option.EvaluateAsync("el => el.parentElement.scrollTop = el.offsetTop - el.parentElement.firstElementChild.offsetTop");
        var zone = page.Locator("#lmxSignupTimeZone");
        var initial = await zone.InputValueAsync();
        var intended = await option.GetAttributeAsync("data-time-zone");
        Assert.NotEqual(initial, intended);
        var list = page.Locator("#lmxSignupTimeZoneList");
        var height = await list.EvaluateAsync<int>("el => el.clientHeight");
        await TapAcrossResizeAsync(option, visualOnly: true, cancel: cancel);
        Assert.Equal(cancel ? initial : intended, await zone.InputValueAsync());
        if (cancel)
        {
            await Assertions.Expect(list).ToBeVisibleAsync();
            Assert.True(await list.EvaluateAsync<int>("el => el.clientHeight") > height);
        }
        else await Assertions.Expect(list).ToBeHiddenAsync();
    }

    [Theory]
    [InlineData("/", "emailInput")]
    [InlineData("/unsubscribe", "email")]
    public async Task NewsletterAddress_StaysVisibleWhenTheKeyboardOpens(string path, string id)
    {
        await using var context = await PhoneAsync();
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, path);
        var input = page.Locator("#" + id);
        await input.FillAsync("reader@example.test");
        await PositionAsync(input, 540);
        var label = page.Locator($"label[for='{id}']");
        await AssertAboveKeyboardAsync(input, label);

        // The footer can reach the end of the scroll range before the address clears a tablet keyboard.
        await page.SetViewportSizeAsync(768, 1024);
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        var height = await page.EvaluateAsync<int>("document.documentElement.scrollHeight");
        await AssertAboveKeyboardAsync(input, label, height: 512);
        Assert.Equal(height, await page.EvaluateAsync<int>("document.documentElement.scrollHeight"));
        await Assertions.Expect(input).ToHaveValueAsync("reader@example.test");
    }

    [Theory]
    [InlineData("/athlete/patrick-ruff?guessmyage=1", "#gmaEntry", "42", ".gma-btn--primary")]
    [InlineData("/", "#emailInput", "reader@example.test", ".enhanced-subscribe-btn")]
    public async Task FormAction_ReceivesTheTapAsKeyboardCloses(string path, string field, string text, string action)
    {
        await using var context = await PhoneAsync();
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, path);
        var input = page.Locator(field);
        await input.FillAsync(text);
        if (field == "#gmaEntry") await AssertAboveKeyboardAsync(input, page.Locator(action), height: 422);
        await page.SetViewportSizeAsync(390, 440);
        if (path == "/") await PositionAsync(input, 180);
        await ExpectClickAcrossResizeAsync(page.Locator(action));
        await Assertions.Expect(input).ToHaveValueAsync(text);
    }

    // Observe the actual native click without submitting a form, sharing or navigating.
    internal static async Task ExpectClickAcrossResizeAsync(ILocator target, int to = 844, float? topInset = null)
    {
        await target.EvaluateAsync("""
            el => window.addEventListener('click', event => {
                event.preventDefault();
                event.stopImmediatePropagation();
                window.__tapLanded = el.contains(event.target);
            }, {capture: true, once: true})
            """);
        await TapAcrossResizeAsync(target, to, topInset: topInset);
        Assert.True(await target.Page.EvaluateAsync<bool>("window.__tapLanded === true"));
    }

    // A locator tap would wait for stability and hit the new position. Split a native
    // touch so that both hit testing and activation must agree at the original point.
    // A leaderboard row's name link is stretched over its row, so a finger on
    // the rank lands on that link and the board finds the rank beneath it.
    private const string ReachesPoint = """
        (el, p) => {
            const [top, ...below] = document.elementsFromPoint(p.x, p.y);
            if (el.contains(top ?? null)) return true;
            const link = top?.closest('.leaderboard tbody tr a.athlete-name');
            return !!link && link.closest('tr').contains(el) && el.contains(below.find(e => !link.contains(e)) ?? null);
        }
        """;

    internal static Task TapAcrossResizeAsync(ILocator button, int to = 844,
        bool nearBottomEdge = false, bool visualOnly = false, bool cancel = false, float? topInset = null)
        => TapDuringUpdateAsync(button, () => visualOnly
            ? SetKeyboardViewportAsync(button.Page, to)
            : button.Page.SetViewportSizeAsync(button.Page.ViewportSize!.Width, to),
            cancel, to, nearBottomEdge, topInset);

    internal static async Task TapDuringUpdateAsync(ILocator button, Func<Task> update,
        bool cancel = false, int to = int.MaxValue, bool nearBottomEdge = false, float? topInset = null)
    {
        var page = button.Page;
        await button.EvaluateAsync("() => new Promise(done => requestAnimationFrame(() => requestAnimationFrame(done)))");
        var box = (await button.BoundingBoxAsync())!;
        var x = box.X + box.Width / 2;
        var y = box.Y + (topInset ?? (nearBottomEdge ? box.Height - 3 : box.Height / 2));
        Assert.InRange(y, 0, Math.Min(await page.EvaluateAsync<int>("visualViewport.height"), to));
        Assert.True(await button.EvaluateAsync<bool>($"(el, p) => ({ReachesPoint})(el, p)", new { x, y }));
        var cdp = await page.Context.NewCDPSessionAsync(page);
        await cdp.SendAsync("Input.dispatchTouchEvent", new Dictionary<string, object>
        {
            ["type"] = "touchStart", ["touchPoints"] = new[] { new { x, y, id = 1 } }
        });
        await update();
        var held = await button.EvaluateAsync<bool>($$"""
            async (el, p) => {
                await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                const onTarget = () => ({{ReachesPoint}})(el, p);
                if (!onTarget()) return false;
                // Growing the portrait can move the row after the first resize frame.
                const panel = document.querySelector('.play-athlete-panel');
                if (panel) await Promise.allSettled(panel.getAnimations({ subtree: true })
                    .filter(a => ['width', 'translate', 'margin-bottom'].includes(a.transitionProperty)).map(a => a.finished));
                return onTarget();
            }
            """, new { x, y });
        await cdp.SendAsync("Input.dispatchTouchEvent", new Dictionary<string, object>
        {
            ["type"] = held && !cancel ? "touchEnd" : "touchCancel", ["touchPoints"] = Array.Empty<object>()
        });
        await cdp.DetachAsync();
        Assert.True(held, $"{button} left the original touch point ({x}, {y}) before release.");
    }
}
