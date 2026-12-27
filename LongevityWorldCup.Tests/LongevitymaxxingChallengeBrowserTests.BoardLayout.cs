using Microsoft.Playwright;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

public sealed partial class LongevitymaxxingChallengeBrowserTests
{
    /// <summary>Crosses every lmx-board container boundary in both directions on the rendered phone board.</summary>
    internal static async Task AssertBoardContainerBoundariesAsync(IPage page, ResponsiveContainerCondition[] conditions)
    {
        Assert.Equal(new[] { 18d, 22d }, conditions.Select(condition => condition.Value).Order());
        var state = BoardWithOpenDays();
        Task Fulfill(IRoute route) => FulfillJsonAsync(route, state.ToJsonString());
        await page.RouteAsync("**/api/longevitymaxxing/state", Fulfill);
        try
        {
            // The board is this container only while it is a phone board.
            await page.SetViewportSizeAsync(760, 900);
            await NavigateAndSettleAsync(page, "/longevitymaxxing");
            await Assertions.Expect(page.Locator("#lmxBoard .lmx-open-divider").First).ToBeVisibleAsync();
            await Assertions.Expect(page.Locator("#lmxWeekLabel")).ToHaveTextAsync("Days 113–126");
            await Assertions.Expect(page.Locator("#lmxBoard [data-participant-id]").First.Locator(".lmx-day-counted")).ToHaveCountAsync(14);
            foreach (var fontSize in new[] { 16, 32 })
            {
                await page.EvaluateAsync("size => document.documentElement.style.fontSize = size + 'px'", fontSize);
                foreach (var condition in conditions)
                {
                    Assert.Equal("max", condition.Bound);
                    Assert.Equal("rem", condition.Unit);
                    var threshold = condition.Value * fontSize;
                    foreach (var delta in condition.BoundaryOffsets)
                    {
                        var width = threshold + delta;
                        var scenario = $"{condition.Value}rem at {width}px, {fontSize}px text";
                        var result = await page.EvaluateAsync<JsonElement>("""
                            async width => {
                                const board = document.getElementById('lmxBoardSection');
                                Object.assign(board.style, { boxSizing: 'content-box', inlineSize: `${width}px`, maxInlineSize: 'none' });
                                await document.fonts.ready;
                                await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                                const strip = board.querySelector('.lmx-board-row:not(.header) .lmx-cell-strip');
                                const box = selector => board.querySelector(selector).getBoundingClientRect();
                                const older = box('#lmxWeekOlder'), label = box('#lmxWeekLabel'), newer = box('#lmxWeekNewer');
                                const closed = strip.querySelector('[data-day="126"]').getBoundingClientRect();
                                const open = [...strip.querySelectorAll('[data-day="127"], [data-day="128"]')].map(cell => cell.getBoundingClientRect());
                                const divider = strip.querySelector('.lmx-open-divider').getBoundingClientRect();
                                return {
                                    width: parseFloat(getComputedStyle(board).width),
                                    columns: getComputedStyle(strip).gridTemplateColumns.split(' ').length,
                                    labelAbove: label.bottom <= Math.min(older.top, newer.top) + 1,
                                    pagerOnOneLine: Math.abs(older.top - newer.top) <= 1 && label.left >= older.right - 1 && label.right <= newer.left + 1,
                                    buttonsOnOneLine: Math.abs(older.top - newer.top) <= 1,
                                    openBelow: open.every(cell => cell.top >= closed.bottom - 1),
                                    openTogether: Math.abs(open[0].top - open[1].top) <= 1 && open.every(cell => cell.left >= divider.right - 1),
                                    avatar: box('.lmx-participant-avatar').width,
                                    overflow: Math.max(0, board.scrollWidth - board.clientWidth, strip.scrollWidth - strip.clientWidth)
                                };
                            }
                            """, width);
                        Assert.Equal(width, result.GetProperty("width").GetDouble(), 1);
                        var weeks = width <= 18 * fontSize;
                        Assert.True(result.GetProperty("columns").GetInt32() == (weeks ? 7 : 14), $"{scenario}: wrong number of day columns.");
                        Assert.True(result.GetProperty("labelAbove").GetBoolean() == weeks, $"{scenario}: the day range is on the wrong line.");
                        Assert.True(weeks || result.GetProperty("pagerOnOneLine").GetBoolean(), $"{scenario}: the pager wraps.");
                        Assert.True(result.GetProperty("buttonsOnOneLine").GetBoolean(), $"{scenario}: the pager buttons part.");
                        Assert.True(result.GetProperty("openBelow").GetBoolean(), $"{scenario}: the open days are not under the scored days.");
                        Assert.True(result.GetProperty("openTogether").GetBoolean(), $"{scenario}: the open days part from their divider.");
                        Assert.Equal((width <= 22 * fontSize ? 1.75 : 2.25) * fontSize, result.GetProperty("avatar").GetDouble(), 1);
                        Assert.True(result.GetProperty("overflow").GetDouble() <= 1, $"{scenario}: the board overflows.");
                    }
                }
            }
        }
        finally
        {
            await page.UnrouteAsync("**/api/longevitymaxxing/state", Fulfill);
        }
    }

