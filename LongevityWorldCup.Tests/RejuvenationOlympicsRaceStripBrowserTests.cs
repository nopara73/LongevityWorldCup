using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed class RejuvenationOlympicsRaceStripBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData("2026-10-21T12:00:00Z", "next,future,future", 0, 0, 0)]
    [InlineData("2026-10-30T23:59:59.999Z", "next,future,future", 0, 0, 0)]
    [InlineData("2026-10-31T00:00:00Z", "past,next,future", 1, 0, 0)]
    [InlineData("2027-01-14T12:00:00Z", "past,next,future", 1, 0.5, 0)]
    [InlineData("2027-03-31T00:00:00Z", "past,past,next", 1, 1, 0)]
    [InlineData("2027-04-08T00:00:00Z", "past,past,next", 1, 1, 0.5)]
    [InlineData("2027-04-16T00:00:00Z", "past,past,past", 1, 1, 1)]
    [InlineData("2027-05-01T12:00:00Z", "past,past,past", 1, 1, 1)]
    public async Task Timeline_FillsEachDeadlinesMeterUpToToday(string now, string states, double first, double second, double third)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1440, Height = 900 },
            ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.Clock.SetFixedTimeAsync(DateTime.Parse(now, null, System.Globalization.DateTimeStyles.AdjustToUniversal));
        await page.GotoAsync("/rejuvenation-olympics");

        var timeline = await page.EvaluateAsync<TimelineState>(
            """
            () => {
                const items = [...document.querySelectorAll('.ro-milestones li')];
                return {
                    States: items.map(item => item.dataset.roState ?? '').join(','),
                    Progress: items.map(item => parseFloat(getComputedStyle(item).getPropertyValue('--ro-progress'))),
                    Band: getComputedStyle(document.querySelector('.ro-timeline')).backgroundColor,
                    Poster: getComputedStyle(document.querySelector('.ro-artwork')).backgroundColor,
                    Meters: items.map(item => getComputedStyle(item, '::before').backgroundImage),
                    Accent: getComputedStyle(document.querySelector('.ro-timeline-heading a')).color,
                    NextDates: items.filter(item => item.dataset.roState === 'next')
                        .map(item => getComputedStyle(item.querySelector('time')).color)
                };
            }
            """);

        Assert.Equal(states, timeline.States);
        Assert.Equal(new[] { first, second, third }, timeline.Progress);
        Assert.Equal(timeline.Poster, timeline.Band);
        Assert.All(timeline.Meters, meter => Assert.Contains("linear-gradient", meter));
        Assert.All(timeline.NextDates, color => Assert.Equal(timeline.Accent, color));
    }

    [Theory]
    [InlineData(1440)]
    [InlineData(390)]
    public async Task Meter_HeadsEachColumnOrRunsBesideEachStackedDeadline(int width)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 900 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.Clock.SetFixedTimeAsync(new DateTime(2027, 1, 14, 12, 0, 0, DateTimeKind.Utc));
        await page.GotoAsync("/rejuvenation-olympics");
        await Assertions.Expect(page.Locator(".ro-milestones[data-ro-live]")).ToHaveCountAsync(1);
        var issues = await page.EvaluateAsync<string[]>("""
            () => {
                const items = [...document.querySelectorAll('.ro-milestones > li')];
                const stacked = items[1].getBoundingClientRect().top >= items[0].getBoundingClientRect().bottom - 1;
                return items.flatMap((item, i) => {
                    const meter = getComputedStyle(item, '::before');
                    const box = item.getBoundingClientRect();
                    const [w, h] = [parseFloat(meter.width), parseFloat(meter.height)];
                    const fits = stacked
                        ? w === 4 && Math.abs(h - box.height) <= 1 && meter.backgroundImage.startsWith('linear-gradient(rgb')
                        : h === 4 && Math.abs(w - box.width) <= 1 && meter.backgroundImage.includes('90deg');
                    return fits ? [] : [`deadline ${i + 1}: ${w}x${h} ${meter.backgroundImage}`];
                });
            }
            """);
        Assert.True(issues.Length == 0, string.Join("; ", issues));
        Assert.Equal(width < 701, await page.EvaluateAsync<bool>(
            "() => { const [a, b] = [...document.querySelectorAll('.ro-milestones > li')].map(e => e.getBoundingClientRect()); return b.top >= a.bottom - 1; }"));
        if (width < 1000) return;

        var rows = await page.EvaluateAsync<double[]>("""
            () => ['time', 'h3', 'p'].map(tag => {
                const tops = [...document.querySelectorAll(`.ro-milestones > li > ${tag}`)].map(e => e.getBoundingClientRect().top);
                return Math.max(...tops) - Math.min(...tops);
            })
            """);
        Assert.All(rows, spread => Assert.InRange(spread, 0, 1));
    }

    [Fact]
    public async Task Clock_RollsSeveralDigitsWithoutReadingTheirLayout()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.NoPreference });
        var page = await context.NewPageAsync();
        var noon = new DateTime(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);
        await page.Clock.SetFixedTimeAsync(noon);
        await page.GotoAsync("/rejuvenation-olympics");
        var clock = page.Locator(".ro-clock");
        await Assertions.Expect(clock).ToHaveTextAsync("116d12:00:00");
        await clock.ScrollIntoViewIfNeededAsync();
        await clock.EvaluateAsync("""
            clock => {
                const width = Object.getOwnPropertyDescriptor(HTMLElement.prototype, 'offsetWidth');
                clock.digits = [...clock.querySelectorAll('.ro-clock-part > :not(.is-sep) > span')].map(g => g.firstChild);
                clock.testLayoutReads = 0;
                Object.defineProperty(HTMLElement.prototype, 'offsetWidth', { ...width, get() {
                    if (clock.contains(this)) clock.testLayoutReads++;
                    return width.get.call(this);
                }});
                clock.addEventListener('animationstart', event => {
                    const glyph = event.target, tile = glyph.parentElement;
                    const frames = glyph.getAnimations().find(a => a.animationName === 'ro-roll')?.effect.getKeyframes() || [];
                    clock.dataset.glyphRoll = String(tile.matches('.ro-clock-part > span')
                        && getComputedStyle(tile).overflow === 'hidden' && frames.some(frame => frame.transform));
                }, { once: true });
            }
            """);
        await page.Clock.SetFixedTimeAsync(noon.AddSeconds(1));
        await Assertions.Expect(clock).ToHaveTextAsync("116d11:59:59");
        Assert.Equal(0, await clock.EvaluateAsync<int>("clock => clock.testLayoutReads"));
        await Assertions.Expect(clock).ToHaveAttributeAsync("data-glyph-roll", "true");
        Assert.True(await clock.EvaluateAsync<bool>("""
            clock => clock.digits.length === 9 && clock.digits.every(digit => {
                if (!digit.isConnected) return false;
                const range = document.createRange();
                range.selectNodeContents(digit);
                return range.getBoundingClientRect().width <= digit.parentElement.parentElement.getBoundingClientRect().width;
            })
            """), "Rolling digits must fit their fixed cells and update in place.");
    }

    [Fact]
    public async Task Meter_RefreshesWithoutReplayingTheEntrance()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = 390, Height = 640 } });
        var page = await context.NewPageAsync();
        var noon = new DateTime(2027, 1, 14, 12, 0, 0, DateTimeKind.Utc);
        await page.Clock.SetFixedTimeAsync(noon);
        await page.GotoAsync("/rejuvenation-olympics");
        var band = page.Locator(".ro-timeline");
        await band.EvaluateAsync("e => window.scrollBy({ top: e.getBoundingClientRect().top - innerHeight + 16, behavior: 'instant' })");
        await page.Locator(".ro-timeline.ro-reveal.is-in").WaitForAsync();
        var active = band.Locator("[aria-current=step]");
        await active.EvaluateAsync("e => Promise.all(e.getAnimations({subtree:true}).map(a => a.finished))");
        await page.Clock.SetFixedTimeAsync(noon.AddMinutes(1));
        Assert.True(await active.EvaluateAsync<bool>("""
            e => {
                window.dispatchEvent(new Event('pageshow'));
                return Number(getComputedStyle(e, '::before').getPropertyValue('--ro-progress')) > 0.5
                    && !e.getAnimations({subtree:true}).some(a => a.effect.target === e);
            }
            """), "A minute refresh should update the meter immediately and leave it still.");
    }

    [Fact]
    public async Task OpenTimeline_AdvancesAtTheInclusiveDeadlineAndWhenRestored()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await context.NewPageAsync();
        var before = DateTime.Parse("2026-10-30T23:59:59Z", null, System.Globalization.DateTimeStyles.AdjustToUniversal);
        await page.Clock.InstallAsync(new() { Time = before.ToString("O") });
        // Freeze Date before pausing timers; the Playwright round trip may have
        // already advanced an installed, running clock past the target instant.
        await page.Clock.SetFixedTimeAsync(before);
        await page.Clock.PauseAtAsync(before);
        await page.GotoAsync("/rejuvenation-olympics");
        var items = page.Locator(".ro-milestones li");
        await Assertions.Expect(items.Nth(0)).ToHaveAttributeAsync("data-ro-state", "next");
        await page.Clock.RunForAsync(1000);
        await Assertions.Expect(items.Nth(0)).ToHaveAttributeAsync("data-ro-state", "past");
        await Assertions.Expect(items.Nth(1)).ToHaveAttributeAsync("aria-current", "step");

        await page.Clock.SetFixedTimeAsync(DateTime.Parse("2027-04-08T00:00:00Z", null, System.Globalization.DateTimeStyles.AdjustToUniversal));
        await page.Clock.RunForAsync(60000);
        await Assertions.Expect(items.Nth(2)).ToHaveAttributeAsync("aria-current", "step");
        Assert.Equal(0.5, await items.Nth(2).EvaluateAsync<double>("e => Number(e.style.getPropertyValue('--ro-progress'))"));

        foreach (var resumeEvent in new[] { "pageshow", "visibilitychange" })
        {
            await page.Clock.SetFixedTimeAsync(DateTime.Parse("2026-10-21T12:00:00Z", null, System.Globalization.DateTimeStyles.AdjustToUniversal));
            await page.EvaluateAsync("name => (name === 'pageshow' ? window : document).dispatchEvent(new Event(name))", resumeEvent);
            await Assertions.Expect(items.Nth(0)).ToHaveAttributeAsync("aria-current", "step");
            await page.Clock.SetFixedTimeAsync(DateTime.Parse("2027-05-01T12:00:00Z", null, System.Globalization.DateTimeStyles.AdjustToUniversal));
            await page.EvaluateAsync("name => (name === 'pageshow' ? window : document).dispatchEvent(new Event(name))", resumeEvent);
            await Assertions.Expect(page.Locator(".ro-milestones [aria-current]")).ToHaveCountAsync(0);
            Assert.Equal(new[] { "past", "past", "past" }, await items.EvaluateAllAsync<string[]>("items => items.map(item => item.dataset.roState)"));
        }
    }

    [Theory]
    [InlineData("Pacific/Kiritimati")]
    [InlineData("America/Los_Angeles")]
    public async Task DateOnlyDeadlines_IncludeTheWholeUtcDayInEveryVisitorTimezone(string timezone)
    {
        await using var context = await NewContextAsync(Browser, App, new() { TimezoneId = timezone });
        var page = await context.NewPageAsync();
        var ends = new[] { "2026-10-31", "2027-03-31", "2027-04-16" };
        for (var i = 0; i < ends.Length; i++)
        {
            var end = DateTime.Parse(ends[i] + "T00:00:00Z", null, System.Globalization.DateTimeStyles.AdjustToUniversal);
            await page.Clock.SetFixedTimeAsync(end.AddMilliseconds(-1));
            await page.GotoAsync("/rejuvenation-olympics");
            await Assertions.Expect(page.Locator(".ro-milestones li").Nth(i)).ToHaveAttributeAsync("data-ro-state", "next");
            await page.Clock.SetFixedTimeAsync(end);
            await page.ReloadAsync();
            await Assertions.Expect(page.Locator(".ro-milestones li").Nth(i)).ToHaveAttributeAsync("data-ro-state", "past");
        }
    }

    [Theory]
    [InlineData(ColorScheme.Light)]
    [InlineData(ColorScheme.Dark)]
    public async Task PastMilestones_KeepReadableContrastAndExposeTheirStatus(ColorScheme scheme)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ColorScheme = scheme });
        var page = await context.NewPageAsync();
        await page.Clock.SetFixedTimeAsync(DateTime.Parse("2027-01-14T12:00:00Z", null, System.Globalization.DateTimeStyles.AdjustToUniversal));
        await page.GotoAsync("/rejuvenation-olympics");
        // Contrast belongs to the revealed reading state, after its entrance has settled.
        await page.Locator(".ro-timeline").ScrollIntoViewIfNeededAsync();
        // A pending reveal can still report full opacity before its transition starts.
        await page.Locator(".ro-timeline.is-in").WaitForAsync();
        await Assertions.Expect(page.Locator(".ro-milestones li[data-ro-state=past] time"))
            .ToHaveCSSAsync("opacity", "1");
        await page.WaitForFunctionAsync("() => [...document.querySelectorAll('.ro-milestones li > :is(time,h3,p)')].every(e => getComputedStyle(e).opacity === '1')");
        Assert.True(await page.Locator(".ro-milestones li[data-ro-state=past] > :is(time,h3,p)")
            .EvaluateAllAsync<bool>("elements => elements.every(e => getComputedStyle(e).opacity === '1')"),
            "Fading milestone children compounds with their text alpha and loses contrast.");
        var contrast = await BrowserContrast.MeasureVisibleTextAsync(page, ".ro-milestones time", ".ro-milestones h3", ".ro-milestones p");
        Assert.Equal(9, contrast.Length);
        BrowserContrast.AssertMinimum($"{scheme} race strip", contrast);
        var snapshot = await page.Locator(".ro-milestones").AriaSnapshotAsync();
        Assert.Contains("Deadline passed.", snapshot);
        Assert.Contains("Next deadline.", snapshot);
        Assert.Contains("Upcoming deadline.", snapshot);
        await Assertions.Expect(page.Locator(".ro-milestones [aria-current=step]")).ToHaveCountAsync(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnavailableScript_KeepsTheStaticDatesAndEntryLinksUsable(bool javascript)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            JavaScriptEnabled = javascript,
            ViewportSize = new() { Width = 320, Height = 640 }
        });
        await context.RouteAsync("**/js/ro-timeline.js*", route => route.AbortAsync());
        var page = await context.NewPageAsync();
        await page.GotoAsync("/rejuvenation-olympics");
        await Assertions.Expect(page.Locator(".ro-standings")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator(".ro-milestones li")).ToHaveCountAsync(3);
        await Assertions.Expect(page.Locator(".ro-milestones [data-ro-state], .ro-milestones [aria-current]")).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator(".ro-milestones")).ToContainTextAsync("30 Oct 2026");
        await Assertions.Expect(page.Locator(".ro-timeline-note")).ToBeVisibleAsync();
        var join = page.GetByRole(AriaRole.Link, new() { Name = "Join Longevity World Cup" });
        await Assertions.Expect(join).ToHaveAttributeAsync("href", "/join");
        await join.FocusAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { Name = "View leaderboard" })).ToBeFocusedAsync();
        await FlowActionDockBrowserTests.ExpectNoHorizontalOverflowAsync(page);
    }

    [Fact]
    public async Task SlowTimelineDownload_KeepsTheRuleAndClosingLinksReadable()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/js/ro-timeline.js*", async route =>
        {
            requested.TrySetResult();
            await release.Task;
            await route.ContinueAsync();
        });
        var page = await context.NewPageAsync();
        try
        {
            await page.GotoAsync("/rejuvenation-olympics", new() { WaitUntil = WaitUntilState.Commit });
            await requested.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Assertions.Expect(page.Locator(".ro-timeline-note")).ToBeVisibleAsync();
            await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { Name = "Join Longevity World Cup" }))
                .ToHaveAttributeAsync("href", "/join");
            await Assertions.Expect(page.GetByRole(AriaRole.Link, new() { Name = "View leaderboard" }))
                .ToHaveAttributeAsync("href", "/leaderboard");
            await Assertions.Expect(page.Locator(".ro-milestones [data-ro-state]")).ToHaveCountAsync(0);
        }
        finally
        {
            release.TrySetResult();
        }
        await Assertions.Expect(page.Locator(".ro-milestones[data-ro-live]")).ToHaveCountAsync(1);
    }

    [Theory]
    [InlineData(1440, ColorScheme.Light)]
    [InlineData(1440, ColorScheme.Dark)]
    [InlineData(390, ColorScheme.Light)]
    [InlineData(390, ColorScheme.Dark)]
    public async Task ClosingBand_FollowsTheBoardWithInternalActionsThatStayOnOneLine(int width, ColorScheme colorScheme)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 },
            ColorScheme = colorScheme,
            ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/rejuvenation-olympics");
        await page.EvaluateAsync("() => document.fonts.ready");

        var issues = await page.EvaluateAsync<string[]>(
            """
            () => {
                const issues = [];
                const next = document.querySelector('.ro-standings:not([hidden])') || document.querySelector('.ro-actions');
                if (getComputedStyle(next, '::before').content !== 'none') issues.push('a finish line still divides the band from the board');
                const band = document.querySelector('.ro-timeline').getBoundingClientRect();
                if (Math.abs(next.getBoundingClientRect().top - band.bottom) > 1) issues.push('the board does not follow the timeline band');
                for (const link of document.querySelectorAll('.ro-actions a')) {
                    const arrow = link.querySelector('[aria-hidden="true"]')?.textContent;
                    if (arrow !== '→') issues.push(`${link.textContent.trim()} uses an external-link arrow for an internal page`);
                    const lineHeight = parseFloat(getComputedStyle(link).lineHeight) || 24;
                    const text = [...link.childNodes].find(node => node.nodeType === Node.TEXT_NODE);
                    const range = document.createRange();
                    range.selectNodeContents(text);
                    if (range.getClientRects().length > 1 || range.getBoundingClientRect().height > lineHeight * 1.5)
                        issues.push(`${link.textContent.trim()} wraps`);
                }
                const note = getComputedStyle(document.querySelector('.ro-timeline-note'));
                if (note.borderLeftWidth !== '0px') issues.push('the qualifying rule is still a separate callout card');
                return issues;
            }
            """);

        Assert.True(issues.Length == 0, $"{width}px {colorScheme}: {string.Join("; ", issues)}");
        await FlowActionDockBrowserTests.ExpectNoHorizontalOverflowAsync(page);
    }

    private sealed class TimelineState
    {
        public string States { get; set; } = "";
        public double[] Progress { get; set; } = [];
        public string Band { get; set; } = "";
        public string Poster { get; set; } = "";
        public string[] Meters { get; set; } = [];
        public string Accent { get; set; } = "";
        public string[] NextDates { get; set; } = [];
    }
}
