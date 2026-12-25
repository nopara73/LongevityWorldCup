using System.Text.Json;
using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

// Each Highlights entry says what kind of moment it is from its portrait, names
// read as names instead of a row of underlines, and badges sit on the text line.
[Collection(BrowserTestCollections.WorkloadB)]
public sealed class HighlightsEventAnatomyBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    private const string Events =
        """
        [
          { "Id": "a-joined", "Type": 1, "Text": "slug[ada_aging]", "OccurredAt": "2026-10-20T10:00:00Z", "Relevance": 5 },
          { "Id": "a-rank", "Type": 2, "Text": "slug[ada_aging] rank[3] prev[bo_biomarker]", "OccurredAt": "2026-10-19T10:00:00Z", "Relevance": 10 },
          { "Id": "a-badge", "Type": 5, "Text": "slug[bo_biomarker] badge[Best domain – vitamin D] cat[Global] val[] place[1]", "OccurredAt": "2026-10-18T10:00:00Z", "Relevance": 10 },
          { "Id": "a-pro", "Type": 9, "Text": "slug[bo_biomarker]", "OccurredAt": "2026-10-17T10:00:00Z", "Relevance": 10 },
          { "Id": "a-younger", "Type": 10, "Text": "slug[ada_aging] clock[pheno] from[41.94] to[40.29]", "OccurredAt": "2026-10-16T10:00:00Z", "Relevance": 10 },
          { "Id": "a-crowd", "Type": 11, "Text": "slug[bo_biomarker] place[5] prevPlace[7] prev[ada_aging] crowdAge[46.5] crowdCount[862]", "OccurredAt": "2026-10-15T10:00:00Z", "Relevance": 10 },
          { "Id": "a-improvement", "Type": 12, "Text": "slug[ada_aging] clock[bortz] place[5] prev[bo_biomarker] improvement[-1.19] ageReduction[-15.9]", "OccurredAt": "2026-10-14T10:00:00Z", "Relevance": 10 },
          { "Id": "a-test", "Type": 13, "Text": "slug[bo_biomarker] date[2026-04-14]", "OccurredAt": "2026-10-13T10:00:00Z", "Relevance": 5 },
          { "Id": "a-season", "Type": 7, "Text": "slug[ada_aging] season[2025] place[2] clock[PhenoAge] ageDiff[-5.28]", "OccurredAt": "2026-10-12T10:00:00Z", "Relevance": 10 },
          { "Id": "a-challenge", "Type": 8, "Text": "challenge[longevitymaxxing] pid[p1] name[Ada Aging] place[1] checkedIn[14] points[125] days[14] slug[ada_aging] completed[1]", "OccurredAt": "2026-10-11T10:00:00Z", "Relevance": 10 },
          { "Id": "a-donation", "Type": 3, "Text": "tx[abc] sats[8455]", "OccurredAt": "2026-10-10T10:00:00Z", "Relevance": 5 }
        ]
        """;

    [Theory]
    [InlineData(1280, "light")]
    [InlineData(390, "dark")]
    public async Task PhenoTop10AppearsOnHomepageEventsAndAthleteHistory(int width, string scheme)
    {
        await using var context = await NewContextAsync(width, scheme);
        const string phenoEvent = """
            [{"Id":"pheno-top10","Type":14,"Text":"slug[ada_aging] place[6] prevPlace[8] prev[bo_biomarker] ageReduction[-20.4]","OccurredAt":"2026-11-09T10:00:00Z","Relevance":10}]
            """;
        await context.RouteAsync("**/api/events", route => route.FulfillAsync(new()
        {
            ContentType = "application/json", Body = phenoEvent
        }));
        var page = await context.NewPageAsync();
        foreach (var path in new[] { "/", "/events" })
        {
            await page.GotoAsync(path, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            var row = page.Locator("tr.main-row[data-event-id='pheno-top10']");
            await Assertions.Expect(row).ToContainTextAsync("climbed from 8th to 6th in Pheno Age");
            await Assertions.Expect(row).ToContainTextAsync("age reduction: -20.4");
            await Assertions.Expect(row.GetByRole(AriaRole.Link, new() { Name = "Pheno Age", Exact = true }))
                .ToHaveAttributeAsync("href", "/league/pheno");
            Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= innerWidth"));
            if (path == "/events" && Environment.GetEnvironmentVariable("LWC_PHENO_CAPTURE_DIR") is { Length: > 0 } capture)
            {
                Directory.CreateDirectory(capture);
                await row.ScrollIntoViewIfNeededAsync();
                await row.ScreenshotAsync(new() { Path = Path.Combine(capture, $"pheno-{width}-{scheme}.png") });
            }
        }
        await page.GotoAsync($"/event-board-embed.html?embed=1&athlete=bo-biomarker&rows=all&theme={scheme}",
            new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var lost = page.Locator("tr.main-row[data-event-id='pheno-top10']");
        await Assertions.Expect(lost).ToContainTextAsync("lost the 6th Pheno Age position to");
        Assert.Equal(1, await lost.Locator(".fa-arrow-trend-down").CountAsync());
    }

    private const string Athletes =
        """
        [
          { "AthleteSlug": "ada_aging", "Name": "Ada Aging", "CurrentPlacement": 3, "ProfilePicThumb": "/missing/ada-aging.webp" },
          { "AthleteSlug": "bo_biomarker", "Name": "Bo Biomarker", "CurrentPlacement": 12 }
        ]
        """;

    private const string RankingEvents =
        """
        [
          { "Id": "pheno-ranking", "Type": 12, "Text": "slug[ada_aging] clock[pheno] place[5] prev[bo_biomarker] improvement[-5.6]", "OccurredAt": "2026-10-20T10:00:00Z", "Relevance": 10 },
          { "Id": "bortz-ranking", "Type": 12, "Text": "slug[ada_aging] clock[Bortz Age] place[3] prevPlace[5] prev[bo_biomarker] improvement[-1.2]", "OccurredAt": "2026-10-19T10:00:00Z", "Relevance": 10 },
          { "Id": "crowd-ranking", "Type": 11, "Text": "slug[ada_aging] place[4] prev[bo_biomarker] crowdAge[46.5] crowdCount[862]", "OccurredAt": "2026-10-18T10:00:00Z", "Relevance": 10 }
        ]
        """;

    [Theory]
    [InlineData(1280)]
    [InlineData(390)]
    public async Task RankingHighlightsLinkToTheirLeaguesOnHomepageAndEvents(int width)
    {
        await using var context = await NewContextAsync(width, "light");
        var events = System.Text.Json.Nodes.JsonNode.Parse(RankingEvents)!.AsArray();
        await context.RouteAsync("**/api/events", route => route.FulfillAsync(new()
        {
            ContentType = "application/json", Body = "[" + events[0]!.ToJsonString() + "]"
        }));
        var page = await context.NewPageAsync();
        await page.GotoAsync("/", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var row = page.Locator("tr.main-row[data-event-id='pheno-ranking']");
        await Assertions.Expect(row).ToContainTextAsync("entered the top 10 at 5th in Pheno Improvement");
        var homeLink = row.GetByRole(AriaRole.Link, new() { Name = "Pheno Improvement", Exact = true });
        await Assertions.Expect(homeLink).ToHaveAttributeAsync("href", "/league/improvement");
        Assert.Contains("underline", await homeLink.EvaluateAsync<string>("e => getComputedStyle(e).textDecorationLine"));
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= innerWidth"));
        if (Environment.GetEnvironmentVariable("LWC_HIGHLIGHTS_LEAGUE_CAPTURE_DIR") is { Length: > 0 } capture)
        {
            Directory.CreateDirectory(capture);
            await row.ScrollIntoViewIfNeededAsync();
            await page.Locator("#events-root-index").ScreenshotAsync(new() { Path = Path.Combine(capture, $"homepage-{width}.png") });
        }

        await homeLink.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await page.WaitForURLAsync("**/league/improvement");

        await context.RouteAsync("**/api/events", route => route.FulfillAsync(new()
        {
            ContentType = "application/json", Body = RankingEvents
        }));
        await page.GotoAsync("/events", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        foreach (var (id, name, href) in new[]
        {
            ("pheno-ranking", "Pheno Improvement", "/league/improvement"),
            ("bortz-ranking", "Bortz Improvement", "/league/bortz-improvement"),
            ("crowd-ranking", "Crowd Age", "/league/crowd")
        })
        {
            var league = page.Locator($"tr.main-row[data-event-id='{id}']")
                .GetByRole(AriaRole.Link, new() { Name = name, Exact = true });
            await Assertions.Expect(league).ToHaveAttributeAsync("href", href);
            Assert.Null(await league.GetAttributeAsync("target"));
        }
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= innerWidth"));
        var crowd = page.Locator("tr.main-row[data-event-id='crowd-ranking'] .event-league-link");
        await crowd.ClickAsync();
        await page.WaitForURLAsync("**/league/crowd");
    }

    [Fact]
    public async Task ProfileRankingHighlightsLinkToLeaguesForGainsAndLosses()
    {
        await using var context = await NewContextAsync(390, "dark");
        await context.RouteAsync("**/api/events", route => route.FulfillAsync(new()
        {
            ContentType = "application/json", Body = RankingEvents
        }));
        var page = await context.NewPageAsync();
        foreach (var (athlete, verb) in new[] { ("ada-aging", "in"), ("bo-biomarker", "lost") })
        {
            await page.GotoAsync($"/event-board-embed.html?embed=1&athlete={athlete}&rows=all&linkNames=false&theme=dark",
                new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            foreach (var (id, name, href) in new[]
            {
                ("pheno-ranking", "Pheno Improvement", "/league/improvement"),
                ("bortz-ranking", "Bortz Improvement", "/league/bortz-improvement"),
                ("crowd-ranking", "Crowd Age", "/league/crowd")
            })
            {
                var row = page.Locator($"tr.main-row[data-event-id='{id}']");
                await Assertions.Expect(row).ToContainTextAsync(verb);
                var league = row.GetByRole(AriaRole.Link, new() { Name = name, Exact = true });
                await Assertions.Expect(league).ToHaveAttributeAsync("href", href);
                Assert.Equal("_blank", await league.GetAttributeAsync("target"));
                Assert.Contains("noopener", await league.GetAttributeAsync("rel"));
                Assert.Contains("underline", await league.EvaluateAsync<string>("e => getComputedStyle(e).textDecorationLine"));
            }
            Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= innerWidth"));
            if (Environment.GetEnvironmentVariable("LWC_HIGHLIGHTS_LEAGUE_CAPTURE_DIR") is { Length: > 0 } capture)
            {
                Directory.CreateDirectory(capture);
                await page.Locator("#events-root").ScreenshotAsync(new() { Path = Path.Combine(capture, $"profile-{athlete}.png") });
            }
        }

        var bortz = page.Locator("tr.main-row[data-event-id='bortz-ranking'] .event-league-link");
        var popup = await page.RunAndWaitForPopupAsync(() => bortz.ClickAsync());
        await Assertions.Expect(popup).ToHaveURLAsync(new System.Text.RegularExpressions.Regex(@"/league/bortz-improvement$"));
        await popup.CloseAsync();
    }

    [Theory]
    [InlineData(1280, "light")]
    [InlineData(390, "dark")]
    public async Task EachAthleteMomentCarriesItsKindOnThePortrait(int width, string scheme)
    {
        await using var context = await OpenEventsAsync(width, scheme);
        var page = context.Pages[0];

        var expected = new Dictionary<string, string>
        {
            ["a-joined"] = "joined",
            ["a-rank"] = "rank",
            ["a-badge"] = "badge",
            ["a-pro"] = "pro",
            ["a-younger"] = "younger",
            ["a-crowd"] = "crowd",
            ["a-improvement"] = "improvement",
            ["a-challenge"] = "challenge"
        };
        foreach (var (id, kind) in expected)
        {
            var mark = page.Locator($"tr.main-row[data-event-id='{id}'] td.col-avatar .event-kind");
            Assert.True(await mark.CountAsync() == 1, $"{id} has no kind mark; rows: "
                + string.Join(",", await page.Locator("tr.main-row").EvaluateAllAsync<string[]>("rows => rows.map(r => r.dataset.eventId)")));
            Assert.Equal(kind, await mark.GetAttributeAsync("data-kind"));
            Assert.Equal("true", await mark.GetAttributeAsync("aria-hidden"));
        }

        // Rows that are already an icon carry no second mark.
        Assert.Equal(0, await page.Locator("tr.main-row[data-event-id='a-donation'] .event-kind").CountAsync());

        var problems = await page.EvaluateAsync<string[]>(
            """
            () => {
                const issues = [];
                for (const mark of document.querySelectorAll('.event-board-page .event-kind')) {
                    const row = mark.closest('tr').dataset.eventId;
                    const portrait = mark.parentElement.querySelector('.avatar, .avatar-fallback');
                    if (!portrait) { issues.push(`${row}: mark lost its portrait`); continue; }
                    const p = portrait.getBoundingClientRect(), m = mark.getBoundingClientRect();
                    const style = getComputedStyle(mark);
                    if (style.display === 'none' || m.width < 14 || m.width > 20) issues.push(`${row}: mark is ${m.width}px`);
                    // It sits on the portrait's lower right edge, not beside it.
                    const cx = m.left + m.width / 2, cy = m.top + m.height / 2;
                    if (cx < p.left + p.width / 2 || cx > p.right + 2 || cy < p.top + p.height / 2 || cy > p.bottom + 2)
                        issues.push(`${row}: mark is not on the portrait's lower right`);
                    const luminance = color => {
                        const channels = color.match(/[\d.]+/g).slice(0, 3).map(Number).map(v => {
                            const c = v / 255;
                            return c <= .04045 ? c / 12.92 : ((c + .055) / 1.055) ** 2.4;
                        });
                        return channels[0] * .2126 + channels[1] * .7152 + channels[2] * .0722;
                    };
                    const ink = luminance(getComputedStyle(mark.querySelector('i')).color);
                    const fill = luminance(style.backgroundColor);
                    const contrast = (Math.max(ink, fill) + .05) / (Math.min(ink, fill) + .05);
                    if (contrast < 3) issues.push(`${row}: glyph contrast is ${contrast.toFixed(2)}:1`);
                }
                if (document.documentElement.scrollWidth > innerWidth) issues.push('page overflows horizontally');
                return issues;
            }
            """);
        Assert.True(problems.Length == 0, $"{width}px {scheme}: {string.Join("; ", problems)}");
    }

    [Fact]
    public async Task ABrokenPortraitKeepsItsKindMark()
    {
        await using var context = await OpenEventsAsync(1280, "light");
        var page = context.Pages[0];
        var frame = page.Locator("tr.main-row[data-event-id='a-joined'] .event-avatar-frame");
        await Assertions.Expect(frame.Locator(".avatar-fallback")).ToHaveTextAsync("AA");
        Assert.Equal(0, await frame.Locator("img").CountAsync());
        Assert.Equal("joined", await frame.Locator(".event-kind").GetAttributeAsync("data-kind"));
        var link = frame.Locator("..");
        Assert.Equal("/athlete/ada-aging", await link.GetAttributeAsync("href"));
        Assert.Equal("Ada Aging", await link.GetAttributeAsync("aria-label"));
        Assert.Equal("ada-aging", await link.GetAttributeAsync("data-athlete-slug"));
    }

    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    public async Task ProfileFeedKeepsLossMeaningAndBrokenPortraitNavigation(string scheme)
    {
        await using var context = await NewContextAsync(390, scheme);
        var page = await context.NewPageAsync();
        await page.GotoAsync($"/event-board-embed.html?embed=1&athlete=bo-biomarker&rows=all&theme={scheme}",
            new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var rank = page.Locator("tr.main-row[data-event-id='a-rank']");
        await Assertions.Expect(rank).ToContainTextAsync("lost");
        await Assertions.Expect(rank.Locator(".event-kind")).ToHaveAttributeAsync("data-lost", "true");
        // Every row is about the same face, so the mark stands on the line alone.
        Assert.Equal("grid", await rank.Locator(".event-kind").EvaluateAsync<string>("e => getComputedStyle(e).display"));
        Assert.Equal(0, await rank.Locator(".avatar, .avatar-fallback").CountAsync());
        Assert.Equal(1, await rank.Locator(".fa-arrow-trend-down").CountAsync());
        Assert.Equal("test", await page.Locator("tr.main-row[data-event-id='a-test'] .event-kind").GetAttributeAsync("data-kind"));

        // Ada's profile projects Bo's Crowd Age gain as Ada's loss, retaining
        // the winner's original new-tab name link.
        await page.GotoAsync($"/event-board-embed.html?embed=1&athlete=ada-aging&rows=all&theme={scheme}",
            new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var lostCrowd = page.Locator("tr.main-row[data-event-id='a-crowd']");
        await Assertions.Expect(lostCrowd).ToContainTextAsync("lost");
        await Assertions.Expect(lostCrowd.Locator(".event-kind")).ToHaveAttributeAsync("data-lost", "true");
        Assert.Equal(1, await lostCrowd.Locator(".fa-arrow-trend-down").CountAsync());
        var winner = lostCrowd.GetByRole(AriaRole.Link, new() { Name = "Bo Biomarker", Exact = true });
        Assert.Equal("/athlete/bo-biomarker", await winner.GetAttributeAsync("href"));
        Assert.Equal("_blank", await winner.GetAttributeAsync("target"));
        Assert.Equal("season", await page.Locator("tr.main-row[data-event-id='a-season'] .event-kind").GetAttributeAsync("data-kind"));

        // Ask for Bo's profile again, with an event that mentions Ada but gives no
        // loss projection. The broken image must keep its own new-tab link.
        var moreEvents = System.Text.Json.Nodes.JsonNode.Parse(Events)!.AsArray();
        moreEvents.Add(System.Text.Json.Nodes.JsonNode.Parse("""{"Id":"cross-portrait","Type":1,"Text":"slug[ada_aging] slug[bo_biomarker]","OccurredAt":"2026-10-22T10:00:00Z"}"""));
        await context.RouteAsync("**/api/events", route => route.FulfillAsync(new() {ContentType="application/json", Body=moreEvents.ToJsonString()}));
        await page.GotoAsync($"/event-board-embed.html?embed=1&athlete=bo-biomarker&rows=all&theme={scheme}",
            new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var portrait = page.Locator("tr.main-row[data-event-id='cross-portrait'] .avatar-link");
        await Assertions.Expect(portrait.Locator(".avatar-fallback")).ToHaveTextAsync("AA");
        Assert.Equal("/athlete/ada-aging", await portrait.GetAttributeAsync("href"));
        Assert.Equal("_blank", await portrait.GetAttributeAsync("target"));
        Assert.Contains("noopener", await portrait.GetAttributeAsync("rel"));
        await context.RouteAsync("**/athlete/ada-aging", route => route.FulfillAsync(new() {ContentType="text/html", Body="<title>Ada destination</title>"}));
        var popup = await page.RunAndWaitForPopupAsync(() => portrait.ClickAsync());
        await Assertions.Expect(popup).ToHaveURLAsync(new System.Text.RegularExpressions.Regex(@"/athlete/ada-aging$"));
        await popup.CloseAsync();
    }

    [Fact]
    public async Task UnknownAndAggregateEventsKeepTheirExistingMeaning()
    {
        await using var context = await NewContextAsync(1280, "light");
        var extra = System.Text.Json.Nodes.JsonNode.Parse(Events)!.AsArray();
        extra.Add(System.Text.Json.Nodes.JsonNode.Parse("""{"Id":"unknown","Type":987,"Text":"An unfamiliar event","OccurredAt":"2026-10-21T10:00:00Z"}"""));
        extra.Add(System.Text.Json.Nodes.JsonNode.Parse("""{"Id":"second-badge","Type":5,"Text":"slug[bo_biomarker] badge[PhenoAge - lowest] cat[Global] val[] place[2]","OccurredAt":"2026-10-18T10:00:05Z"}"""));
        extra.Add(System.Text.Json.Nodes.JsonNode.Parse("""{"Id":"no-athlete-challenge","Type":8,"Text":"name[Challenge Guest] place[4] checkedIn[0] points[0] days[14]","OccurredAt":"2026-10-21T09:00:00Z"}"""));
        await context.RouteAsync("**/api/events", route => route.FulfillAsync(new() {ContentType="application/json", Body=extra.ToJsonString()}));
        var page = await context.NewPageAsync();
        await page.GotoAsync("/events", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.Locator("tr.main-row[data-event-id='unknown']")).ToContainTextAsync("An unfamiliar event");
        Assert.Equal(0, await page.Locator("tr.main-row[data-event-id='unknown'] .event-kind").CountAsync());
        var badges = page.Locator("tr.main-row[data-event-id='a-badge']");
        Assert.Equal("badge", await badges.Locator(".event-kind").GetAttributeAsync("data-kind"));
        await Assertions.Expect(badges).ToContainTextAsync("2");
        var challenge = page.Locator("tr.main-row[data-event-id='no-athlete-challenge']");
        Assert.Equal(0, await challenge.Locator(".event-kind").CountAsync());
        await Assertions.Expect(challenge).ToContainTextAsync("0/14 checked-in days and 0 points");
        Assert.Equal(new[] {"0/14", "0"}, await challenge.Locator(".count-accent").AllInnerTextsAsync());
    }

    [Theory]
    [InlineData(1280, "light")]
    [InlineData(390, "dark")]
    public async Task NamesReadAsNamesAndTheRankStaysQuiet(int width, string scheme)
    {
        await using var context = await OpenEventsAsync(width, scheme);
        var page = context.Pages[0];
        var row = page.Locator("tr.main-row[data-event-id='a-rank']");
        var name = row.Locator(".event-message .name-and-rank > a.event-athlete-link").First;
        var rank = row.Locator(".event-message .name-and-rank .placement-link").First;
        await Assertions.Expect(name).ToHaveTextAsync("Ada Aging");
        await Assertions.Expect(rank).ToHaveTextAsync("(#3)");

        var styles = await row.EvaluateAsync<string[]>(
            """
            row => {
                const name = getComputedStyle(row.querySelector('.name-and-rank > a.event-athlete-link'));
                const rank = getComputedStyle(row.querySelector('.name-and-rank .placement-link'));
                const text = getComputedStyle(row.querySelector('.event-message-cell'));
                return [name.textDecorationLine, name.fontWeight, rank.color, name.color,
                        String(parseFloat(rank.fontSize) < parseFloat(text.fontSize))];
            }
            """);
        Assert.Equal("none", styles[0]);
        Assert.True(int.Parse(styles[1]) >= 700, $"name weight {styles[1]}");
        Assert.NotEqual(styles[3], styles[2]);
        Assert.Equal("true", styles[4]);
        Assert.Equal(0, await row.Locator(".rank-badge strong[style]").CountAsync());
        Assert.Equal(await name.EvaluateAsync<string>("e => getComputedStyle(e).color"),
            await row.Locator(".rank-badge strong").First.EvaluateAsync<string>("e => getComputedStyle(e).color"));

        // Hover still shows it is a link.
        if (width > 600)
        {
            await name.HoverAsync();
            Assert.Contains("underline", await name.EvaluateAsync<string>("e => getComputedStyle(e).textDecorationLine"));
        }
        await rank.FocusAsync();
        await Assertions.Expect(rank).ToHaveCSSAsync("color",
            await name.EvaluateAsync<string>("e => getComputedStyle(e).color"));
        Assert.Contains("underline", await rank.EvaluateAsync<string>("e => getComputedStyle(e).textDecorationLine"));
    }

    [Fact]
    public async Task AnimatedRerendersReleaseOldRowsAndKeepOneResizeHandler()
    {
        await using var context = await NewContextAsync(1280, "light");
        await context.AddInitScriptAsync(
            """
            (() => {
                const listeners = new Set();
                const add = window.addEventListener, remove = window.removeEventListener;
                window.addEventListener = function(type, fn, options) {
                    if (type === 'resize') listeners.add(fn);
                    return add.call(this, type, fn, options);
                };
                window.removeEventListener = function(type, fn, options) {
                    if (type === 'resize') listeners.delete(fn);
                    return remove.call(this, type, fn, options);
                };
                const targets = new Set();
                const NativeObserver = window.IntersectionObserver;
                window.IntersectionObserver = class extends NativeObserver {
                    observed = new Set();
                    observe(element) { this.observed.add(element); targets.add(element); super.observe(element); }
                    unobserve(element) { this.observed.delete(element); targets.delete(element); super.unobserve(element); }
                    disconnect() { this.observed.forEach(element => targets.delete(element)); this.observed.clear(); super.disconnect(); }
                };
                window.eventLifecycle = () => ({
                    listeners: listeners.size,
                    detachedRows: [...targets].filter(element => element.matches('tr.row-appear') && !element.isConnected).length
                });
            })();
            """);
        var page = await context.NewPageAsync();
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.NoPreference });
        await page.GotoAsync("/events", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.WaitForFunctionAsync("() => document.querySelector('#events-root')?.getAttribute('aria-busy') === 'false'");
        var listeners = await page.EvaluateAsync<int>("() => eventLifecycle().listeners");
        for (var i = 0; i < 4; i++)
        {
            await page.EvaluateAsync("() => loadEventsTable(null, false)");
            await page.WaitForFunctionAsync("() => document.querySelector('#events-root')?.getAttribute('aria-busy') === 'false'");
        }
        Assert.Equal(listeners, await page.EvaluateAsync<int>("() => eventLifecycle().listeners"));
        Assert.Equal(0, await page.EvaluateAsync<int>("() => eventLifecycle().detachedRows"));
        var last = page.Locator("tr.main-row[data-event-id='a-donation']");
        await last.ScrollIntoViewIfNeededAsync();
        await page.SetViewportSizeAsync(1000, 700);
        await Assertions.Expect(last).ToHaveClassAsync(new System.Text.RegularExpressions.Regex(@"\bis-visible\b"));
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
        await page.EvaluateAsync("() => loadEventsTable(null, false)");
        await page.WaitForFunctionAsync("() => document.querySelector('#events-root')?.getAttribute('aria-busy') === 'false'");
        Assert.Equal(0, await page.Locator("tr.row-appear:not(.is-visible)").CountAsync());
        Assert.Equal(0, await page.EvaluateAsync<int>("() => eventLifecycle().detachedRows"));
    }

    [Theory]
    [InlineData(1280)]
    [InlineData(390)]
    public async Task ABadgeSitsOnItsTextLine(int width)
    {
        await using var context = await OpenEventsAsync(width, "light");
        var page = context.Pages[0];
        var offset = await page.Locator("tr.main-row[data-event-id='a-badge'] .event-message-cell").EvaluateAsync<double>(
            """
            cell => {
                const badge = cell.querySelector('.badge-class').getBoundingClientRect();
                const word = [...cell.querySelector('.event-sentence').childNodes].find(node => node.nodeType === 3 && node.textContent.includes('adds'));
                const range = document.createRange();
                range.selectNodeContents(word);
                const line = [...range.getClientRects()].filter(rect => rect.width > 0).pop();
                return (badge.top + badge.height / 2) - (line.top + line.height / 2);
            }
            """);
        Assert.InRange(offset, -3, 3);
    }

    [Fact]
    public async Task ChallengeResultsAccentOnlyTheirNumbers()
    {
        await using var context = await OpenEventsAsync(1280, "light");
        var page = context.Pages[0];
        var message = page.Locator("tr.main-row[data-event-id='a-challenge'] .event-message-cell");
        await Assertions.Expect(message).ToContainTextAsync("with 14/14 checked-in days and 125 points");
        var accents = await message.Locator(".count-accent").AllInnerTextsAsync();
        Assert.Equal(new[] { "14/14", "125" }, accents);
    }

    [Fact]
    public async Task HomepageAndProfileHistoryShowTheirKindMarks()
    {
        await using var context = await NewContextAsync(1280, "light");
        var page = await context.NewPageAsync();
        await page.GotoAsync("/", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var mark = page.Locator("#events-root tr.main-row .event-kind").First;
        await mark.WaitForAsync(new() { State = WaitForSelectorState.Attached });
        Assert.Equal("grid", await mark.EvaluateAsync<string>("e => getComputedStyle(e).display"));
        Assert.Equal("none", await page.Locator("#events-root .name-and-rank > a").First
            .EvaluateAsync<string>("e => getComputedStyle(e).textDecorationLine"));
        await page.GotoAsync("/event-board-embed.html?embed=1&athlete=ada-aging&rows=all", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await mark.WaitForAsync(new() { State = WaitForSelectorState.Attached });
        Assert.Equal("grid", await mark.EvaluateAsync<string>("e => getComputedStyle(e).display"));
    }

    [Fact]
    public async Task ProfileHistoryShowsDatesAndSentencesFromTheirFirstFrame()
    {
        await using var context = await NewContextAsync(390, "dark");
        var page = await context.NewPageAsync();
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.NoPreference });
        await page.AddInitScriptAsync("""
            window.arrivalOpacity = new Promise(resolve => {
                let first, frames = 0, minimum = 1;
                function sample(now) {
                    const row = document.querySelector('#events-embed-root tr.main-row.day-start');
                    if (row) {
                        first ??= now;
                        frames++;
                        for (const node of row.querySelectorAll('time, .event-message-cell')) {
                            let opacity = 1;
                            for (let el = node; el; el = el.parentElement) opacity *= Number(getComputedStyle(el).opacity);
                            minimum = Math.min(minimum, opacity);
                        }
                        if (frames >= 8 && now - first >= 600) { resolve(minimum); return; }
                    }
                    requestAnimationFrame(sample);
                }
                requestAnimationFrame(sample);
            });
            """);
        await page.GotoAsync("/event-board-embed.html?embed=1&athlete=ada-aging&rows=all&theme=dark");
        await page.Locator("tr.day-start time").First.WaitForAsync();
        Assert.Equal(1, await page.EvaluateAsync<double>("window.arrivalOpacity"));
    }

    [Theory]
    [InlineData("UTC")]
    [InlineData("Asia/Tokyo")]
    public async Task ProfileHistoryStampsEachLocalDayOnceAndOpensPastYears(string timezone)
    {
        await using var context = await NewContextAsync(390, "dark", timezone);
        await context.RouteAsync("**/api/events", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = """
                [
                  { "Id": "late", "Type": 2, "Text": "slug[ada_aging] rank[3] prev[bo_biomarker]", "OccurredAt": "2025-12-31T16:00:00Z" },
                  { "Id": "same-day", "Type": 9, "Text": "slug[ada_aging]", "OccurredAt": "2025-12-31T15:30:00Z" },
                  { "Id": "earlier", "Type": 2, "Text": "slug[bo_biomarker] rank[2] prev[ada_aging]", "OccurredAt": "2025-12-30T10:00:00Z" },
                  { "Id": "oldest", "Type": 1, "Text": "slug[ada_aging]", "OccurredAt": "2024-03-02T10:00:00Z" }
                ]
                """
        }));
        var page = await context.NewPageAsync();
        await page.Clock.SetFixedTimeAsync(new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc));
        await page.GotoAsync("/event-board-embed.html?embed=1&athlete=ada-aging&rows=all&linkNames=false&theme=dark",
            new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.Locator("tr.main-row[data-event-id='oldest']").WaitForAsync();
        // 16:00 UTC on New Year's Eve is already New Year's Day in Tokyo.
        var stamps = await page.Locator("tr.main-row").EvaluateAllAsync<string[]>("""
            rows => rows.map(row => [row.dataset.eventId, row.dataset.year || '',
                row.classList.contains('day-repeat') ? 'repeat' : row.querySelector('time').textContent].join('|'))
            """);
        Assert.Equal(timezone == "UTC"
            ? new[] { "late|2025|31 Dec", "same-day||repeat", "earlier||30 Dec", "oldest|2024|2 Mar" }
            : new[] { "late||1 Jan", "same-day||repeat", "earlier|2025|30 Dec", "oldest|2024|2 Mar" }, stamps);
        Assert.Equal("3", await page.Locator("tr[data-event-id='late'] .event-kind").GetAttributeAsync("data-place"));
        Assert.Null(await page.Locator("tr[data-event-id='earlier'] .event-kind").GetAttributeAsync("data-place"));
    }

    /// <summary>Crosses the profile history's container boundary in both directions, as its frame narrows and as its text grows.</summary>
    internal static async Task AssertProfileHistoryContainerBoundariesAsync(IPage page, ResponsiveContainerCondition[] conditions)
    {
        var condition = Assert.Single(conditions);
        Assert.Null(condition.Name);
        Assert.Equal("max", condition.Bound);
        Assert.Equal("rem", condition.Unit);
        Assert.Equal(15, condition.Value);
        // Two days of a past year, a second past year, an announcement, a badge and a rival.
        const string history = """
            [
              { "Id": "story", "Type": 6, "Text": "An announcement about the cup\n\nIts story names slug[ada_aging].", "OccurredAt": "2024-11-23T10:00:00Z" },
              { "Id": "lost", "Type": 2, "Text": "slug[bo_biomarker] rank[2] prev[ada_aging]", "OccurredAt": "2024-11-22T10:00:00Z" },
              { "Id": "badge", "Type": 5, "Text": "slug[ada_aging] badge[Podium] cat[Global] val[] place[1]", "OccurredAt": "2024-11-22T09:00:00Z" },
              { "Id": "joined", "Type": 1, "Text": "slug[ada_aging]", "OccurredAt": "2023-03-28T10:00:00Z" }
            ]
            """;
        Task FulfillEvents(IRoute route) => route.FulfillAsync(new() { ContentType = "application/json", Body = history });
        Task FulfillAthletes(IRoute route) => route.FulfillAsync(new() { ContentType = "application/json", Body = Athletes });
        await page.RouteAsync("**/api/events", FulfillEvents);
        await page.RouteAsync("**/api/data/athletes", FulfillAthletes);
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
        try
        {
            await NavigateAndSettleAsync(page, "/event-board-embed.html?embed=1&athlete=ada-aging&rows=all&linkNames=false&theme=dark");
            await page.Locator("tr.main-row[data-event-id='joined']").WaitForAsync();
            foreach (var fontSize in new[] { 16, 32 })
            {
                await page.EvaluateAsync("size => document.documentElement.style.fontSize = size + 'px'", fontSize);
                var threshold = condition.Value * fontSize;
                foreach (var delta in new[] { -1, 0, 1, 0, -1 })
                {
                    // The container is the whole frame, so the frame itself crosses the boundary.
                    var width = (int)threshold + delta;
                    await page.SetViewportSizeAsync(width, 900);
                    var scenario = $"{width}px, {fontSize}px text";
                    var result = await page.EvaluateAsync<JsonElement>("""
                        async () => {
                            await document.fonts.ready;
                            await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                            const root = document.getElementById('events-embed-root');
                            const rows = [...root.querySelectorAll('tr.main-row')];
                            const box = element => element.getBoundingClientRect();
                            const days = rows.filter(row => row.classList.contains('day-start')).map(row => {
                                const stamp = box(row.querySelector('time')), mark = box(row.querySelector('.event-avatar-frame'));
                                const cell = row.querySelector('.event-message-cell'), words = box(cell), style = getComputedStyle(cell);
                                const first = words.top + parseFloat(style.paddingTop), year = getComputedStyle(row, '::before');
                                return {
                                    above: stamp.bottom <= first + 1 && stamp.bottom <= mark.top + 1 && stamp.left >= mark.right - 1,
                                    beside: stamp.right <= mark.left + 1 && Math.abs((stamp.top + stamp.bottom - mark.top - mark.bottom) / 2) <= 2,
                                    markBeforeWords: mark.right <= words.left + 1,
                                    yearClear: !row.dataset.year || parseFloat(year.top) + parseFloat(year.height) <= stamp.top - box(row).top + 1,
                                    year: row.dataset.year || ''
                                };
                            });
                            return {
                                width: parseFloat(getComputedStyle(root).width),
                                dateColumn: parseFloat(getComputedStyle(rows[0]).gridTemplateColumns),
                                above: days.every(day => day.above), beside: days.every(day => day.beside),
                                clear: days.every(day => day.markBeforeWords && day.yearClear),
                                years: days.map(day => day.year).filter(Boolean).join(),
                                repeat: rows.filter(row => row.classList.contains('day-repeat')).every(row => box(row.querySelector('time')).width <= 1),
                                overflow: Math.max(0, document.documentElement.scrollWidth - innerWidth, root.scrollWidth - root.clientWidth,
                                    ...rows.map(row => row.querySelector('.event-message-cell')).map(cell => cell.scrollWidth - cell.clientWidth))
                            };
                        }
                        """);
                    var stacked = width <= threshold;
                    Assert.Equal(width, result.GetProperty("width").GetDouble(), 1);
                    Assert.True(result.GetProperty("dateColumn").GetDouble() == 0 == stacked, $"{scenario}: wrong date column.");
                    Assert.True(result.GetProperty(stacked ? "above" : "beside").GetBoolean(), $"{scenario}: a day's stamp is not {(stacked ? "above its words" : "beside its mark")}.");
                    Assert.True(result.GetProperty("clear").GetBoolean(), $"{scenario}: a mark, year or stamp touches its neighbour.");
                    Assert.Equal("2024,2023", result.GetProperty("years").GetString());
                    Assert.True(result.GetProperty("repeat").GetBoolean(), $"{scenario}: a repeated day shows its stamp again.");
                    Assert.True(result.GetProperty("overflow").GetDouble() <= 1, $"{scenario}: the history overflows.");
                }
            }
        }
        finally
        {
            await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Null });
            await page.UnrouteAsync("**/api/events", FulfillEvents);
            await page.UnrouteAsync("**/api/data/athletes", FulfillAthletes);
        }
    }

    // The profile dialog's story narrows with its own column, not the window.
    internal static async Task AssertDialogStoryContainerBoundariesAsync(IPage page, ResponsiveContainerCondition[] conditions)
    {
        Assert.Equal(["px:520", "rem:15"], conditions.Select(c => $"{c.Unit}:{c.Value}").Order());
        Assert.All(conditions, condition =>
        {
            Assert.Null(condition.Name);
            Assert.Equal("max", condition.Bound);
        });
        // A rival on one day, a badge later that day, and a first day in an earlier year.
        const string story = """
            [
              { "Id": "rival", "Type": 2, "Text": "slug[michael_lustgarten] rank[3] prev[siim_land]", "OccurredAt": "2025-11-22T10:00:00Z" },
              { "Id": "badge", "Type": 5, "Text": "slug[michael_lustgarten] badge[Podium] cat[Global] val[] place[1]", "OccurredAt": "2025-11-22T09:00:00Z" },
              { "Id": "joined", "Type": 1, "Text": "slug[michael_lustgarten]", "OccurredAt": "2024-03-28T10:00:00Z" }
            ]
            """;
        Task FulfillEvents(IRoute route) => route.FulfillAsync(new() { ContentType = "application/json", Body = story });
        await page.RouteAsync("**/api/events", FulfillEvents);
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
        try
        {
            await NavigateAndSettleAsync(page, "/leaderboard");
            await page.WaitForFunctionAsync("() => typeof window.openAthleteModalBySlug === 'function' && window.modulesReady");
            await page.EvaluateAsync("() => window.openAthleteModalBySlug('michael-lustgarten', { suppressGuessMyAge: true })");
            await page.WaitForFunctionAsync("""
                () => {
                    const content = document.querySelector('#detailsModal .modal-content');
                    return content?.dataset.athleteSlug === 'michael-lustgarten' && !content.classList.contains('is-loading');
                }
                """);
            await RevealAthleteStoryAsync(page);
            foreach (var font in new[] { 16, 32 })
            foreach (var condition in conditions)
            foreach (var delta in new[] { -1, 0, 1 })
            {
                var narrowAt = 15 * font;
                var width = (condition.Unit == "rem" ? condition.Value * font : condition.Value) + delta;
                var scenario = $"{width}px story, {font}px text";
                var result = await page.EvaluateAsync<JsonElement>("""
                    async ({ font, width }) => {
                        document.documentElement.style.fontSize = font + 'px';
                        const root = document.querySelector('#athleteHighlights #events-embed-root');
                        root.style.boxSizing = 'content-box';
                        root.style.width = width + 'px';
                        await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                        const board = root.querySelector('.events-board');
                        const rows = [...root.querySelectorAll('tr.main-row')];
                        const day = rows.find(row => row.classList.contains('day-start'));
                        return {
                            width: parseFloat(getComputedStyle(root).width),
                            node: getComputedStyle(board).getPropertyValue('--history-node').trim(),
                            stacked: getComputedStyle(day.querySelector('td.col-date')).position === 'absolute',
                            repeat: rows.filter(row => row.classList.contains('day-repeat')).length,
                            overflow: Math.max(0, root.scrollWidth - root.clientWidth,
                                ...rows.map(row => row.querySelector('.event-message-cell')).map(cell => cell.scrollWidth - cell.clientWidth))
                        };
                    }
                    """, new { font, width });
                Assert.Equal(width, result.GetProperty("width").GetDouble(), 1);
                var narrow = width <= narrowAt;
                Assert.True(result.GetProperty("stacked").GetBoolean() == narrow, $"{scenario}: the stamp should {(narrow ? "" : "not ")}sit above its words.");
                Assert.Equal(narrow ? "28px" : width <= 520 ? "42px" : "48px", result.GetProperty("node").GetString());
                Assert.Equal(1, result.GetProperty("repeat").GetInt32());
                Assert.True(result.GetProperty("overflow").GetDouble() <= 1, $"{scenario}: the story overflows.");
            }
        }
        finally
        {
            await page.EvaluateAsync("""
                () => {
                    document.documentElement.style.fontSize = '';
                    document.querySelector('#athleteHighlights #events-embed-root')?.removeAttribute('style');
                }
                """);
            await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Null });
            await page.UnrouteAsync("**/api/events", FulfillEvents);
        }
    }

    private async Task<IBrowserContext> OpenEventsAsync(int width, string scheme)
    {
        var context = await NewContextAsync(width, scheme);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/events", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.Locator("tr.main-row[data-event-id='a-donation']").WaitForAsync();
        return context;
    }

    private async Task<IBrowserContext> NewContextAsync(int width, string scheme, string timezone = "UTC")
    {
        var context = await Browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = App.BaseAddress.ToString(),
            Locale = "en-US",
            TimezoneId = timezone,
            ColorScheme = scheme == "dark" ? ColorScheme.Dark : ColorScheme.Light,
            ReducedMotion = ReducedMotion.Reduce,
            ViewportSize = new ViewportSize { Width = width, Height = 900 }
        });
        await context.RouteAsync("**/*", async route =>
        {
            if (!Uri.TryCreate(route.Request.Url, UriKind.Absolute, out var uri))
            {
                await route.ContinueAsync();
                return;
            }

            if (uri.IsLoopback)
            {
                var body = uri.AbsolutePath.Equals("/api/events", StringComparison.OrdinalIgnoreCase) ? Events
                    : uri.AbsolutePath.Equals("/api/data/athletes", StringComparison.OrdinalIgnoreCase) ? Athletes
                    : null;
                if (body is not null)
                    await route.FulfillAsync(new RouteFulfillOptions { Status = 200, ContentType = "application/json", Body = body });
                else
                    await route.ContinueAsync();
                return;
            }

            await route.FulfillAsync(new RouteFulfillOptions
            {
                Status = 200,
                ContentType = route.Request.ResourceType switch
                {
                    "script" => "application/javascript",
                    "stylesheet" => "text/css",
                    _ => "text/plain"
                },
                Body = uri.AbsolutePath.Contains("/aos/", StringComparison.OrdinalIgnoreCase) ? "window.AOS={init(){},refresh(){}};" : ""
            });
        });
        return context;
    }
}
