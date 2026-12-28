using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed class AutocompleteInteractionBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData("/apply", "flag")]
    [InlineData("/edit-profile", "flagDisplayInput")]
    public async Task FlagSelection_ConsumesEnterWithoutAdvancingTheForm(string path, string id)
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await PrepareAsync(context, path);
        var input = page.Locator("#" + id);
        await input.FillAsync("United");
        await page.Locator("#" + id + "-autocomplete-list > div").First.WaitForAsync();
        var action = path == "/apply" ? "nextButton" : "submitButton";
        // Observe the real click handler without submitting an application.
        await page.EvaluateAsync("""
            id => {
                window.__autocompleteActionClicks = 0;
                document.getElementById(id).addEventListener('click', event => {
                    window.__autocompleteActionClicks++;
                    event.preventDefault();
                    event.stopImmediatePropagation();
                }, true);
            }
            """, action);

        await input.PressAsync("ArrowDown");
        // The keyboard can still own these keys just after compositionend.
        Assert.True(await input.EvaluateAsync<bool>("""
            input => ['ArrowDown', 'Enter'].every(key =>
                input.dispatchEvent(new KeyboardEvent('keydown', { key, keyCode: 229, bubbles: true, cancelable: true })))
            """));
        Assert.Equal("United", await input.InputValueAsync());
        Assert.Equal(0, await page.EvaluateAsync<int>("window.__autocompleteActionClicks"));

        // Holding Enter after choosing a flag must not activate the form shortcut.
        await page.Keyboard.DownAsync("Enter");
        await page.Keyboard.DownAsync("Enter");
        await page.Keyboard.UpAsync("Enter");

        Assert.Equal("United Kingdom", await input.InputValueAsync());
        Assert.Equal(0, await page.EvaluateAsync<int>("window.__autocompleteActionClicks"));
        Assert.Equal("false", await input.GetAttributeAsync("aria-expanded"));
        Assert.True(await input.EvaluateAsync<bool>("element => element === document.activeElement"));

        // Once the suggestion is accepted, a separate Enter may use the existing form shortcut.
        await input.PressAsync("Enter");
        Assert.Equal(1, await page.EvaluateAsync<int>("window.__autocompleteActionClicks"));
    }

    [Theory]
    [InlineData("/apply", "flag", "United")]
    [InlineData("/edit-profile", "flagDisplayInput", "United")]
    [InlineData("/select-athlete", "playAthleteInput", "Test")]
    [InlineData("/longevitymaxxing", "lmxSignupAthlete", "Test")]
    public async Task Suggestions_ExposeSelectionAndDismissWithoutChangingTheInput(string path, string id, string query)
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await PrepareAsync(context, path);
        var input = page.Locator("#" + id);
        await input.FillAsync(query);
        await page.Locator("#" + id + "-autocomplete-list").WaitForAsync();
        await input.PressAsync("ArrowDown");

        Assert.Equal("true", await input.GetAttributeAsync("aria-expanded"));
        Assert.Equal(id + "-autocomplete-list", await input.GetAttributeAsync("aria-controls"));
        var activeId = await input.GetAttributeAsync("aria-activedescendant");
        Assert.False(string.IsNullOrWhiteSpace(activeId));
        var active = page.Locator("#" + activeId);
        Assert.Equal("option", await active.GetAttributeAsync("role"));
        Assert.Equal("true", await active.GetAttributeAsync("aria-selected"));
        Assert.Equal(1, await page.Locator("#" + id + "-autocomplete-list [aria-selected='true']").CountAsync());

        await input.PressAsync("Escape");
        await AssertClosedAsync(page, input, id, query);
        await input.PressAsync("ArrowDown");
        await page.Locator("#" + id + "-autocomplete-list").WaitForAsync();
        await input.PressAsync("Tab");
        await AssertClosedAsync(page, input, id, query);
        Assert.False(await input.EvaluateAsync<bool>("element => element === document.activeElement"));
    }

    [Theory]
    [InlineData("/apply", "flag", 390, 844)]
    [InlineData("/apply", "flag", 1280, 844)]
    [InlineData("/edit-profile", "flagDisplayInput", 390, 400)]
    public async Task FlagKeyboardNavigation_KeepsTheActiveSuggestionInsideThePopup(string path, string id, int width, int height)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            ReducedMotion = ReducedMotion.Reduce
        });
        var page = await PrepareAsync(context, path);
        var input = page.Locator("#" + id);
        await input.FillAsync("");
        await input.FocusAsync();
        var list = page.Locator("#" + id + "-autocomplete-list");
        await list.WaitForAsync();
        if (width < 600)
        {
            // The form can scroll under the dock while the field still has focus.
            await page.EvaluateAsync("() => window.scrollTo({ top: 0, behavior: 'instant' })");
            Assert.True(await page.Locator(".flow-action-stack--docked > .back-button").EvaluateAsync<bool>("""
                button => {
                    const rect = button.getBoundingClientRect();
                    return button.contains(document.elementFromPoint(rect.x + rect.width / 2, rect.y + rect.height / 2));
                }
                """));
        }
        for (var index = 0; index < 12; index++) await input.PressAsync("ArrowDown");
        await AssertPopupFitsAsync(list);

        var activeId = await input.GetAttributeAsync("aria-activedescendant");
        Assert.NotNull(activeId);
        var activeBox = await page.Locator("#" + activeId).BoundingBoxAsync();
        var listBox = await list.BoundingBoxAsync();
        Assert.NotNull(activeBox);
        Assert.NotNull(listBox);
        Assert.True(activeBox.Y >= listBox.Y && activeBox.Y + activeBox.Height <= listBox.Y + listBox.Height,
            "Keyboard selection moved outside the visible suggestion list.");
        Assert.InRange(activeBox.Y, 0, height - activeBox.Height);

        // Narrowing a deeply scrolled list must not leave the old selection's scroll range.
        await input.FillAsync("United");
        await Assertions.Expect(list.GetByRole(AriaRole.Option)).ToHaveCountAsync(2);
        await Assertions.Expect(list.GetByRole(AriaRole.Option).First).ToBeInViewportAsync(new() { Ratio = 1 });
        Assert.True(await list.EvaluateAsync<bool>("el => el.scrollTop === 0 && el.scrollHeight <= el.clientHeight"));
    }

    [Theory]
    [InlineData(1440, 900)]
    [InlineData(390, 844)]
    public async Task ApplyFlagSuggestions_RemainClickableBeyondTheStageCard(int width, int height)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            ReducedMotion = ReducedMotion.Reduce,
            IsMobile = width < 600,
            HasTouch = width < 600
        });
        var page = await PrepareAsync(context, "/apply");
        await page.EvaluateAsync("async () => { await document.fonts.ready; window.LwcFlowActionDock?.refreshNow(); await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))); }");
        var input = page.Locator("#flag");
        await input.FillAsync("");
        await input.FocusAsync();
        var list = page.Locator("#flag-autocomplete-list");
        await list.WaitForAsync();
        await AssertPopupFitsAsync(list);

        // Bounds alone still pass when an ancestor clips the popup's painted, clickable area.
        var obscuredOptions = await list.EvaluateAsync<string[]>(
            """
            popup => {
                const bounds = popup.getBoundingClientRect();
                return Array.from(popup.querySelectorAll(':scope > [role="option"]')).filter(option => {
                    const rect = option.getBoundingClientRect();
                    const top = Math.max(rect.top, bounds.top + popup.clientTop);
                    const bottom = Math.min(rect.bottom, bounds.bottom - 4);
                    if (bottom - top < 8) return false;
                    const hit = document.elementFromPoint(rect.left + rect.width / 2, (top + bottom) / 2);
                    return !hit || !option.contains(hit);
                }).map(option => option.textContent.trim());
            }
            """);
        Assert.Empty(obscuredOptions);

        var option = list.GetByRole(AriaRole.Option).Nth(3);
        var selectedFlag = await option.Locator(".lwc-flag-name").InnerTextAsync();
        await option.ClickAsync();
        Assert.Equal(selectedFlag, await input.InputValueAsync());
        Assert.Equal("false", await input.GetAttributeAsync("aria-expanded"));
    }

    [Theory]
    [InlineData("/apply", "flag")]
    [InlineData("/edit-profile", "flagDisplayInput")]
    public async Task FreeformFlags_AllowEmptyResultsAndArrowKeysWithoutErrors(string path, string id)
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await PrepareAsync(context, path);
        var errors = new List<string>();
        page.PageError += (_, error) => errors.Add(error);
        var input = page.Locator("#" + id);
        await input.FillAsync("Cyberspace");
        await input.PressAsync("ArrowDown");
        await input.PressAsync("ArrowUp");
        await input.PressAsync("Tab");

        Assert.Empty(errors);
        Assert.Equal("Cyberspace", await input.InputValueAsync());
        Assert.Equal(0, await page.Locator("#" + id + "-autocomplete-list").CountAsync());
    }

    [Theory]
    [InlineData("/apply", "flag", false)]
    [InlineData("/apply", "flag", true)]
    [InlineData("/edit-profile", "flagDisplayInput", false)]
    [InlineData("/edit-profile", "flagDisplayInput", true)]
    public async Task FlagPopup_FitsAboveTheActionBarAndAcceptsTouchSelection(string path, string id, bool dark)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 320, Height = 720 },
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light,
            ReducedMotion = ReducedMotion.Reduce,
            IsMobile = true,
            HasTouch = true
        });
        var page = await PrepareAsync(context, path);
        var input = page.Locator("#" + id);
        await input.FillAsync("United");
        var list = page.Locator("#" + id + "-autocomplete-list");
        await list.WaitForAsync();
        await AssertPopupFitsAsync(list);

        // The viewport changes while the popup is open, as it does around a mobile keyboard.
        await page.SetViewportSizeAsync(320, 440);
        await input.ScrollIntoViewIfNeededAsync();
        await page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
        await AssertPopupFitsAsync(list);
        await list.GetByRole(AriaRole.Option, new() { Name = "United Kingdom" }).TapAsync();
        Assert.Equal("United Kingdom", await input.InputValueAsync());
        Assert.Equal("false", await input.GetAttributeAsync("aria-expanded"));
        Assert.Equal(0, await list.CountAsync());
        Assert.False(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth > innerWidth"));
    }

    [Theory]
    [InlineData("/apply", "flag")]
    [InlineData("/edit-profile", "flagDisplayInput")]
    public async Task FlagPopup_RefitsWhenActionsDockWithoutResizingTheViewport(string path, string id)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 320, Height = 640 },
            ReducedMotion = ReducedMotion.Reduce,
            IsMobile = true,
            HasTouch = true
        });
        var page = await PrepareAsync(context, path);
        await page.WaitForFunctionAsync("() => !!window.LwcFlowActionDock && !document.documentElement.hasAttribute('data-initial-view')");
        await page.EvaluateAsync("""
            () => {
                document.querySelectorAll('[data-flow-dock]').forEach(actions => actions.dataset.flowDock = 'off');
                window.LwcFlowActionDock.refreshNow();
            }
            """);
        var input = page.Locator("#" + id);
        await input.FillAsync("United");
        var list = page.Locator("#" + id + "-autocomplete-list");
        await list.WaitForAsync();
        await input.EvaluateAsync("""
            input => new Promise(resolve => {
                const popup = document.getElementById(input.id + '-autocomplete-list');
                const viewport = visualViewport;
                const bottom = (viewport?.offsetTop ?? 0) + (viewport?.height ?? innerHeight);
                const wantedBottom = bottom - popup.getBoundingClientRect().height - 24;
                window.scrollBy({top: input.getBoundingClientRect().bottom - wantedBottom, behavior:'instant'});
                requestAnimationFrame(() => requestAnimationFrame(resolve));
            })
            """);
        await AssertPopupFitsAsync(list);
        await page.EvaluateAsync("""
            () => new Promise((resolve, reject) => {
                const actions = Array.from(document.querySelectorAll('[data-flow-dock]'))
                    .find(element => element.getBoundingClientRect().height > 0);
                if (!actions) { reject(new Error('No visible action stack')); return; }
                const resized = new ResizeObserver(() => requestAnimationFrame(() => {
                    resized.disconnect();
                    resolve();
                }));
                resized.observe(actions, {box:'border-box'});
                document.querySelectorAll('[data-flow-dock]').forEach(element => element.dataset.flowDock = 'always');
                window.LwcFlowActionDock.refreshNow();
            })
            """);
        await Assertions.Expect(page.Locator(".flow-action-stack--docked")).ToBeVisibleAsync();
        await AssertPopupFitsAsync(list);
        await list.GetByRole(AriaRole.Option, new() { Name = "United Kingdom" }).TapAsync();
        Assert.Equal("United Kingdom", await input.InputValueAsync());
        Assert.Equal("false", await input.GetAttributeAsync("aria-expanded"));
    }

    private static async Task AssertPopupFitsAsync(ILocator list)
    {
        var geometry = await list.EvaluateAsync<double[]>("""
            popup => {
                const bounds = popup.getBoundingClientRect();
                const viewport = visualViewport;
                const top = viewport?.offsetTop ?? 0;
                const bottom = top + (viewport?.height ?? innerHeight);
                const dock = document.querySelector('.flow-action-stack--docked')?.getBoundingClientRect();
                return [bounds.top, bounds.bottom, top, dock && dock.height > 0 && dock.top > top ? Math.min(bottom, dock.top) : bottom];
            }
            """);
        Assert.True(geometry[0] >= geometry[2] && geometry[1] <= geometry[3],
            $"Flag suggestions overlap the viewport edge or action bar: {geometry[0]}–{geometry[1]}; available {geometry[2]}–{geometry[3]}.");
    }

    [Theory]
    [InlineData(320)]
    [InlineData(1280)]
    public async Task ChallengeSuggestions_KeepFollowingFieldsAndSignupReachable(int width)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 },
            ReducedMotion = ReducedMotion.Reduce
        });
        var page = await PrepareAsync(context, "/longevitymaxxing");
        var input = page.Locator("#lmxSignupAthlete");
        await input.FillAsync("Test");
        var list = page.Locator("#lmxSignupAthlete-autocomplete-list");
        await list.WaitForAsync();
        var listBox = await list.BoundingBoxAsync();
        var timeZoneBox = await page.Locator("#lmxSignupTimeZoneButton").BoundingBoxAsync();
        var signupBox = await page.Locator("#lmxSignupForm button[type='submit']").BoundingBoxAsync();
        Assert.NotNull(listBox);
        Assert.NotNull(timeZoneBox);
        Assert.NotNull(signupBox);
        Assert.True(listBox.Y + listBox.Height <= timeZoneBox.Y,
            "Athlete suggestions cover the following timezone field.");
        Assert.True(listBox.Y + listBox.Height <= signupBox.Y,
            "Athlete suggestions cover the signup action.");
        await list.GetByRole(AriaRole.Option, new() { Name = "Test Athlete One test-one" }).ClickAsync();
        Assert.Equal("test-one", await input.GetAttributeAsync("data-athlete-slug"));
        Assert.Equal(0, await list.CountAsync());
    }

    [Fact]
    public async Task ProfilePicture_LoadingAfterAnEditDoesNotMoveFieldsBehindTheActionBar()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 },
            ReducedMotion = ReducedMotion.Reduce
        });
        var releasePicture = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pictureRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/assets/content-images/play-athlete-placeholder.webp*", async route =>
        {
            pictureRequested.TrySetResult();
            await releasePicture.Task;
            await route.ContinueAsync();
        });
        try
        {
            var page = await PrepareAsync(context, "/edit-profile");
            await pictureRequested.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var picture = page.Locator(".edit-profile-visual .illustration");
            var before = await picture.BoundingBoxAsync();
            Assert.NotNull(before);
            await page.Locator("#personalLinkInput").FillAsync("https://example.test/new-profile");
            await page.Locator("#personalLinkInput").PressAsync("Tab");
            await page.EvaluateAsync("() => window.LwcFlowActionDock.refreshNow()");
            releasePicture.TrySetResult();
            await picture.EvaluateAsync("image => image.decode()");
            await page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
            var after = await picture.BoundingBoxAsync();
            Assert.NotNull(after);
            Assert.InRange(Math.Abs(after.Height - before.Height), 0, 1);
            var why = await page.Locator("#whyDisplayInput").BoundingBoxAsync();
            var actions = await page.Locator(".edit-profile-actions").BoundingBoxAsync();
            Assert.NotNull(why);
            Assert.NotNull(actions);
            Assert.True(why.Y + why.Height <= actions.Y, "The loaded portrait pushed profile fields behind the action bar.");
        }
        finally
        {
            releasePicture.TrySetResult();
        }
    }

    private static async Task AssertClosedAsync(IPage page, ILocator input, string id, string value)
    {
        Assert.Equal(0, await page.Locator("#" + id + "-autocomplete-list").CountAsync());
        Assert.Equal("false", await input.GetAttributeAsync("aria-expanded"));
        Assert.Null(await input.GetAttributeAsync("aria-activedescendant"));
        Assert.Equal(value, await input.InputValueAsync());
    }

    [Theory]
    [InlineData("/select-athlete", "**/api/data/athletes", "#playAthleteInput", "#playAthleteInput")]
    [InlineData("/edit-profile", "**/api/data/flags", "#flagDisplayInput", "#personalLinkInput")]
    [InlineData("/longevitymaxxing", "**/api/data/athletes", "#lmxSignupAthlete", "#lmxSignupTimeZoneButton")]
    public async Task LateSuggestionsDoNotTakeThePressedField(string path, string endpoint, string search, string target)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, HasTouch = true, IsMobile = true,
            ReducedMotion = ReducedMotion.Reduce
        });
        await ConfigureDirectoryAsync(context, path);
        var page = await context.NewPageAsync();
        var pending = new TaskCompletionSource<IRoute>(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync(endpoint, route => pending.TrySetResult(route));
        await page.GotoAsync(path, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        if (path == "/longevitymaxxing")
            await page.Locator(".lmx-identity-options label").Filter(new() { HasText = "Yes" }).ClickAsync();
        var request = await pending.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var input = page.Locator(search);
        if (path == "/edit-profile") await Assertions.Expect(input).ToHaveValueAsync("Hungary");
        await input.FillAsync("a");
        await input.EvaluateAsync("""
            async el => {
                await document.fonts.ready;
                el.scrollIntoView({block: 'center', behavior: 'instant'});
            }
            """);
        var field = page.Locator(target);
        await field.EvaluateAsync("el => el.addEventListener('click', () => window.fieldClicked = true, {once:true})");
        await PhoneKeyboardTapBrowserTests.TapDuringUpdateAsync(field, async () =>
        {
            var response = await page.RunAndWaitForResponseAsync(async () =>
            {
                if (path == "/edit-profile") await request.FallbackAsync();
                else await request.FulfillAsync(new()
                {
                    ContentType = "application/json",
                    Body = System.Text.Json.JsonSerializer.Serialize(Enumerable.Range(1, 6)
                        .Select(i => new { Name = $"Athlete {i}", AthleteSlug = $"athlete-{i}", Biomarkers = Array.Empty<object>() }))
                });
            }, endpoint);
            await response.FinishedAsync();
        });
        Assert.True(await page.EvaluateAsync<bool>("window.fieldClicked === true"));
        await Assertions.Expect(input).ToHaveValueAsync("a");
        if (path == "/longevitymaxxing")
        {
            await Assertions.Expect(page.Locator("#lmxSignupTimeZoneSearch")).ToBeVisibleAsync();
            return;
        }
        await Assertions.Expect(field).ToBeFocusedAsync();
        var option = page.Locator(search + "-autocomplete-list [role=option]").First;
        if (path == "/edit-profile")
        {
            await Assertions.Expect(page.Locator("#flagDisplayInputError")).ToHaveTextAsync("Flag must be at least 3 characters long.");
            await Assertions.Expect(option).ToBeHiddenAsync();
            await input.FillAsync("United");
            await Assertions.Expect(page.Locator("#flagDisplayInputError")).ToBeHiddenAsync();
        }
        await Assertions.Expect(option).ToBeVisibleAsync();
    }

    private static async Task ConfigureDirectoryAsync(IBrowserContext context, string path)
    {
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.RouteAsync("**/api/data/flags", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = """["Argentina","Australia","Austria","Belgium","Brazil","Canada","Denmark","Estonia","France","Germany","Hungary","India","Italy","Japan","Liberland","United Kingdom","United States"]"""
        }));
        await context.RouteAsync("**/api/data/athletes", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = """[{"Name":"Test Athlete One","AthleteSlug":"test-one","Biomarkers":[]},{"Name":"Test Athlete Two","AthleteSlug":"test-two","Biomarkers":[]}]"""
        }));
        await context.AddInitScriptAsync("localStorage.setItem('gmaSkipAll','true')");
        if (path == "/edit-profile")
        {
            await context.AddInitScriptAsync("""
                const athlete = {Name:'Browser Test Athlete',DisplayName:'Browser Test Athlete',Division:'Open',Flag:'Hungary',
                    DateOfBirth:{Year:1980,Month:5,Day:20},PersonalLink:'https://example.test',MediaContact:'preview@example.test',
                    Why:'A longer, healthier life.',ProfilePic:'/assets/content-images/play-athlete-placeholder.webp',Biomarkers:[]};
                sessionStorage.setItem('selectedAthlete',JSON.stringify(athlete));
                localStorage.setItem('selectedAthleteName',athlete.Name);
                localStorage.setItem('hasApplication','true');
                """);
        }
    }

    internal static async Task<IPage> PrepareAsync(IBrowserContext context, string path)
    {
        await ConfigureDirectoryAsync(context, path);
        var page = await context.NewPageAsync();
        await page.GotoAsync(path, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        if (path == "/apply")
        {
            await page.WaitForFunctionAsync("() => document.getElementById('flag')?.hasAttribute('data-keydown-listener')");
            await page.Locator("#name").FillAsync("New Test Applicant");
            await page.Locator("#division").SelectOptionAsync("Open");
        }
        if (path == "/edit-profile")
        {
            await page.WaitForFunctionAsync("() => document.getElementById('flagDisplayInput')?.value === 'Hungary'");
            // Wait for the directory request as well as the prefilled profile.
            await page.Locator("#flagDisplayInput").FillAsync("United");
            await page.Locator("#flagDisplayInput-autocomplete-list > div").First.WaitForAsync();
        }
        if (path == "/longevitymaxxing")
            await page.Locator(".lmx-identity-options label").Filter(new() { HasText = "Yes" }).ClickAsync();
        return page;
    }
}
