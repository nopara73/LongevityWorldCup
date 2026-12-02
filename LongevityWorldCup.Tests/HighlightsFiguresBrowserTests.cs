using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

// The Highlights page draws what happened beside each sentence: a place in a top ten
// as a flight of ten steps, years gained on one scale for the whole feed, and a
// newcomer's flag. One athlete's moments of a day share one portrait.
[Collection(BrowserTestCollections.WorkloadB)]
public sealed class HighlightsFiguresBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    private const string Athletes = """
        [
          {"Key":"fig-ada","Name":"Ada Figure","CurrentPlacement":6,"Flag":"Hungary","ProfilePic":"/assets/favicon-64x64.png"},
          {"Key":"fig-bo","Name":"Bo Figure","CurrentPlacement":2,"Flag":"Estonia"},
          {"Key":"fig-cy","Name":"Cy Figure","CurrentPlacement":30,"Flag":"Hungary"}
        ]
        """;

    private const string Events = """
        [
          {"Id":"fig-rank","Type":2,"Text":"slug[fig-ada] rank[6] prev[fig-bo] prevPlace[9]","OccurredAt":"2026-11-20T12:00:00Z","Relevance":10},
          {"Id":"fig-entered","Type":12,"Text":"slug[fig-ada] clock[pheno] place[2] prev[fig-bo] improvement[-6.56] ageReduction[-14.2]","OccurredAt":"2026-11-20T11:00:00Z","Relevance":10},
          {"Id":"fig-small","Type":10,"Text":"slug[fig-cy] clock[pheno] from[41.59] to[40.59]","OccurredAt":"2026-11-18T12:00:00Z","Relevance":10},
          {"Id":"fig-big","Type":10,"Text":"slug[fig-bo] clock[pheno] from[43.12] to[33.97]","OccurredAt":"2026-11-16T12:00:00Z","Relevance":10},
          {"Id":"fig-joined","Type":1,"Text":"slug[fig-cy]","OccurredAt":"2026-11-14T12:00:00Z","Relevance":5},
          {"Id":"fig-crowd","Type":11,"Text":"slug[fig-bo] place[5] prevPlace[7] prev[fig-ada] crowdAge[46.5] crowdCount[862]","OccurredAt":"2026-11-12T12:00:00Z","Relevance":10},
          {"Id":"fig-challenge","Type":8,"Text":"challenge[longevitymaxxing] pid[p1] name[Ada Figure] place[1] checkedIn[14] points[125] days[14] slug[fig-ada] completed[1]","OccurredAt":"2026-11-10T12:00:00Z","Relevance":10},
          {"Id":"fig-partial","Type":10,"Text":"slug[fig-cy] clock[pheno] from[52]","OccurredAt":"2026-11-08T12:00:00Z","Relevance":10},
          {"Id":"fig-legacy","Type":2,"Text":"slug[fig-ada] prev[fig-bo]","OccurredAt":"2026-11-07T12:00:00Z","Relevance":10}
        ]
        """;

    [Theory]
    [InlineData(1440, "light")]
    [InlineData(390, "dark")]
    public async Task Figures_DrawThePlacesYearsAndFlagsTheirEventsName(int width, string scheme)
    {
        await using var context = await OpenAsync(width, scheme, ReducedMotion.Reduce);
        var page = context.Pages[0];
        var problems = await page.EvaluateAsync<string[]>(
            """
            () => {
                const issues = [];
                const row = id => document.querySelector(`tr.main-row[data-event-id="${id}"]`);
                const steps = id => [...row(id).querySelectorAll('.event-ladder > i')].map(step => step.dataset.step).join();
                const expect = (id, actual, wanted) => { if (actual !== wanted) issues.push(`${id}: ${actual}, expected ${wanted}`); };
                const above = n => Array(n).fill('above'), below = n => Array(n).fill('below'), climbed = n => Array(n).fill('climbed');
                // Steps run from the tenth place to the first.
                expect('fig-rank', steps('fig-rank'), [...below(1), ...climbed(3), 'now', ...above(5)].join());
                expect('fig-entered', steps('fig-entered'), [...below(8), 'now', ...above(1)].join());
                expect('fig-crowd', steps('fig-crowd'), [...below(3), ...climbed(2), 'now', ...above(4)].join());
                expect('fig-challenge', steps('fig-challenge'), [...below(9), 'now'].join());
                if (row('fig-legacy')?.querySelector('.event-ladder')) issues.push('a current rank was drawn as a historical result');
                if (row('fig-partial').querySelector('.event-gain')) issues.push('an incomplete result has a gain');
                const heights = [...row('fig-rank').querySelectorAll('.event-ladder > i')].map(step => step.getBoundingClientRect().height);
                if (heights.some((height, i) => i && height <= heights[i - 1])) issues.push(`steps do not rise: ${heights}`);
                const gold = getComputedStyle(row('fig-challenge').querySelector('[data-step="now"]')).backgroundColor;
                expect('fig-challenge', gold, 'rgb(255, 215, 0)');
                for (const id of ['fig-small', 'fig-big', 'fig-joined']) if (row(id).querySelector('.event-ladder')) issues.push(`${id} has steps`);

                // Years gained share one scale: the bar ends at the new age, its knob on that end.
                const gain = id => {
                    const lane = row(id).querySelector('.event-gain').getBoundingClientRect();
                    const bar = row(id).querySelector('.event-gain > i').getBoundingClientRect();
                    const knob = row(id).querySelector('.event-gain > b').getBoundingClientRect();
                    if (Math.abs(bar.right - lane.right) > .5) issues.push(`${id}: the bar does not start at the old age`);
                    if (Math.abs(knob.left + knob.width / 2 - bar.left) > .5) issues.push(`${id}: the knob is not at the new age`);
                    return bar.width / lane.width;
                };
                const small = gain('fig-small'), big = gain('fig-big');
                if (Math.abs(big - 1) > .005) issues.push(`the largest gain fills ${big} of its lane`);
                if (Math.abs(small - 1 / 9.15) > .005) issues.push(`a one-year gain fills ${small} of its lane`);

                // A measurement stands under its steps, without brackets.
                const measure = row('fig-crowd').querySelector('.event-figure .event-measurement');
                expect('fig-entered', row('fig-entered').querySelector('.event-measurement')?.textContent.trim(), '-6.6 years');
                expect('fig-crowd', measure?.textContent.trim(), '46.5 years, 862 guesses');
                const ladder = row('fig-crowd').querySelector('.event-ladder').getBoundingClientRect();
                if (innerWidth > 600 && measure.getBoundingClientRect().top < ladder.bottom - 1) issues.push('the measurement is not under its steps');

                // A newcomer arrives under their flag.
                if (!row('fig-joined').querySelector('.event-flag .fi.fi-hu')) issues.push('the newcomer has no flag');
                if (row('fig-joined').querySelector('.event-figure').getAttribute('aria-hidden') === 'true') issues.push('the figure hides its row from assistive technology');
                if (document.documentElement.scrollWidth > innerWidth) issues.push('page overflows');
                return issues;
            }
            """);
        Assert.True(problems.Length == 0, $"{width}px {scheme}: {string.Join("; ", problems)}");
    }

    [Theory]
    [InlineData(1440)]
    [InlineData(390)]
    public async Task AnAthletesMomentsOfADay_ShareOnePortraitAndKeepTheirSubject(int width)
    {
        await using var context = await OpenAsync(width, "light", ReducedMotion.Reduce);
        var page = context.Pages[0];
        var problems = await page.EvaluateAsync<string[]>(
            """
            () => {
                const issues = [];
                const lead = document.querySelector('tr.main-row[data-event-id="fig-rank"]');
                const repeat = document.querySelector('tr.main-row[data-event-id="fig-entered"]');
                if (!lead.classList.contains('athlete-lead') || !repeat.classList.contains('athlete-repeat')) issues.push('the run is not marked');
                const portrait = lead.querySelector('.avatar').getBoundingClientRect().width;
                if (Math.abs(portrait - (innerWidth > 600 ? 48 : 40)) > 1) issues.push(`the lead portrait is ${portrait}px`);
                if (repeat.querySelector('.avatar').getClientRects().length) issues.push('the portrait repeats');
                const mark = repeat.querySelector('.event-kind').getBoundingClientRect();
                if (Math.abs(mark.width - 28) > 1) issues.push(`the repeated moment's mark is ${mark.width}px`);
                const subject = repeat.querySelector('.event-sentence > .name-and-rank');
                if (subject.getBoundingClientRect().width > 1) issues.push('the name repeats');
                if (!repeat.querySelector('.event-sentence').textContent.trim().startsWith('Ada Figure')) issues.push('the sentence lost its subject');
                if ([...subject.querySelectorAll('a')].some(link => link.tabIndex !== -1)) issues.push('a hidden name stays in the tab order');
                if ([...lead.querySelectorAll('.event-sentence > .name-and-rank a')].some(link => link.tabIndex === -1)) issues.push('the lead name left the tab order');
                for (const id of ['fig-small', 'fig-joined'])
                    if (document.querySelector(`tr.main-row[data-event-id="${id}"]`).matches('.athlete-repeat, .athlete-lead')) issues.push(`${id} joined another day's run`);
                return issues;
            }
            """);
        Assert.True(problems.Length == 0, $"{width}px: {string.Join("; ", problems)}");
    }

    [Fact]
    public async Task Figures_PlayOnlyForNews()
    {
        await using var context = await OpenAsync(1440, "light", ReducedMotion.NoPreference);
        var page = context.Pages[0];
        await page.WaitForFunctionAsync("() => document.querySelector('tr[data-event-id=\"fig-rank\"] .event-figure[data-seen]')");
        Assert.True(await page.EvaluateAsync<bool>("() => window.__figureMoves.some(target => target.closest('tr[data-event-id=\"fig-rank\"]'))"),
            "A new climb does not play when it comes into view.");

        await page.ReloadAsync();
        await page.Locator("tr.main-row[data-event-id='fig-challenge']").WaitForAsync();
        Assert.Equal(0, await page.Locator("tr.main-row[data-news]").CountAsync());
        Assert.False(await page.EvaluateAsync<bool>("() => window.__figureMoves.some(target => target.closest('.event-figure'))"),
            "A climb the reader has already met plays again on the next visit.");

        await page.Locator("tr[data-event-id='fig-rank'] .event-sentence a").First.HoverAsync();
        await page.Locator(".event-pulse button").First.HoverAsync();
        Assert.Equal(0, await page.EvaluateAsync<int>("() => window.__figureMoves.length"));

        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
        await page.EvaluateAsync("() => localStorage.removeItem('lwcEventsSeenAt:v1:viewAll')");
        await page.ReloadAsync();
        await page.WaitForFunctionAsync("() => document.querySelector('tr[data-news][data-event-id=\"fig-rank\"] .event-figure[data-seen]')");
        Assert.Equal(0, await page.EvaluateAsync<int>("() => window.__figureMoves.length"));
    }

    [Fact]
    public async Task Refresh_UpdatesOnlyTheFlagAndPlaysOnlyNewResults()
    {
        await using var context = await OpenAsync(1440, "light", ReducedMotion.NoPreference);
        var page = context.Pages[0];
        const string refresh = """
            () => new Promise(resolve => document.querySelector('main.event-board-page').dispatchEvent(
                new CustomEvent('lwc:pull-refresh', {detail: {waitUntil: resolve}})))
            """;
        await page.EvaluateAsync("""
            () => {
                const rank = document.querySelector('tr[data-event-id="fig-rank"]');
                window.__rankDetached = false;
                new MutationObserver(records => {
                    if (records.some(r => [...r.removedNodes].some(node => node.contains(rank))))
                        window.__rankDetached = true;
                }).observe(document.querySelector('#eventsTable'), {childList: true, subtree: true});
            }
            """);
        await page.RouteAsync("**/api/data/athletes", route => route.FulfillAsync(new()
        {
            ContentType = "application/json", Body = Athletes.Replace("Hungary", "Estonia")
        }));
        await page.EvaluateAsync(refresh);
        Assert.Equal(1, await page.Locator("tr[data-event-id='fig-joined'] .event-flag .fi-ee").CountAsync());
        Assert.False(await page.EvaluateAsync<bool>("() => window.__rankDetached"));

        var incoming = Events.Insert(Events.IndexOf('[') + 1, """
            {"Id":"fresh","Type":2,"Text":"slug[fig-ada] rank[3] prevPlace[5]","OccurredAt":"2026-11-21T12:00:00Z","Relevance":10},
            {"Id":"backfill","Type":2,"Text":"slug[fig-bo] rank[7] prevPlace[9]","OccurredAt":"2026-11-19T12:00:00Z","Relevance":10},
            """);
        await page.RouteAsync("**/api/events", route => route.FulfillAsync(new() { ContentType = "application/json", Body = incoming }));
        await page.EvaluateAsync(refresh);
        await page.Locator("tr[data-event-id='fresh'] .event-figure").ScrollIntoViewIfNeededAsync();
        await page.WaitForFunctionAsync("() => window.__figureMoves.some(el => el.closest('tr[data-event-id=\"fresh\"]'))");
        await page.Locator("tr[data-event-id='backfill']").ScrollIntoViewIfNeededAsync();
        Assert.Equal(0, await page.Locator("tr[data-event-id='backfill'][data-news]").CountAsync());
        Assert.False(await page.EvaluateAsync<bool>("() => window.__figureMoves.some(el => el.closest('tr[data-event-id=\"backfill\"]'))"));
    }

    private async Task<IBrowserContext> OpenAsync(int width, string scheme, ReducedMotion motion)
    {
        var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 900 },
            ColorScheme = scheme == "dark" ? ColorScheme.Dark : ColorScheme.Light,
            ReducedMotion = motion,
            IsMobile = width < 600,
            HasTouch = width < 600
        });
        await context.AddInitScriptAsync(
            """
            window.__figureMoves = [];
            const animate = Element.prototype.animate;
            Element.prototype.animate = function (...args) {
                if (this.closest?.('.event-figure')) window.__figureMoves.push(this);
                return animate.apply(this, args);
            };
            """);
        await context.RouteAsync("**/api/data/athletes", route => route.FulfillAsync(new() { ContentType = "application/json", Body = Athletes }));
        await context.RouteAsync("**/api/events", route => route.FulfillAsync(new() { ContentType = "application/json", Body = Events }));
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/events");
        await page.Locator("tr.main-row[data-event-id='fig-challenge']").WaitForAsync();
        return context;
    }
}
