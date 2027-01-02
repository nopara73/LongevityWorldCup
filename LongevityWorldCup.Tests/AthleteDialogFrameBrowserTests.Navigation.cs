using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed partial class AthleteDialogFrameBrowserTests
{
    [Fact]
    public async Task DirectProfilePaging_DoesNotKeepThePreviousPortraitsAccessibleIdentity()
    {
        await using var context = await NewContextAsync(390, 844, dark: true);
        var page = await OpenProfileAsync(context, Profile, "michael-lustgarten");
        await page.Locator(".modal-content > .athlete-steps [data-step=next]").ClickAsync();
        await WaitForProfileAsync(page);

        var portrait = page.Locator("#modalProfilePic");
        var currentAlt = await portrait.GetAttributeAsync("alt");
        Assert.DoesNotContain("Michael Lustgarten", currentAlt);
        Assert.DoesNotContain("Michael Lustgarten", await portrait.GetAttributeAsync("aria-label"));
        await Assertions.Expect(portrait).ToHaveAccessibleNameAsync("Enlarge athlete profile picture");
        await portrait.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(page.Locator(".lwc-viewer")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator(".lwc-viewer img").First).ToHaveAttributeAsync("alt", currentAlt!);
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(portrait).ToBeFocusedAsync();
    }

    [Theory]
    [InlineData(160, 16, true)]
    [InlineData(195, 16, true)]
    [InlineData(240, 16, true)]
    [InlineData(320, 16, false)]
    [InlineData(320, 16, true)]
    [InlineData(320, 32, false)]
    [InlineData(320, 32, true)]
    [InlineData(390, 32, false)]
    [InlineData(390, 32, true)]
    public async Task StickyHeader_NarrowZoomWidthKeepsIdentityAndControlsVisible(int width, int textSize, bool dark)
    {
        await using var context = await NewContextAsync(width, 640, dark);
        var page = await OpenProfileAsync(context, "/athlete/benjamin-garden", "benjamin-garden");
        await page.AddStyleTagAsync(new() { Content = $"html {{ font-size: {textSize}px !important; }}" });
        await Assertions.Expect(page.Locator("#modalStickyHeader")).ToBeHiddenAsync();
        await page.Locator("#detailsModal .modal-content").EvaluateAsync("content => content.scrollTop = content.scrollHeight / 2");
        await Assertions.Expect(page.Locator("#modalStickyHeader")).ToBeVisibleAsync();
        var issues = await page.EvaluateAsync<string[]>("""
            () => {
                const failures = [];
                const header = document.getElementById('modalStickyHeader');
                const elements = [...header.querySelectorAll('button, img, #stickyAthleteName, .sticky-pro-badge')].filter(e => e.checkVisibility());
                for (const element of elements) {
                    if (!element.checkVisibility()) continue;
                    const box = element.getBoundingClientRect();
                    if (box.left < 0 || box.right > innerWidth) failures.push(`${element.id || element.className}: clipped`);
                    if (element.tagName === 'BUTTON' && (box.width < 44 || box.height < 44)) failures.push('small control');
                    if (element.tagName === 'IMG' && Math.abs(box.width - box.height) > 1) failures.push('squashed portrait');
                    if (element.id === 'stickyAthleteName' && box.width < 60) failures.push('name disappeared');
                    if (element.tagName === 'BUTTON' && !element.disabled
                        && !element.contains(document.elementFromPoint(box.left + box.width / 2, box.top + box.height / 2)))
                        failures.push('control is obscured');
                    for (const other of elements) {
                        if (other === element) continue;
                        const r = other.getBoundingClientRect();
                        if (Math.min(box.right, r.right) - Math.max(box.left, r.left) > 1
                            && Math.min(box.bottom, r.bottom) - Math.max(box.top, r.top) > 1)
                            failures.push(`${element.id || element.className} overlaps ${other.id || other.className}`);
                    }
                }
                return failures;
            }
            """);
        Assert.Empty(issues);
    }

    [Fact]
    public async Task ActionHighlight_ReturnsToKeyboardFocusWhenThePointerLeaves()
    {
        await using var context = await NewContextAsync(1280, 860, dark: true);
        var page = await OpenProfileAsync(context, "/athlete/benjamin-garden", "benjamin-garden");
        var contact = page.Locator("#mediaContact");
        await contact.FocusAsync();
        await page.Locator("#shareAthleteProfile").HoverAsync();
        await page.Mouse.MoveAsync(1, 1);

        await Assertions.Expect(contact).ToBeFocusedAsync();
        await page.WaitForFunctionAsync("""
            () => {
                const lens = document.querySelector('.athlete-links.is-gliding .profile-stage-glide');
                const ring = document.querySelector('#mediaContact > i');
                if (!lens || !ring) return false;
                const a = lens.getBoundingClientRect(), b = ring.getBoundingClientRect();
                return Math.abs(a.left + a.width / 2 - b.left - b.width / 2) < 2
                    && Math.abs(a.top + a.height / 2 - b.top - b.height / 2) < 2;
            }
            """);
    }

    [Fact]
    public async Task Paging_DoesNotRemeasureActionsAfterTheDialogHasClosed()
    {
        await using var context = await NewContextAsync(390, 844, dark: false);
        await context.Clock.InstallAsync();
        var page = await OpenProfileAsync(context, Profile, "michael-lustgarten");
        await page.Locator(".modal-content > .athlete-steps [data-step=next]").ClickAsync();
        await WaitForProfileAsync(page);
        await page.Locator("#closeAthleteDetailsModal").ClickAsync();
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();

        // A previous implementation polled each action at 450, 1100 and
        // 2400 ms after the identity changed, even after returning to the board.
        await page.EvaluateAsync("""
            () => {
                window.closedActionReads = 0;
                const action = document.getElementById('shareAthleteProfile');
                action.getClientRects = () => { window.closedActionReads++; return Element.prototype.getClientRects.call(action); };
                const icon = action.querySelector('i');
                const width = Object.getOwnPropertyDescriptor(HTMLElement.prototype, 'offsetWidth').get;
                Object.defineProperty(icon, 'offsetWidth', { get() { window.closedActionReads++; return width.call(this); } });
            }
            """);
        await context.Clock.FastForwardAsync(2500);
        Assert.Equal(0, await page.EvaluateAsync<int>("window.closedActionReads"));
    }

    [Fact]
    public async Task Steps_StayWithinAnIndividualMemberSearchOnTheFlagBoard()
    {
        await using var context = await NewContextAsync(1280, 860, dark: true);
        var page = await context.NewPageAsync();
        await AestheticSystemBrowserTests.NavigateAndSettleAsync(page, "/leaderboard?group=flags");
        var team = page.Locator("#flagLeaderboard .flag-team").First;
        var member = team.Locator(".flag-athlete-link").First;
        var path = await member.GetAttributeAsync("href");
        var name = await member.Locator(".flag-athlete-name").EvaluateAsync<string>("e => e.firstChild.textContent");
        await page.Locator("#athleteSearch").FillAsync(name);
        await Assertions.Expect(team.Locator(".search-reason")).ToBeVisibleAsync();
        await team.Locator("summary").ClickAsync();
        await Assertions.Expect(member).ToHaveAttributeAsync("href", path!);
        await member.ClickAsync();
        await WaitForProfileAsync(page);
        await Assertions.Expect(page.Locator("#detailsModal .athlete-step:visible")).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator(".athlete-find")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Steps_FollowTheExpandedFlagTeamAndStopAtItsBoundary()
    {
        await using var context = await NewContextAsync(1280, 860, dark: true);
        var page = await context.NewPageAsync();
        await AestheticSystemBrowserTests.NavigateAndSettleAsync(page, "/leaderboard?group=flags&search=United%20States");
        var team = page.Locator("#flagLeaderboard .flag-team").First;
        await team.Locator("summary").ClickAsync();
        var links = team.Locator(".flag-athlete-link");
        var paths = await links.EvaluateAllAsync<string[]>("links => links.map(link => new URL(link.href).pathname)");
        Assert.True(paths.Length >= 2);
        await links.First.ClickAsync();
        await WaitForProfileAsync(page);
        var steps = page.Locator(".modal-content > .athlete-steps");
        await Assertions.Expect(steps.Locator("[data-step=previous]")).ToBeDisabledAsync();
        foreach (var path in paths.Skip(1))
        {
            await steps.Locator("[data-step=next]").ClickAsync();
            await page.WaitForURLAsync($"**{path}");
            await WaitForProfileAsync(page);
        }
        await Assertions.Expect(steps.Locator("[data-step=next]")).ToBeDisabledAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
        await Assertions.Expect(links.First).ToBeFocusedAsync();
    }

    [Theory]
    [InlineData(390, 844)]
    [InlineData(1440, 900)]
    public async Task Finder_ReachesAnotherAthleteAndTheirFacesFlipBetweenTheSameSection(int width, int height)
    {
        // With motion: sections above the results settle while the flip slides.
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            ReducedMotion = ReducedMotion.NoPreference,
            IsMobile = width < 600,
            HasTouch = width < 600
        });
        await context.AddInitScriptAsync("localStorage.setItem('gmaSkipAll', 'true');");
        var page = await context.NewPageAsync();
        await AestheticSystemBrowserTests.NavigateAndSettleAsync(page, "/leaderboard?search=siim%20land");
        var opener = page.Locator(".leaderboard tbody tr[data-athlete-name]:visible .athlete-name");
        await Assertions.Expect(opener).ToHaveCountAsync(1);
        await opener.ClickAsync();
        await WaitForProfileAsync(page);
        var controls = page.Locator(".modal-content > .athlete-steps");
        var arrows = page.Locator("#detailsModal .athlete-step:visible");
        await Assertions.Expect(arrows).ToHaveCountAsync(0);
        await page.Keyboard.PressAsync("ArrowRight");
        await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/athlete/siim-land$"));
        await Assertions.Expect(controls.Locator(".athlete-return")).ToBeHiddenAsync();

        await controls.Locator(".athlete-find").ClickAsync();
        await Assertions.Expect(page.Locator("#athleteFinderSearch")).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator(".athlete-finder-row[aria-selected=true]")).ToContainTextAsync("Siim Land");
        await Assertions.Expect(page.Locator(".athlete-finder-row[aria-selected=true]")).ToBeInViewportAsync();
        await page.Keyboard.PressAsync("Shift+Tab");
        await Assertions.Expect(page.Locator(".athlete-finder-back")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Shift+Tab");
        await Assertions.Expect(page.Locator("#athleteFinderSearch")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.Locator(".athlete-finder-back")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator("#athleteFinder")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeVisibleAsync();

        await controls.Locator(".athlete-find").ClickAsync();
        var search = page.Locator("#athleteFinderSearch");
        await search.FillAsync("michael");
        await search.PressAsync("Enter");
        await Assertions.Expect(search).ToBeFocusedAsync();
        await search.FillAsync("lustgardn");
        await Assertions.Expect(page.Locator(".athlete-finder-row")).ToHaveCountAsync(1);
        await page.EvaluateAsync("""
            () => {
                window.removedOptions = 0;
                new MutationObserver(records => {
                    for (const change of records) window.removedOptions += change.removedNodes.length;
                }).observe(document.getElementById('athleteFinderList'), { childList: true });
            }
            """);
        await search.FillAsync("lustgarden");
        Assert.Equal(0, await page.EvaluateAsync<int>("window.removedOptions"));
        Assert.True(await page.EvaluateAsync<bool>("""
            () => {
                const list = document.getElementById('athleteFinderList');
                const row = list.querySelector('.athlete-finder-row');
                return list.scrollHeight <= list.clientHeight + 1 && list.scrollWidth <= list.clientWidth + 1
                    && list.clientHeight <= row.offsetHeight + 32;
            }
            """));
        await page.Keyboard.PressAsync("Enter");
        await page.WaitForURLAsync("**/athlete/michael-lustgarten");
        await WaitForProfileAsync(page);
        Assert.False(await page.Locator("#detailsModal .modal-content").EvaluateAsync<bool>("content => content.classList.contains('guess-mode')"));

        await Assertions.Expect(arrows).ToHaveCountAsync(0);
        await page.Keyboard.PressAsync("ArrowLeft");
        await Assertions.Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/athlete/michael-lustgarten$"));

        // Read partway into the results.
        await page.Locator("#detailsModal .modal-content").EvaluateAsync("content => content.scrollTop = document.getElementById('athlete-biomarkers').offsetTop - 70");
        await WaitForFiniteAnimationsAsync(page);
        var flip = page.Locator("#modalStickyHeader .athlete-return");
        await Assertions.Expect(flip).ToHaveAccessibleNameAsync("Siim Land");
        var section = page.Locator("#athlete-biomarkers");
        // Late highlights below the results must not scroll them under the header.
        Assert.InRange(await section.EvaluateAsync<double>("e => e.offsetTop - e.closest('.modal-content').scrollTop"), 68, 72);
        // The result in the middle of the view comes back at the same height.
        var measure = await section.EvaluateAsync<string>(
            """
            section => {
                const view = section.closest('.modal-content').getBoundingClientRect();
                const header = document.getElementById('modalStickyHeader').getBoundingClientRect().bottom;
                const middle = (Math.max(header, view.top) + view.bottom) / 2;
                return [...section.querySelectorAll('tr.result-summary[data-measure]')].find(row => row.getBoundingClientRect().bottom > middle).dataset.measure;
            }
            """);
        const string resultTop = "(section, measure) => [...section.querySelectorAll('tr.result-summary[data-measure]')].find(row => row.dataset.measure === measure).getBoundingClientRect().top";
        var top = await section.EvaluateAsync<double>(resultTop, measure);
        await flip.ClickAsync();
        await page.WaitForURLAsync("**/athlete/siim-land");
        await Assertions.Expect(flip).ToHaveAccessibleNameAsync("Michael Lustgarten, PhD");
        await WaitForFiniteAnimationsAsync(page);
        Assert.InRange(await section.EvaluateAsync<double>(resultTop, measure), top - 2, top + 2);

        await page.Locator("#stickyAthleteName").ClickAsync();
        await Assertions.Expect(page.Locator("#athleteFinderSearch")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator("#stickyAthleteName")).ToBeFocusedAsync();
        await flip.ClickAsync();
        await page.WaitForURLAsync("**/athlete/michael-lustgarten");
        await page.Locator("#stickyCloseBtn").ClickAsync();
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
        Assert.Equal("/leaderboard?search=siim%20land", new Uri(page.Url).PathAndQuery);
        await Assertions.Expect(opener).ToBeFocusedAsync();
        await opener.ClickAsync();
        await WaitForProfileAsync(page);
        await Assertions.Expect(controls.Locator(".athlete-return")).ToBeHiddenAsync();
    }

    [Theory]
    [InlineData(195, 422, 100)]
    [InlineData(320, 640, 200)]
    public async Task Finder_NarrowViewportKeepsSearchAndReturnReachable(int width, int height, int textPercent)
    {
        await using var context = await NewContextAsync(width, height, dark: true);
        var page = await OpenProfileAsync(context, Profile, "michael-lustgarten");
        await page.EvaluateAsync("size => document.documentElement.style.fontSize = size + '%'", textPercent);
        var find = page.Locator(".modal-content > .athlete-steps .athlete-find");
        await Assertions.Expect(find).ToBeVisibleAsync();
        await find.ClickAsync();
        await page.Locator("#athleteFinderSearch").FillAsync("siim lands");
        var option = page.Locator(".athlete-finder-row");
        await Assertions.Expect(option).ToHaveCountAsync(1);
        Assert.True(await option.EvaluateAsync<bool>("""
            option => [option, option.parentElement, option.closest('.athlete-finder')].every(element =>
                element.scrollHeight <= element.clientHeight + 1 && element.scrollWidth <= element.clientWidth + 1)
            """));
        await option.ClickAsync();
        await page.WaitForURLAsync("**/athlete/siim-land");
        await WaitForProfileAsync(page);
        await page.Locator("#detailsModal .modal-content").EvaluateAsync("el => el.scrollTop = el.scrollHeight / 2");
        var flip = page.Locator("#modalStickyHeader .athlete-return");
        await Assertions.Expect(flip).ToBeVisibleAsync();
        Assert.True(await flip.EvaluateAsync<bool>("el => el.offsetWidth >= 44 && el.offsetHeight >= 44"));
        await flip.ClickAsync();
        await page.WaitForURLAsync("**/athlete/michael-lustgarten");
        await Assertions.Expect(page.Locator("#athleteFinder")).ToBeHiddenAsync();
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/?sort=age&dir=desc")]
    public async Task Steps_ContinuePastTheShortBoardAndReturnToItsActualOpener(string path)
    {
        await using var context = await NewContextAsync(390, 844, dark: true);
        var fullPage = await context.NewPageAsync();
        await AestheticSystemBrowserTests.NavigateAndSettleAsync(fullPage, path.Replace("/", "/leaderboard"));
        var fullPaths = await fullPage.Locator(".leaderboard tbody tr[data-athlete-name]:visible .athlete-name")
            .EvaluateAllAsync<string[]>("links => links.map(link => new URL(link.href).pathname)");
        var page = await context.NewPageAsync();
        await AestheticSystemBrowserTests.NavigateAndSettleAsync(page, path);
        var opener = page.Locator(".leaderboard tbody tr[data-athlete-name]:visible .athlete-name").Last;
        var openedPath = await opener.EvaluateAsync<string>("link => new URL(link.href).pathname");
        var next = fullPaths[Array.IndexOf(fullPaths, openedPath) + 1];
        await opener.EvaluateAsync("e => e.scrollIntoView({block:'center', behavior:'instant'})");
        var scroll = await page.EvaluateAsync<double>("scrollY");
        await opener.ClickAsync();
        await WaitForProfileAsync(page);
        var historyLength = await page.EvaluateAsync<int>("history.length");
        await Assertions.Expect(page.Locator(".modal-content > .athlete-steps [data-step=next]")).ToBeEnabledAsync();
        await page.Locator(".modal-content > .athlete-steps [data-step=next]").ClickAsync();
        await page.WaitForURLAsync($"**{next}");
        await WaitForProfileAsync(page);
        Assert.Equal(historyLength, await page.EvaluateAsync<int>("history.length"));
        await page.GoBackAsync();
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
        Assert.Equal(path, new Uri(page.Url).PathAndQuery);
        await Assertions.Expect(opener).ToBeFocusedAsync();
        Assert.InRange(await page.EvaluateAsync<double>("scrollY"), scroll - 2, scroll + 2);
    }

    [Theory]
    [InlineData(390, 844, true)]
    [InlineData(1280, 860, false)]
    public async Task DirectoryHydration_PreservesTheDialogOpenerForItsReturn(int width, int height, bool dark)
    {
        await using var context = await NewContextAsync(width, height, dark);
        var page = await context.NewPageAsync();
        var releaseDirectory = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync("**/api/data/athletes", async route =>
        {
            await releaseDirectory.Task;
            await route.ContinueAsync();
        });
        try
        {
            await AestheticSystemBrowserTests.NavigateAndSettleAsync(page, "/");
            var opener = page.Locator(".leaderboard tbody tr[data-athlete-name]:visible .athlete-name").Last;
            var openedPath = await opener.EvaluateAsync<string>("link => new URL(link.href).pathname");
            await opener.EvaluateAsync("link => link.scrollIntoView({ block: 'center', behavior: 'instant' })");
            await opener.ClickAsync();
            await Assertions.Expect(page.Locator("#detailsModal")).ToBeVisibleAsync();
            releaseDirectory.TrySetResult();
            await WaitForProfileAsync(page);
            await page.WaitForFunctionAsync("() => !document.querySelector('.leaderboard tbody').hasAttribute('data-server-rendered')");
            await page.Keyboard.PressAsync("Escape");
            await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
            await Assertions.Expect(page.Locator($".leaderboard .athlete-name[href='{openedPath}']")).ToBeFocusedAsync();
        }
        finally
        {
            releaseDirectory.TrySetResult();
        }
    }

    [Fact]
    public async Task Steps_AdvancePendingIntentAndClosedRequestsCannotReopenTheDialog()
    {
        await using var context = await NewContextAsync(1280, 860, dark: true);
        var page = await OpenProfileAsync(context, Profile, "michael-lustgarten");
        await page.EvaluateAsync("""
            () => {
                const original = window.getSharedAthletes;
                window.pendingProfiles = [];
                window.getSharedAthletes = () => new Promise(resolve => window.pendingProfiles.push(resolve));
                window.releaseProfile = async () => {
                    const athletes = await original();
                    window.pendingProfiles.reverse().forEach(resolve => resolve(athletes));
                };
            }
            """);
        await page.Locator(".modal-content > .athlete-steps [data-step=next]").ClickAsync();
        var pendingSlug = await page.Locator("#detailsModal .modal-content").GetAttributeAsync("data-athlete-slug");
        await page.Keyboard.PressAsync("ArrowRight");
        Assert.NotEqual(pendingSlug, await page.Locator("#detailsModal .modal-content").GetAttributeAsync("data-athlete-slug"));
        Assert.Equal(2, await page.EvaluateAsync<int>("window.pendingProfiles.length"));
        await page.Locator("#closeAthleteDetailsModal").ClickAsync();
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
        await page.EvaluateAsync("window.releaseProfile()");
        await page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
        Assert.Equal("/", new Uri(page.Url).AbsolutePath);
    }

    [Theory]
    [InlineData("[role=tablist] button")]
    [InlineData("#shareAthleteProfile")]
    public async Task Steps_DoNotConsumeKeysOwnedByClockTabsOrTheShareSheet(string selector)
    {
        await using var context = await NewContextAsync(1280, 860, dark: true);
        await context.AddInitScriptAsync("Object.defineProperty(navigator, 'share', {value:undefined, configurable:true});");
        const string path = "/athlete/benjamin-garden";
        var page = await OpenProfileAsync(context, path, "benjamin-garden");
        if (selector == "#shareAthleteProfile") await page.Locator(selector).ClickAsync();
        else await page.Locator(selector).First.FocusAsync();
        await page.Keyboard.PressAsync("ArrowRight");
        Assert.Equal(path, new Uri(page.Url).AbsolutePath);
        await Assertions.Expect(page.Locator("#athleteName")).ToContainTextAsync("Benjamin Garden");
    }
}
