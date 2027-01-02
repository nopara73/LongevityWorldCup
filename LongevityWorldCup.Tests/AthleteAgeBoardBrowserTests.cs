using Microsoft.Playwright;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Xunit;

namespace LongevityWorldCup.Tests;

// The age results in the profile dialog read as one chart: the reference ages
// first, then a band for each clock with its lane, figures larger than the basics.
[Collection(BrowserTestCollections.WorkloadB)]
public sealed class AthleteAgeBoardBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData(1440, "Pacific/Kiritimati", 6, 10, "2026-06-09T23:55:00Z", "45")]
    [InlineData(390, "America/Los_Angeles", 6, 10, "2026-06-10T00:05:00Z", "46")]
    [InlineData(390, "UTC", 2, 29, "2026-02-28T00:05:00Z", "46")]
    [InlineData(1440, "UTC", 2, 29, "2028-02-28T23:55:00Z", "47")]
    public async Task ChronologicalAge_UsesTheUtcBirthdayLikeTheInitialProfile(
        int width, string timeZone, int birthMonth, int birthDay, string instant, string expectedAge)
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 },
            TimezoneId = timeZone,
            ReducedMotion = ReducedMotion.Reduce
        });
        await context.AddInitScriptAsync("localStorage.setItem('gmaSkipAll', 'true')");
        await RouteAthleteFixtureAsync(context, athletes =>
        {
            var athlete = athletes.OfType<JsonObject>()
                .Single(candidate => candidate["AthleteSlug"]?.GetValue<string>() == "michael_lustgarten");
            athlete["DateOfBirth"] = new JsonObject { ["Year"] = 1980, ["Month"] = birthMonth, ["Day"] = birthDay };
        });

        var page = await context.NewPageAsync();
        await page.Clock.SetFixedTimeAsync(instant);
        await page.GotoAsync("/athlete/michael-lustgarten", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.Locator("#proofsGallery[data-proof-count]").WaitForAsync(new() { State = WaitForSelectorState.Attached });
        await Assertions.Expect(page.Locator("#chronologicalAge")).ToHaveTextAsync(expectedAge);
    }

    [Theory]
    [InlineData(1440, true, true)]
    [InlineData(390, false, true)]
    [InlineData(390, true, false)]
    public async Task TwoClocks_StackTheirBandsOnOneScaleAboveTheBasics(int width, bool dark, bool javascript)
    {
        await using var context = await NewContextAsync(width, dark, javascript);
        var page = await OpenAsync(context, "benjamin-garden", javascript);
        var problems = await page.EvaluateAsync<string[]>("""
            () => {
                const failures = [];
                const box = id => document.getElementById(id).getBoundingClientRect();
                const pairs = [['lowestBortzAgeContainer', 'lowestPhenoAgeContainer'],
                    ['bortzPaceOfAgingContainer', 'paceOfAgingContainer'],
                    ['bortzAgeReductionContainer', 'ageReductionContainer']];
                for (const [bortz, pheno] of pairs) {
                    const upper = box(bortz), lower = box(pheno);
                    if (Math.abs(upper.left - lower.left) > 1) failures.push(`${bortz} and ${pheno} are not one column`);
                    if (!(upper.bottom <= box('lowestPhenoAgeContainer').top + 1)) failures.push(`${bortz} is not in the Bortz band`);
                }
                const lanes = [...document.querySelectorAll('.athlete-age-board .age-lane')].map(lane => lane.getBoundingClientRect());
                if (lanes.length !== 2 || document.querySelectorAll('.age-lane > span').length !== 10) failures.push('the lanes are not drawn');
                if (Math.abs(lanes[0].left - lanes[1].left) > 1 || Math.abs(lanes[0].width - lanes[1].width) > 1)
                    failures.push('the lanes do not share one scale');
                const board = document.querySelector('.athlete-age-board').getBoundingClientRect();
                if (lanes[0].left < board.left || lanes[0].right > board.right || lanes[0].width < board.width * .85)
                    failures.push('the lanes do not run the width of the board');
                const pace = box('bortzPaceOfAgingContainer'), reduction = box('bortzAgeReductionContainer');
                if (Math.abs(pace.top - reduction.top) > 1 || !(pace.right <= reduction.left + 1)) failures.push('pace and reduction are not one row');
                if (innerWidth > 1000 ? Math.abs(pace.top - box('lowestBortzAgeContainer').top) > 1 : !(lanes[0].bottom <= pace.top + 1))
                    failures.push('the band is out of order');
                const texts = [...document.querySelectorAll('#bortzPaceOfAging, #bortzAgeReduction, #lowestBortzAge')].map(e => e.getBoundingClientRect());
                if (innerWidth > 1000 && texts.some(text => text.bottom > lanes[0].top + 1)) failures.push('the lane runs under its figures');
                if (!(box('chronologicalAgeContainer').bottom <= box('lowestBortzAgeContainer').top + 1))
                    failures.push('chronological age does not lead the clocks');
                const basics = document.getElementById('athleteDivision').closest('tr').getBoundingClientRect();
                if (!(box('ageReductionContainer').bottom <= basics.top + 1)) failures.push('age results do not come before the basics');
                const size = element => parseFloat(getComputedStyle(element).fontSize);
                const basic = size(document.getElementById('athleteDivision').closest('td'));
                for (const id of ['lowestBortzAge', 'lowestPhenoAge', 'chronologicalAge', 'ageReduction'])
                    if (!(size(document.getElementById(id)) >= basic * 1.4)) failures.push(`${id} figure is not set above the basics`);
                const bortz = getComputedStyle(document.getElementById('lowestBortzAge')).color;
                const pheno = getComputedStyle(document.getElementById('lowestPhenoAge')).color;
                if (bortz === pheno) failures.push('lowest ages do not carry their clock colours');
                for (const th of document.querySelectorAll('.athlete-age-board th'))
                    if (th.offsetParent && th.textContent.trim().endsWith(':')) failures.push(`${th.textContent.trim()} keeps a row colon`);
                const modal = document.querySelector('#detailsModal .modal-content');
                if (modal.scrollWidth > modal.clientWidth + 1) failures.push('dialog overflows horizontally');
                return failures;
            }
            """);
        Assert.True(problems.Length == 0, $"{width}px, js={javascript}: {string.Join(", ", problems)}");
    }

    [Theory]
    [InlineData(1440, 3)]
    [InlineData(390, 1)]
    public async Task OneClock_SetsAgePaceAndReductionAsTilesOnOneGrid(int width, int perRow)
    {
        await using var context = await NewContextAsync(width, true, true);
        var page = await OpenAsync(context, "michael-lustgarten", true);
        var problems = await page.EvaluateAsync<string[]>("""
            perRow => {
                const failures = [];
                const ids = ['lowestPhenoAgeContainer', 'paceOfAgingContainer', 'ageReductionContainer'];
                const tops = ids.map(id => Math.round(document.getElementById(id).getBoundingClientRect().top));
                const firstRow = tops.filter(top => Math.abs(top - tops[0]) <= 1).length;
                if (firstRow !== perRow) failures.push(`${firstRow} clock tiles share the first row instead of ${perRow}`);
                const board = document.querySelector('.athlete-age-board').getBoundingClientRect();
                for (const tile of document.querySelectorAll('.athlete-age-board > tr')) {
                    if (!tile.offsetParent) continue;
                    const bounds = tile.getBoundingClientRect();
                    if (bounds.left < board.left - 1 || bounds.right > board.right + 1) failures.push(`${tile.id} leaves the board`);
                    const range = document.createRange();
                    for (const cell of tile.querySelectorAll(':scope > :not(.age-lane)')) {
                        range.selectNodeContents(cell);
                        if ([...range.getClientRects()].some(rect => rect.left < bounds.left - 1 || rect.right > bounds.right + 1))
                            failures.push(`${tile.id} text leaves its tile`);
                    }
                }
                const first = document.getElementById('lowestPhenoAgeContainer').getBoundingClientRect();
                if (perRow === 1 && Math.abs(first.width - board.width) > 2) failures.push('the lowest age and its lane do not take the row');
                return failures;
            }
            """, perRow);
        Assert.True(problems.Length == 0, $"{width}px: {string.Join(", ", problems)}");
    }

    // The lanes are measured on screen against the calculated results, never
    // against the formatted figures beside them.
    [Theory]
    [InlineData("benjamin-garden", 1440)]
    [InlineData("benjamin-garden", 390)]
    [InlineData("melian-attila", 390)]
    [InlineData("bestape", 1440)]
    public async Task Lanes_DrawTheirClocksResultsAndTheReferenceAges(string slug, int width)
    {
        await using var context = await NewContextAsync(width, true, true);
        var page = await OpenAsync(context, slug, true);
        var problems = await page.EvaluateAsync<string[]>("""
            async slug => {
                const failures = [], api = window.ageBoardTest;
                const full = (await window.getSharedAthletes()).find(a => a.AthleteSlug.replaceAll('_', '-') === slug);
                const athlete = api.results().find(a => a.name === full.Name);
                const settle = () => new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)));
                for (const [crowd, guess] of [[null, null], [athlete.chronologicalAge + 9.5, null], [athlete.chronologicalAge - 4, athlete.chronologicalAge + 21]]) {
                    api.updateCrowdContainer(crowd, crowd === null ? 0 : 12);
                    window.LwcGuessState.get = () => guess === null ? null : { value: guess };
                    window.updateYourGuess();
                    await settle();
                    const clocks = [['bortz', athlete.lowestBortzAge, athlete.bortzRankResult], ['pheno', athlete.lowestPhenoAge, athlete.phenoRankResult]]
                        .filter(([, low]) => low !== null);
                    const max = Math.max(athlete.chronologicalAge, crowd ?? 0, guess ?? 0, ...clocks.flatMap(([, low, rank]) => [low, rank.bio, rank.chrono]));
                    for (const [clock, low, rank] of clocks) {
                        const lane = document.querySelector(`tr[data-clock="${clock}"] > .age-lane`), track = lane.getBoundingClientRect();
                        const age = (mark, edge) => {
                            const r = lane.querySelector('.age-lane-' + mark).getBoundingClientRect();
                            return ((edge ? r[edge] : r.left + r.width / 2) - track.left) / track.width * max;
                        };
                        const check = (what, actual, expected) => {
                            if (!(Math.abs(actual - expected) <= max / track.width * 1.2)) failures.push(`${clock} ${what}: ${actual} instead of ${expected}`);
                        };
                        check('knob', age('biological'), low);
                        check('tick', age('chronological'), athlete.chronologicalAge);
                        check('bar start', age('reduction', 'left'), Math.min(rank.bio, rank.chrono));
                        check('bar end', age('reduction', 'right'), Math.max(rank.bio, rank.chrono));
                        if (lane.hasAttribute('data-older') !== rank.bio > rank.chrono) failures.push(`${clock}: wrong direction`);
                        for (const [mark, value] of [['crowd', crowd], ['guess', guess]]) {
                            if (lane.querySelector('.age-lane-' + mark).checkVisibility() !== (value !== null)) failures.push(`${clock}: wrong ${mark} mark`);
                            else if (value !== null) check(mark, age(mark), value);
                        }
                    }
                }
                return failures;
            }
            """, slug);
        Assert.True(problems.Length == 0, $"{slug}, {width}px: {string.Join("; ", problems)}");
    }

    [Theory]
    [InlineData("benjamin-garden")]
    [InlineData("michael-lustgarten")]
    public async Task ServerAndClient_KeepTheSameClockValuesPacesAndGlobalPaceRanks(string slug)
    {
        await using var staticContext = await NewContextAsync(390, true, false);
        var initial = await OpenAsync(staticContext, slug, false);
        await using var context = await NewContextAsync(390, true, true);
        var hydrated = await OpenAsync(context, slug, true);
        const string facts = """
            () => [...document.querySelectorAll('.athlete-age-board > tr')].filter(tr => tr.checkVisibility())
                .map(tr => `${tr.id}: ${tr.textContent.trim().replace(/\s+/g, ' ')}`)
            """;
        var before = await initial.EvaluateAsync<string[]>(facts);
        Assert.Contains(before, text => text.StartsWith("paceOfAgingContainer:"));
        if (slug == "benjamin-garden") Assert.Contains(before, text => text.StartsWith("bortzPaceOfAgingContainer:"));
        Assert.Equal(before, await hydrated.EvaluateAsync<string[]>(facts));
        Assert.Equal(before.Length, await hydrated.GetByRole(AriaRole.Rowgroup).Filter(new() { Has = hydrated.Locator("#chronologicalAgeContainer") }).GetByRole(AriaRole.Rowheader).CountAsync());
        const string marks = """
            () => [...document.querySelectorAll('.age-lane')].flatMap(lane => {
                const track = lane.getBoundingClientRect();
                return [...lane.children].filter(mark => mark.checkVisibility()).map(mark => {
                    const r = mark.getBoundingClientRect();
                    return (r.left + r.width / 2 - track.left) / track.width * 1000;
                });
            })
            """;
        var served = await initial.EvaluateAsync<double[]>(marks);
        var drawn = await hydrated.EvaluateAsync<double[]>(marks);
        Assert.Equal(served.Length, drawn.Length);
        Assert.All(served.Zip(drawn), pair => Assert.Equal(pair.First, pair.Second, 1.0));
    }

    [Theory]
    [InlineData("bortz")]
    [InlineData("pheno")]
    [InlineData("both-without-bortz-pace")]
    [InlineData("both-without-pheno-pace")]
    [InlineData("crowd")]
    public async Task ServerVisibility_PreservesCanonicalClockValuesAndHidesUnavailablePaceDetails(string state)
    {
        using var client = App.CreateClient();
        var snapshot = new PublicLeaderboardSnapshot((await client.GetFromJsonAsync<JsonArray>("/api/data/athletes"))!, DateTime.UtcNow);
        var athlete = snapshot.Athletes.Single(a => a.Stats.Name == "Benjamin Garden");
        var original = athlete.Stats;
        // Exercise unavailable presentation boundaries with the existing
        // calculator results. No measurements or competition data are changed.
        var stats = new PhenoStatsCalculator.Result
        {
            Slug = original.Slug, Name = original.Name, DobUtc = original.DobUtc, ChronoAge = original.ChronoAge,
            LowestPhenoAge = state == "bortz" ? null : original.LowestPhenoAge,
            AgeReduction = state == "bortz" ? null : original.AgeReduction,
            PhenoPaceOfAging = state is "bortz" or "both-without-pheno-pace" ? null : original.PhenoPaceOfAging,
            LowestBortzAge = state == "pheno" ? null : original.LowestBortzAge,
            BortzAgeReduction = state == "pheno" ? null : original.BortzAgeReduction,
            BortzPaceOfAging = state is "pheno" or "both-without-bortz-pace" ? null : original.BortzPaceOfAging,
            CrowdAge = state == "crowd" ? 59 : null, CrowdCount = state == "crowd" ? 123 : 0
        };
        var html = PublicProfileHtmlRenderer.Render(await client.GetStringAsync("/"), snapshot, athlete with { Stats = stats }, DateTime.UtcNow);
        await using var context = await NewContextAsync(1440, true, false);
        await context.RouteAsync("**/athlete/benjamin-garden", route => route.FulfillAsync(new() { ContentType = "text/html", Body = html }));
        var page = await OpenAsync(context, "benjamin-garden", false);
        await Assertions.Expect(page.Locator("#yourGuessContainer")).ToBeHiddenAsync();
        foreach (var (clock, expected) in new[] { ("bortz", state != "pheno"), ("pheno", state != "bortz") })
        {
            var id = clock == "bortz" ? "lowestBortzAge" : "lowestPhenoAge";
            Assert.Equal(expected, await page.Locator("#" + id + "Container").IsVisibleAsync());
            if (expected) await Assertions.Expect(page.Locator("#" + id)).ToHaveTextAsync(PublicHtmlFormat.Fixed(clock == "bortz" ? original.LowestBortzAge : original.LowestPhenoAge));
        }
        if (state is "bortz" or "pheno")
        {
            var perRow = await page.Locator(".athlete-age-board").EvaluateAsync<int>("""
                board => { const tiles = [...board.querySelectorAll('tr[data-clock]')].filter(row => row.checkVisibility());
                    return tiles.filter(row => Math.abs(row.getBoundingClientRect().top - tiles[0].getBoundingClientRect().top) < 1).length; }
                """);
            Assert.Equal(3, perRow);
        }
        if (state is "both-without-bortz-pace" or "both-without-pheno-pace")
        {
            var bortz = state == "both-without-bortz-pace";
            await Assertions.Expect(page.Locator(bortz ? "#bortzPaceOfAgingContainer" : "#paceOfAgingContainer")).ToBeHiddenAsync();
            await Assertions.Expect(page.Locator(bortz ? "#bortzAgeReductionShare" : "#ageReductionShare")).ToBeHiddenAsync();
            await Assertions.Expect(page.Locator(bortz ? "#ageReductionShare" : "#bortzAgeReductionShare")).ToBeVisibleAsync();
            Assert.True(await page.EvaluateAsync<bool>("Math.abs(document.getElementById('bortzAgeReductionContainer').getBoundingClientRect().left - document.getElementById('ageReductionContainer').getBoundingClientRect().left) < 1"));
        }
        if (state == "crowd")
        {
            await Assertions.Expect(page.Locator("#crowdAgeContainer")).ToBeVisibleAsync();
            await Assertions.Expect(page.Locator("#crowdAge")).ToHaveTextAsync("59");
            await Assertions.Expect(page.Locator("#crowdCount")).ToHaveTextAsync("123");
        }
        else await Assertions.Expect(page.Locator("#crowdAgeContainer")).ToBeHiddenAsync();
    }

    [Theory]
    [InlineData(1440, 100)]
    [InlineData(390, 100)]
    [InlineData(320, 200)]
    public async Task Rerender_PreservesClockPairsHiddenReferencesAndWrappedSavedGuesses(int width, int textPercent)
    {
        await using var context = await NewContextAsync(width, true, true);
        var page = await OpenAsync(context, "benjamin-garden", true);
        await page.EvaluateAsync("percent => document.documentElement.style.fontSize = `${percent}%`", textPercent);
        var problems = await page.EvaluateAsync<string[]>("""
            async () => {
                const failures = [], api = window.ageBoardTest;
                const full = (await window.getSharedAthletes()).find(a => a.Name === 'Benjamin Garden');
                const original = api.results().find(a => a.name === full.Name);
                const board = document.querySelector('.athlete-age-board');
                const box = id => document.getElementById(id).getBoundingClientRect();
                const settle = () => new Promise(r => requestAnimationFrame(() => requestAnimationFrame(r)));
                const checkText = state => {
                    for (const tile of board.children) {
                        if (!tile.checkVisibility()) continue;
                        const bounds = tile.getBoundingClientRect(), walker = document.createTreeWalker(tile, NodeFilter.SHOW_TEXT);
                        while (walker.nextNode()) {
                            if (!walker.currentNode.textContent.trim()) continue;
                            const range = document.createRange(); range.selectNodeContents(walker.currentNode);
                            for (const rect of range.getClientRects())
                                if (rect.width && (rect.left < bounds.left - 1 || rect.right > bounds.right + 1 || rect.top < bounds.top - 1 || rect.bottom > bounds.bottom + 1)) failures.push(`${state}: ${tile.id} text escapes`);
                        }
                    }
                };
                for (const clock of ['both', 'bortz', 'pheno']) {
                    const data = { ...original };
                    if (clock === 'bortz') Object.assign(data, { lowestPhenoAge: null, ageReduction: null, ageReductionPercent: null, chronoAtLowestPhenoAge: null });
                    if (clock === 'pheno') Object.assign(data, { lowestBortzAge: null, bortzAgeReduction: null, bortzAgeReductionPercent: null, chronoAtLowestBortzAge: null });
                    window.LwcGuessState.get = () => null;
                    api.populateModal(full, data, api.computeBestLeagueRank(data));
                    api.updateCrowdContainer(null, 0);
                    await settle();
                    for (const [name, id] of [['bortz', 'lowestBortzAgeContainer'], ['pheno', 'lowestPhenoAgeContainer']])
                        if (document.getElementById(id).checkVisibility() !== (clock === 'both' || clock === name)) failures.push(`${clock}: wrong ${name} visibility`);
                    checkText(clock);
                    if (clock !== 'both') {
                        const tiles = [...board.querySelectorAll('tr[data-clock]')].filter(tile => tile.checkVisibility());
                        const count = tiles.filter(tile => Math.abs(tile.getBoundingClientRect().top - tiles[0].getBoundingClientRect().top) < 1).length;
                        const expected = innerWidth > 1000 ? 3 : 1;
                        if (count !== expected) failures.push(`${clock}: ${count} tiles in first row instead of ${expected}`);
                    }
                    if (clock === 'both') {
                        data.chronoAtLowestBortzAge = null;
                        api.populateModal(full, data, api.computeBestLeagueRank(data));
                        await settle();
                        if (document.getElementById('bortzPaceOfAgingContainer').checkVisibility()) failures.push('missing pace remains visible');
                        const upper = box('bortzAgeReductionContainer'), lower = box('ageReductionContainer');
                        if (innerWidth > 1000 && Math.abs(upper.left - lower.left) > 1) failures.push('missing pace moves the reduction out of its column');
                    }
                }
                api.populateModal(full, original, api.computeBestLeagueRank(original));
                for (const crowd of [false, true]) for (const guess of [null, {value:50,first:true}, {value:51,first:true}, {value:150,first:true}]) {
                    api.updateCrowdContainer(crowd ? 60 : null, crowd ? 123456 : 0);
                    window.LwcGuessState.get = () => guess;
                    window.updateYourGuess();
                    // Other inline styles must not affect layout visibility.
                    document.getElementById('chronologicalAgeContainer').style.userSelect = 'none';
                    await settle(); checkText(`crowd=${crowd}, guess=${guess?.value}`);
                    if (!document.getElementById('chronologicalAgeContainer').checkVisibility()) failures.push('an unrelated inline style hides chronological age');
                    const firstClock = box('lowestBortzAgeContainer');
                    for (const row of board.querySelectorAll('tr:not([data-clock])'))
                        if (row.checkVisibility() && row.getBoundingClientRect().bottom > firstClock.top + 1) failures.push('reference follows a clock tile');
                }
                api.updateCrowdContainer(null, 0); window.LwcGuessState.get = () => null; window.updateYourGuess();
                document.getElementById('chronologicalAgeContainer').hidden = true;
                await settle();
                if (Math.abs(box('lowestBortzAgeContainer').top - board.getBoundingClientRect().top) > 1) failures.push('hidden references leave an empty row');
                document.getElementById('chronologicalAgeContainer').hidden = false;
                api.updateCrowdContainer(59, 123); window.updateYourGuess();
                for (const id of ['chronologicalAge', 'lowestBortzAge', 'lowestPhenoAge', 'crowdCount', 'bortzAgeReductionPercent', 'ageReductionPercent']) document.getElementById(id).textContent = '12345678901234567890.1';
                for (const id of ['bortzPaceOfAgingRank', 'paceOfAgingRank']) document.getElementById(id).textContent = '#12345678901234567890';
                await settle(); checkText('long numeric stress fixture');
                return failures;
            }
            """);
        Assert.True(problems.Length == 0, $"{width}px / {textPercent}%: {string.Join("; ", problems)}");
    }

    [Fact]
    public async Task WrappedStandingLink_CoversItsTileAndHonorsReducedMotion()
    {
        await using var context = await NewContextAsync(390, true, true);
        var page = await OpenAsync(context, "max", true);
        await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
        var tile = page.Locator("#athleteRankContainer");
        await tile.ScrollIntoViewIfNeededAsync();
        Assert.True(await tile.EvaluateAsync<bool>("""
            row => {
                const link = row.querySelector('a'), box = row.getBoundingClientRect();
                return link.contains(document.elementFromPoint(box.x + box.width / 2, box.y + box.height / 2))
                    && link.contains(document.elementFromPoint(box.x + 8, box.y + 8));
            }
            """));
        await tile.HoverAsync();
        await Assertions.Expect(tile).ToHaveCSSAsync("transform", "none");
    }

    [Fact]
    public async Task NarrowDivisionLink_LeavesTheHighlightOnItsTile()
    {
        await using var context = await NewContextAsync(390, true, true);
        var page = await OpenAsync(context, "max", true);
        var link = page.Locator("#athleteDivision a");
        await link.HoverAsync();
        await Assertions.Expect(link).ToHaveCSSAsync("background-color", "rgba(0, 0, 0, 0)");
        Assert.True(await link.EvaluateAsync<bool>("""
            link => link.getBoundingClientRect().height <= parseFloat(getComputedStyle(link).lineHeight) + 1
            """));

        await page.Mouse.MoveAsync(0, 0);
        await page.Locator("#athleteRank a").FocusAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(link).ToBeFocusedAsync();
        await Assertions.Expect(link).ToHaveCSSAsync("background-color", "rgba(0, 0, 0, 0)");
        Assert.True(await link.EvaluateAsync<bool>("""
            link => getComputedStyle(link, '::after').outlineStyle === 'solid'
            """));
    }

    [Fact]
    public async Task TouchPress_OpensTheLeagueFromTheCornerOfTheDivisionTile()
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, IsMobile = true,
            HasTouch = true, ReducedMotion = ReducedMotion.NoPreference
        });
        var page = await OpenAsync(context, "benjamin-garden", true);
        await Assertions.Expect(page.Locator("html")).ToHaveAttributeAsync("data-lwc-touch", "touch");
        var tile = page.Locator(".athlete-info-basics > tr:has(#athleteDivision)");
        await tile.ScrollIntoViewIfNeededAsync();
        var box = (await tile.BoundingBoxAsync())!;
        await tile.TapAsync(new() { Position = new() { X = box.Width - 10, Y = box.Height - 10 } });
        // The standing opens its board at the athlete's own row.
        await Assertions.Expect(page).ToHaveURLAsync(new Uri(App.BaseAddress, "/league/mens#rank-1").ToString());
    }

    [Fact]
    public async Task CrowdRefresh_PreservesUnchangedStandingsAndMissingBestRankIsEmpty()
    {
        await using var context = await NewContextAsync(390, true, true);
        await RouteAthleteFixtureAsync(context, athletes =>
        {
            // The runner-up leads their flag until the Crowd Age result qualifies.
            var leader = RedemptionArcTests.Athlete("leader", RedemptionArcTests.Panel("2026-06-01", 0));
            var target = RedemptionArcTests.Athlete("benjamin_garden", RedemptionArcTests.Panel("2026-06-01", 1));
            target["Name"] = "Benjamin Garden";
            target["Flag"] = "Scotland";
            athletes.Clear();
            athletes.Add(leader);
            athletes.Add(target);
        });
        var page = await OpenAsync(context, "benjamin-garden", true);
        var bestLink = page.Locator("#athleteRank a");
        var originalHref = await bestLink.GetAttributeAsync("href");
        Assert.NotEqual("/league/crowd", originalHref);
        Assert.True(await page.EvaluateAsync<bool>("""
            () => {
                const tiles = document.querySelector('.athlete-info-basics');
                const chips = [...tiles.querySelectorAll('.standing-rank')];
                const link = tiles.querySelector('#athleteRank a');
                link.focus();
                window.updateAthleteCrowdAge('benjamin-garden', 50, 120);
                return chips.length >= 3 && chips.every(chip => chip.isConnected)
                    && document.activeElement === link;
            }
            """));
        await Assertions.Expect(bestLink).ToHaveAttributeAsync("href", "/league/crowd#rank-1");
        await Assertions.Expect(bestLink).ToHaveTextAsync("Crowd Age leaderboard");
        var crowdLink = page.Locator("#athleteRankings a[data-competition='crowd']");
        await crowdLink.FocusAsync();
        await page.EvaluateAsync("window.updateAthleteCrowdAge('benjamin-garden', 50, 121)");
        await Assertions.Expect(crowdLink).ToBeFocusedAsync();
        await page.EvaluateAsync("window.updateAthleteCrowdAge('benjamin-garden', null, 0)");
        await Assertions.Expect(bestLink).ToHaveAttributeAsync("href", originalHref!);
        await Assertions.Expect(bestLink).ToBeFocusedAsync();
        Assert.Equal("", await page.EvaluateAsync<string>("window.LwcLeaderboardBestRank.renderBestRankLink(null)"));
    }

    private async Task<IBrowserContext> NewContextAsync(int width, bool dark, bool javascript)
    {
        var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 900 },
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light,
            ReducedMotion = ReducedMotion.Reduce,
            JavaScriptEnabled = javascript
        });
        if (javascript) await context.RouteAsync("**/js/leaderboard-page.js*", async route =>
        {
            var response = await route.FetchAsync();
            var source = await response.TextAsync();
            var end = source.LastIndexOf("})();", StringComparison.Ordinal);
            Assert.True(end > 0);
            await route.FulfillAsync(new() { Response = response, Body = source.Insert(end,
                "window.ageBoardTest = {populateModal, computeBestLeagueRank, updateCrowdContainer, results: () => athleteResults};\n") });
        });
        return context;
    }

    private static async Task<IPage> OpenAsync(IBrowserContext context, string slug, bool javascript)
    {
        if (javascript)
            await context.AddInitScriptAsync("localStorage.setItem('gmaSkipAll', 'true');");
        var page = await context.NewPageAsync();
        // With scripts disabled, page timers cannot poll for a late print stylesheet.
        var ready = javascript ? WaitUntilState.DOMContentLoaded : WaitUntilState.Load;
        await page.GotoAsync($"/athlete/{slug}", new() { WaitUntil = ready });
        if (javascript)
            await page.WaitForFunctionAsync("""
                slug => document.querySelector('#detailsModal .modal-content')?.dataset.athleteSlug === slug
                    && !document.querySelector('#detailsModal .modal-content').classList.contains('is-loading')
                    && [...document.querySelectorAll('link[rel="stylesheet"]')].every(link => !!link.sheet)
                """, slug);
        else
        {
            Assert.Empty(await page.Locator("link[rel=stylesheet]").EvaluateAllAsync<string[]>(
                "links => links.filter(link => !link.sheet).map(link => link.href)"));
            await page.EvaluateAsync("() => document.fonts?.ready");
            return page;
        }
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        return page;
    }
}
