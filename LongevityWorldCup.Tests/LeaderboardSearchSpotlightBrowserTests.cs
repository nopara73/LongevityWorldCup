using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadC)]
public sealed class LeaderboardSearchSpotlightBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    private const string Rows = ".leaderboard tbody tr[data-athlete-name]";

    [Fact]
    public async Task WaitingApplicant_NamesakesKeepSeparateOptionsUntilTheSubmittedPortraitAppears()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        var published = false;
        var submitted = new string('a', 64);
        await page.RouteAsync("**/api/data/athletes/selected?portrait=" + submitted, route => route.FulfillAsync(new()
        {
            Json = published ? new[] { new { Name = "Alex North", ProfileImageId = submitted } } : []
        }));
        await page.RouteAsync("**/api/data/athletes", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = System.Text.Json.JsonSerializer.Serialize(new[] { new { Name = "Alex North", ProfileImageId = new string(published ? 'a' : 'b', 64) } })
        }));
        await page.GotoAsync("/play");
        await page.WaitForFunctionAsync("() => !!window.LwcApplicationWait");
        await page.EvaluateAsync("""
            () => {
                localStorage.hasApplication = 'true';
                window.LwcApplicationWait.remember('Alex North', null, null, { profileImageId: 'a'.repeat(64) });
            }
            """);
        await page.GotoAsync("/select-athlete");
        var input = page.Locator("#playAthleteInput");
        await input.FillAsync("Alex No");
        var options = page.Locator("[role=listbox] [role=option]");
        await Assertions.Expect(options).ToHaveCountAsync(2);
        await page.EvaluateAsync("() => window.choices = [...document.querySelectorAll('[role=listbox] [role=option]')]");
        await input.PressSequentiallyAsync("rth");
        await input.PressAsync("Enter");
        await Assertions.Expect(options).ToHaveCountAsync(2);
        Assert.True(await options.EvaluateAllAsync<bool>("items => items.every((el, i) => el === window.choices[i])"));
        Assert.Null(await page.EvaluateAsync<string?>("localStorage.getItem('selectedAthleteName')"));
        await Assertions.Expect(page.Locator("#playConfirmAthleteBtn")).ToBeDisabledAsync();
        await input.PressAsync("ArrowDown");
        await input.PressAsync("Enter");
        await page.WaitForURLAsync("**/review?from=waiting-application");
        published = true;
        await page.GotoAsync("/play");
        await Assertions.Expect(page.Locator(".play-crest-step .fa-trophy")).ToBeVisibleAsync();
        Assert.Null(await page.EvaluateAsync<string?>("localStorage.getItem('applicationInReview')"));
        Assert.Equal("Alex North", await page.EvaluateAsync<string>("localStorage.selectedAthleteName"));
    }

    [Theory]
    [InlineData(390, 844)]
    [InlineData(1440, 900)]
    public async Task WaitingApplicant_EnlargedPickerAndReviewFitWithoutClipping(int width, int height)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.AddInitScriptAsync("document.addEventListener('DOMContentLoaded', () => document.documentElement.style.fontSize = '200%')");
        await page.GotoAsync("/select-athlete");
        await page.WaitForFunctionAsync("() => !!window.LwcApplicationWait");
        await page.EvaluateAsync("() => window.LwcApplicationWait.remember('Lina Fox', null, 'Italy')");
        var input = page.Locator("#playAthleteInput");
        await input.FillAsync("Lina Fox");
        var option = page.Locator(".athlete-option--waiting[role=option]");
        await Assertions.Expect(option).ToBeVisibleAsync();
        await page.EvaluateAsync("async () => { await document.fonts.ready; }");
        const string fits = "el => el.scrollWidth <= el.clientWidth + 1 && el.scrollHeight <= el.clientHeight + 1";
        Assert.True(await input.EvaluateAsync<bool>(fits));
        Assert.True(await option.EvaluateAsync<bool>(fits));
        Assert.True(await page.Locator(".athlete-suggestions[role=listbox]").EvaluateAsync<bool>(fits));
        await option.ClickAsync();
        var title = page.Locator("#appReviewTitle");
        await Assertions.Expect(title).ToBeVisibleAsync();
        await page.EvaluateAsync("async () => { await document.fonts.ready; }");
        Assert.True(await title.EvaluateAsync<bool>(fits));
    }

    [Fact]
    public async Task WaitingApplicant_UsesOnlyThePairedCheckoutAcrossReloads()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard");
        await page.WaitForFunctionAsync("() => window.LwcApplicationWait && document.querySelector('tr[data-athlete-name]')");
        await page.EvaluateAsync("""
            () => {
                const put = (storage, key, invoiceId, waitId) => storage.setItem(key, JSON.stringify({
                    submissionType: 'application', submissionId: 'server-' + invoiceId,
                    applicantName: 'Waiting Athlete', accountEmail: invoiceId + '@example.test', invoiceId, waitId
                }));
                const stale = window.LwcApplicationWait.remember('Waiting Athlete', null, null);
                put(sessionStorage, 'pendingPaymentInvoice', 'stale', stale);
                const current = window.LwcApplicationWait.remember('Waiting Athlete', null, null);
                put(localStorage, 'pendingPaymentInvoicePersistent', 'current', current);
            }
            """);
        Assert.DoesNotContain("submissionId", await page.EvaluateAsync<string>("localStorage.getItem('applicationInReview')"));
        await page.RouteAsync("**/api/application/payment-status", route => route.FulfillAsync(new()
        {
            ContentType = "application/json", Body = """{"success":true,"checkedInvoice":true,"isPaid":false,"status":"new"}"""
        }));
        for (var visit = 0; visit < 2; visit++)
        {
            var poll = page.WaitForRequestAsync("**/api/application/payment-status");
            if (visit == 0) await page.GotoAsync("/review?from=waiting-application");
            else await page.ReloadAsync();
            Assert.Equal("""{"invoiceId":"current"}""", (await poll).PostData);
            await Assertions.Expect(page.Locator("#contactEmailPlaceholder")).ToHaveTextAsync("current@example.test");
            Assert.Contains("server-stale", await page.EvaluateAsync<string>("sessionStorage.getItem('pendingPaymentInvoice')"));
            Assert.DoesNotContain("server-current", await page.EvaluateAsync<string>("JSON.stringify(history.state)"));
        }
    }

    [Theory]
    [InlineData(390, true)]
    [InlineData(1440, false)]
    public async Task WaitingApplicant_CanFindTheirOwnReviewAfterAnotherSubmission(int width, bool revise)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard");
        await page.WaitForFunctionAsync("() => window.LwcApplicationWait && document.querySelector('tr[data-athlete-name]')");
        await page.EvaluateAsync("""
            () => {
                window.LwcApplicationWait.remember('Zzx Pending', null, null, { contact: 'applicant@example.test' });
                localStorage.setItem('contactEmailFor:Zzx Pending', 'namesake@example.test');
                sessionStorage.setItem('reviewSubmission', JSON.stringify({kind:'result', id:'result-2'}));
                sessionStorage.setItem('contactEmail', 'result@example.test');
            }
            """);
        var search = page.Locator("#athleteSearch");
        var row = page.Locator(".leaderboard-waiting-row .athlete-name");
        await search.FillAsync("Zzx Pend");
        await Assertions.Expect(row).ToBeVisibleAsync();
        var count = page.Locator("#leaderboardResultCount");
        await Assertions.Expect(count).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator(Rows + ":visible")).ToHaveCountAsync(0);
        await row.EvaluateAsync("el => window.waitingLink = el");
        await search.PressSequentiallyAsync("ing");
        await Assertions.Expect(page.Locator("[data-chip-key=search]")).ToContainTextAsync("Zzx Pending");
        await page.EmulateMediaAsync(new() { Media = Media.Print });
        await Assertions.Expect(row).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("[data-chip-key=search]")).ToBeHiddenAsync();
        await page.EmulateMediaAsync(new() { Media = Media.Screen });
        await Assertions.Expect(row).ToBeVisibleAsync();
        await Assertions.Expect(search).ToHaveValueAsync("Zzx Pending");
        Assert.True(await row.EvaluateAsync<bool>("el => el === window.waitingLink"));
        if (revise)
        {
            await search.FillAsync("Zzx Pendingx");
            await Assertions.Expect(count).ToBeVisibleAsync();
            await Assertions.Expect(count).ToHaveTextAsync("0 athletes");
            await Assertions.Expect(page.Locator(".no-results-empty-state")).ToBeVisibleAsync();
            await search.PressAsync("Backspace");
            await Assertions.Expect(row).ToBeVisibleAsync();
        }
        await Assertions.Expect(count).ToBeHiddenAsync();
        await row.ClickAsync();
        var panel = page.Locator(".application-review-panel");
        await Assertions.Expect(panel).ToHaveAttributeAsync("data-review-kind", "application");
        await Assertions.Expect(page.Locator("#contactEmailPlaceholder")).ToHaveTextAsync("applicant@example.test");
        await page.ReloadAsync();
        await Assertions.Expect(page.Locator("#contactEmailPlaceholder")).ToHaveTextAsync("applicant@example.test");
        Assert.DoesNotContain("example.test", page.Url);
        Assert.DoesNotContain("example.test", await page.EvaluateAsync<string>("JSON.stringify(history.state)"));
        await page.GotoAsync("/review");
        await Assertions.Expect(panel).ToHaveAttributeAsync("data-review-kind", "result");
        await Assertions.Expect(page.Locator("#contactEmailPlaceholder")).ToHaveTextAsync("result@example.test");
    }

    [Theory]
    [InlineData(390)]
    [InlineData(1440)]
    public async Task Typing_KeepsMatchingReasonButtonsAndAnimations_WhileUpdatingTheirEvidence(int width)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 }, ReducedMotion = ReducedMotion.NoPreference,
            HasTouch = width == 390
        });
        await RouteAthleteFixtureAsync(context, athletes =>
        {
            var keith = athletes.First(a => a!["Name"]!.GetValue<string>() == "Keith Blondin")!;
            keith["Flag"] = "United States";
            keith["Why"] = "Marathon training";
        });
        var page = await OpenAsync(context, "unit");
        // Keep this animation active while checking identity, independent of machine speed.
        await page.AddStyleTagAsync(new() { Content = ".search-reason { animation-duration: 30s !important; }" });
        var row = page.Locator(Rows + "[data-athlete-name='Keith Blondin']");
        var flag = row.Locator(".search-reason--flag");
        await flag.EvaluateAsync("""
            chip => {
                window.keptReason = chip;
                window.keptAnimation = chip.getAnimations()[0];
                window.renderedSearch = '';
                document.addEventListener('lwc:standings-ready', () => renderedSearch = document.querySelector('#athleteSearch').value);
            }
            """);
        var search = page.Locator("#athleteSearch");
        await search.FillAsync("unite");
        await page.WaitForFunctionAsync("() => renderedSearch === 'unite'");
        Assert.True(await flag.EvaluateAsync<bool>("chip => chip === keptReason && keptAnimation && chip.getAnimations().includes(keptAnimation)"));
        await flag.FocusAsync();
        await flag.PressAsync("Enter");
        await Assertions.Expect(page.Locator(".search-reason-popover .highlight")).ToHaveTextAsync("Unite");
        await page.Keyboard.PressAsync("Escape");

        await search.FillAsync("unite mar");
        await page.WaitForFunctionAsync("() => renderedSearch === 'unite mar'");
        Assert.Equal(new[] { "Flag match", "Motivation match" }, await row.Locator(".search-reason").EvaluateAllAsync<string[]>("chips => chips.map(chip => chip.getAttribute('aria-label'))"));
        Assert.True(await flag.EvaluateAsync<bool>("chip => chip === keptReason"));
        var why = row.Locator(".search-reason--why");
        await why.EvaluateAsync("chip => { window.keptWhy = chip; window.whyAnimation = chip.getAnimations()[0]; }");
        await search.FillAsync("mar");
        await page.WaitForFunctionAsync("() => renderedSearch === 'mar'");
        await Assertions.Expect(flag).ToHaveCountAsync(0);
        Assert.True(await why.EvaluateAsync<bool>("chip => chip === keptWhy && whyAnimation && chip.getAnimations().includes(whyAnimation)"));
        await search.FillAsync("");
        await Assertions.Expect(page.Locator(".search-reason, .is-search-hit, .is-search-value")).ToHaveCountAsync(0);
    }

    [Theory]
    [InlineData("siim lands", "Siim Land", "Siim", "Land")]
    [InlineData("lustgarden", "Michael Lustgarten, PhD", "Lustgarten")]
    [InlineData("matrin helstb", "Martin Helstáb", "Martin", "Helstáb")]
    public async Task MisspelledName_FindsTheAthleteAndLightsUpTheNameItWasReadAs(string query, string name, params string[] lit)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await OpenAsync(context, "");
        var search = page.Locator("#athleteSearch");
        var names = page.Locator(Rows + ":visible .athlete-name");
        await search.FillAsync(query);
        await Assertions.Expect(names).ToHaveTextAsync([name]);
        Assert.Equal(lit, await names.Locator(".highlight").AllTextContentsAsync());
        await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("search=" + query.Replace(" ", "\\+") + "$"));

        await search.FillAsync("qwerty nobody");
        await Assertions.Expect(names).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator(".no-results-empty-state")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task League_DoesNotOfferALookalikeForAnAthleteWhoCompetesElsewhere()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        await RouteAthleteFixtureAsync(context, athletes =>
        {
            athletes.First(a => a!["Name"]!.GetValue<string>() == "Valerie Orsoni")!["Name"] = "Siime Lind";
        });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/league/womens");
        await LoadedAsync(page);
        var names = page.Locator(Rows + ":visible .athlete-name");
        await page.Locator("#athleteSearch").FillAsync("siim lnd");
        await Assertions.Expect(names).ToHaveCountAsync(1);
        await page.Locator("#athleteSearch").FillAsync("siim land");
        await Assertions.Expect(names).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task ClearingHighlights_PreservesNamesThatHaveNoHighlight()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await OpenAsync(context, "mar");
        Assert.True(await page.Locator(".athlete-name .highlight").CountAsync() > 0);
        var changed = await page.EvaluateAsync<int>("""
            () => {
                const untouched = [...document.querySelectorAll('.athlete-name')]
                    .filter(name => !name.querySelector('.highlight'));
                if (!untouched.length) throw new Error('Expected unhighlighted athletes in fixture');
                const children = untouched.map(name => name.firstChild);
                const names = [...document.querySelectorAll('.athlete-name')].map(name => name.textContent);
                window.removeAllHighlights();
                if ([...document.querySelectorAll('.athlete-name')].some((name, i) => name.textContent !== names[i]))
                    throw new Error('Clearing highlights changed an athlete name');
                return untouched.filter((name, i) => name.firstChild !== children[i]).length;
            }
            """);
        Assert.Equal(0, changed);
        Assert.Equal(0, await page.Locator(".athlete-name .highlight").CountAsync());
    }

    [Theory]
    [InlineData(1440, 900, false)]
    [InlineData(390, 844, true)]
    [InlineData(320, 568, false)]
    [InlineData(768, 900, true)]
    [InlineData(844, 390, false)]
    [InlineData(195, 422, true)]
    public async Task Reason_DisclosesByKeyboardAndTouchWithoutOpeningProfile_AndFits(int width, int height, bool dark)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height }, HasTouch = true,
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await OpenAsync(context, "mar");
        var reason = page.Locator(Rows + "[data-athlete-name='Keith Blondin'] .search-reason--why");
        await Assertions.Expect(reason).ToHaveAttributeAsync("type", "button");
        await reason.ScrollIntoViewIfNeededAsync();
        await reason.FocusAsync();
        await reason.PressAsync("Enter");
        var panel = page.Locator(".search-reason-popover");
        await Assertions.Expect(panel).ToBeVisibleAsync();
        await Assertions.Expect(reason).ToHaveAttributeAsync("aria-expanded", "true");
        await Assertions.Expect(panel.Locator(".highlight")).ToContainTextAsync("mar");
        await AssertFitsAsync(page, panel);
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(panel).ToBeHiddenAsync();
        await Assertions.Expect(reason).ToBeFocusedAsync();
        await reason.TapAsync();
        await Assertions.Expect(panel).ToBeVisibleAsync();
        await AssertFitsAsync(page, panel);
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
        await page.Keyboard.PressAsync("Escape");
        await page.Locator("#athleteSearch").FillAsync("");
        await Assertions.Expect(page.Locator(".search-reason, .is-search-hit, .is-search-value")).ToHaveCountAsync(0);
        await Assertions.Expect(panel).ToBeHiddenAsync();
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
    }

    [Fact]
    public async Task Escape_DismissesSearchEvidenceBeforeTheOpenFilterDeck()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1440, Height = 900 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await OpenAsync(context, "mar");
        await page.Locator(".sidebar-toggle").ClickAsync();
        var reason = page.Locator(Rows + "[data-athlete-name='Keith Blondin'] .search-reason--why");
        await reason.FocusAsync();
        await reason.PressAsync("Enter");
        var panel = page.Locator(".search-reason-popover");
        await Assertions.Expect(panel).ToBeVisibleAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(panel).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator(".sidebar")).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("\\bexpanded\\b"));
        await Assertions.Expect(reason).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator(".sidebar-toggle")).ToHaveAttributeAsync("aria-expanded", "false");
    }

    [Fact]
    public async Task Ordering_PreservesReasonsAndRankMarks_AndFlagTeamsExplainMemberMatches()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await OpenAsync(context, "mar");
        await page.EvaluateAsync("window.savedReason = document.querySelector('[data-athlete-name=\"Keith Blondin\"] .search-reason--why')");
        await page.Locator("#leaderboardOrderToggle").ClickAsync();
        await page.Locator("#leaderboardOrderPrimary").SelectOptionAsync("age");
        Assert.True(await page.EvaluateAsync<bool>("savedReason.isConnected"));
        await page.Keyboard.PressAsync("Escape");
        await page.Locator("#athleteSearch").FillAsync("47");
        await Assertions.Expect(page.Locator(Rows + ":visible .rank.is-search-value").First).ToBeVisibleAsync();
        await page.GotoAsync("/leaderboard?group=flags&search=mar");
        await LoadedAsync(page);
        await Assertions.Expect(page.Locator(".flag-team[data-flag='Biomarker Optimizers'] .flag-team-name .highlight")).ToHaveTextAsync("mar");
        await Assertions.Expect(page.Locator("#flagLeaderboard .search-reason").First).ToBeVisibleAsync();
        await page.Locator("#flagLeaderboard .search-reason").First.ClickAsync();
        await Assertions.Expect(page.Locator(".search-reason-popover")).ToBeVisibleAsync();
        await AssertFitsAsync(page, page.Locator(".search-reason-popover"));
    }

    [Fact]
    public async Task FlagMemberEvidence_KeepsLongNamesInsideTheirLayoutAtEveryTextBreakpoint()
    {
        const string flag = "CounterintuitiveLongevityResearchCollective";
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        await RouteAthleteFixtureAsync(context, athletes =>
        {
            var keith = athletes.First(a => a!["Name"]!.GetValue<string>() == "Keith Blondin")!;
            keith["Flag"] = flag;
        });
        var page = await context.NewPageAsync();
        foreach (var (width, textPercent) in new[] { (320, 100), (390, 200), (195, 100) })
        {
            await page.SetViewportSizeAsync(width, 844);
            await NavigateAndSettleAsync(page, "/leaderboard?group=flags&search=blondin");
            await LoadedAsync(page);
            await page.EvaluateAsync("size => document.documentElement.style.fontSize = size + '%'", textPercent);
            var team = page.Locator($".flag-team[data-flag='{flag}']");
            var reason = team.Locator(".search-reason");
            await reason.EvaluateAsync("chip => window.previousMemberChip = chip");
            await page.Locator("#athleteSearch").FillAsync("blondi");
            await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("search=blondi(?:&|$)"));
            Assert.True(await reason.EvaluateAsync<bool>("chip => chip === window.previousMemberChip"));
            await reason.ScrollIntoViewIfNeededAsync();
            await Assertions.Expect(reason).ToBeVisibleAsync();
            var captureDir = Environment.GetEnvironmentVariable("LWC_SEARCH_CAPTURE_DIR");
            if (!string.IsNullOrEmpty(captureDir))
                await page.ScreenshotAsync(new() { Path = Path.Combine(captureDir, $"flag-layout-{width}-{textPercent}.png") });
            Assert.True(await team.EvaluateAsync<bool>("""
                team => {
                    const summary=team.querySelector('summary'), bounds=summary.getBoundingClientRect();
                    const title=team.querySelector('.flag-team-name > span:last-of-type').getBoundingClientRect();
                    const chip=team.querySelector('.search-reason').getBoundingClientRect();
                    return summary.scrollWidth<=summary.clientWidth && title.left>=bounds.left && title.right<=bounds.right
                        && chip.left>=title.left && chip.right<=title.right && chip.top>=title.top && chip.bottom<=title.bottom;
                }
                """), $"Flag title and disclosure must share the bounded name area at {width}px/{textPercent}% text.");
            await reason.ClickAsync();
            await Assertions.Expect(page.Locator(".search-reason-popover")).ToContainTextAsync("Keith Blondin");
            Assert.Null(await team.GetAttributeAsync("open"));
            await page.Keyboard.PressAsync("Escape");
            await page.Locator("#athleteSearch").FillAsync("");
            await Assertions.Expect(team.Locator(".flag-team-name > span:last-child")).ToHaveTextAsync(flag);
        }
    }

    [Fact]
    public async Task Badges_HighlightTheirOwnShape_AndHiddenBadgesRemainExplainableOnPhone()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = 1440, Height = 900 }, ReducedMotion = ReducedMotion.Reduce });
        await RouteAthleteFixtureAsync(context, athletes =>
        {
            var michael = athletes.First(a => a!["Name"]!.GetValue<string>() == "Michael Lustgarten")!;
            michael["Badges"] = System.Text.Json.Nodes.JsonNode.Parse("""
                [{"BadgeLabel":"Best domain – liver","Place":1}]
                """);
        });
        var page = await OpenAsync(context, "liver");
        var badge = page.Locator(Rows + ":visible .badge-family-domain.is-search-hit").First;
        await Assertions.Expect(badge).ToBeVisibleAsync();
        Assert.Equal("0px", await badge.EvaluateAsync<string>("e => getComputedStyle(e).borderRadius"));
        Assert.Equal("3px", await badge.EvaluateAsync<string>("e => getComputedStyle(e, '::before').top"));
        await page.SetViewportSizeAsync(390, 844);
        var reason = page.Locator(Rows + ":visible .search-reason--badge").First;
        await Assertions.Expect(reason).ToBeVisibleAsync();
        await reason.ClickAsync();
        await Assertions.Expect(page.Locator(".search-reason-popover")).ToContainTextAsync("Liver");
        await AssertFitsAsync(page, page.Locator(".search-reason-popover"));
    }

    [Fact]
    public async Task NumericAndCanonicalNameMatches_HaveEvidenceEvenWhenDisplayedDifferently()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        await context.AddInitScriptAsync("""
            let ordering;
            Object.defineProperty(window, 'LwcLeaderboardOrder', {
                get() { return ordering; },
                set(api) {
                    ordering = api;
                    const render = api.renderValues;
                    api.renderValues = (entries, ...args) => { window.searchEntries = entries; return render(entries, ...args); };
                }
            });
            """);
        await RouteAthleteFixtureAsync(context, athletes =>
        {
            var athlete = athletes.First(a => a!["Name"]!.GetValue<string>() == "Keith Blondin")!;
            athlete["DisplayName"] = "Keith B.";
        });
        var page = await OpenAsync(context, "blondin");
        await Assertions.Expect(page.Locator(Rows + "[data-athlete-name='Keith Blondin'] .search-reason--name")).ToBeVisibleAsync();
        var metric = await page.EvaluateAsync<string>("() => searchEntries.find(e => e.athlete.name === 'Keith Blondin').athlete.ageReductionPercent.toFixed(1)");
        await page.GotoAsync("/leaderboard?view=pheno&search=" + Uri.EscapeDataString(metric));
        await LoadedAsync(page);
        var reason = page.Locator(Rows + "[data-athlete-name='Keith Blondin'] .search-reason--metric");
        await Assertions.Expect(reason).ToBeVisibleAsync();
        await reason.ClickAsync();
        await Assertions.Expect(page.Locator(".search-reason-popover")).ToContainTextAsync(metric);
    }

    [Fact]
    public async Task NativeZoomAndEnlargedText_KeepShortReasonsWhole()
    {
        var temporary = Directory.CreateTempSubdirectory("lwc-search-zoom-");
        try
        {
            var extension = Path.Combine(temporary.FullName, "extension");
            Directory.CreateDirectory(extension);
            await File.WriteAllTextAsync(Path.Combine(extension, "manifest.json"), """
                {"manifest_version":3,"name":"Local search zoom verification","version":"1.0","permissions":["tabs"],"background":{"service_worker":"background.js"}}
                """);
            await File.WriteAllTextAsync(Path.Combine(extension, "background.js"), "chrome.runtime.onInstalled.addListener(() => {});");
            await File.WriteAllTextAsync(Path.Combine(extension, "control.html"), "<!doctype html><title>Local zoom control</title>");
            using var playwright = await Playwright.CreateAsync();
            await using var context = await playwright.Chromium.LaunchPersistentContextAsync(Path.Combine(temporary.FullName, "profile"), new()
            {
                Channel = "chromium", Headless = true, BaseURL = App.BaseAddress.ToString(),
                ViewportSize = new() { Width = 1440, Height = 900 }, ReducedMotion = ReducedMotion.Reduce,
                IgnoreDefaultArgs = ["--hide-scrollbars"],
                Args = [$"--disable-extensions-except={extension}", $"--load-extension={extension}", "--disable-features=OverlayScrollbar,FluentOverlayScrollbar"]
            });
            await BrowserTestApp.RouteExternalResourcesAsync(context);
            var page = await OpenAsync(context, "mar");
            var cdp = await context.NewCDPSessionAsync(page);
            var targets = await cdp.SendAsync("Target.getTargets");
            var extensionId = System.Text.RegularExpressions.Regex.Match(targets?.ToString() ?? "", @"chrome-extension://([a-p]+)/background.js").Groups[1].Value;
            Assert.NotEmpty(extensionId);
            var control = await context.NewPageAsync();
            await control.GotoAsync($"chrome-extension://{extensionId}/control.html");
            foreach (var width in new[] { 1440, 390 })
            foreach (var dark in new[] { false, true })
            {
                await page.SetViewportSizeAsync(width, width == 1440 ? 900 : 844);
                await page.EmulateMediaAsync(new() { ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light });
                Assert.Equal(2, await control.EvaluateAsync<double>("""
                    async url => {
                        const tab = (await chrome.tabs.query({})).find(t => t.url === url);
                        await chrome.tabs.setZoomSettings(tab.id, {mode:'automatic', scope:'per-tab'});
                        await chrome.tabs.setZoom(tab.id, 2);
                        return await chrome.tabs.getZoom(tab.id);
                    }
                    """, page.Url));
                await page.WaitForFunctionAsync("w => Math.abs(innerWidth - w / 2) <= 1 && devicePixelRatio === 2", width);
                foreach (var enlarged in new[] { false, true })
                {
                    await page.EvaluateAsync("large => document.documentElement.style.fontSize = large ? '200%' : ''", enlarged);
                    var reason = page.Locator(Rows + "[data-athlete-name='Sergey Vlasov'] .search-reason--flag");
                    await reason.ClickAsync();
                    await AssertFitsAsync(page, page.Locator(".search-reason-popover"));
                    Assert.True(await reason.EvaluateAsync<bool>("e => getComputedStyle(e).animationName === 'none'"));
                    var dir = Environment.GetEnvironmentVariable("LWC_SEARCH_CAPTURE_DIR");
                    if (!string.IsNullOrEmpty(dir))
                    {
                        var shot = await cdp.SendAsync("Page.captureScreenshot", new() { ["format"] = "png", ["captureBeyondViewport"] = false });
                        await File.WriteAllBytesAsync(Path.Combine(dir, $"zoom-200-{width}-{dark}-{enlarged}.png"), Convert.FromBase64String(shot!.Value.GetProperty("data").GetString()!));
                    }
                    await page.Keyboard.PressAsync("Escape");
                    await Assertions.Expect(reason).ToBeFocusedAsync();
                }
                await page.EvaluateAsync("document.documentElement.style.fontSize = ''");
                await control.EvaluateAsync("async url => { const tab=(await chrome.tabs.query({})).find(t=>t.url===url); await chrome.tabs.setZoom(tab.id,1); }", page.Url);
            }
        }
        finally { temporary.Delete(true); }
    }

    [Fact]
    public async Task LongReason_RemainsKeyboardScrollable_AndUnicodeSnippetIncludesTheMatch()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = 320, Height = 480 }, ReducedMotion = ReducedMotion.Reduce });
        var terms = Enumerable.Range(0, 12).Select(i => $"marker{i:00}").ToArray();
        await RouteAthleteFixtureAsync(context, athletes =>
        {
            var keith = athletes.First(a => a!["Name"]!.GetValue<string>() == "Keith Blondin")!;
            keith["Why"] = string.Join(" ", terms.Select(t => "🧭 Oﬃce " + new string('x', 100) + " " + t + " " + new string('y', 100)));
        });
        var page = await OpenAsync(context, string.Join(' ', terms));
        var reason = page.Locator(Rows + "[data-athlete-name='Keith Blondin'] .search-reason--why");
        await reason.ClickAsync();
        var panel = page.Locator(".search-reason-popover");
        foreach (var term in terms) await Assertions.Expect(panel).ToContainTextAsync(term);
        Assert.True(await panel.EvaluateAsync<bool>("e => e.scrollHeight > e.clientHeight && e.scrollWidth <= e.clientWidth"));
        Assert.True(await reason.EvaluateAsync<bool>("""
            chip => {
                const a = chip.getBoundingClientRect(), b = document.querySelector('.search-reason-popover').getBoundingClientRect();
                return b.bottom <= a.top || b.top >= a.bottom || b.right <= a.left || b.left >= a.right;
            }
            """), "The quote must leave the button available for another tap.");
        await reason.PressAsync("Tab");
        await Assertions.Expect(panel).ToBeFocusedAsync();
        // Scrolling the reason into view brings in the sticky header and shortens the panel.
        await Assertions.Expect(page.Locator("#site-sticky-header.visible:not([inert])")).ToBeVisibleAsync();
        await panel.PressAsync("Control+End");
        await page.WaitForFunctionAsync("() => { const e=document.querySelector('.search-reason-popover'); return e.scrollTop + e.clientHeight >= e.scrollHeight - 1; }");
        await PhonePopupBottomBrowserTests.SetKeyboardViewportAsync(page, 360, 120);
        Assert.True(await panel.EvaluateAsync<bool>("e => e.scrollTop + e.clientHeight >= e.scrollHeight - 1"));
        await page.Keyboard.PressAsync("Control+Home");
        Assert.Equal(0, await panel.EvaluateAsync<double>("e => e.scrollTop"));
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(reason).ToBeFocusedAsync();
    }

    [Theory]
    [InlineData(390, true)]
    [InlineData(1440, false)]
    public async Task Evidence_ShowsTheRealFlagAndBadge_BesideTheName(int width, bool phone)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 }, HasTouch = phone, IsMobile = phone,
            ColorScheme = phone ? ColorScheme.Dark : ColorScheme.Light, ReducedMotion = ReducedMotion.Reduce
        });
        await RouteAthleteFixtureAsync(context, athletes =>
        {
            var keith = athletes.First(a => a!["Name"]!.GetValue<string>() == "Keith Blondin")!;
            keith["Flag"] = "Hungary";
            keith["Why"] = "I train for marathons.";
            keith["Badges"] = System.Text.Json.Nodes.JsonNode.Parse("""
                [{"BadgeLabel":"Best domain – liver","Place":1}]
                """);
        });
        var page = await OpenAsync(context, "");
        var row = page.Locator(Rows + "[data-athlete-name='Keith Blondin']");
        const string height = "row => row.getBoundingClientRect().height";
        var plain = await row.EvaluateAsync<double>(height);
        var search = page.Locator("#athleteSearch");

        await search.FillAsync("hungary");
        var flag = row.Locator(".search-reason--flag");
        await Assertions.Expect(flag.Locator(".fi.fi-hu")).ToBeVisibleAsync();
        Assert.Equal(0, await flag.Locator("i").CountAsync());
        // The evidence follows the name instead of opening a line of its own.
        Assert.InRange(await row.EvaluateAsync<double>(height), plain - 1, plain + 1);
        var panel = page.Locator(".search-reason-popover");
        for (var i = 0; i < 3; i++)
        {
            // A second press on the same evidence puts it away again.
            if (phone) await flag.TapAsync(); else await flag.ClickAsync();
            await Assertions.Expect(panel).ToContainTextAsync("Hungary");
            if (phone) await flag.TapAsync(); else await flag.ClickAsync();
            await Assertions.Expect(panel).ToBeHiddenAsync();
            await Assertions.Expect(flag).ToHaveAttributeAsync("aria-expanded", "false");
        }

        await search.FillAsync("liver");
        await Assertions.Expect(row.Locator(".badge-section .badge-family-domain.is-search-hit")).ToHaveCountAsync(1);
        if (phone)
        {
            var badge = row.Locator(".search-reason--badge");
            await badge.ScrollIntoViewIfNeededAsync();
            await Assertions.Expect(badge.Locator(".badge-class.badge-family-domain")).ToBeVisibleAsync();
            Assert.Equal(0, await badge.Locator("a, i.fa-medal, .is-search-hit").CountAsync());
            Assert.InRange(await row.EvaluateAsync<double>(height), plain - 1, plain + 1);
            // A small mark keeps a full touch target.
            Assert.True(await badge.EvaluateAsync<bool>("""
                chip => {
                    const box = chip.getBoundingClientRect(), y = box.top + box.height / 2;
                    return [box.left - 2, box.right + 12].every(x => chip.contains(document.elementFromPoint(x, y)))
                        && chip.contains(document.elementFromPoint(box.left + box.width / 2, box.top - 8));
                }
                """));
            await search.FillAsync("hungary marathon");
            await Assertions.Expect(row.Locator(".search-reason--why")).ToBeVisibleAsync();
            foreach (var landscape in new[] { false, true })
            {
                if (landscape) await page.SetViewportSizeAsync(844, 390);
                Assert.True(await flag.EvaluateAsync<bool>("""
                    async chip => {
                        chip.scrollIntoView({ block: 'center', behavior: 'instant' });
                        await new Promise(done => requestAnimationFrame(() => requestAnimationFrame(done)));
                        const box = chip.getBoundingClientRect();
                        return chip.contains(document.elementFromPoint(box.right + 12, box.top + box.height / 2));
                    }
                    """), "The adjacent quote must not intercept the flag's touch area.");
            }
        }
        await search.FillAsync("");
        await Assertions.Expect(page.Locator(".search-reason, .is-search-hit, .is-search-value")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task HiddenBadgeMatch_ShowsOnlyTheMatchingMedalAndItsExplanation()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, HasTouch = true, ReducedMotion = ReducedMotion.Reduce
        });
        await RouteAthleteFixtureAsync(context, athletes =>
        {
            var keith = athletes.First(a => a!["Name"]!.GetValue<string>() == "Keith Blondin")!;
            keith["Badges"] = System.Text.Json.Nodes.JsonNode.Parse("""
                [{"Label":"Best domain – liver"},{"Label":"Best domain – kidney"},{"Label":"Best domain – metabolic"},
                 {"Label":"Best domain – immune"},{"Label":"Best domain – vitamin D"}]
                """);
        });
        var page = await OpenAsync(context, "sun");
        var row = page.Locator(Rows + "[data-athlete-name='Keith Blondin']");
        var overflow = row.Locator(".badge-overflow-count");
        var explanation = (await overflow.GetAttributeAsync("title"))!.Split('\n').Single(line => line.Contains("Sun God"));
        var chip = row.Locator(".search-reason--badge");
        var medal = chip.Locator(".badge-class.badge-family-domain .fa-sun");
        await Assertions.Expect(medal).ToBeVisibleAsync();
        await medal.EvaluateAsync("icon => window.originalSun = icon");
        await page.Locator("#athleteSearch").FillAsync("sun god");
        await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("search=sun(?:%20|\\+|%2520)god"));
        Assert.True(await medal.EvaluateAsync<bool>("icon => icon === originalSun"));
        await chip.TapAsync();
        var panel = page.Locator(".search-reason-popover");
        await Assertions.Expect(panel).ToHaveTextAsync(explanation);
        await AssertFitsAsync(page, panel);
        await page.SetViewportSizeAsync(1440, 900);
        await Assertions.Expect(medal).ToBeVisibleAsync();
    }

    [Fact]
    public async Task NarrowingFlagResults_KeepsTheSurvivingPortraitAndAnimation()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.NoPreference });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/leaderboard?group=flags&search=si");
        await LoadedAsync(page);
        await page.AddStyleTagAsync(new() { Content = ".search-reason { animation-duration: 30s !important; }" });
        var chip = page.Locator(".flag-team[data-flag='Estonia'] .search-reason");
        await chip.EvaluateAsync("e => { window.face = e.firstChild; window.started = e.getAnimations()[0]; }");
        await page.Locator("#athleteSearch").FillAsync("sii");
        await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("search=sii(?:&|$)"));
        Assert.True(await chip.EvaluateAsync<bool>("e => e.firstChild === face && started && e.getAnimations().includes(started)"));
    }

    [Fact]
    public async Task Evidence_QuotesWholeSentences_AndHighlightsLeaveNamesTheirWidth()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = 1440, Height = 900 }, ReducedMotion = ReducedMotion.Reduce });
        await RouteAthleteFixtureAsync(context, athletes =>
        {
            var keith = athletes.First(a => a!["Name"]!.GetValue<string>() == "Keith Blondin")!;
            keith["Why"] = "I grew up on a farm where everyone worked until they dropped. Marathon training keeps me honest every single week. I lift weights twice a week to stay strong for my grandchildren and their kids.";
        });
        var page = await OpenAsync(context, "");
        var name = page.Locator(Rows + "[data-athlete-name='Keith Blondin'] .athlete-name-content");
        const string width = "name => name.getBoundingClientRect().width";
        var plain = await name.EvaluateAsync<double>(width);
        var search = page.Locator("#athleteSearch");
        await search.FillAsync("lond");
        await Assertions.Expect(name.Locator(".highlight")).ToHaveTextAsync("lond");
        Assert.InRange(await name.EvaluateAsync<double>(width), plain - .5, plain + .5);

        await search.FillAsync("lift");
        await page.Locator(Rows + "[data-athlete-name='Keith Blondin'] .search-reason--why").ClickAsync();
        await Assertions.Expect(page.Locator(".search-reason-popover"))
            .ToHaveTextAsync("…I lift weights twice a week to stay strong for my grandchildren and their kids.");
    }

    [Theory]
    [InlineData(390, "USA")]
    [InlineData(1440, "U.S.A.")]
    public async Task FlagAliases_FindTheWholeTeamAndCombineWithMemberNames(int width, string alias)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = width, Height = 844 }, ReducedMotion = ReducedMotion.Reduce });
        await RouteAthleteFixtureAsync(context, athletes =>
        {
            foreach (var athlete in athletes)
            {
                var keith = athlete!["Name"]!.GetValue<string>() == "Keith Blondin";
                athlete["Flag"] = keith ? "United States" : "Hungary";
                athlete["Why"] = keith ? "Marathon training" : $"Visiting the {alias}";
            }
        });
        var page = await OpenAsync(context, alias);
        var row = page.Locator(Rows + "[data-athlete-name='Keith Blondin']");
        var flag = row.Locator(".search-reason--flag");
        await Assertions.Expect(flag.Locator(".fi-us")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator(Rows + ":visible .search-reason--why").First).ToBeVisibleAsync();
        await flag.ClickAsync();
        await Assertions.Expect(page.Locator(".search-reason-popover")).ToHaveTextAsync("United States");
        await page.Locator("#athleteSearch").FillAsync(alias + " Blondin");
        await Assertions.Expect(page.Locator(Rows + ":visible")).ToHaveCountAsync(1);
        await Assertions.Expect(row).ToBeVisibleAsync();

        await page.GotoAsync("/leaderboard?group=flags&search=" + alias);
        await LoadedAsync(page);
        var team = page.Locator("#flag-team-united-states");
        await Assertions.Expect(team.Locator(".flag-team-name .highlight")).ToHaveTextAsync("United States");
        await Assertions.Expect(team.Locator(".search-reason--member")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task FlagTeams_ShowTheMatchingMembersFace_AndNameThemOnce()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = 1440, Height = 900 }, ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/leaderboard?group=flags&search=blondin");
        await LoadedAsync(page);
        var reason = page.Locator("#flagLeaderboard .search-reason");
        await Assertions.Expect(reason.Locator("img.search-reason-face")).ToBeVisibleAsync();
        await page.WaitForFunctionAsync("() => { const face = document.querySelector('#flagLeaderboard .search-reason img'); return face?.complete && face.naturalWidth > 0 && face.alt === ''; }");
        await reason.ClickAsync();
        await Assertions.Expect(page.Locator(".search-reason-popover")).ToHaveTextAsync("Keith Blondin");
    }

    private static async Task<IPage> OpenAsync(IBrowserContext context, string query)
    {
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/leaderboard?search=" + Uri.EscapeDataString(query));
        await LoadedAsync(page);
        return page;
    }

    private static Task LoadedAsync(IPage page) => Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");

    private static async Task AssertFitsAsync(IPage page, ILocator panel)
    {
        await Assertions.Expect(panel).ToBeVisibleAsync();
        await page.EvaluateAsync("() => document.fonts.ready");
        await WaitForFiniteAnimationsAsync(page);
        await Assertions.Expect(panel).ToBeVisibleAsync();
        Assert.True(await panel.EvaluateAsync<bool>("""
            e => {
                const r = e.getBoundingClientRect();
                return r.width > 0 && r.height > 0 && e.scrollWidth <= e.clientWidth && e.scrollHeight <= e.clientHeight
                    && r.left >= 0 && r.right <= innerWidth && r.top >= 0 && r.bottom <= innerHeight;
            }
            """), "Short matching snippets must fit without clipping or internal scrollbars.");
    }
}
