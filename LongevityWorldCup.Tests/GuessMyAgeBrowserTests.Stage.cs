using System.Text.Json;
using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.GuessMyAgeBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed class GuessMyAgeStageBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    private const string OpenGuessModeScript =
        """
        ({ imageId, slug, showSkipAll }) => {
            const modal = document.getElementById('detailsModal');
            const modalContent = modal.querySelector('.modal-content');
            modal.style.display = 'block';
            modalContent.classList.remove('is-loading');
            modalContent.dataset.athleteSlug = slug;
            modalContent.dataset.profileImageId = imageId;
            document.getElementById('gmaSkipAll').style.display = showSkipAll ? 'inline-block' : 'none';
            modalContent.classList.add('guess-mode');
        }
        """;

    private static async Task<IPage> OpenInputRoundAsync(IBrowserContext context, int textPercent = 100, bool showSkipAll = false)
    {
        await context.RouteAsync("**/api/data/athletes*", route => route.FulfillAsync(new()
        {
            ContentType = "application/json", Body = "[]"
        }));
        var page = await context.NewPageAsync();
        await AestheticSystemBrowserTests.NavigateAndSettleAsync(page, "/leaderboard?search=stage-input-test");
        await page.EvaluateAsync("size => document.documentElement.style.fontSize = size + '%'", textPercent);
        await page.EvaluateAsync(OpenGuessModeScript, new { imageId = ProfileImageA, slug = "stage-input-test", showSkipAll });
        return page;
    }

    [Fact]
    public async Task GuessStage_DialogDoesNotAnnounceTheHiddenProfileName()
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            ReducedMotion = ReducedMotion.Reduce
        });
        var page = await OpenInputRoundAsync(context);
        var dialog = page.Locator("#detailsModal");
        var name = dialog.Locator("#athleteName");
        await name.EvaluateAsync("heading => heading.textContent = 'Example athlete'");
        await Assertions.Expect(name).ToBeHiddenAsync();
        await Assertions.Expect(dialog).ToHaveAccessibleNameAsync("Guess my age!");

        await dialog.GetByRole(AriaRole.Button, new() { Name = "Skip", Exact = true }).FocusAsync();
        await page.Keyboard.DownAsync("Enter");
        var close = dialog.Locator("#closeAthleteDetailsModal");
        await Assertions.Expect(close).ToBeFocusedAsync();
        // Holding Skip must leave the newly named profile open until a fresh press.
        await page.Keyboard.DownAsync("Enter");
        await page.Keyboard.UpAsync("Enter");
        await Assertions.Expect(name).ToBeVisibleAsync();
        await Assertions.Expect(dialog).ToHaveAccessibleNameAsync("Example athlete");
        await Assertions.Expect(close).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(dialog).ToBeHiddenAsync();
    }

    [Fact]
    public async Task GuessStage_HeldEnterDoesNotRetryOrDismissAfterFocusMoves()
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            ReducedMotion = ReducedMotion.Reduce
        });
        var attempts = 0;
        await context.RouteAsync("**/api/Guess/athlete-age**", route => route.FulfillAsync(++attempts == 1
            ? new() { Status = 503, Body = "{}" }
            : new()
            {
                ContentType = "application/json",
                Body = """{"previousCrowdAge":42,"crowdAge":42,"crowdCount":4,"actualAge":41,"guessAccepted":true}"""
            }));
        var page = await OpenInputRoundAsync(context);
        var submit = page.Locator("#guessAgeContainer .gma-btn--primary");
        var close = page.Locator("#closeAthleteDetailsModal");

        // A second keydown before keyup is the operating system repeating the same press.
        await page.Keyboard.TypeAsync("35");
        await page.Keyboard.DownAsync("Enter");
        await Assertions.Expect(submit).ToBeFocusedAsync();
        await page.Keyboard.DownAsync("Enter");
        await page.Keyboard.UpAsync("Enter");
        await Assertions.Expect(submit).ToBeFocusedAsync();
        Assert.Equal(1, attempts);

        await page.Keyboard.DownAsync("Enter");
        await Assertions.Expect(close).ToBeFocusedAsync();
        await page.Keyboard.DownAsync("Enter");
        await page.Keyboard.UpAsync("Enter");
        await Assertions.Expect(close).ToBeFocusedAsync();
        Assert.Equal(2, attempts);
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
    }

    [Fact]
    public async Task GuessStage_KeyboardKeepsTheFirstDigitWhenItMatchesTheSlider()
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1440, Height = 900 }
        });
        await context.RouteAsync("**/api/Guess/athlete-age**", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = """{"previousCrowdAge":42,"crowdAge":42,"crowdCount":4,"actualAge":41,"guessAccepted":true}"""
        }));
        var page = await OpenInputRoundAsync(context);
        var slider = page.Locator("#gmaRange");
        var submit = page.Locator("#guessAgeContainer .gma-btn--primary");
        await Assertions.Expect(slider).ToBeFocusedAsync();
        await Assertions.Expect(submit).ToBeDisabledAsync();

        // Exercise input during the opening fade without racing the animation clock.
        await page.EvaluateAsync("""
            () => document.getAnimations().filter(a => a.animationName === 'gma-control-fade')
                .forEach(a => { a.pause(); a.currentTime = 0; })
            """);
        for (var i = 0; i < 3; i++) await page.Keyboard.PressAsync("ArrowRight");
        await Assertions.Expect(slider).ToHaveValueAsync("3");
        await page.Keyboard.TypeAsync("35");
        await Assertions.Expect(page.Locator("#gmaEntry")).ToHaveValueAsync("35");
        await Assertions.Expect(slider).ToHaveAttributeAsync("aria-valuetext", "35 years");
        await Assertions.Expect(page.Locator(".gma-slider-wrap")).ToHaveCSSAsync("opacity", "1");
        await Assertions.Expect(submit).ToBeEnabledAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = "Skip", Exact = true })).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator(".gma-actions")).ToHaveCSSAsync("opacity", "1");
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(submit).ToBeFocusedAsync();
        var request = await page.RunAndWaitForRequestAsync(
            () => page.Keyboard.PressAsync("Enter"), "**/api/Guess/athlete-age**");
        Assert.Contains("ageGuess=35", request.Url);
        await Assertions.Expect(page.Locator("#gmaStatus")).ToContainTextAsync("Your guess: 35.");
    }

    [Fact]
    public async Task GuessStage_UndoAndRedoStayWithinOneRound()
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            ReducedMotion = ReducedMotion.Reduce
        });
        var page = await OpenInputRoundAsync(context);
        var entry = page.Locator("#gmaEntry");
        var submit = page.Locator("#guessAgeContainer .gma-btn--primary");
        // The browser can direct Undo to an earlier edit behind the dialog.
        await page.EvaluateAsync("""
            () => {
                const draft = document.createElement('input');
                draft.id = 'other-draft';
                draft.tabIndex = -1;
                document.body.prepend(draft);
                draft.focus();
            }
            """);
        await page.Keyboard.InsertTextAsync("draft");
        await page.Locator("#gmaRange").FocusAsync();
        await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.InsertTextAsync("4");
        await Assertions.Expect(entry).ToHaveValueAsync("4");

        await page.EvaluateAsync(OpenGuessModeScript, new { imageId = ProfileImageB, slug = "stage-next-test", showSkipAll = false });
        await Assertions.Expect(page.Locator("#gmaRange")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(entry).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Control+z");
        await Assertions.Expect(entry).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator("#other-draft")).ToHaveValueAsync("draft");
        await page.Keyboard.PressAsync("Control+y");
        await Assertions.Expect(entry).ToHaveValueAsync("");
        await Assertions.Expect(submit).ToBeDisabledAsync();

        // Tapping outside the inputs can leave the dialog itself focused.
        await page.Locator("#gmaHeading").ClickAsync();
        await page.Keyboard.PressAsync("Control+z");
        await Assertions.Expect(page.Locator("#other-draft")).ToHaveValueAsync("draft");
        await entry.FocusAsync();
        await page.Keyboard.InsertTextAsync("37");
        await page.Keyboard.PressAsync("Control+z");
        await Assertions.Expect(submit).ToBeDisabledAsync();
        await page.Keyboard.PressAsync("Control+y");
        await Assertions.Expect(entry).ToHaveValueAsync("37");
        await Assertions.Expect(submit).ToBeEnabledAsync();

        // Undo a composed replacement, then keep typing at its end after Redo.
        await page.Keyboard.PressAsync("Home");
        await page.Keyboard.PressAsync("Shift+ArrowRight");
        var session = await context.NewCDPSessionAsync(page);
        await session.SendAsync("Input.imeSetComposition", new()
        {
            ["text"] = "１", ["selectionStart"] = 1, ["selectionEnd"] = 1
        });
        await session.SendAsync("Input.insertText", new() { ["text"] = "１" });
        await Assertions.Expect(entry).ToHaveValueAsync("17");
        await page.Keyboard.PressAsync("Control+z");
        await Assertions.Expect(entry).ToHaveValueAsync("37");
        await page.Keyboard.PressAsync("Control+y");
        await Assertions.Expect(entry).ToHaveValueAsync("17");
        await page.Keyboard.PressAsync("2");
        await Assertions.Expect(page.Locator("#gmaRange")).ToHaveValueAsync("127");

        // After Redo the caret belongs between the digits. Typing at the end
        // would silently turn 120 into 102.
        await entry.SelectTextAsync();
        await page.Keyboard.InsertTextAsync("１ ０");
        await page.Keyboard.PressAsync("ArrowLeft");
        await page.Keyboard.PressAsync("Backspace");
        await Assertions.Expect(entry).ToHaveValueAsync("10");
        await page.Keyboard.PressAsync("Control+z");
        await Assertions.Expect(entry).ToHaveValueAsync("１ ０");
        await Assertions.Expect(submit).ToBeDisabledAsync();
        await page.Keyboard.PressAsync("Control+y");
        await page.Keyboard.PressAsync("2");
        await Assertions.Expect(page.Locator("#gmaRange")).ToHaveValueAsync("120");

        // Undo a composed correction back to an invalid age. Leaving 120
        // enabled here would let Enter submit the edit the player just undid.
        await entry.SelectTextAsync();
        await page.Keyboard.InsertTextAsync("１ ０");
        await page.Keyboard.PressAsync("ArrowLeft");
        await page.Keyboard.PressAsync("Shift+ArrowLeft");
        await session.SendAsync("Input.imeSetComposition", new()
        {
            ["text"] = "２", ["selectionStart"] = 1, ["selectionEnd"] = 1
        });
        await session.SendAsync("Input.insertText", new() { ["text"] = "２" });
        await Assertions.Expect(entry).ToHaveValueAsync("120");
        await page.Keyboard.PressAsync("Control+z");
        await Assertions.Expect(entry).ToHaveValueAsync("１ ０");
        await Assertions.Expect(submit).ToBeDisabledAsync();
        await page.Keyboard.PressAsync("Control+z");
        await Assertions.Expect(entry).ToHaveValueAsync("120");
        await page.Keyboard.PressAsync("Control+y");
        await Assertions.Expect(entry).ToHaveValueAsync("１ ０");
        await page.Keyboard.PressAsync("Control+y");
        await page.Keyboard.PressAsync("Backspace");
        await Assertions.Expect(page.Locator("#gmaRange")).ToHaveValueAsync("10");
        await Assertions.Expect(page.Locator("#other-draft")).ToHaveValueAsync("draft");
    }

    [Fact]
    public async Task GuessStage_RedoCannotAppendStaleDigitsAfterChangingTheAge()
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 },
            IsMobile = true, HasTouch = true, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await OpenInputRoundAsync(context);
        var entry = page.Locator("#gmaEntry");
        var range = page.Locator("#gmaRange");

        // Redo used to append the old text to the new value, turning 1 into 122.
        await entry.TapAsync();
        await page.Keyboard.TypeAsync("2");
        await page.Keyboard.PressAsync("ArrowDown");
        await Assertions.Expect(entry).ToHaveValueAsync("1");
        await page.Keyboard.PressAsync("Control+z");
        await Assertions.Expect(entry).ToHaveValueAsync("2");
        await page.Keyboard.PressAsync("Control+y");
        await Assertions.Expect(range).ToHaveValueAsync("1");

        // A slider change supersedes the text edit, including when Home clears it.
        await range.TapAsync();
        await Assertions.Expect(range).ToHaveValueAsync("65");
        await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.PressAsync("Control+z");
        await page.Keyboard.PressAsync("Control+y");
        await Assertions.Expect(entry).ToHaveValueAsync("65");
        await page.Keyboard.TypeAsync("3");
        await Assertions.Expect(entry).ToHaveValueAsync("3");
        await page.Keyboard.PressAsync("Shift+Tab");
        await page.Keyboard.PressAsync("Home");
        await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.PressAsync("Control+z");
        await page.Keyboard.PressAsync("Control+y");
        await Assertions.Expect(entry).ToHaveValueAsync("");
        await Assertions.Expect(page.Locator("#guessAgeContainer .gma-btn--primary")).ToBeDisabledAsync();
    }

    [Fact]
    public async Task GuessStage_ArrowKeysCorrectTheTypedAgeWithoutJumpingToTheOtherEnd()
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1280, Height = 720 }
        });
        var page = await OpenInputRoundAsync(context);
        var entry = page.Locator("#gmaEntry");
        var submit = page.Locator("#guessAgeContainer .gma-btn--primary");

        await page.Keyboard.TypeAsync("131");
        await page.Keyboard.PressAsync("ArrowUp");
        await Assertions.Expect(entry).ToHaveValueAsync("131");
        await Assertions.Expect(submit).ToBeDisabledAsync();
        await page.Keyboard.PressAsync("ArrowDown");
        await Assertions.Expect(entry).ToHaveValueAsync("130");
        await Assertions.Expect(submit).ToBeEnabledAsync();
        await page.Keyboard.PressAsync("ArrowDown");
        await Assertions.Expect(page.Locator("#gmaRange")).ToHaveValueAsync("129");

        await page.Keyboard.TypeAsync("0");
        await page.Keyboard.PressAsync("ArrowDown");
        await Assertions.Expect(entry).ToHaveValueAsync("0");
        await Assertions.Expect(submit).ToBeDisabledAsync();
        await page.Keyboard.PressAsync("ArrowUp");
        await Assertions.Expect(entry).ToHaveValueAsync("1");
        await Assertions.Expect(entry).ToBeFocusedAsync();

        // Move the caret after Tab selects the age, then insert at each end.
        await page.Keyboard.PressAsync("Shift+Tab");
        await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.PressAsync("Control+ArrowRight");
        await page.Keyboard.TypeAsync("2");
        await Assertions.Expect(entry).ToHaveValueAsync("12");
        await page.Keyboard.PressAsync("Shift+Tab");
        await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.PressAsync("Control+ArrowLeft");
        await page.Keyboard.TypeAsync("1");
        await Assertions.Expect(page.Locator("#gmaRange")).ToHaveValueAsync("112");

        // With Shift, select to the end or beginning of the text instead of stepping.
        await page.Keyboard.PressAsync("Home");
        await page.Keyboard.PressAsync("ArrowRight");
        await page.Keyboard.PressAsync("Shift+ArrowDown");
        await page.Keyboard.TypeAsync("8");
        await Assertions.Expect(entry).ToHaveValueAsync("18");
        await page.Keyboard.PressAsync("ArrowLeft");
        await page.Keyboard.PressAsync("Shift+ArrowUp");
        await page.Keyboard.TypeAsync("7");
        await Assertions.Expect(page.Locator("#gmaRange")).ToHaveValueAsync("78");
    }

    [Fact]
    public async Task GuessStage_TypedAgeStaysInViewWhenSteppingOrCommittingCompositionAtPinchZoom()
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            IsMobile = true, HasTouch = true, ReducedMotion = ReducedMotion.Reduce,
            ViewportSize = new() { Width = 390, Height = 844 }
        });
        var page = await OpenInputRoundAsync(context);
        var session = await context.NewCDPSessionAsync(page);
        await page.Keyboard.PressAsync("End");
        await session.SendAsync("Emulation.setPageScaleFactor", new() { ["pageScaleFactor"] = 2 });
        Task EntryInViewAsync() => page.WaitForFunctionAsync("""
            () => {
                const r = document.getElementById('gmaEntry').getBoundingClientRect();
                const v = visualViewport;
                return v.scale >= 1.9 && r.width > 0 && r.left >= v.offsetLeft - 1
                    && r.right <= v.offsetLeft + v.width + 1 && r.top >= v.offsetTop - 1
                    && r.bottom <= v.offsetTop + v.height + 1;
            }
            """);

        // Zooming can hide the selected age. End at the limit fires no input.
        await page.Keyboard.PressAsync("End");
        await Assertions.Expect(page.Locator("#gmaRange")).ToHaveValueAsync("130");
        await EntryInViewAsync();

        // A tap inside the visible track can leave half of the age offscreen.
        var slider = page.Locator("#gmaRange");
        var y = await slider.EvaluateAsync<float>("""
            slider => {
                const r = slider.getBoundingClientRect();
                return r.top + r.height / 2 - visualViewport.offsetTop;
            }
            """);
        await page.Touchscreen.TapAsync(4, y);
        await Assertions.Expect(slider).Not.ToHaveValueAsync("130");
        await Assertions.Expect(slider).ToBeFocusedAsync();
        await EntryInViewAsync();

        await page.Keyboard.TypeAsync("85");
        await EntryInViewAsync();
        for (var i = 0; i < 12; i++) await page.Keyboard.DownAsync("ArrowUp");
        await page.Keyboard.UpAsync("ArrowUp");
        await Assertions.Expect(page.Locator("#gmaEntry")).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator("#gmaEntry")).ToHaveValueAsync("97");
        await EntryInViewAsync();

        // Caret movement after another pinch should recover the same number.
        await session.SendAsync("Emulation.setPageScaleFactor", new() { ["pageScaleFactor"] = 1 });
        await session.SendAsync("Emulation.setPageScaleFactor", new() { ["pageScaleFactor"] = 2 });
        await page.Keyboard.PressAsync("Home");
        await Assertions.Expect(page.Locator("#gmaEntry")).ToHaveValueAsync("97");
        await EntryInViewAsync();

        // Commit a digit at the other end of the track with a phone keyboard.
        await page.Keyboard.PressAsync("Control+a");
        await session.SendAsync("Input.imeSetComposition", new()
        {
            ["text"] = "７", ["selectionStart"] = 1, ["selectionEnd"] = 1
        });
        await session.SendAsync("Input.insertText", new() { ["text"] = "７" });
        await Assertions.Expect(page.Locator("#gmaEntry")).ToHaveValueAsync("7");
        await EntryInViewAsync();
    }

    [Fact]
    public async Task GuessStage_MagnifiedButtonsKeepSkipAndSkipAllDistinguishable()
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            IsMobile = true, HasTouch = true, ReducedMotion = ReducedMotion.Reduce,
            ViewportSize = new() { Width = 320, Height = 568 }
        });
        var page = await OpenInputRoundAsync(context, 200, showSkipAll: true);
        var session = await context.NewCDPSessionAsync(page);
        await session.SendAsync("Emulation.setPageScaleFactor", new() { ["pageScaleFactor"] = 2.5 });
        await page.Keyboard.TypeAsync("115");

        async Task CheckButtonAsync(string key, string name)
        {
            await page.Keyboard.PressAsync(key);
            await Assertions.Expect(page.GetByRole(AriaRole.Button, new() { Name = name, Exact = true })).ToBeFocusedAsync();
            // The pill fills the row, but its text fits in the visible part of the screen.
            await page.WaitForFunctionAsync("""
                () => {
                    const text = document.createRange();
                    text.selectNodeContents(document.activeElement);
                    const r = text.getBoundingClientRect();
                    const v = visualViewport;
                    return v.scale >= 2.4 && r.width > 0 && r.left >= v.offsetLeft - 1
                        && r.right <= v.offsetLeft + v.width + 1;
                }
                """);
        }

        await CheckButtonAsync("Tab", "Skip all");
        await CheckButtonAsync("Tab", "Skip");
        await CheckButtonAsync("Tab", "Submit");
        await CheckButtonAsync("Shift+Tab", "Skip");
        await CheckButtonAsync("Shift+Tab", "Skip all");
    }

    [Fact]
    public async Task GuessStage_InsertingTextCannotSilentlyChangeTheAge()
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            IsMobile = true, HasTouch = true, ReducedMotion = ReducedMotion.Reduce,
            ViewportSize = new() { Width = 390, Height = 844 }
        });
        var page = await OpenInputRoundAsync(context);
        var entry = page.Locator("#gmaEntry");
        var slider = page.Locator("#gmaRange");
        var submit = page.Locator("#guessAgeContainer .gma-btn--primary");
        await entry.TapAsync();
        await page.Keyboard.InsertTextAsync("\u200f ١٢٧ \u200f");
        await Assertions.Expect(entry).ToHaveValueAsync("127");
        await Assertions.Expect(slider).ToHaveValueAsync("127");

        // IME commits can skip cancelable beforeinput and be shortened by maxlength.
        var cdp = await context.NewCDPSessionAsync(page);
        await entry.SelectTextAsync();
        await cdp.SendAsync("Input.imeSetComposition", new()
        {
            ["text"] = "１２３４", ["selectionStart"] = 4, ["selectionEnd"] = 4
        });
        await Assertions.Expect(submit).ToBeDisabledAsync();
        await cdp.SendAsync("Input.insertText", new() { ["text"] = "１２３４" });
        await Assertions.Expect(slider).ToHaveValueAsync("0");
        await Assertions.Expect(submit).ToBeDisabledAsync();
        await page.Keyboard.PressAsync("Backspace");
        await Assertions.Expect(entry).ToHaveValueAsync("123");
        await Assertions.Expect(slider).ToHaveValueAsync("123");
        // Undo the correction, including the change from full-width digits.
        await page.Keyboard.PressAsync("Control+z");
        await Assertions.Expect(entry).ToHaveValueAsync("１２３４");
        await Assertions.Expect(submit).ToBeDisabledAsync();
        await page.Keyboard.PressAsync("Control+y");
        await Assertions.Expect(entry).ToHaveValueAsync("123");
        await Assertions.Expect(slider).ToHaveValueAsync("123");

        foreach (var text in new[] { "1234", "3,5", "-12" })
        {
            await entry.SelectTextAsync();
            await page.Keyboard.InsertTextAsync(text);
            await Assertions.Expect(entry).ToHaveAttributeAsync("aria-invalid", "true");
            await Assertions.Expect(slider).ToHaveValueAsync("0");
            await Assertions.Expect(submit).ToBeDisabledAsync();
        }
        // A space at the edge of a pasted fragment can fall between digits.
        await entry.SelectTextAsync();
        await page.Keyboard.InsertTextAsync("3");
        await page.Keyboard.PressAsync("End");
        await page.Keyboard.InsertTextAsync(" 5");
        await Assertions.Expect(entry).ToHaveValueAsync("3 5");
        await Assertions.Expect(slider).ToHaveValueAsync("0");
        await Assertions.Expect(submit).ToBeDisabledAsync();
        // Erasing the last digit must not also erase the separator and
        // silently join the next digit to the first number.
        await page.Keyboard.PressAsync("Backspace");
        await Assertions.Expect(entry).ToHaveValueAsync("3 ");
        await Assertions.Expect(submit).ToBeDisabledAsync();
        await page.Keyboard.PressAsync("Control+z");
        await Assertions.Expect(entry).ToHaveValueAsync("3 5");
        await page.Keyboard.PressAsync("Control+y");
        await page.Keyboard.PressAsync("5");
        await Assertions.Expect(entry).ToHaveValueAsync("3 5");
        await Assertions.Expect(submit).ToBeDisabledAsync();
        await page.Keyboard.PressAsync("ArrowLeft");
        await page.Keyboard.PressAsync("Backspace");
        await Assertions.Expect(slider).ToHaveValueAsync("35");
        await Assertions.Expect(submit).ToBeEnabledAsync();

        await entry.SelectTextAsync();
        await page.Keyboard.InsertTextAsync(" 105 ");
        await Assertions.Expect(slider).ToHaveValueAsync("105");
        await Assertions.Expect(submit).ToBeEnabledAsync();

        // Replace only the first digit with a two-code-unit decimal one.
        // Continuing at the end would silently change the guess to 102.
        await entry.SelectTextAsync();
        await page.Keyboard.InsertTextAsync("70");
        await page.Keyboard.PressAsync("Home");
        await page.Keyboard.PressAsync("Shift+ArrowRight");
        const string one = "𝟙";
        await cdp.SendAsync("Input.imeSetComposition", new()
        {
            ["text"] = one, ["selectionStart"] = one.Length, ["selectionEnd"] = one.Length
        });
        await cdp.SendAsync("Input.insertText", new() { ["text"] = one });
        await page.Keyboard.PressAsync("2");
        await Assertions.Expect(entry).ToHaveValueAsync("120");
        await Assertions.Expect(slider).ToHaveValueAsync("120");
    }

    [Theory]
    [InlineData(390, 100)]
    [InlineData(320, 200)]
    public async Task GuessStage_MobileDecimalDigitsKeepTheirValueThroughCorrectionAndSubmit(int width, int textPercent)
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            IsMobile = true, HasTouch = true, ReducedMotion = ReducedMotion.Reduce,
            ViewportSize = new() { Width = width, Height = 844 }
        });
        await context.RouteAsync("**/api/Guess/athlete-age**", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = """{"previousCrowdAge":42,"crowdAge":42,"crowdCount":4,"actualAge":41,"guessAccepted":true}"""
        }));
        var page = await OpenInputRoundAsync(context, textPercent);
        var entry = page.Locator("#gmaEntry");
        var slider = page.Locator("#gmaRange");
        var submit = page.Locator("#guessAgeContainer .gma-btn--primary");

        // A phone keyboard can insert text without sending individual digit keys.
        await entry.TapAsync();
        await page.Keyboard.InsertTextAsync("٤5");
        await Assertions.Expect(entry).ToHaveValueAsync("45");
        await Assertions.Expect(slider).ToHaveAttributeAsync("aria-valuetext", "45 years");
        await entry.SelectTextAsync();
        await page.Keyboard.InsertTextAsync("１３１");
        await Assertions.Expect(entry).ToHaveAttributeAsync("aria-invalid", "true");
        await Assertions.Expect(submit).ToBeDisabledAsync();
        var session = await context.NewCDPSessionAsync(page);
        await session.SendAsync("Emulation.setPageScaleFactor", new() { ["pageScaleFactor"] = 3 });
        // Read the limit and the invalid entry together before correcting the age.
        await page.WaitForFunctionAsync("""
            () => {
                const v = visualViewport;
                const input = document.getElementById('gmaEntry').getBoundingClientRect();
                const hint = document.getElementById('gmaEntryError').getBoundingClientRect();
                const heading = document.getElementById('gmaHeading').getBoundingClientRect();
                // If the padding cannot fit, the digits still need to fit.
                const age = input.width <= v.width ? input : document.querySelector('#gmaBubble output').getBoundingClientRect();
                return v.scale >= 2.9 && hint.height > 0 && hint.top >= heading.bottom && hint.bottom <= input.top
                    && Math.min(age.left, hint.left) >= v.offsetLeft - 1
                    && Math.max(age.right, hint.right) <= v.offsetLeft + v.width + 1
                    && Math.min(input.top, hint.top) >= v.offsetTop - 1
                    && Math.max(input.bottom, hint.bottom) <= v.offsetTop + v.height + 1;
            }
            """);
        await page.Keyboard.PressAsync("Backspace");
        await Assertions.Expect(page.Locator("#gmaEntryError")).ToBeHiddenAsync();
        await session.SendAsync("Emulation.setPageScaleFactor", new() { ["pageScaleFactor"] = 1 });
        await page.Keyboard.InsertTextAsync("०");
        await Assertions.Expect(slider).ToHaveValueAsync("130");
        await entry.SelectTextAsync();
        await session.SendAsync("Input.imeSetComposition", new()
        {
            ["text"] = "۳۵", ["selectionStart"] = 2, ["selectionEnd"] = 2
        });
        await session.SendAsync("Input.insertText", new() { ["text"] = "۳۵" });

        // The last IME key can arrive after compositionend with only code 229.
        // Choosing or accepting a candidate must not step or submit the guess.
        foreach (var key in new[] { "ArrowDown", "Enter" })
        {
            foreach (var type in new[] { "rawKeyDown", "keyUp" })
                await session.SendAsync("Input.dispatchKeyEvent", new()
                {
                    ["type"] = type, ["key"] = key, ["code"] = key, ["windowsVirtualKeyCode"] = 229
                });
            await Assertions.Expect(entry).ToHaveValueAsync("35");
            await Assertions.Expect(entry).ToBeFocusedAsync();
        }
        var request = await page.RunAndWaitForRequestAsync(() => submit.TapAsync(), "**/api/Guess/athlete-age**");
        Assert.Contains("ageGuess=35", request.Url);
        await Assertions.Expect(page.Locator("#gmaStatus")).ToContainTextAsync("Your guess: 35.");
    }

    [Fact]
    public async Task GuessStage_PinchZoomKeepsTheSliderValueAndResultFocusInView()
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            IsMobile = true, HasTouch = true, ReducedMotion = ReducedMotion.Reduce,
            ViewportSize = new() { Width = 390, Height = 844 }
        });
        await context.RouteAsync("**/api/Guess/athlete-age**", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = """{"previousCrowdAge":42,"crowdAge":42,"crowdCount":4,"actualAge":41,"guessAccepted":true}"""
        }));
        var page = await OpenInputRoundAsync(context);
        var session = await context.NewCDPSessionAsync(page);
        await session.SendAsync("Emulation.setPageScaleFactor", new() { ["pageScaleFactor"] = 2 });
        // The layout viewport still contains controls outside the magnified screen.
        Task WithinZoomAsync(string id) => page.WaitForFunctionAsync("""
            id => {
                const r = document.getElementById(id).getBoundingClientRect();
                const v = visualViewport;
                return v.scale >= 1.9 && r.width > 0 && r.height > 0
                    && r.left >= v.offsetLeft - 1 && r.right <= v.offsetLeft + v.width + 1
                    && r.top >= v.offsetTop - 1 && r.bottom <= v.offsetTop + v.height + 1;
            }
            """, id);

        async Task PanAcrossSliderAsync()
        {
            await page.Keyboard.PressAsync("End");
            await WithinZoomAsync("gmaBubble");
            await page.Keyboard.PressAsync("Home");
            await WithinZoomAsync("gmaBubble");
        }

        await PanAcrossSliderAsync();
        await page.Keyboard.TypeAsync("35");
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(page.Locator("#closeAthleteDetailsModal")).ToBeFocusedAsync();
        await WithinZoomAsync("closeAthleteDetailsModal");

        // Pan from Close to the answer without zooming back out.
        await Assertions.Expect(page.Locator("#gmaRealBubble.is-settled")).ToBeVisibleAsync();
        Task TouchAsync(string type, params object[] points) =>
            session.SendAsync("Input.dispatchTouchEvent", new() { ["type"] = type, ["touchPoints"] = points });
        await TouchAsync("touchStart", new { x = 92, y = 340 });
        await TouchAsync("touchMove", new { x = 92, y = 112 });
        await TouchAsync("touchEnd");
        await WithinZoomAsync("gmaRealBubble");

        await page.EvaluateAsync(OpenGuessModeScript, new { imageId = ProfileImageB, slug = "stage-next-test", showSkipAll = false });
        await Assertions.Expect(page.Locator("#gmaRange")).ToBeFocusedAsync();
        await WithinZoomAsync("gmaBubble");

        // After panning back, Skip is visible but the left edge of Close can be off screen.
        await PanAcrossSliderAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Skip", Exact = true }).PressAsync("Enter");
        await Assertions.Expect(page.Locator("#closeAthleteDetailsModal")).ToBeFocusedAsync();
        await WithinZoomAsync("closeAthleteDetailsModal");
    }

    [Fact]
    public async Task GuessStage_ShortResultsKeepBothAgesAndTheFocusedCloseInView()
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            IsMobile = true, HasTouch = true, ReducedMotion = ReducedMotion.Reduce,
            ViewportSize = new() { Width = 320, Height = 390 }
        });
        await context.RouteAsync("**/api/Guess/athlete-age**", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = """{"previousCrowdAge":51,"crowdAge":51,"crowdCount":12,"actualAge":48,"guessAccepted":true}"""
        }));
        var page = await OpenInputRoundAsync(context, 200);
        await page.Clock.InstallAsync();
        await page.Locator("#gmaEntry").TapAsync();
        await page.Keyboard.InsertTextAsync("35");
        await PauseClockAsync(page);
        await page.Keyboard.PressAsync("Enter");
        var close = page.Locator("#closeAthleteDetailsModal");
        await Assertions.Expect(close).ToBeFocusedAsync();
        foreach (var (width, height) in new[] { (320, 390), (568, 240), (390, 844), (320, 285) })
        {
            await page.SetViewportSizeAsync(width, height);
            await Assertions.Expect(page.Locator("#gmaRealBubble")).ToBeInViewportAsync(new() { Ratio = 1 });
            await Assertions.Expect(page.Locator("#gmaBubble")).ToBeInViewportAsync(new() { Ratio = 1 });
            await Assertions.Expect(close).ToBeFocusedAsync();
            await Assertions.Expect(close).ToBeInViewportAsync(new() { Ratio = 1 });
        }
        await page.Clock.ResumeAsync();
        await close.TapAsync();
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GuessStage_MagnifiedLandscapeKeepsTheAgeAndThumbCenterInView(bool reducedMotion)
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            IsMobile = true, HasTouch = true,
            ReducedMotion = reducedMotion ? ReducedMotion.Reduce : ReducedMotion.NoPreference,
            ViewportSize = new() { Width = 568, Height = 240 }
        });
        // Press the keys while the dialog is still entering, even on a busy runner.
        if (!reducedMotion)
            await context.AddInitScriptAsync("""
                document.addEventListener('DOMContentLoaded', () => {
                    document.querySelector('#detailsModal .modal-content').style.animationPlayState = 'paused';
                });
                """);
        var page = await OpenInputRoundAsync(context, 200);
        var range = page.Locator("#gmaRange");
        await Assertions.Expect(range).ToBeFocusedAsync();
        var session = await context.NewCDPSessionAsync(page);
        await session.SendAsync("Emulation.setPageScaleFactor", new() { ["pageScaleFactor"] = 2 });
        await page.Keyboard.PressAsync("End");
        await page.Keyboard.PressAsync("ArrowLeft");
        await Assertions.Expect(range).ToHaveValueAsync("129");
        if (!reducedMotion)
        {
            await page.WaitForFunctionAsync("() => visualViewport.offsetLeft > 0");
            await page.Locator("#detailsModal .modal-content").EvaluateAsync("""
                panel => panel.getAnimations().find(a => a.animationName === 'athlete-frame-in').finish()
                """);
        }
        await page.WaitForFunctionAsync("""
            () => {
                const view = visualViewport;
                const bubble = document.getElementById('gmaBubble');
                const age = bubble.querySelector('output').getBoundingClientRect();
                const track = document.getElementById('gmaRange').getBoundingClientRect();
                return view.scale >= 1.9 && !bubble.getAnimations().length
                    && age.left >= view.offsetLeft - 1 && age.right <= view.offsetLeft + view.width + 1
                    && age.top >= view.offsetTop - 1 && track.top + track.height / 2 < view.offsetTop + view.height;
            }
            """);
        await Assertions.Expect(range).ToBeFocusedAsync();
    }

    [Theory]
    [InlineData(320, 568, 285)]
    [InlineData(1280, 900, 480)]
    public async Task GuessStage_ResizingKeepsTheFocusedControlInView(int width, int height, int shortHeight)
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            IsMobile = width == 320, HasTouch = width == 320, ReducedMotion = ReducedMotion.Reduce,
            ViewportSize = new() { Width = width, Height = height }
        });
        var page = await OpenInputRoundAsync(context, 200);
        var entry = page.Locator("#gmaEntry");
        if (width == 320) await entry.TapAsync();
        await page.Keyboard.TypeAsync("37");
        await page.Keyboard.PressAsync("ArrowLeft");
        if (width == 320) await PhoneKeyboardTapBrowserTests.AssertAboveKeyboardAsync(entry);
        await page.SetViewportSizeAsync(width, shortHeight);
        await Assertions.Expect(entry).ToBeFocusedAsync();
        await Assertions.Expect(entry).ToBeInViewportAsync(new() { Ratio = 1 });
        Assert.Equal(1, await entry.EvaluateAsync<int>("input => input.selectionStart"));

        await page.SetViewportSizeAsync(width, height);
        await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.PressAsync("Tab");
        var submit = page.Locator("#guessAgeContainer .gma-btn--primary");
        await Assertions.Expect(submit).ToBeFocusedAsync();
        await page.SetViewportSizeAsync(width, shortHeight);
        await Assertions.Expect(submit).ToBeInViewportAsync(new() { Ratio = 1 });
        await Assertions.Expect(submit).ToBeFocusedAsync();
        await Assertions.Expect(entry).ToHaveValueAsync("37");
    }

    [Fact]
    public async Task GuessStage_FocusStaysVisibleWhenTheViewportReturnsToItsSizeWithinOneFrame()
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            ReducedMotion = ReducedMotion.Reduce,
            ViewportSize = new() { Width = 1280, Height = 900 }
        });
        await context.RouteAsync("**/api/data/athletes*", route => route.FulfillAsync(new()
        {
            ContentType = "application/json", Body = "[]"
        }));
        // A child viewport lets us change height twice in one turn of the browser event loop.
        var page = await context.NewPageAsync();
        await page.RouteAsync("**/resize-test", route => route.FulfillAsync(new()
        {
            ContentType = "text/html",
            Body = """<body style="margin:0"><iframe name="round" width="1280" height="480" style="border:none" src="/leaderboard?search=stage-input-test"></iframe>"""
        }));
        await page.GotoAsync("/resize-test");
        var round = page.Frame("round")!;
        await round.EvaluateAsync("() => { document.documentElement.style.fontSize = '200%'; }");
        await round.EvaluateAsync(OpenGuessModeScript, new { imageId = ProfileImageA, slug = "stage-input-test", showSkipAll = false });
        await round.Locator("#gmaEntry").FillAsync("37");
        var submit = round.Locator("#guessAgeContainer .gma-btn--primary");
        await submit.EvaluateAsync("""
            async button => {
                await document.fonts.ready;
                await new Promise(resolve => {
                    const observer = new ResizeObserver(() => { observer.disconnect(); resolve(); });
                    observer.observe(button.closest('.modal-content'));
                });
                frameElement.height = 900;
                button.focus();
                frameElement.height = 480;
            }
            """);
        await Assertions.Expect(submit).ToBeFocusedAsync();
        await Assertions.Expect(submit).ToBeInViewportAsync(new() { Ratio = 1 });
    }

    [Fact]
    public async Task GuessStage_InterruptedTouchKeepsTheEntryAndDoesNotArmSubmit()
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            IsMobile = true, HasTouch = true, ReducedMotion = ReducedMotion.Reduce,
            ViewportSize = new() { Width = 1280, Height = 900 }
        });
        var page = await OpenInputRoundAsync(context, 200);
        var range = page.Locator("#gmaRange");
        var entry = page.Locator("#gmaEntry");
        var submit = page.Locator("#guessAgeContainer .gma-btn--primary");
        var touch = await context.NewCDPSessionAsync(page);
        Task SendAsync(string type, params object[] points) =>
            touch.SendAsync("Input.dispatchTouchEvent", new() { ["type"] = type, ["touchPoints"] = points });

        // On a tablet the second finger can land outside the panel.
        await entry.FillAsync("131");
        await range.ScrollIntoViewIfNeededAsync();
        var box = (await range.BoundingBoxAsync())!;
        var x = box.X + box.Width / 2;
        var y = box.Y + box.Height / 2;
        await SendAsync("touchStart", new { x, y, id = 1 });
        await SendAsync("touchStart", new { x, y, id = 1 }, new { x = 8, y, id = 2 });
        await SendAsync("touchMove", new { x = x + 30, y, id = 1 }, new { x = 4, y, id = 2 });
        await SendAsync("touchEnd");
        await Assertions.Expect(entry).ToHaveValueAsync("131");
        await Assertions.Expect(submit).ToBeDisabledAsync();

        await page.SetViewportSizeAsync(320, 390);
        await entry.FillAsync("35");
        await range.ScrollIntoViewIfNeededAsync();
        box = (await range.BoundingBoxAsync())!;
        x = box.X + box.Width / 2;
        y = box.Y + box.Height / 2;
        await SendAsync("touchStart", new { x = x - 20, y, id = 1 }, new { x = x + 20, y, id = 2 });
        await SendAsync("touchMove", new { x = x - 52, y, id = 1 }, new { x = x + 52, y, id = 2 });
        await SendAsync("touchEnd");
        await Assertions.Expect(range).ToHaveValueAsync("35");
        await range.TapAsync();
        await Assertions.Expect(range).ToHaveValueAsync("65");
        await Assertions.Expect(entry).ToHaveValueAsync("65");

        // Swipe last so momentum scrolling can't move the track under a later gesture.
        await entry.FillAsync("131");
        await range.ScrollIntoViewIfNeededAsync();
        box = (await range.BoundingBoxAsync())!;
        y = box.Y + box.Height / 2;
        await SendAsync("touchStart", new { x, y });
        await SendAsync("touchMove", new { x, y = y - 60 });
        await SendAsync("touchEnd");
        await Assertions.Expect(entry).ToHaveValueAsync("131");
        await Assertions.Expect(entry).ToHaveAttributeAsync("aria-invalid", "true");
        await Assertions.Expect(submit).ToBeDisabledAsync();
    }

    [Theory]
    [InlineData(320, 568)]
    [InlineData(320, 285)]
    [InlineData(568, 240)]
    public async Task GuessStage_EnlargedTouchRoundsKeepTheActiveControlAndErrorVisible(int width, int height)
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            IsMobile = true, HasTouch = true, ReducedMotion = ReducedMotion.Reduce,
            ViewportSize = new() { Width = width, Height = height }
        });
        var pending = new TaskCompletionSource<IRoute>(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/Guess/athlete-age**", route =>
        {
            pending.TrySetResult(route);
            return Task.CompletedTask;
        });
        var page = await OpenInputRoundAsync(context, 200);
        var slider = page.Locator("#gmaRange");
        var entry = page.Locator("#gmaEntry");
        var status = page.Locator("#gmaStatus");
        var submit = page.Locator("#guessAgeContainer .gma-btn--primary");
        await Assertions.Expect(slider).ToBeFocusedAsync();
        await Assertions.Expect(slider).ToBeInViewportAsync(new() { Ratio = 1 });
        var point = await slider.EvaluateAsync<float[]>("""
            range => {
                const rect = range.getBoundingClientRect();
                const thumb = parseFloat(getComputedStyle(range).getPropertyValue('--gma-thumb-size'));
                return [rect.left + thumb / 2, rect.top + rect.height / 2];
            }
            """);
        var x = point[0];
        var y = point[1];
        // Dragging past the minimum sends no input event. Only a tap should open the editor.
        var touch = await context.NewCDPSessionAsync(page);
        await touch.SendAsync("Input.dispatchTouchEvent", new() { ["type"] = "touchStart", ["touchPoints"] = new[] { new { x, y } } });
        await touch.SendAsync("Input.dispatchTouchEvent", new() { ["type"] = "touchMove", ["touchPoints"] = new[] { new { x = x - 30, y } } });
        await touch.SendAsync("Input.dispatchTouchEvent", new() { ["type"] = "touchEnd", ["touchPoints"] = Array.Empty<object>() });
        await touch.DetachAsync();
        await Assertions.Expect(slider).ToBeFocusedAsync();
        await page.Touchscreen.TapAsync(x, y);
        await Assertions.Expect(entry).ToBeFocusedAsync();
        await Assertions.Expect(entry).ToBeInViewportAsync(new() { Ratio = 1 });
        await page.Keyboard.TypeAsync("131");
        await Assertions.Expect(entry).ToHaveAttributeAsync("aria-invalid", "true");
        await Assertions.Expect(submit).ToBeDisabledAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(page.Locator("#gmaEntryError")).ToBeInViewportAsync(new() { Ratio = 1 });
        Assert.True(await page.EvaluateAsync<bool>("""
            () => document.getElementById('gmaEntryError').getBoundingClientRect().left
                > document.getElementById('gmaBubble').getBoundingClientRect().right
            """));
        await page.Keyboard.PressAsync("Backspace");
        await Assertions.Expect(slider).ToHaveValueAsync("13");
        await Assertions.Expect(submit).ToBeEnabledAsync();
        await page.Keyboard.PressAsync("Enter");
        var heldGuess = await pending.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Contains("ageGuess=13", heldGuess.Request.Url);
        await Assertions.Expect(status).ToBeFocusedAsync();
        await Assertions.Expect(status).ToBeInViewportAsync(new() { Ratio = 1 });
        await Assertions.Expect(entry).ToBeDisabledAsync();
        await page.Keyboard.PressAsync("Control+z");
        await Assertions.Expect(submit).ToBeDisabledAsync();
        await Assertions.Expect(status).ToBeFocusedAsync();
        await heldGuess.FulfillAsync(new() { Status = 503, Body = "{}" });
        await Assertions.Expect(submit).ToBeFocusedAsync();
        await Assertions.Expect(submit).ToBeInViewportAsync(new() { Ratio = 1 });
        await Assertions.Expect(status).ToBeInViewportAsync(new() { Ratio = .99f });
        await Assertions.Expect(submit).ToHaveAccessibleDescriptionAsync(await status.InnerTextAsync());
        await Assertions.Expect(entry).ToHaveValueAsync("13");
        // A short keyboard viewport still stacks the portrait on narrow phones.
        if (width >= 560 && width > height)
            await Assertions.Expect(page.Locator("#athlete-profile .portrait-wrapper")).ToBeInViewportAsync(new() { Ratio = 1 });

        await page.EvaluateAsync(OpenGuessModeScript, new { imageId = ProfileImageB, slug = "stage-next-test", showSkipAll = true });
        await Assertions.Expect(slider).ToBeFocusedAsync();
        await Assertions.Expect(slider).ToBeInViewportAsync(new() { Ratio = 1 });
        await Assertions.Expect(entry).ToHaveValueAsync("");
        await Assertions.Expect(submit).ToBeDisabledAsync();
        await Assertions.Expect(submit).ToHaveAccessibleDescriptionAsync("");
        await page.Keyboard.PressAsync("ArrowRight");
        await Assertions.Expect(entry).ToHaveValueAsync("1");
        await Assertions.Expect(page.Locator("#gmaBubble")).ToBeInViewportAsync(new() { Ratio = 1 });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GuessStage_FitsTheWholeGameInsideTheDialog(bool phone)
    {
        (int Width, int Height)[] sizes = phone
            ? [(390, 844), (320, 640)]
            : [(1920, 1080), (1440, 900), (1366, 768), (1280, 720), (1024, 768), (768, 1024)];
        await using var context = await Browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = App.BaseAddress.ToString(),
            Locale = "en-US",
            ReducedMotion = ReducedMotion.Reduce,
            IsMobile = phone,
            HasTouch = phone,
            ViewportSize = new() { Width = sizes[0].Width, Height = sizes[0].Height }
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync("() => document.getElementById('gmaRange') && typeof updateYourGuess === 'function'");
        await page.EvaluateAsync(OpenGuessModeScript, new { imageId = ProfileImageA, slug = "stage-fit-test", showSkipAll = true });
        await page.WaitForFunctionAsync("() => document.getElementById('gmaRange')?.getBoundingClientRect().width > 0");

        await Assert.AllAsync(sizes, async size =>
        {
            await page.SetViewportSizeAndWaitForLayoutAsync(size.Width, size.Height);
            await AssertStageFitsAsync(page);
        });
    }

    private static async Task AssertStageFitsAsync(IPage page)
    {
        var stage = await page.EvaluateAsync<JsonElement>(
            """
            () => {
                const rect = element => element.getBoundingClientRect();
                const modalContent = document.querySelector('#detailsModal .modal-content');
                const modal = rect(modalContent);
                const card = rect(document.getElementById('guessAgeContainer'));
                const portrait = rect(document.querySelector('#athlete-profile .portrait-wrapper'));
                const slider = rect(document.querySelector('#guessAgeContainer .gma-slider-wrap'));
                const range = rect(document.getElementById('gmaRange'));
                const actions = rect(document.querySelector('#guessAgeContainer .gma-actions'));
                const buttons = [...document.querySelectorAll('#guessAgeContainer .gma-btn')].map(rect);
                return {
                    scrollOverflow: modalContent.scrollHeight - modalContent.clientHeight,
                    pageOverflow: document.documentElement.scrollWidth - document.documentElement.clientWidth,
                    buttonCount: buttons.length,
                    buttonsInside: buttons.every(button => button.width > 0
                        && button.top >= modal.top - 0.5
                        && button.bottom <= modal.bottom + 0.5
                        && button.bottom <= window.innerHeight + 0.5
                        && button.left >= modal.left - 0.5
                        && button.right <= modal.right + 0.5),
                    cardInside: card.bottom <= modal.bottom + 0.5,
                    minButtonHeight: Math.min(...buttons.map(button => button.height)),
                    maxButtonHeight: Math.max(...buttons.map(button => button.height)),
                    rangeHeight: range.height,
                    sliderWidth: slider.width,
                    actionsWidth: actions.width,
                    portraitWidth: portrait.width,
                    portraitHeight: portrait.height,
                    portraitDock: portrait.bottom - card.top,
                    portraitTop: portrait.top - modal.top
                };
            }
            """);

        Assert.True(stage.GetProperty("scrollOverflow").GetDouble() <= 1, $"Dialog scrolls by {stage}");
        Assert.InRange(stage.GetProperty("pageOverflow").GetDouble(), -0.5, 0.5);
        Assert.Equal(3, stage.GetProperty("buttonCount").GetInt32());
        Assert.True(stage.GetProperty("buttonsInside").GetBoolean(), $"A game button is cut off: {stage}");
        Assert.True(stage.GetProperty("cardInside").GetBoolean(), $"The game card is cut off: {stage}");

        // Skip, Skip all and Submit are one row of equal pills at least as tall as the track.
        var minButtonHeight = stage.GetProperty("minButtonHeight").GetDouble();
        Assert.InRange(stage.GetProperty("maxButtonHeight").GetDouble() - minButtonHeight, 0, 0.5);
        Assert.True(minButtonHeight >= 44, $"Buttons are too small: {stage}");
        Assert.True(minButtonHeight >= stage.GetProperty("rangeHeight").GetDouble(), $"Buttons are smaller than the slider: {stage}");
        Assert.True(
            stage.GetProperty("actionsWidth").GetDouble() >= stage.GetProperty("sliderWidth").GetDouble() - 1,
            $"The button row does not span the slider: {stage}");

        // The portrait stays round, clear of the close button, and docks onto the card's top edge.
        Assert.InRange(stage.GetProperty("portraitWidth").GetDouble() - stage.GetProperty("portraitHeight").GetDouble(), -0.5, 0.5);
        Assert.True(stage.GetProperty("portraitWidth").GetDouble() >= 90, $"The portrait collapsed: {stage}");
        Assert.True(stage.GetProperty("portraitTop").GetDouble() >= 40, $"The portrait can collide with the close button: {stage}");
        Assert.InRange(stage.GetProperty("portraitDock").GetDouble(), 12, 60);
    }

    [Fact]
    public async Task GuessStage_PayoffBannerTakesTheButtonSlotWithoutResizingTheCard()
    {
        await using var context = await Browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = App.BaseAddress.ToString(),
            Locale = "en-US",
            ViewportSize = new ViewportSize { Width = 1440, Height = 900 }
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.RouteAsync("**/api/Guess/athlete-age**", route => route.FulfillAsync(new RouteFulfillOptions
        {
            Status = 200,
            ContentType = "application/json",
            Body = """{"previousCrowdAge":50,"crowdAge":45,"crowdCount":2,"actualAge":44,"guessAccepted":true}"""
        }));
        var page = await context.NewPageAsync();
        await page.Clock.InstallAsync();
        await page.GotoAsync("/leaderboard", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync("() => document.getElementById('gmaRange') && typeof updateYourGuess === 'function'");
        await page.EvaluateAsync(OpenGuessModeScript, new { imageId = ProfileImageA, slug = "stage-payoff-test", showSkipAll = false });
        await page.Clock.RunForAsync(3000);
        await page.WaitForFunctionAsync(
            """
            () => document.querySelector('#guessAgeContainer')
                ?.getAnimations({ subtree: true })
                .every(animation => animation.playState === 'finished') === true
            """);
        await page.Locator("#gmaRange").EvaluateAsync(
            "range => { range.value = '40'; range.dispatchEvent(new Event('input', { bubbles: true })); }");

        const string geometryScript =
            """
            selector => {
                const card = document.getElementById('guessAgeContainer').getBoundingClientRect();
                const slot = document.querySelector(selector)?.getBoundingClientRect();
                return [card.top, card.height, slot ? slot.top + (slot.height / 2) : -1, slot ? slot.height : -1];
            }
            """;
        var before = await page.EvaluateAsync<double[]>(geometryScript, "#guessAgeContainer .gma-btn--primary");

        await PauseClockAsync(page);
        await page.Locator("#guessAgeContainer .gma-btn--primary").ClickAsync();
        await AdvanceRevealUntilAsync(page, "() => !!document.querySelector('.gma-pop-banner.show')");
        Assert.Contains("Actual age: 44.", await page.Locator("#gmaStatus").TextContentAsync());
        await page.GetByText("You beat the crowd!", new PageGetByTextOptions { Exact = true }).WaitForAsync();
        await page.WaitForFunctionAsync(
            """
            () => document.querySelector('.gma-pop-banner')?.getAnimations().every(animation => animation.playState === 'finished') === true
                && document.getElementById('guessAgeContainer').getAnimations().every(animation => animation.playState === 'finished')
            """);
        var after = await page.EvaluateAsync<double[]>(geometryScript, ".gma-pop-banner");

        Assert.InRange(after[0] - before[0], -1, 1);
        Assert.InRange(after[1] - before[1], -1, 1);
        Assert.InRange(after[2] - before[2], -2, 2);
        Assert.InRange(after[3] - before[3], -1, 1);
    }

    [Fact]
    public async Task GuessStage_ExitGlidesThePortraitIntoTheProfile()
    {
        await using var context = await Browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = App.BaseAddress.ToString(),
            Locale = "en-US",
            ViewportSize = new ViewportSize { Width = 1440, Height = 900 }
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync("() => document.getElementById('gmaRange') && typeof updateYourGuess === 'function'");
        await page.EvaluateAsync(OpenGuessModeScript, new { imageId = ProfileImageA, slug = "stage-exit-test", showSkipAll = false });
        await page.WaitForFunctionAsync(
            "() => getComputedStyle(document.querySelector('#guessAgeContainer .gma-actions')).opacity === '1'");

        var stagePortrait = await page.EvaluateAsync<double[]>(
            "() => { const r = document.querySelector('#athlete-profile .portrait-wrapper').getBoundingClientRect(); return [r.top, r.height]; }");
        await page.EvaluateAsync(
            """
            () => {
                const modalContent = document.querySelector('#detailsModal .modal-content');
                const portrait = document.querySelector('#athlete-profile .portrait-wrapper');
                window.__gmaStageExit = new Promise(resolve => {
                    new MutationObserver((_, observer) => {
                        if (modalContent.classList.contains('guess-mode')) return;
                        observer.disconnect();
                        const glide = portrait.getAnimations().find(animation =>
                            String(animation.effect?.getKeyframes()[0]?.transform || '').includes('translate'));
                        resolve({
                            gliding: Boolean(glide),
                            duration: Number(glide?.effect?.getTiming().duration || 0)
                        });
                    }).observe(modalContent, { attributes: true, attributeFilter: ['class'] });
                });
            }
            """);
        await page.EvaluateAsync(
            """
            () => {
                const card = document.getElementById('guessAgeContainer');
                const modalContent = document.querySelector('#detailsModal .modal-content');
                const portrait = document.querySelector('#athlete-profile .portrait-wrapper');
                const read = () => {
                    const rect = portrait.getBoundingClientRect();
                    return [rect.x, rect.y, rect.width, rect.height];
                };
                const start = read();
                window.__gmaPortraitDrift = { samples: 0, maximum: 0 };
                const sample = () => {
                    if (!modalContent.classList.contains('guess-mode')) return;
                    if (card.classList.contains('gma-done')) {
                        window.__gmaPortraitDrift.samples += 1;
                        window.__gmaPortraitDrift.maximum = Math.max(
                            window.__gmaPortraitDrift.maximum,
                            ...read().map((value, index) => Math.abs(value - start[index])));
                    }
                    requestAnimationFrame(sample);
                };
                requestAnimationFrame(sample);
            }
            """);
        await page.Locator("#guessAgeContainer .gma-btn--ghost:not(#gmaSkipAll)").ClickAsync();
        var exit = await page.EvaluateAsync<JsonElement>("() => window.__gmaStageExit");
        var drift = await page.EvaluateAsync<JsonElement>("() => window.__gmaPortraitDrift");

        // While the card steps back, the portrait holds still; it only moves once it glides.
        Assert.True(drift.GetProperty("samples").GetInt32() >= 1, $"No frame was sampled while the card left: {drift}");
        Assert.InRange(drift.GetProperty("maximum").GetDouble(), 0, 1);
        Assert.InRange(stagePortrait[1], 200, 400);
        Assert.True(exit.GetProperty("gliding").GetBoolean(), $"The portrait snapped into the profile: {exit}");
        Assert.InRange(exit.GetProperty("duration").GetDouble(), 250, 600);
    }
}