    private static JsonObject BoardWithOpenDays()
    {
        var state = JsonSerializer.SerializeToNode(BuildPublicState(includeMentionParticipants: true))!.AsObject();
        // Three-digit days and two open days make the widest pager label and both halves of the strip.
        state["days"] = new JsonArray(Enumerable.Range(1, 128).Select(day => (JsonNode)new JsonObject
        {
            ["challengeDay"] = day, ["date"] = DateOnly.Parse("2026-06-08").AddDays(day - 1).ToString("yyyy-MM-dd")
        }).ToArray());
        state["scoringWindow"] = new JsonObject
        {
            ["startDay"] = 113, ["endDay"] = 126, ["nextClosesAtUtc"] = "2026-10-14T12:00:00Z"
        };
        foreach (var row in state["leaderboard"]!.AsArray())
            row!["cells"] = new JsonArray(Enumerable.Range(1, 128).Select(day => (JsonNode)new JsonObject
            {
                ["challengeDay"] = day, ["checkedIn"] = true, ["countsForScore"] = day != 1,
                ["score"] = day == 1 ? null : 11, ["sleep"] = 2, ["exercise"] = 2, ["nutrition"] = 2, ["vices"] = 2
            }).ToArray());
        return state;
    }

    [Fact]
    public async Task BoardHistory_KeyboardCanScrollPastLinkedNamesAndKeepsFocusAcrossLayouts()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1440, Height = 900 }, ReducedMotion = ReducedMotion.Reduce
        });
        var state = BoardWithOpenDays();
        state["leaderboard"]![0]!["athleteUrl"] = "/athlete/test-participant";
        var json = state.ToJsonString();
        await context.RouteAsync("**/api/longevitymaxxing/state", route => FulfillJsonAsync(route, json));
        var page = await context.NewPageAsync();
        await page.GotoAsync("/longevitymaxxing");
        var strip = page.Locator(".lmx-board-scroll");
        var participant = strip.Locator("a[href='/athlete/test-participant']");
        await participant.FocusAsync();
        await page.Keyboard.PressAsync("Shift+Tab");
        await Assertions.Expect(strip).ToBeFocusedAsync();
        var left = await strip.EvaluateAsync<double>("e => e.scrollLeft");
        Assert.True(left > 0);
        await page.Keyboard.PressAsync("ArrowLeft");
        await page.WaitForFunctionAsync("left => document.querySelector('.lmx-board-scroll').scrollLeft < left", left);
        await page.Keyboard.PressAsync("Tab");
        foreach (var width in new[] { 390, 1440 })
        {
            await page.SetViewportSizeAsync(width, 530);
            await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
            await Assertions.Expect(participant).ToBeFocusedAsync();
            await Assertions.Expect(participant).ToBeInViewportAsync(new() { Ratio = 0.99f });
            Assert.Equal(width == 1440, await strip.EvaluateAsync<bool>("e => e.tabIndex === 0"));
        }
        await page.Keyboard.PressAsync("Shift+Tab");
        await Assertions.Expect(strip).ToBeFocusedAsync();
        await page.SetViewportSizeAsync(390, 844);
        await Assertions.Expect(page.Locator("#lmxWeekOlder")).ToBeFocusedAsync();
        await page.SetViewportSizeAsync(1440, 900);
        await Assertions.Expect(strip).ToBeFocusedAsync();
    }

    [Theory]
    [InlineData(ReducedMotion.NoPreference)]
    [InlineData(ReducedMotion.Reduce)]
    public async Task PhoneBoard_PagesEveryHistoryTogetherWithNamesAndScoresInPlace(ReducedMotion motion)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, IsMobile = true, HasTouch = true, ReducedMotion = motion
        });
        var state = BoardWithOpenDays().ToJsonString();
        await context.RouteAsync("**/api/longevitymaxxing/state", route => FulfillJsonAsync(route, state));
        var page = await context.NewPageAsync();
        await page.GotoAsync("/longevitymaxxing");
        await Assertions.Expect(page.Locator("#lmxWeekLabel")).ToHaveTextAsync("Days 113–126");

        var issues = await page.EvaluateAsync<string[]>("""
            reduce => {
                const errors = [];
                const rows = [...document.querySelectorAll('#lmxBoard .lmx-board-row[data-participant-id]')];
                const names = rows.map(row => row.querySelector('.lmx-name'));
                const scores = rows.map(row => row.querySelector('.lmx-number'));
                for (const [id, first, last, direction] of [
                    ['lmxWeekOlder',99,112,-1], ['lmxWeekOlder',85,98,-1], ['lmxWeekNewer',99,112,1], ['lmxWeekNewer',113,126,1]
                ]) {
                    document.getElementById(id).click();
                    const latest = last === 126;
                    if (document.getElementById('lmxWeekLabel').textContent !== 'Days ' + first + '–' + last) errors.push('label');
                    for (const [index, row] of rows.entries()) {
                        if (!names[index].isConnected || !scores[index].isConnected) { errors.push('rebuilt standings'); continue; }
                        const strip = row.querySelector('.lmx-cell-strip');
                        const closed = [...strip.querySelectorAll('[data-day]:not(.lmx-reporting-open)')];
                        if (closed.length !== 14 || closed.some((c,i) => +c.dataset.day !== first + i)) errors.push('wrong fortnight');
                        if (new Set(closed.map(c => c.offsetTop)).size !== 1) errors.push('wrapped fortnight');
                        if (strip.querySelectorAll('.lmx-reporting-open').length !== (latest ? 2 : 0)) errors.push('open days');
                        const animations = strip.getAnimations();
                        if (animations.length !== (reduce ? 0 : 1)) errors.push('missing or unexpected motion');
                        for (const animation of animations) {
                            const timing = animation.effect.getTiming();
                            if (timing.delay !== 0 || timing.duration > 220) errors.push('staggered or long entrance');
                            animation.pause();
                            animation.currentTime = 0;
                            const style = getComputedStyle(strip);
                            if (style.opacity !== '1' || Math.sign(new DOMMatrixReadOnly(style.transform).m41) !== direction)
                                errors.push('history hidden or arriving from the wrong side');
                        }
                    }
                }
                return errors;
            }
            """, motion == ReducedMotion.Reduce);
        Assert.Empty(issues);
    }

    [Fact]
    public async Task BoardHabitKeysAndRestingToggle_KeepActiveRowsWithoutMeasuringBeads()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = 1440, Height = 900 } });
        var state = BoardWithOpenDays();
        state["leaderboard"]!.AsArray()[2]!["challengeInactive"] = true;
        await context.RouteAsync("**/api/longevitymaxxing/state", route => FulfillJsonAsync(route, state.ToJsonString()));
        var page = await context.NewPageAsync();
        await page.GotoAsync("/longevitymaxxing");
        var keys = page.Locator("#lmxBoardSection .lmx-habit-key button");
        await Assertions.Expect(keys.First).ToBeVisibleAsync();
        await Assertions.Expect(keys.First).ToBeEnabledAsync();
        await keys.First.FocusAsync();
        await page.Keyboard.PressAsync("Space");
        await Assertions.Expect(keys.First).ToBeFocusedAsync();
        await Assertions.Expect(keys.First).ToHaveAttributeAsync("aria-pressed", "true");
        var issues = await page.EvaluateAsync<string[]>("""
            () => {
                const errors = [];
                const board = document.getElementById('lmxBoard');
                const row = board.querySelector('[data-participant-id]');
                const cell = row.querySelector('.lmx-day-counted .lmx-habit-marks');
                const buttons = [...document.querySelectorAll('#lmxBoardSection .lmx-habit-key button')];
                const rect = Element.prototype.getBoundingClientRect;
                let measurements = 0;
                try {
                    Element.prototype.getBoundingClientRect = function () {
                        if (this.closest('.lmx-cell[data-day]')) measurements++;
                        return rect.call(this);
                    };
                    for (const key of [...buttons, ...buttons, buttons[3]]) {
                        key.click();
                        const lane = board.dataset.lane;
                        const visible = [...cell.children].filter(mark => getComputedStyle(mark).display !== 'none');
                        if (visible.length !== (lane ? 1 : 4) || lane && visible[0].dataset.key !== lane) errors.push('wrong habit');
                        if (buttons.some(b => b.getAttribute('aria-pressed') !== String(b.dataset.key === lane))) errors.push('wrong key');
                    }
                    const toggle = document.getElementById('lmxInactiveToggle');
                    for (let i = 0; i < 4; i++) toggle.click();
                    if (!row.isConnected || !cell.isConnected || !buttons.every(b => b.isConnected)) errors.push('rebuilt active board');
                } finally { Element.prototype.getBoundingClientRect = rect; }
                if (measurements) errors.push(measurements + ' day geometry reads');
                return errors;
            }
            """);
        Assert.Empty(issues);
    }

    [Theory]
    [InlineData(1280, ColorScheme.Light)]
    [InlineData(1280, ColorScheme.Dark)]
    [InlineData(390, ColorScheme.Light)]
    [InlineData(320, ColorScheme.Dark)]
    public async Task EmptyLeaderboard_ShowsOneMessageInsteadOfBlankDays(int width, ColorScheme theme)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 900 }, ColorScheme = theme,
            IsMobile = width < 600, HasTouch = width < 600
        });
        var state = JsonSerializer.SerializeToNode(BuildPublicState())!.AsObject();
        state["leaderboard"] = new JsonArray();
        await context.RouteAsync("**/api/longevitymaxxing/state", route => FulfillJsonAsync(route, state.ToJsonString()));
        var page = await context.NewPageAsync();
        await page.GotoAsync("/longevitymaxxing");

        var rows = page.Locator("#lmxBoard .lmx-board-row:not(.header)");
        await Assertions.Expect(rows).ToHaveCountAsync(1);
        await Assertions.Expect(rows.First).ToHaveClassAsync(new System.Text.RegularExpressions.Regex("\\blmx-empty-row\\b"));
        await Assertions.Expect(rows.First).ToHaveTextAsync("No one has joined yet");
        Assert.Equal(0, await rows.First.Locator(".lmx-cell, .lmx-number").CountAsync());
        Assert.Equal("3", await rows.First.GetByRole(AriaRole.Cell).GetAttributeAsync("aria-colspan"));
        var message = Assert.IsType<LocatorBoundingBoxResult>(await rows.First.Locator(".lmx-empty-name").BoundingBoxAsync());
        Assert.True(message.Width > 0 && message.Height > 0);
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= window.innerWidth"));
    }

    [Theory]
    [InlineData(390, 100)]
    [InlineData(320, 100)]
    [InlineData(390, 200)]
    public async Task PhoneLeaderboard_KeepsScoreBesideTheNameUntilEnlargedTextNeedsTheRoom(int width, int textPercent)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 900 }, IsMobile = true, HasTouch = true
        });
        await context.RouteAsync("**/api/longevitymaxxing/state",
            route => FulfillJsonAsync(route, JsonSerializer.Serialize(BuildPublicState(includeMentionParticipants: true))));
        var page = await context.NewPageAsync();
        await page.GotoAsync("/longevitymaxxing");
        await Assertions.Expect(page.Locator("#lmxBoard .lmx-board-row:not(.header) .lmx-number").First).ToBeVisibleAsync();
        await page.EvaluateAsync("percent => document.documentElement.style.fontSize = `${percent}%`", textPercent);
        await page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");

        var problems = await page.EvaluateAsync<string[]>(
            """
            enlarged => {
                const issues = [];
                if (getComputedStyle(document.querySelector('#lmxBoard .lmx-board-row.header')).display !== 'none')
                    issues.push('column header is shown on a phone');
                for (const row of document.querySelectorAll('#lmxBoard .lmx-board-row:not(.header)')) {
                    const label = row.querySelector('.lmx-participant-label');
                    const name = row.querySelector('.lmx-name').getBoundingClientRect();
                    const score = row.querySelector('.lmx-number').getBoundingClientRect();
                    const days = row.querySelector('.lmx-cell-strip').getBoundingClientRect();
                    const who = label.textContent.trim();
                    const besideName = score.left >= name.right - 1 && Math.abs((score.top + score.bottom) / 2 - (name.top + name.bottom) / 2) < 12;
                    const underName = score.top >= name.bottom - 1;
                    if (!enlarged && !besideName) issues.push(`${who}: score is not beside the name`);
                    if (!besideName && !underName) issues.push(`${who}: score overlaps the name`);
                    // A row with nothing in this window drops its days on phones.
                    const quiet = row.classList.contains('lmx-board-row--quiet');
                    if (!quiet && days.top < Math.max(name.bottom, score.bottom) - 1) issues.push(`${who}: days overlap the name or score`);
                    if (quiet && days.height !== 0) issues.push(`${who}: empty days still show`);
                    // A name may wrap between words, but never one letter per line.
                    const text = label.querySelector('a, span') ?? label;
                    const words = text.textContent.trim().split(/\s+/).length;
                    const range = document.createRange();
                    range.selectNodeContents(text);
                    const lines = new Set([...range.getClientRects()].map(rect => Math.round(rect.top))).size;
                    if (lines > Math.max(2, words + 1)) issues.push(`${who}: name breaks into ${lines} lines`);
                }
                if (document.documentElement.scrollWidth > innerWidth + 1) issues.push('page overflows');
                return issues;
            }
            """, textPercent > 100);
        Assert.True(problems.Length == 0, $"{width}px / {textPercent}%: {string.Join(", ", problems)}");
    }

    [Theory]
    [InlineData(320, 100, ColorScheme.Light)]
    [InlineData(390, 100, ColorScheme.Dark)]
    [InlineData(320, 200, ColorScheme.Dark)]
    [InlineData(390, 200, ColorScheme.Light)]
    public async Task PhoneLeaderboard_WrapsWideScoresBeforeSqueezingLongNames(int width, int textPercent, ColorScheme theme)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 900 }, ColorScheme = theme,
            IsMobile = true, HasTouch = true
        });
        var state = JsonSerializer.SerializeToNode(BuildPublicState(includeMentionParticipants: true))!.AsObject();
        var participants = state["leaderboard"]!.AsArray();
        participants[0]!["displayName"] = "Vishwamithra Shashishekara";
        participants[0]!["hasFullMarks"] = true;
        participants[1]!["displayName"] = "Alexandria Chandrasekharan";
        participants[1]!["hasFullMarks"] = true;
        participants[1]!["totalPoints"] = 168;
        await context.RouteAsync("**/api/longevitymaxxing/state", route => FulfillJsonAsync(route, state.ToJsonString()));
        var page = await context.NewPageAsync();
        await page.GotoAsync("/longevitymaxxing");
        await Assertions.Expect(page.Locator("#lmxBoard .lmx-full-marks-icon").First).ToBeVisibleAsync();
        await page.EvaluateAsync("percent => document.documentElement.style.fontSize = `${percent}%`", textPercent);
        await page.EvaluateAsync("() => document.fonts.ready");

        var problems = await page.EvaluateAsync<string[]>(
            """
            () => {
                const issues = [];
                const canvas = document.createElement('canvas').getContext('2d');
                for (const row of document.querySelectorAll('#lmxBoard .lmx-board-row:not(.header)')) {
                    const text = row.querySelector('.lmx-participant-label > a, .lmx-participant-label > span');
                    const label = text.closest('.lmx-participant-label').getBoundingClientRect();
                    const rowBox = row.getBoundingClientRect();
                    const available = rowBox.right - parseFloat(getComputedStyle(row).paddingRight) - label.left;
                    const font = getComputedStyle(text);
                    canvas.font = `${font.fontWeight} ${font.fontSize} ${font.fontFamily}`;
                    const longestWord = Math.max(...text.textContent.trim().split(/\s+/).map(word => canvas.measureText(word).width));
                    // Break an oversized token only after giving the name the whole card's space.
                    if (longestWord <= available + 1 && label.width < longestWord - 1)
                        issues.push(`${text.textContent}: label squeezed to ${label.width}px for a ${longestWord}px word`);
                    const name = row.querySelector('.lmx-name').getBoundingClientRect();
                    const score = row.querySelector('.lmx-number').getBoundingClientRect();
                    const days = row.querySelector('.lmx-cell-strip').getBoundingClientRect();
                    const beside = score.left >= name.right - 1;
                    if (!beside && score.top < name.bottom - 1) issues.push('score overlaps the name');
                    if (!row.classList.contains('lmx-board-row--quiet') && days.top < Math.max(name.bottom, score.bottom) - 1)
                        issues.push('days overlap the name or score');
                }
                if (document.documentElement.scrollWidth > innerWidth + 1) issues.push('horizontal overflow');
                return issues;
            }
            """);
        Assert.True(problems.Length == 0, $"{width}px / {textPercent}%: {string.Join(", ", problems)}");
    }

    [Theory]
    [InlineData(1280, 100)]
    [InlineData(195, 100)]
    [InlineData(320, 200)]
    [InlineData(390, 200)]
    public async Task LeaderboardHistoryControls_KeepLabelsSeparateAndTouchTargetsUsable(int width, int textPercent)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 900 },
            IsMobile = width < 600, HasTouch = width < 600
        });
        var state = JsonSerializer.SerializeToNode(BuildPublicState(includeMentionParticipants: true))!.AsObject();
        state["leaderboard"]!.AsArray()[2]!["challengeInactive"] = true;
        await context.RouteAsync("**/api/longevitymaxxing/state", route => FulfillJsonAsync(route, state.ToJsonString()));
        var page = await context.NewPageAsync();
        await page.GotoAsync("/longevitymaxxing");
        var toggle = page.Locator("#lmxInactiveToggle");
        await Assertions.Expect(toggle).ToBeVisibleAsync();
        await page.EvaluateAsync("percent => document.documentElement.style.fontSize = `${percent}%`", textPercent);
        await page.EvaluateAsync("() => document.fonts.ready");
        var toggleBox = Assert.IsType<LocatorBoundingBoxResult>(await toggle.BoundingBoxAsync());
        Assert.True(toggleBox.Height >= 44, $"Resting toggle is only {toggleBox.Height}px tall.");
        await toggle.FocusAsync();
        await page.Keyboard.PressAsync("Space");
        await Assertions.Expect(toggle).ToHaveTextAsync("Hide resting");
        await Assertions.Expect(toggle).ToBeFocusedAsync();
        if (width > 760) return;

        var older = page.Locator("#lmxWeekOlder");
        var newer = page.Locator("#lmxWeekNewer");
        foreach (var control in new[] { older, newer })
        {
            var box = Assert.IsType<LocatorBoundingBoxResult>(await control.BoundingBoxAsync());
            Assert.True(box.Height >= 44 && box.Width >= 44);
        }
        var problems = await page.EvaluateAsync<string[]>(
            """
            () => {
                const issues = [];
                const key = document.querySelector('#lmxBoardSection .lmx-habit-key');
                const keyBox = key.getBoundingClientRect();
                for (const button of key.querySelectorAll('button')) {
                    const box = button.getBoundingClientRect();
                    if (box.width < 44 || box.height < 44 || box.left < keyBox.left || box.right > keyBox.right)
                        issues.push(button.getAttribute('aria-label') + ' is clipped or too small');
                }
                const label = document.querySelector('#lmxWeekLabel');
                const labelRange = document.createRange();
                labelRange.selectNodeContents(label);
                for (const button of document.querySelectorAll('#lmxWeekPager button')) {
                    const box = button.getBoundingClientRect();
                    for (const line of labelRange.getClientRects())
                        if (line.left < box.right - 1 && line.right > box.left + 1 && line.top < box.bottom - 1 && line.bottom > box.top + 1)
                            issues.push('day range overlaps a pager button');
                    const range = document.createRange();
                    range.selectNodeContents(button.querySelector('span'));
                    for (const line of range.getClientRects())
                        if (line.left < box.left - 1 || line.right > box.right + 1) issues.push('pager text escapes its button');
                }
                if (document.documentElement.scrollWidth > innerWidth + 1) issues.push('horizontal overflow');
                return issues;
            }
            """);
        Assert.True(problems.Length == 0, string.Join(", ", problems));
        await older.FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(page.Locator("#lmxWeekLabel")).ToHaveTextAsync("Days 1–8");
        await Assertions.Expect(newer).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(page.Locator("#lmxWeekLabel")).ToHaveTextAsync("Days 9–22");
        await Assertions.Expect(older).ToBeFocusedAsync();
    }
}
