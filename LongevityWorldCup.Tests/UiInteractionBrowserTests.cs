using System.Text.Json;
using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadD)]
public sealed class UiInteractionBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture) : BrowserIntegrationTest(browserFixture, appFixture)
{
    private async Task<IBrowserContext> NewContextAsync(int width = 390, int height = 844, bool reduced = true)
    {
        var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            ViewportSize = new() { Width = width, Height = height },
            ReducedMotion = reduced ? ReducedMotion.Reduce : ReducedMotion.NoPreference
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.AddInitScriptAsync("localStorage.setItem('gmaSkipAll', 'true')");
        return context;
    }

    // A profile's Highlights link to rivals, not to the athlete being read.
    private const string RivalEvent = """[{"Id":"rival","Type":2,"Text":"slug[michael_lustgarten] rank[30] prev[siim_land]","OccurredAt":"2026-08-01T10:00:00Z","Relevance":10}]""";

    private static Task RouteRivalEventAsync(IBrowserContext context) => context.RouteAsync("**/api/events**", route => route.FulfillAsync(new()
    {
        ContentType = "application/json",
        Body = RivalEvent
    }));

    [Theory]
    [InlineData(390, false)]
    [InlineData(1440, true)]
    public async Task Profile_StoryKeepsTheEventsPageIntact(int width, bool retry)
    {
        await using var context = await NewContextAsync(width);
        await context.RouteAsync("**/api/events**", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = RivalEvent[..^1] + """
                ,{"Id":"donation","Type":3,"Text":"tx[abc] sats[8455]","OccurredAt":"2026-10-10T10:00:00Z","Relevance":5}]
                """
        }));
        var page = await context.NewPageAsync();
        await page.GotoAsync("/events");
        var timeline = page.Locator("main tr[data-event-id='donation'].main-row");
        await Assertions.Expect(timeline).ToBeVisibleAsync();
        var original = await timeline.ElementHandleAsync();
        if (retry)
            await page.EvaluateAsync("""
                () => {
                    const load = window.getSharedEvents;
                    window.getSharedEvents = (...args) => {
                        window.getSharedEvents = load;
                        return Promise.reject(new Error('Story unavailable'));
                    };
                }
                """);
        await page.EvaluateAsync("() => window.openAthleteModalBySlug('michael-lustgarten', { suppressGuessMyAge: true })");
        await page.Locator("#detailsModal .modal-content[data-athlete-slug='michael-lustgarten']:not(.is-loading)").WaitForAsync();
        await page.Locator("#detailsModal #athlete-proofs").EvaluateAsync("e => e.scrollIntoView({ behavior: 'instant' })");
        var story = page.Locator("#athleteHighlights");
        if (retry)
        {
            await story.GetByRole(AriaRole.Button, new() { Name = "Retry" }).ClickAsync();
            Assert.True(await original.EvaluateAsync<bool>("row => row.isConnected"));
        }
        await Assertions.Expect(story.Locator("tr.main-row[data-event-id='rival']")).ToBeVisibleAsync();
        await Assertions.Expect(story.Locator(".event-stamp-link")).ToHaveAttributeAsync("href", "/events?athlete=michael-lustgarten&event=rival");
        Assert.True(await timeline.EvaluateAsync<bool>("(row, original) => row === original", original));
    }

    [Fact]
    public async Task AthleteHighlights_RefreshingBehindARivalKeepsTheOriginalTimeline()
    {
        await using var context = await NewContextAsync();
        await context.RouteAsync("**/api/events", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = RivalEvent[..^1] + """
                ,{"Id":"arrival","Type":1,"Text":"slug[siim_land]","OccurredAt":"2025-01-01T10:00:00Z"}]
                """
        }));
        var page = await context.NewPageAsync();
        await page.GotoAsync("/events?athlete=michael-lustgarten");
        var row = page.Locator("main tr.main-row");
        await Assertions.Expect(row).ToHaveCountAsync(1);
        var original = await row.ElementHandleAsync();
        await page.Locator(".event-board-athlete-name").ClickAsync();
        await RevealAthleteStoryAsync(page);
        await page.Locator("#athleteHighlights .event-athlete-link").ClickAsync();
        await page.Locator("#detailsModal .modal-content[data-athlete-slug='siim-land']:not(.is-loading)").WaitForAsync();
        await RevealAthleteStoryAsync(page);
        await Assertions.Expect(page.Locator("#athleteHighlights tr.main-row")).ToHaveCountAsync(2);
        await page.EvaluateAsync("() => window.loadEventsTable(Infinity, false, null, true, { live: true })");
        await page.GoBackAsync();
        await page.Locator("#detailsModal .modal-content[data-athlete-slug='michael-lustgarten']:not(.is-loading)").WaitForAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
        Assert.Equal("/events?athlete=michael-lustgarten", new Uri(page.Url).PathAndQuery);
        await Assertions.Expect(page.Locator(".event-board-athlete-text")).ToContainTextAsync("Michael Lustgarten");
        Assert.True(await row.EvaluateAsync<bool>("(current, original) => current === original", original));
        Assert.Single(context.Pages);
        await Assertions.Expect(page.Locator("#events-root")).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator("#eventsTable")).ToHaveCountAsync(1);
    }

    [Theory]
    [InlineData(390, ".event-stamp-link")]
    [InlineData(1440, ".athlete-highlights-head")]
    public async Task AthleteHighlights_BackRestoresTheStoryLinkInsideTheProfile(int width, string selector)
    {
        await using var context = await NewContextAsync(width);
        await RouteRivalEventAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/michael-lustgarten");
        await RevealAthleteStoryAsync(page);
        var link = page.Locator("#athleteHighlights " + selector);
        await link.FocusAsync();
        await link.PressAsync("Enter");
        await Assertions.Expect(page.Locator("#events-root tr[data-event-id=rival]")).ToBeVisibleAsync();

        await page.GoBackAsync();
        await Assertions.Expect(link).ToBeFocusedAsync();
        await Assertions.Expect(link).ToBeInViewportAsync(new() { Ratio = 1 });
    }

    [Fact]
    public async Task AthleteHighlights_TiedAwardsKeepTheirDirectionDayAndDestination()
    {
        await using var context = await NewContextAsync();
        await context.RouteAsync("**/api/events", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = """
                [
                  {"Id":"won","Type":5,"Text":"slug[michael_lustgarten] badge[Podium] place[1]","OccurredAt":"2026-10-01T10:00:00Z"},
                  {"Id":"also","Type":5,"Text":"slug[michael_lustgarten] badge[Best domain – liver] place[2]","OccurredAt":"2026-10-01T10:00:00Z"},
                  {"Id":"lost","Type":5,"Text":"slug[siim_land] badge[Best domain – kidney] place[1] prev[michael_lustgarten]","OccurredAt":"2026-10-01T10:00:00Z"},
                  {"Id":"rank","Type":2,"Text":"slug[michael_lustgarten] rank[30] prev[siim_land]","OccurredAt":"2026-08-01T10:00:00Z"},
                  {"Id":"middle","Type":2,"Text":"slug[michael_lustgarten] rank[31]","OccurredAt":"2026-07-01T10:00:00Z"},
                  {"Id":"first","Type":1,"Text":"slug[michael_lustgarten]","OccurredAt":"2025-01-01T10:00:00Z"}
                ]
                """
        }));
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/michael-lustgarten");
        await RevealAthleteStoryAsync(page);
        var story = page.Locator("#athleteHighlights");
        Assert.Equal(["lost", "won", "rank", "first"], await story.Locator("tr.main-row")
            .EvaluateAllAsync<string[]>("rows => rows.map(r => r.dataset.eventId)"));
        await Assertions.Expect(story.Locator(".athlete-highlights-count")).ToHaveTextAsync("+1");
        var group = story.Locator("[data-event-id=won] .event-stamp-link");
        await group.PressAsync("Enter");
        var linked = page.Locator("main tr.is-linked");
        await Assertions.Expect(linked).ToHaveAttributeAsync("data-event-id", "won");
        await Assertions.Expect(linked.Locator(".badge-class")).ToHaveCountAsync(2);
        await Assertions.Expect(page.Locator("main tr[data-event-id=lost]")).ToContainTextAsync("lost");
        await Assertions.Expect(page.Locator("main tr.main-row")).ToHaveCountAsync(5);
        var rank = page.Locator("main tr[data-event-id=rank]");
        const string path = "/events?athlete=michael-lustgarten&event=rank";
        await Assertions.Expect(rank.Locator(".event-permalink")).ToHaveAttributeAsync("href", path);
        await page.GotoAsync(path);
        await Assertions.Expect(linked).ToHaveAttributeAsync("data-event-id", "rank");
        await Assertions.Expect(rank).ToBeFocusedAsync();
        await Assertions.Expect(rank).ToBeInViewportAsync();
        await page.Locator(".event-board-athlete-clear").ClickAsync();
        await Assertions.Expect(page.Locator("#eventBoardTitle")).ToHaveTextAsync("Highlights");
        await page.GoBackAsync();
        await Assertions.Expect(rank).ToBeInViewportAsync();
        Assert.Equal(path, new Uri(page.Url).PathAndQuery);
    }

    [Fact]
    public async Task AthleteHighlights_LargeTextKeepsTheCountAndNameReadableWithoutReparsingTheFeed()
    {
        await using var context = await NewContextAsync(320);
        var events = Enumerable.Range(1, 17).Select(day => new
        {
            Id = day.ToString(), Type = 2, Text = "slug[michael_lustgarten] rank[30] prev[siim_land]",
            OccurredAt = $"2026-08-{day:00}T10:00:00Z"
        }).ToArray();
        await context.RouteAsync("**/api/events", route => route.FulfillAsync(new() { Json = events }));
        var page = await context.NewPageAsync();
        await page.GotoAsync("/events?athlete=michael-lustgarten");
        await page.Locator("main tr.main-row").First.WaitForAsync();
        await page.EvaluateAsync("""
            async () => {
                document.documentElement.style.fontSize = '32px';
                await document.fonts.ready;
                const rows = await window.getSharedEvents();
                window.eventReads = 0;
                for (const row of rows) {
                    const text = row.Text;
                    Object.defineProperty(row, 'Text', { get() { window.eventReads++; return text; } });
                }
            }
            """);
        var link = page.Locator(".event-board-athlete-name");
        var name = link.Locator(".event-board-athlete-text");
        Assert.True(await name.EvaluateAsync<bool>("e => e.offsetWidth >= e.closest('h1').clientWidth / 2"));
        await link.ClickAsync();
        await RevealAthleteStoryAsync(page);
        var count = page.Locator(".athlete-highlights-count");
        await Assertions.Expect(count).ToHaveTextAsync("+13");
        Assert.True(await count.EvaluateAsync<bool>("""
            e => {
                const range = document.createRange();
                range.selectNodeContents(e);
                const box = e.closest('#athleteHighlights').getBoundingClientRect();
                return range.getClientRects().length === 1 && e.scrollHeight <= e.clientHeight + 1
                    && e.getBoundingClientRect().left >= box.left && e.getBoundingClientRect().right <= box.right;
            }
            """));
        await page.Locator("#athleteHighlights .event-athlete-link").First.ClickAsync();
        await page.Locator("#detailsModal .modal-content[data-athlete-slug='siim-land']:not(.is-loading)").WaitForAsync();
        await RevealAthleteStoryAsync(page);
        Assert.Equal(0, await page.EvaluateAsync<int>("window.eventReads"));
    }

    // Holds the story's events until released, and reports when they were asked for.
    private static Task HoldRivalEventAsync(IBrowserContext context, TaskCompletionSource requested, TaskCompletionSource release)
        => context.RouteAsync("**/api/events**", async route =>
        {
            requested.TrySetResult();
            await release.Task;
            await route.FulfillAsync(new() { ContentType = "application/json", Body = RivalEvent });
        });

    [Theory]
    [InlineData(390, 844)]
    [InlineData(1440, 900)]
    public async Task Profile_OwnsFocusDuringLoadingHydrationAndNestedNavigation(int width, int height)
    {
        await using var context = await NewContextAsync(width, height);
        await RouteRivalEventAsync(context);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/api/data/athletes", async route =>
        {
            await release.Task;
            await route.ContinueAsync();
        });
        var page = await context.NewPageAsync();
        try
        {
            await page.GotoAsync("/athlete/michael-lustgarten", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.Locator("#closeAthleteDetailsModal")).ToBeFocusedAsync();
            Assert.True(await page.Locator("header").EvaluateAsync<bool>("e => e.inert"));
            await page.Keyboard.PressAsync("Tab");
            Assert.True(await page.EvaluateAsync<bool>("!!document.activeElement.closest('#detailsModal')"));
            // Releasing the route only lets the request start. Keep network
            // delivery separate from the post-data hydration assertion below.
            var dataResponse = page.WaitForResponseAsync(response =>
                response.Url.EndsWith("/api/data/athletes", StringComparison.Ordinal)
                && response.Request.Frame == page.MainFrame);
            release.TrySetResult();
            var delivered = await dataResponse;
            Assert.True(delivered.Ok);
            Assert.Null(await delivered.FinishedAsync());
            await Assertions.Expect(page.Locator("#detailsModal .modal-content")).Not.ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-loading"));
            Assert.True(await page.EvaluateAsync<bool>("!!document.activeElement.closest('#detailsModal')"));
            await CaptureAsync(page, $"profile-{width}");

            await RevealAthleteStoryAsync(page);
            var storyLinks = page.Locator("#athleteHighlights a[href]:visible");
            await Assertions.Expect(storyLinks.First).ToBeVisibleAsync();
            await page.Locator("#closeAthleteDetailsModal").FocusAsync();
            await page.Keyboard.PressAsync("Shift+Tab");
            Assert.True(await page.EvaluateAsync<bool>("!!document.activeElement.closest('#detailsModal')"),
                await FocusDiagnosticsAsync(page));
            await WaitForVisibleFocusAsync(page);
            await page.Keyboard.PressAsync("Tab");
            Assert.True(await page.EvaluateAsync<bool>("document.activeElement.matches('#closeAthleteDetailsModal, #stickyCloseBtn')"),
                await FocusDiagnosticsAsync(page));

            // The story's last link hands focus on to the profile below it.
            await storyLinks.Last.FocusAsync();
            await page.Keyboard.PressAsync("Tab");
            Assert.True(await page.EvaluateAsync<bool>("""
                () => {
                    const active = document.activeElement, story = document.getElementById('athleteHighlights');
                    return !!active.closest('#detailsModal') && !story.contains(active)
                        && !!(story.compareDocumentPosition(active) & Node.DOCUMENT_POSITION_FOLLOWING);
                }
                """), await FocusDiagnosticsAsync(page));
            await WaitForVisibleFocusAsync(page);
            await page.Locator("#closeAthleteDetailsModal").FocusAsync();
            await page.Keyboard.PressAsync("Escape");
            await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
            Assert.False(await page.Locator("header").EvaluateAsync<bool>("e => e.inert"));
            Assert.False(await page.Locator("body").EvaluateAsync<bool>("e => e.classList.contains('no-scroll')"));
            // A profile that opened with the page has no opener: focus meets the
            // athlete's own row on the board behind it.
            Assert.True(await page.EvaluateAsync<bool>("""
                () => document.activeElement.matches('#athleteLeaderboard tr[aria-current="location"] a.athlete-name')
                    && document.activeElement.getAttribute('href') === '/athlete/michael-lustgarten'
                """), await FocusDiagnosticsAsync(page));
            // The rows between the leaders and that athlete fold into one mark
            // with their count. Opening it continues the board from rank 11.
            var fold = page.Locator("#athleteLeaderboard tr.leaderboard-fold");
            Assert.True(await fold.EvaluateAsync<bool>("""
                fold => {
                    const shown = row => row && !row.hidden && row.style.display !== 'none';
                    let before = fold.previousElementSibling;
                    while (before && !shown(before)) before = before.previousElementSibling;
                    let after = fold.nextElementSibling;
                    while (after && !(shown(after) && after.dataset.athleteName)) after = after.nextElementSibling;
                    return shown(fold) && before?.id === 'rank-10' && fold.textContent === `+${Number(after?.dataset.rank) - 11}`;
                }
                """), await FocusDiagnosticsAsync(page));
            Assert.True(await fold.Locator(".leaderboard-fold-count").EvaluateAsync<bool>("""
                async count => {
                    await document.fonts.ready;
                    const text = document.createRange();
                    text.selectNodeContents(count);
                    const label = text.getBoundingClientRect();
                    const box = count.getBoundingClientRect();
                    return count.scrollWidth <= count.clientWidth && count.scrollHeight <= count.clientHeight
                        && label.left >= box.left + 3 && label.right <= box.right - 3;
                }
                """));
            var leader = await page.Locator("#rank-10 a.athlete-name").ElementHandleAsync();
            await page.EvaluateAsync("""
                document.addEventListener('lwc:standings-ready', () => window.boardFiltered = true);
                """);
            await fold.Locator("button").FocusAsync();
            await page.Keyboard.PressAsync("Enter");
            await Assertions.Expect(fold).ToBeHiddenAsync();
            await Assertions.Expect(page.Locator("#rank-11 a.athlete-name")).ToBeFocusedAsync();
            await Assertions.Expect(page.Locator("#leaderboard-peek")).ToBeHiddenAsync();
            Assert.True(await leader.EvaluateAsync<bool>("link => link.isConnected && !window.boardFiltered"));

            // Editing the board must not resurrect the closed profile on reload.
            await page.Locator("#athleteSearch").FillAsync("lustgarten");
            await page.WaitForFunctionAsync("() => new URL(location.href).searchParams.has('search')");
            Assert.Equal("/", new Uri(page.Url).AbsolutePath);
            await Assertions.Expect(page.Locator("#athleteLeaderboard [aria-current=location]")).ToHaveCountAsync(0);
            await page.Locator("#athleteSearch").ClearAsync();
            await Assertions.Expect(page.Locator("#athleteLeaderboard tr[data-athlete-name]:visible")).ToHaveCountAsync(7);
        }
        finally { release.TrySetResult(); }
    }

    [Theory]
    [InlineData(390, false)]
    [InlineData(1440, true)]
    public async Task Profile_KeyboardFocusSurvivesThePinnedHeaderHandoff(int width, bool reduced)
    {
        await using var context = await NewContextAsync(width, 900, reduced);
        await RouteRivalEventAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/michael-lustgarten");
        await RevealAthleteStoryAsync(page);
        var content = page.Locator("#detailsModal .modal-content");

        foreach (var (pinned, inline) in new[]
        {
            ("#stickyCloseBtn", "#closeAthleteDetailsModal"),
            ("#stickyAthleteName", ".athlete-steps .athlete-find"),
            ("[data-step=next]", ".athlete-steps [data-step=next]")
        })
        {
            await content.EvaluateAsync("e => e.scrollTo({top:e.scrollHeight,behavior:'instant'})");
            var control = page.Locator("#modalStickyHeader.visible " + pinned);
            await control.EvaluateAsync("e => e.focus({preventScroll:true})");
            await Assertions.Expect(control).ToBeFocusedAsync();
            await content.EvaluateAsync("e => e.scrollTo({top:0,behavior:'instant'})");
            await Assertions.Expect(page.Locator("#detailsModal .modal-content > " + inline)).ToBeFocusedAsync();
            await WaitForVisibleFocusAsync(page);
        }
    }

    [Theory]
    [InlineData(1440)]
    [InlineData(390)]
    public async Task Profile_TextCaretKeepsItsKeysWithoutChangingAthletes(int width)
    {
        await using var context = await NewContextAsync(width);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/michael-lustgarten");
        var content = page.Locator("#detailsModal .modal-content");
        await Assertions.Expect(content).Not.ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-loading"));
        await page.Locator("#closeAthleteDetailsModal").FocusAsync();
        var originalSlug = await content.GetAttributeAsync("data-athlete-slug");

        foreach (var selected in new[] { false, true })
        foreach (var key in new[] { "ArrowLeft", "ArrowRight", "Home", "End" })
        {
            await page.Locator("#athleteName").EvaluateAsync("""
                (el, selected) => {
                    const text = [...el.childNodes].find(node => node.nodeType === Node.TEXT_NODE && node.textContent.trim());
                    getSelection().collapse(text, 4);
                    if (selected) getSelection().extend(text, 8);
                }
                """, selected);
            await page.EvaluateAsync("() => window.addEventListener('keydown', e => window.keyHandled = e.defaultPrevented, {once:true})");
            await page.Keyboard.PressAsync(key);
            Assert.False(await page.EvaluateAsync<bool>("window.keyHandled"));
            await Assertions.Expect(content).ToHaveAttributeAsync("data-athlete-slug", originalSlug!);
        }

        await page.EvaluateAsync("() => getSelection().removeAllRanges()");
        await page.Keyboard.PressAsync("ArrowRight");
        await Assertions.Expect(content).Not.ToHaveAttributeAsync("data-athlete-slug", originalSlug!);
    }

    [Fact]
    public async Task Profile_ReverseTabSkipsTheStickyHeaderAsTheProfileReturnsToTheTop()
    {
        await using var context = await NewContextAsync(1440, 900);
        await RouteRivalEventAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/michael-lustgarten", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await RevealAthleteStoryAsync(page);
        await Assertions.Expect(page.Locator("#modalStickyHeader.visible")).ToBeVisibleAsync();
        // Replay the scroll caused by focusing Close in the same frame as
        // Shift+Tab, before the pending scroll event can unpin the header.
        await page.EvaluateAsync("""
            () => {
                document.getElementById('closeAthleteDetailsModal').focus({preventScroll:true});
                document.addEventListener('keydown', function returnToTop(event) {
                    if (event.key !== 'Tab') return;
                    document.removeEventListener('keydown', returnToTop, true);
                    document.querySelector('#detailsModal .modal-content').scrollTo({top:0, behavior:'instant'});
                }, true);
            }
            """);
        await page.Keyboard.PressAsync("Shift+Tab");
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        Assert.True(await page.EvaluateAsync<bool>("!!document.activeElement.closest('#proofsGallery')"),
            await FocusDiagnosticsAsync(page));
        await WaitForVisibleFocusAsync(page);
        await page.Keyboard.PressAsync("Tab");
        Assert.True(await page.EvaluateAsync<bool>("document.activeElement.matches('#closeAthleteDetailsModal, #stickyCloseBtn')"),
            await FocusDiagnosticsAsync(page));
    }

    [Theory]
    [InlineData(390, false)]
    [InlineData(1440, true)]
    public async Task Profile_HeaderActionsKeepFocusWhenTheNamePinsAndUnpins(int width, bool reduced)
    {
        await using var context = await NewContextAsync(width, 844, reduced);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/michael-lustgarten", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var content = page.Locator("#detailsModal .modal-content[data-athlete-slug]:not(.is-loading)");
        var close = content.Locator("#closeAthleteDetailsModal");
        var find = content.Locator(":scope > .athlete-steps .athlete-find");
        var pinnedFind = page.Locator("#stickyAthleteName");
        await close.FocusAsync();
        await content.Locator("#athlete-proofs").EvaluateAsync("el => el.scrollIntoView({ block: 'end', behavior: 'instant' })");
        await Assertions.Expect(page.Locator("#stickyCloseBtn")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(pinnedFind).ToBeFocusedAsync();
        Assert.True(await content.EvaluateAsync<bool>("""
            card => card.scrollTop > 0 && [...card.querySelectorAll(':scope > .athlete-steps button, #closeAthleteDetailsModal')]
                .every(action => action.tabIndex < 0)
            """));

        await content.EvaluateAsync("card => card.scrollTo({ top: 0, behavior: 'instant' })");
        await Assertions.Expect(page.Locator("#modalStickyHeader")).ToBeHiddenAsync();
        await Assertions.Expect(find).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Shift+Tab");
        await Assertions.Expect(close).ToBeFocusedAsync();
        await WaitForVisibleFocusAsync(page);

        // The profile can move behind the open search. Escape should return
        // to the same action in the header the reader can see now.
        await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(page.Locator("#athleteFinderSearch")).ToBeFocusedAsync();
        await content.EvaluateAsync("card => card.scrollTo({ top: 900, behavior: 'instant' })");
        await Assertions.Expect(page.Locator("#modalStickyHeader")).ToBeVisibleAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(pinnedFind).ToBeFocusedAsync();
        await WaitForVisibleFocusAsync(page);

        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(page.Locator("#athleteFinderSearch")).ToBeFocusedAsync();
        await content.EvaluateAsync("card => card.scrollTo({ top: 0, behavior: 'instant' })");
        await Assertions.Expect(page.Locator("#modalStickyHeader")).ToBeHiddenAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(find).ToBeFocusedAsync();
        await WaitForVisibleFocusAsync(page);
    }

    [Theory]
    [InlineData(1440)]
    [InlineData(390)]
    public async Task Profile_ReverseTabKeepsFocusInPlaceWhenTheStoryArrives(int width)
    {
        await using var context = await NewContextAsync(width, 900);
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await HoldRivalEventAsync(context, requested, release);
        var page = await context.NewPageAsync();
        try
        {
            await page.GotoAsync("/athlete/michael-lustgarten", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.Locator("#detailsModal .modal-content")).Not.ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-loading"));
            await page.Locator("#closeAthleteDetailsModal").FocusAsync();
            await page.Keyboard.PressAsync("Shift+Tab");
            await WaitForVisibleFocusAsync(page);
            // Reaching the end asks for the story, which then arrives above the focus.
            await requested.Task.WaitAsync(TimeSpan.FromSeconds(15));
            var before = await page.EvaluateAsync<double>("() => document.activeElement.getBoundingClientRect().top");
            release.TrySetResult();
            await WaitForAthleteStoryAsync(page);
            var after = await page.EvaluateAsync<double>("() => document.activeElement.getBoundingClientRect().top");
            Assert.True(Math.Abs(after - before) <= 1, $"The focused control moved from {before} to {after}. {await FocusDiagnosticsAsync(page)}");
            await WaitForVisibleFocusAsync(page);
        }
        finally { release.TrySetResult(); }
    }

    [Theory]
    [InlineData(1440)]
    [InlineData(390)]
    [InlineData(195)] // 390 physical pixels at 200% page zoom.
    public async Task Profile_HighlightsBadgeKeepsItsEventInViewAndReturnsFocus(int width)
    {
        await using var context = await NewContextAsync(width, 844);
        await context.RouteAsync("**/api/events**", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = JsonSerializer.Serialize(Enumerable.Range(1, 30).Select(day => new {
                Id = $"badge-{day}", Type = 5, Text = "slug[michael_lustgarten] badge[Podium] cat[Global] val[] place[1]",
                OccurredAt = new DateTimeOffset(2026, 1, 31 - day, 12, 0, 0, TimeSpan.Zero), Relevance = 10
            }))
        }));
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/michael-lustgarten", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.Locator("#detailsModal .modal-content")).Not.ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-loading"));
        await RevealAthleteStoryAsync(page);
        // The story keeps a career's latest three moments and its first one.
        foreach (var day in new[] { 2, 3, 30 })
        {
            var badge = page.Locator($"#athleteHighlights tr[data-event-id='badge-{day}'] .badge-class").First;
            // Rest the badge mid-screen, and press it only once the profile above has settled.
            var before = await page.EvaluateAsync<double>("""
                async day => {
                    const dialog = document.querySelector('#detailsModal .modal-content');
                    const badge = document.querySelector(`#athleteHighlights tr[data-event-id='badge-${day}'] .badge-class`);
                    dialog.style.scrollBehavior = 'auto';
                    for (let still = 0, i = 0; still < 10 && i < 300; i++) {
                        const off = badge.getBoundingClientRect().top - 420;
                        still = Math.abs(off) < 1 ? still + 1 : 0;
                        if (!still) dialog.scrollTop += off;
                        await new Promise(requestAnimationFrame);
                    }
                    return dialog.scrollTop;
                }
                """, day);
            var spot = (await badge.BoundingBoxAsync())!;
            if (day == 3)
            {
                // Touch activation can leave focus on the profile until the dialog opens.
                await badge.EvaluateAsync("""
                    badge => {
                        badge.addEventListener('pointerdown', event => event.preventDefault(), { once: true });
                        badge.ownerDocument.addEventListener('beforetoggle', event => {
                            if (event.target.matches('dialog.badge-tip') && event.newState === 'open')
                                badge.dataset.focusedAtOpen = String(badge.ownerDocument.activeElement === badge);
                        }, { capture: true, once: true });
                    }
                    """);
            }
            await page.Mouse.ClickAsync(spot.X + spot.Width / 2, spot.Y + spot.Height / 2);
            var phone = width <= 390;
            var tip = page.Locator(".badge-tip[role='dialog']");
            await Assertions.Expect(tip).ToBeVisibleAsync();
            if (day == 3) await Assertions.Expect(badge).ToHaveAttributeAsync("data-focused-at-open", "true");
            var box = (await tip.BoundingBoxAsync())!;
            var owner = (await badge.BoundingBoxAsync())!;
            Assert.InRange(box.Y, 0, 844 - box.Height);
            if (phone)
            {
                await Assertions.Expect(tip).ToHaveAttributeAsync("aria-modal", "true");
                Assert.InRange(box.Y + box.Height, 843, 845);
                if (day == 3)
                {
                    // The keyboard shrinks the visual viewport under the open sheet.
                    await PhonePopupBottomBrowserTests.SetKeyboardViewportAsync(page, 444);
                    var keyboardBox = (await tip.BoundingBoxAsync())!;
                    Assert.InRange(keyboardBox.Y + keyboardBox.Height, 443, 445);
                    await PhonePopupBottomBrowserTests.SetKeyboardViewportAsync(page, 844);
                    // A wheel gesture on the backdrop must leave the profile in place.
                    await page.Mouse.MoveAsync(width / 2, 250);
                    await page.Mouse.WheelAsync(0, 200);
                    await page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
                    // WebKit can scroll the embedding page after the native dialog has taken focus.
                    await page.Locator("#detailsModal .modal-content").EvaluateAsync("""
                        async scroller => {
                            scroller.scrollBy({ top: 180, behavior: 'instant' });
                            await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                        }
                        """);
                }
            }
            else
            {
                Assert.True(Math.Min(Math.Abs(owner.Y - box.Y - box.Height), Math.Abs(box.Y - owner.Y - owner.Height)) < 80,
                    $"The desktop explanation belongs beside its badge: badge {owner.Y}, card {box.Y}-{box.Y + box.Height}.");
            }
            Assert.InRange(owner.Y - spot.Y, -1, 1);
            var overflow = await tip.Locator(".badge-tip-content").EvaluateAsync<int[]>(
                "e => [e.scrollHeight - e.clientHeight, e.scrollWidth - e.clientWidth]");
            Assert.All(overflow, delta => Assert.InRange(delta, 0, 1));
            Assert.InRange(await tip.EvaluateAsync<int>("e => e.scrollWidth - e.clientWidth"), 0, 1);
            Assert.InRange(await page.Locator("#detailsModal .modal-content").EvaluateAsync<double>("e => e.scrollTop") - before, -1, 1);
            if (day == 3) await tip.GetByRole(AriaRole.Button, new() { Name = "Close badge details" }).ClickAsync();
            else await page.Keyboard.PressAsync("Escape");
            await Assertions.Expect(tip).ToBeHiddenAsync();
            await Assertions.Expect(badge).ToBeFocusedAsync();
            Assert.InRange((await badge.BoundingBoxAsync())!.Y - spot.Y, -1, 1);
            Assert.InRange(await page.Locator("#detailsModal .modal-content").EvaluateAsync<double>("e => e.scrollTop") - before, -1, 1);
            await Assertions.Expect(page.Locator("#detailsModal")).ToBeVisibleAsync();
        }
    }

    [Theory]
    [InlineData(390)]
    [InlineData(1440)]
    public async Task AthleteHighlights_ShortHistoryFitsTheRivalPreviewAndKeepsItsBadgeUntilFocusReturns(int width)
    {
        await using var context = await NewContextAsync(width);
        await context.RouteAsync("**/api/events**", route => route.FulfillAsync(new() {
            ContentType = "application/json",
            Body = """
                [
                  {"Id":"test","Type":13,"Text":"slug[michael_lustgarten] date[2026-10-01]","OccurredAt":"2026-10-03T12:00:00Z"},
                  {"Id":"rival","Type":2,"Text":"slug[michael_lustgarten] rank[3] prev[siim_land]","OccurredAt":"2026-10-02T12:00:00Z"},
                  {"Id":"badge","Type":5,"Text":"slug[michael_lustgarten] badge[Podcast]","OccurredAt":"2026-10-01T12:00:00Z"},
                  {"Id":"joined","Type":1,"Text":"slug[michael_lustgarten]","OccurredAt":"2026-09-30T12:00:00Z"}
                ]
                """
        }));
        await context.RouteAsync("**/api/data/athletes", async route =>
        {
            var response = await route.FetchAsync();
            var athletes = System.Text.Json.Nodes.JsonNode.Parse(await response.TextAsync())!.AsArray();
            var siim = athletes.Single(athlete => (string?)athlete?["Name"] == "Siim Land")!;
            siim["Badges"] = System.Text.Json.Nodes.JsonNode.Parse("""[{"Label":"Perfect application"}]""");
            await route.FulfillAsync(new() { Json = athletes });
        });
        var page = await context.NewPageAsync();
        // The profile's story opens a rival in place; the athlete's own
        // Highlights on /events preview the rival's card.
        await page.GotoAsync("/events?athlete=michael-lustgarten", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var rival = page.Locator("#events-root .event-message a[href*='/athlete/siim-land']").First;
        await rival.WaitForAsync();
        await rival.ScrollIntoViewIfNeededAsync();
        await page.Keyboard.PressAsync("Shift");
        await rival.FocusAsync();
        var preview = page.Locator("#eventAthletePreview");
        await Assertions.Expect(preview).ToBeVisibleAsync();
        Assert.InRange(await preview.EvaluateAsync<int>("e => e.scrollHeight - e.clientHeight"), 0, 1);
        var badge = preview.Locator(".badge-class[role=button]").First;
        await badge.FocusAsync();
        await page.Clock.InstallAsync();
        await page.Keyboard.PressAsync("Enter");
        var sheet = page.Locator(".badge-tip[role=dialog]");
        await Assertions.Expect(sheet).ToBeVisibleAsync();
        Assert.InRange(await sheet.Locator(".badge-tip-content").EvaluateAsync<int>("e => e.scrollHeight - e.clientHeight"), 0, 1);
        // Let the preview's pending focusout dismissal run while reading the sheet.
        await page.Clock.RunForAsync(500);
        await Assertions.Expect(preview).ToBeVisibleAsync();
        await Assertions.Expect(sheet).ToBeVisibleAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(badge).ToBeFocusedAsync();
        await Assertions.Expect(preview).ToBeVisibleAsync();
    }

    [Theory]
    [InlineData(1440)]
    [InlineData(390)]
    public async Task Profile_ReverseTabRevealsItsTargetWhileTheStoryIsPending(int width)
    {
        await using var context = await NewContextAsync(width, 900);
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await HoldRivalEventAsync(context, requested, release);
        var page = await context.NewPageAsync();
        try
        {
            await page.GotoAsync("/athlete/michael-lustgarten", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await Assertions.Expect(page.Locator("#detailsModal .modal-content")).Not.ToHaveClassAsync(new System.Text.RegularExpressions.Regex("is-loading"));
            await page.Locator("#closeAthleteDetailsModal").FocusAsync();
            await page.Keyboard.PressAsync("Shift+Tab");
            Assert.True(await page.EvaluateAsync<bool>("!!document.activeElement.closest('#detailsModal') && !document.activeElement.closest('#athleteHighlights')"),
                await FocusDiagnosticsAsync(page));
            await WaitForVisibleFocusAsync(page);
            await requested.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.True(await page.Locator("#athleteHighlights").IsHiddenAsync());
            await WaitForVisibleFocusAsync(page);
        }
        finally { release.TrySetResult(); }
    }

    [Theory]
    [InlineData("/", 390, 100, true)]
    [InlineData("/events", 320, 200, false)]
    [InlineData("/event-board-embed.html?athlete=michael-lustgarten&embed=1", 1440, 100, true)]
    public async Task EventDisclosure_HidesClosedLinksAndFitsLongContent(string path, int width, int textPercent, bool reduced)
    {
        await using var context = await NewContextAsync(width, 900, reduced);
        await context.RouteAsync("**/api/events**", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = JsonSerializer.Serialize(new[] { new {
                Id = "interaction-event", Type = 6,
                Text = "Announcement slug[michael-lustgarten]\n\n" + string.Join("\n\n", Enumerable.Repeat("Long details keep every line readable at enlarged text sizes.", 45)) + "\n\n[Read more](https://example.test/details)",
                OccurredAt = DateTimeOffset.UtcNow, Relevance = 10
            } })
        }));
        var page = await context.NewPageAsync();
        await page.GotoAsync(path, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var toggle = page.Locator(".custom-event-expander").First;
        await toggle.WaitForAsync();
        await page.EvaluateAsync("p => document.documentElement.style.fontSize = p + '%'", textPercent);
        if (path == "/events")
        {
            await page.EvaluateAsync("() => document.fonts.ready");
            Assert.Equal(1, await page.Locator("#eventBoardTitle").EvaluateAsync<int>("""
                heading => {
                    const range = document.createRange(); range.selectNodeContents(heading);
                    return new Set([...range.getClientRects()].map(rect => Math.round(rect.top))).size;
                }
                """));
        }
        await toggle.FocusAsync();
        await page.Keyboard.PressAsync("Tab");
        Assert.False(await page.EvaluateAsync<bool>("!!document.activeElement.closest('.custom-event-content')"));
        var content = page.Locator(".custom-event-content").First;
        Assert.True(await content.EvaluateAsync<bool>("e => e.inert && e.getAttribute('aria-hidden') === 'true'"));
        if (!reduced)
        {
            Assert.True(await toggle.EvaluateAsync<bool>("""
                button => {
                    button.click();
                    const panel = document.querySelector('.custom-event-content');
                    for (const animation of panel.getAnimations()) {
                        animation.pause();
                        animation.currentTime = animation.effect.getComputedTiming().endTime / 2;
                    }
                    return panel.clientHeight > 0 && panel.clientHeight < panel.firstElementChild.scrollHeight
                        && !panel.inert && panel.getAttribute('aria-hidden') === 'false';
                }
                """));
            await CaptureAsync(page, "disclosure-intermediate");
            await content.EvaluateAsync("e => e.getAnimations().forEach(animation => animation.play())");
        }
        else await toggle.ClickAsync();
        await Assertions.Expect(toggle).ToHaveAttributeAsync("aria-expanded", "true");
        await page.WaitForFunctionAsync("() => { const e = document.querySelector('.custom-event-content'); return e.clientHeight > 1400 && e.clientHeight >= e.firstElementChild.scrollHeight - 1; }");
        Assert.True(await content.EvaluateAsync<bool>("e => e.scrollHeight > 1400"));
        await toggle.FocusAsync();
        await page.Keyboard.PressAsync("Tab");
        Assert.True(await page.EvaluateAsync<bool>("!!document.activeElement.closest('.custom-event-content')"));
        await CaptureAsync(page, $"disclosure-{width}-{textPercent}");
        await toggle.ClickAsync();
        await Assertions.Expect(content).ToHaveAttributeAsync("aria-hidden", "true");
        // Interrupt both directions before their animations settle.
        await page.EvaluateAsync("() => { const b = document.querySelector('.custom-event-expander'); b.click(); b.click(); b.click(); }");
        await page.WaitForFunctionAsync("() => { const e = document.querySelector('.custom-event-content'); return e.clientHeight > 1400 && e.clientHeight >= e.firstElementChild.scrollHeight - 1 && !e.inert; }");
        await toggle.ClickAsync();
        await page.WaitForFunctionAsync("() => document.querySelector('.custom-event-content').clientHeight === 0");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RankAndEventDeepLinks_RespectMotionPreference(bool reduced)
    {
        await using var context = await NewContextAsync(390, 844, reduced);
        await context.AddInitScriptAsync("""
            window.uiScrollRequests = [];
            const original = Element.prototype.scrollIntoView;
            Element.prototype.scrollIntoView = function(options) {
                if (this.id === 'rank-4' || this.dataset.eventId?.startsWith('motion-'))
                    window.uiScrollRequests.push(options.behavior);
                return original.call(this, options);
            };
            """);
        await context.RouteAsync("**/api/events**", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = JsonSerializer.Serialize(new[] { new {
                Id = "motion-event", Type = 6, Text = "Motion test\n\n[Read more](https://example.test/story)",
                OccurredAt = DateTimeOffset.UtcNow, Relevance = 10
            }, new {
                Id = "motion-note", Type = 6, Text = "A short announcement without extra details.",
                OccurredAt = DateTimeOffset.UtcNow, Relevance = 10
            } })
        }));
        var page = await context.NewPageAsync();
        foreach (var path in new[] { "/leaderboard#rank-4", "/events?event=motion-event", "/events?event=motion-note" })
        {
            await page.GotoAsync(path, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.WaitForFunctionAsync("() => window.uiScrollRequests.length > 0");
            Assert.Equal(reduced ? "instant" : "smooth", await page.EvaluateAsync<string>("window.uiScrollRequests[0]"));
            if (path.EndsWith("event=motion-event", StringComparison.Ordinal))
            {
                await Assertions.Expect(page.Locator(".custom-event-expander")).ToHaveAttributeAsync("aria-expanded", "true");
                Assert.False(await page.Locator(".custom-event-content").EvaluateAsync<bool>("e => e.inert"));
            }
        }
    }

    [Fact]
    public async Task StickyHeader_RecalculatesAfterResizeAndTextChangesWithoutScrolling()
    {
        await using var context = await NewContextAsync(1440, 900);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/about");
        await page.EvaluateAsync("() => document.fonts.ready");
        await page.EvaluateAsync("() => { document.documentElement.style.overflowAnchor = 'none'; scrollTo({ top: 45, behavior: 'instant' }); }");
        await page.SetViewportSizeAsync(390, 844);
        var compactPlay = page.Locator("#site-sticky-header.visible:not([inert]) .scrolled-button");
        await Assertions.Expect(compactPlay).ToBeInViewportAsync();

        // At the same scroll position the enlarged banner puts its own Play
        // control back on screen, even when the compact bar is taller than the banner.
        await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
        var bannerPlay = page.Locator("header[role=banner]:not([aria-hidden=true]) .join-game");
        await Assertions.Expect(bannerPlay).ToBeInViewportAsync();
        await Assertions.Expect(compactPlay).ToHaveCountAsync(0);
        Assert.Equal(45, await page.EvaluateAsync<int>("scrollY"));
        await page.SetViewportSizeAsync(844, 390);
        await CaptureAsync(page, "header-landscape-enlarged");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(50)]
    [InlineData(150)]
    public async Task ProfileAndViewer_ReopenDuringClosingKeepTheirNewestState(int reversalMs)
    {
        await using var context = await NewContextAsync(844, 390, false);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/athlete/michael-lustgarten");
        await page.WaitForFunctionAsync("() => !document.querySelector('#detailsModal .modal-content').classList.contains('is-loading')");
        await page.EvaluateAsync("openEnlargedView(document.querySelector('#modalProfilePic'), { pushHistory: false })");
        await Assertions.Expect(page.Locator(".lwc-viewer")).ToHaveAttributeAsync("data-state", "open");
        // Native picture animations use the browser animation timeline, which
        // Playwright's timer clock does not advance. Observe their real states.
        Assert.True(await page.EvaluateAsync<bool>("""
            delay => {
                closeEnlargedView();
                const stillModal = document.querySelector('.lwc-viewer').matches(':modal');
                setTimeout(() => openEnlargedView(document.querySelector('#modalProfilePic'), { pushHistory: false }), delay);
                return stillModal;
            }
            """, reversalMs));
        await Assertions.Expect(page.Locator(".lwc-viewer")).ToHaveAttributeAsync("data-state", "open");
        await Assertions.Expect(page.Locator(".lwc-viewer")).ToHaveAttributeAsync("aria-hidden", "false");
        Assert.False(await page.Locator(".lwc-viewer").EvaluateAsync<bool>("e => e.inert"));
        Assert.True(await page.Locator(".lwc-viewer").EvaluateAsync<bool>("e => e.matches(':modal')"));
        await page.EvaluateAsync("closeEnlargedView(document.querySelector('.lwc-viewer'))");
        await Assertions.Expect(page.Locator(".lwc-viewer")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#modalProfilePic")).ToBeFocusedAsync();
        await page.Clock.InstallAsync();
        await page.EvaluateAsync("closeModal({ fromHistory: true })");
        await page.Clock.RunForAsync(reversalMs);
        await page.EvaluateAsync("window.openAthleteModalBySlug('michael-lustgarten', { suppressGuessMyAge: true })");
        await page.Clock.RunForAsync(300);
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeVisibleAsync();
        Assert.True(await page.Locator("header").EvaluateAsync<bool>("e => e.inert"));
        await page.Clock.ResumeAsync();
    }

    [Fact]
    public async Task Profile_OverlappingCloseRequestsKeepTheOriginalOpener()
    {
        await using var context = await NewContextAsync(1280, 900, false);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard?search=michael");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        var opener = page.Locator(".leaderboard tbody .athlete-name").Filter(new() { HasText = "Michael Lustgarten" }).First;
        await opener.PressAsync("Enter");
        await page.WaitForFunctionAsync("() => document.querySelector('#detailsModal').style.display === 'block' && !document.querySelector('.modal-content').classList.contains('is-loading')");
        await page.EvaluateAsync("() => { closeModal({ fromHistory: true }); closeModal({ fromHistory: true }); }");
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
        await Assertions.Expect(opener).ToBeFocusedAsync();
    }

    [Fact]
    public async Task Profile_ReopeningBeforeTheFadeFinishesKeepsTheOriginalOpener()
    {
        await using var context = await NewContextAsync(1280, 900, false);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/leaderboard?search=michael");
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        var opener = page.Locator(".leaderboard tbody .athlete-name").Filter(new() { HasText = "Michael Lustgarten" }).First;
        await opener.PressAsync("Enter");
        await page.WaitForFunctionAsync("() => !document.querySelector('.modal-content').classList.contains('is-loading')");
        await page.EvaluateAsync("() => { closeModal({ fromHistory: true }); window.openAthleteModalBySlug('michael-lustgarten', { suppressGuessMyAge: true }); }");
        await page.WaitForFunctionAsync("() => !document.querySelector('.modal-content').classList.contains('is-loading')");
        await page.EvaluateAsync("closeModal({ fromHistory: true })");
        await Assertions.Expect(page.Locator("#detailsModal")).ToBeHiddenAsync();
        await Assertions.Expect(opener).ToBeFocusedAsync();
    }

    [Theory]
    [InlineData("/about")]
    [InlineData("/history")]
    [InlineData("/ruleset")]
    [InlineData("/media")]
    [InlineData("/rejuvenation-olympics")]
    [InlineData("/privacy")]
    [InlineData("/unsubscribe")]
    [InlineData("/error/404.html")]
    [InlineData("/error/502.html")]
    [InlineData("/error/503.html")]
    [InlineData("/error/504.html")]
    public async Task PublicDocumentsAndRecovery_ReflowWithEnlargedText(string path)
    {
        await using var context = await NewContextAsync(320, 740);
        var page = await context.NewPageAsync();
        await page.GotoAsync(path, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
        await page.EvaluateAsync("() => document.fonts.ready");
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth + 1"), path);
        await page.Keyboard.PressAsync("Tab");
        Assert.True(await page.EvaluateAsync<bool>("document.activeElement !== document.body && document.activeElement.getClientRects().length > 0"), path);
        await CaptureAsync(page, "reflow-" + path.Trim('/').Replace('/', '-'));
    }

    [Fact]
    public async Task LoadingToAlert_RestoresFocusAndReleasesScrollOnlyAfterDismissal()
    {
        await using var context = await NewContextAsync();
        var page = await context.NewPageAsync();
        await page.GotoAsync("/pheno-age");
        await page.Locator("#dob-year").FocusAsync();
        await page.EvaluateAsync("showLoading()");
        await page.EvaluateAsync("() => { hideLoading(); void customAlert('Verification error'); }");
        await Assertions.Expect(page.Locator("#custom-alert-close")).ToBeFocusedAsync();
        Assert.True(await page.Locator("body").EvaluateAsync<bool>("e => e.classList.contains('no-scroll')"));
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.Locator("#custom-alert-close")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator("#dob-year")).ToBeFocusedAsync();
        Assert.False(await page.Locator("body").EvaluateAsync<bool>("e => e.classList.contains('no-scroll')"));
    }

    private static async Task WaitForVisibleFocusAsync(IPage page)
    {
        try
        {
            await page.WaitForFunctionAsync("""
                () => {
                    let element = document.activeElement;
                    const frame = element.tagName === 'IFRAME' ? element : null;
                    let rect = element.getBoundingClientRect();
                    if (frame) {
                        element = frame.contentDocument.activeElement;
                        const child = element.getBoundingClientRect();
                        rect = { left: rect.left + child.left, top: rect.top + child.top, width: child.width, height: child.height };
                    }
                    if (!rect.width || !rect.height) return false;
                    const hit = document.elementFromPoint(rect.left + rect.width / 2, rect.top + rect.height / 2);
                    return frame ? hit === frame : !!hit && element.contains(hit);
                }
                """, options: new() { Timeout = 5000 });
        }
        catch (TimeoutException)
        {
            await CaptureAsync(page, "focus-failure");
            throw new Xunit.Sdk.XunitException(await FocusDiagnosticsAsync(page));
        }
    }

    private static Task<string> FocusDiagnosticsAsync(IPage page) => page.EvaluateAsync<string>("""
        () => JSON.stringify({ active:document.activeElement.outerHTML.slice(0,200),
            activeRect:document.activeElement.getBoundingClientRect().toJSON(),
            frameRect:document.querySelector('#events-frame')?.getBoundingClientRect().toJSON(),
            childRect:document.querySelector('#events-frame')?.contentDocument?.activeElement?.getBoundingClientRect().toJSON(),
            scrollers:[...document.querySelectorAll('#detailsModal, #detailsModal .modal-content')].map(e => ({id:e.id, className:e.className, top:e.scrollTop, height:e.clientHeight, total:e.scrollHeight})),
            frame:document.querySelector('#events-frame')?.contentDocument?.activeElement?.outerHTML.slice(0,200),
            controls:[...document.querySelectorAll('#detailsModal a[href], #detailsModal button')]
                .filter(e => e.getClientRects().length && !e.closest('[hidden], [inert]'))
                .map(e => e.id || e.tagName + ':' + e.textContent.slice(0,25)) })
        """);

    private static async Task CaptureAsync(IPage page, string name)
    {
        if (Environment.GetEnvironmentVariable("LWC_UI_CAPTURE_DIR") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        await page.ScreenshotAsync(new() { Path = Path.Combine(directory, name + ".png") });
    }
}
