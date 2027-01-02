using System.Text.Json;
using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

// Each square is a local day. Weeks run down the rail or across the in-flow card.
public sealed partial class HighlightsTimelineBrowserTests
{
    [Theory]
    [InlineData(390, 844)]
    [InlineData(520, 284)]
    [InlineData(640, 320)]
    [InlineData(768, 960)]
    public async Task PinnedCalendarFollowsASwipeAcrossNewYearAndKeepsFocusInTheFeed(int width, int height)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height }, ReducedMotion = ReducedMotion.Reduce,
            HasTouch = true, IsMobile = true, TimezoneId = "America/Los_Angeles"
        });
        var events = Enumerable.Range(0, 72).Select(i => new
        {
            Id = $"story-{i}", Type = 6, Text = $"Story {i}\n\nDetails.",
            OccurredAt = new DateTime(2026, 1, 21, 1, 0, 0, DateTimeKind.Utc).AddDays(-i).ToString("O")
        });
        await context.RouteAsync("**/api/events", r => r.FulfillAsync(new()
        {
            ContentType = "application/json", Body = JsonSerializer.Serialize(events)
        }));
        var page = await context.NewPageAsync();
        await page.Clock.SetFixedTimeAsync(new DateTime(2026, 2, 1, 12, 0, 0, DateTimeKind.Utc));
        await NavigateAndSettleAsync(page, "/events");
        var button = page.Locator(".events-month-row.is-pinned .events-month-calendar");
        var sheet = page.Locator("#eventPulseDrop");
        await page.Locator("tr.main-row[data-event-id='story-71']").WaitForAsync(new() { State = WaitForSelectorState.Attached });
        await page.Locator("tr.main-row[data-event-id='story-12']")
            .EvaluateAsync("row => row.scrollIntoView({ block: 'center', behavior: 'instant' })");
        // The pinned class can change before the browser updates hit testing for the sticky row.
        await Assertions.Expect(button).ToBeInViewportAsync();
        // WebKit need not synthesize a click on a non-interactive text span.
        // Both the label and the day must hit the actual button.
        Assert.True(await button.EvaluateAsync<bool>("""
            button => ['.events-month-label', '.events-day-chip'].every(selector => {
                const box = button.parentElement.querySelector(selector).getBoundingClientRect();
                return document.elementFromPoint(box.left + box.width / 2, box.top + box.height / 2) === button;
            })
            """));
        await button.TapAsync();
        await Assertions.Expect(sheet).ToBeVisibleAsync();
        Assert.True(await sheet.EvaluateAsync<bool>("""
            sheet => sheet.getBoundingClientRect().bottom <= innerHeight + 1 &&
                sheet.scrollHeight <= sheet.clientHeight && sheet.scrollWidth <= sheet.clientWidth
            """));
        // Only five weeks of 2026 exist. Keep the sheet close to its controls.
        if (width == 768)
            Assert.True(await sheet.EvaluateAsync<bool>("""
                sheet => {
                    const grid = sheet.querySelector('.event-pulse-grid');
                    const nav = grid.parentElement;
                    const style = getComputedStyle(nav);
                    return nav.clientWidth - grid.offsetWidth <= parseFloat(style.paddingLeft) + parseFloat(style.paddingRight) + 1;
                }
                """));

        // A touch pan cancels the pointer and never clicks. Keep the same calendar
        // and avoid measuring unrelated months even as the pinned band changes.
        await page.Locator("tr.main-row[data-event-id='story-24']").EvaluateAsync("""
            row => {
                window.decemberDay = document.querySelector('.event-pulse [data-day="2025-12-27"]');
                const other = document.querySelector('tr.events-month-row[data-month="2025-11"]');
                window.otherMonthReads = 0;
                const rect = other.getBoundingClientRect.bind(other);
                other.getBoundingClientRect = () => { window.otherMonthReads++; return rect(); };
                for (const type of ['pointerdown', 'pointercancel'])
                    row.dispatchEvent(new PointerEvent(type, { bubbles: true, pointerType: 'touch' }));
                row.scrollIntoView({block:'start', behavior:'instant'});
            }
            """);
        await Assertions.Expect(button).ToHaveAttributeAsync("aria-expanded", "true");
        var day = sheet.Locator("[aria-current]");
        await Assertions.Expect(day).ToHaveAttributeAsync("data-day", "2025-12-27");
        Assert.True(await day.EvaluateAsync<bool>("""
            cell => {
                const rect = cell.getBoundingClientRect(), grid = cell.closest('.event-pulse-grid').getBoundingClientRect();
                return cell === window.decemberDay && rect.width > 0 && rect.left >= grid.left && rect.right <= grid.right;
            }
            """));
        Assert.Equal(0, await page.EvaluateAsync<int>("window.otherMonthReads"));
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(button).ToBeFocusedAsync();
        await button.PressAsync("Enter");
        await Assertions.Expect(day).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Shift+Tab");
        await Assertions.Expect(button).ToBeFocusedAsync();
        await Assertions.Expect(sheet).ToBeHiddenAsync();
        await button.PressAsync("Enter");
        await page.Keyboard.PressAsync("ArrowUp");
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(sheet).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("tr.main-row.is-current-day")).ToHaveAttributeAsync("data-event-id", "story-25");
        await Assertions.Expect(page.Locator("tr.main-row.is-current-day .custom-event-expander")).ToBeFocusedAsync();
        if (width == 390)
        {
            // Follow the keyboard choice, even when the pinned story is a different day.
            await button.PressAsync("Enter");
            await sheet.Locator("button[data-day='2025-12-26']").PressAsync("ArrowDown");
            var chosen = page.Locator(".event-pulse button[data-day='2025-12-27']");
            await Assertions.Expect(chosen).ToBeFocusedAsync();
            await page.SetViewportSizeAsync(1440, 900);
            await Assertions.Expect(page.Locator(".event-pulse-rail").Locator(chosen)).ToBeFocusedAsync();
            await AssertReadingDayAsync(page, "story-25");
            await page.SetViewportSizeAsync(width, 240);
            await Assertions.Expect(chosen).ToBeFocusedAsync();
            await Assertions.Expect(chosen).ToBeInViewportAsync(new() { Ratio = 1 });
            await AssertReadingDayAsync(page, "story-25");
            await page.Keyboard.PressAsync("ArrowDown");
            var sunday = page.Locator(".event-pulse button[data-day='2025-12-28']");
            await Assertions.Expect(sunday).ToBeFocusedAsync();
            await Assertions.Expect(sunday).ToBeInViewportAsync(new() { Ratio = 1 });
            await page.Keyboard.PressAsync("Escape");
            await Assertions.Expect(button).ToBeFocusedAsync();
        }
    }

    [Theory]
    [InlineData(390)]
    [InlineData(1024)]
    public async Task MonthCalendarReopensAfterRepeatedEscapeDuringTheFold(int width)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 }, ReducedMotion = ReducedMotion.NoPreference
        });
        var events = Enumerable.Range(1, 24).Select(i => new
        {
            Id = $"day-{i}", Type = 6, Text = $"Story {i}", OccurredAt = $"2026-10-{i:00}T12:00:00Z"
        });
        await context.RouteAsync("**/api/events", r => r.FulfillAsync(new()
        {
            ContentType = "application/json", Body = JsonSerializer.Serialize(events)
        }));
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/events");
        await page.Locator("tr.main-row[data-event-id='day-12']").ScrollIntoViewIfNeededAsync();
        var button = page.Locator(".events-month-row.is-pinned .events-month-calendar");
        var sheet = page.Locator("#eventPulseDrop");
        await button.ClickAsync();
        await Assertions.Expect(sheet).ToBeVisibleAsync();

        // Start a repeat mid-fold, then finish the first animation before the second can finish.
        await sheet.EvaluateAsync("""
            el => {
                const escape = repeat => document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', repeat, cancelable: true }));
                escape(false);
                const fold = el.getAnimations().at(-1);
                fold.currentTime = fold.effect.getComputedTiming().duration / 2;
                escape(true);
                fold.finish();
            }
            """);
        await Assertions.Expect(sheet).ToBeHiddenAsync();
        await Assertions.Expect(button).ToBeFocusedAsync();
        await button.PressAsync("Enter");
        await Assertions.Expect(sheet).ToBeVisibleAsync();
        await sheet.EvaluateAsync("el => Promise.all(el.getAnimations().map(a => a.finished)).then(() => true)");
        await Assertions.Expect(sheet).ToHaveCSSAsync("clip-path", "none");
    }

    [Theory]
    [InlineData(1440)]
    [InlineData(390)]
    public async Task CalendarWeekdayArrowsStayInTheirWeek(int width)
    {
        string[] dates = ["2026-12-01", "2026-11-30", "2026-11-28", "2026-11-24", "2026-11-17"];
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 },
            IsMobile = width < 600, HasTouch = width < 600, TimezoneId = "UTC", ReducedMotion = ReducedMotion.Reduce
        });
        await context.RouteAsync("**/api/events", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = JsonSerializer.Serialize(dates.Select(date => new
            {
                Id = date, Type = 6, Text = $"Archive {date}\n\nDetails.", OccurredAt = date + "T12:00:00Z"
            }))
        }));
        await context.RouteAsync("**/api/data/athletes", route => route.FulfillAsync(new() { ContentType = "application/json", Body = "[]" }));
        var page = await context.NewPageAsync();
        await page.GotoAsync("/events");
        var calendar = page.GetByRole(AriaRole.Navigation, new() { Name = "Highlights by day" });
        await calendar.GetByRole(AriaRole.Button, new() { Name = "2026", Exact = true }).ClickAsync();
        var first = calendar.Locator("button[data-day='2026-11-24']");
        var last = calendar.Locator("button[data-day='2026-11-28']");

        await last.FocusAsync();
        await page.SetViewportSizeAsync(width, 240);
        await Assertions.Expect(last).ToBeInViewportAsync(new() { Ratio = 1 });
        await page.Keyboard.PressAsync(width >= 1280 ? "ArrowRight" : "ArrowDown");
        await Assertions.Expect(last).ToBeFocusedAsync();
        await page.Keyboard.PressAsync(width >= 1280 ? "ArrowLeft" : "ArrowUp");
        await Assertions.Expect(first).ToBeFocusedAsync();
        await page.Keyboard.PressAsync(width >= 1280 ? "ArrowLeft" : "ArrowUp");
        await Assertions.Expect(first).ToBeFocusedAsync();
        await page.Keyboard.PressAsync(width >= 1280 ? "ArrowRight" : "ArrowDown");
        await Assertions.Expect(last).ToBeFocusedAsync();
        await Assertions.Expect(last).ToBeInViewportAsync(new() { Ratio = 1 });
        await page.SetViewportSizeAsync(width, 844);

        await first.FocusAsync();
        await page.Keyboard.PressAsync(width >= 1280 ? "ArrowUp" : "ArrowRight");
        await Assertions.Expect(calendar.Locator("button[data-day='2026-12-1']")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync(width >= 1280 ? "ArrowDown" : "ArrowLeft");
        await Assertions.Expect(first).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(page.Locator("tr.main-row[data-event-id='2026-11-24']")).ToBeInViewportAsync();
    }

    [Theory]
    [InlineData(1440)]
    [InlineData(390)]
    public async Task OlderYearsStayAButtonAwayAndEachSquareIsOneDay(int width)
    {
        List<string> dates = ["2026-11-19", "2026-11-17", "2026-11-02", "2026-10-30", "2026-09-07", "1990-01-03"];
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 }, TimezoneId = "UTC",
            Locale = "en-US", ReducedMotion = ReducedMotion.Reduce
        });
        await context.RouteAsync("**/api/events", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = JsonSerializer.Serialize(dates.Select(date => new
            {
                Id = date, Type = 6, Text = $"Archive {date}\n\nDetails.", OccurredAt = date + "T12:00:00Z"
            }))
        }));
        await context.RouteAsync("**/api/data/athletes", route => route.FulfillAsync(new() { ContentType = "application/json", Body = "[]" }));
        var page = await context.NewPageAsync();
        await page.Clock.SetFixedTimeAsync(new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc));
        await page.GotoAsync("/events");
        var calendar = page.GetByRole(AriaRole.Navigation, new() { Name = "Highlights by day" });
        await Assertions.Expect(calendar.Locator(".event-pulse-grid button")).ToHaveCountAsync(dates.Count);

        // One strip runs from the first Highlight to today. Years without
        // Highlights are left out; every year on the strip has its button.
        Assert.Equal(["1990", "2026", "2027"], await calendar.Locator(".event-pulse-year-button").AllInnerTextsAsync());
        var current = calendar.GetByRole(AriaRole.Button, new() { Name = "2027", Exact = true });
        await Assertions.Expect(current).ToHaveAttributeAsync("aria-pressed", "true");
        var shape = await calendar.EvaluateAsync<JsonElement>(
            """
            nav => {
                const grid = nav.querySelector('.event-pulse-grid');
                const week = grid.querySelector('.event-pulse-year[data-year="2027"]').lastElementChild;
                const end = innerWidth >= 1280 ? grid.scrollTop : grid.scrollLeft + grid.clientWidth - grid.scrollWidth;
                const today = week.querySelector('.is-today');
                return {
                    days: grid.querySelectorAll('.event-pulse-cell:not(.is-outside)').length,
                    week: [...week.children].map(cell => cell.classList.contains('is-outside') ? 'outside'
                        : cell.classList.contains('is-today') ? 'today' : cell.classList.contains('is-year-week') ? 'new year' : 'day'),
                    label: innerWidth >= 1280 ? week.dataset.latest : week.dataset.month,
                    date: getComputedStyle(today, '::before').content,
                    end: Math.round(end)
                };
            }
            """);
        // 1990 from its first Highlight, all of 2026, and 2027 so far.
        Assert.Equal(363 + 365 + 2, shape.GetProperty("days").GetInt32());
        // The last week of December and the first of January share one column, ending today.
        Assert.Equal(["day", "day", "day", "day", "new year", "today", "outside"],
            shape.GetProperty("week").EnumerateArray().Select(cell => cell.GetString()));
        Assert.Equal(width >= 1280 ? "January 2027" : "2027", shape.GetProperty("label").GetString());
        Assert.Equal("\"2\"", shape.GetProperty("date").GetString());
        Assert.InRange(shape.GetProperty("end").GetInt32(), -1, 1);
        await Assertions.Expect(calendar.Locator(".is-today")).ToBeInViewportAsync(new() { Ratio = 1 });

        // An older year opens where it meets the year being read: 2026 at its December.
        var top = await current.EvaluateAsync<double>("b => b.getBoundingClientRect().top");
        await calendar.GetByRole(AriaRole.Button, new() { Name = "2026", Exact = true }).ClickAsync();
        await Assertions.Expect(calendar.Locator("[data-day='2026-11-19']")).ToBeInViewportAsync(new() { Ratio = 1 });
        await Assertions.Expect(calendar.Locator(".is-today")).ToBeInViewportAsync();
        Assert.InRange(Math.Abs(await current.EvaluateAsync<double>("b => b.getBoundingClientRect().top") - top), 0, 1);
        var september = calendar.Locator("[data-day='2026-9-7']");
        await september.FocusAsync();
        await september.EvaluateAsync("b => window.retainedArchiveDay = b");

        dates.Add("2010-06-16");
        await page.EvaluateAsync("() => loadEventsTable(null, false, null, true, {live:true})");
        Assert.True(await september.EvaluateAsync<bool>("b => b === window.retainedArchiveDay && document.activeElement === b"));
        await Assertions.Expect(calendar.GetByRole(AriaRole.Button, new() { Name = "2010", Exact = true })).ToBeVisibleAsync();

        // The weeks run on into older years; the first year starts at its first Highlight.
        await september.PressAsync(width >= 1280 ? "ArrowDown" : "ArrowLeft");
        await Assertions.Expect(calendar.Locator("[data-day='2010-6-16']")).ToBeFocusedAsync();
        await Assertions.Expect(calendar.GetByRole(AriaRole.Button, new() { Name = "2010", Exact = true })).ToHaveAttributeAsync("aria-pressed", "true");
        await calendar.GetByRole(AriaRole.Button, new() { Name = "1990", Exact = true }).ClickAsync();
        var firstWeek = await calendar.EvaluateAsync<string[]>(
            "nav => [...nav.querySelector('.event-pulse-year[data-year=\"1990\"] .event-pulse-week').children].map(cell => cell.dataset.day || (cell.classList.contains('is-outside') ? 'outside' : 'empty'))");
        Assert.Equal(["outside", "outside", "1990-1-3", "empty", "empty", "empty", "empty"], firstWeek);
        var oldest = calendar.Locator("[data-day='1990-1-3']");
        await oldest.FocusAsync();
        await page.Keyboard.PressAsync("End");
        await Assertions.Expect(oldest).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Enter");
        await Assertions.Expect(page.Locator("tr.main-row[data-event-id='1990-01-03']")).ToBeInViewportAsync();
    }

    [Theory]
    [InlineData(1440, "ArrowRight", "ArrowLeft", "ArrowDown")]
    [InlineData(390, "ArrowDown", "ArrowUp", "ArrowLeft")]
    public async Task KeyboardCanCrossYearsThatShareOneWeek(int width, string nextDay, string previousDay, string previousWeek)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 }, TimezoneId = "UTC", Locale = "en-US",
            ReducedMotion = ReducedMotion.Reduce
        });
        await context.RouteAsync("**/api/events", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = """
                [{"Id":"january","Type":6,"Text":"First day","OccurredAt":"2026-01-01T12:00:00Z"},
                 {"Id":"thursday","Type":6,"Text":"Thursday","OccurredAt":"2026-12-31T12:00:00Z"},
                 {"Id":"friday","Type":6,"Text":"Friday","OccurredAt":"2027-01-01T12:00:00Z"}]
                """
        }));
        var page = await context.NewPageAsync();
        await page.Clock.SetFixedTimeAsync(new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc));
        await NavigateAndSettleAsync(page, "/events");
        var calendar = page.GetByRole(AriaRole.Navigation, new() { Name = "Highlights by day" });
        // Switching from one week to a full year keeps the year controls
        // in place and exposes the first day with Highlights.
        // New Year's Eve and Day share one column. Pressing the older year keeps
        // the year controls in place and lands on its last day with Highlights.
        var previous = calendar.GetByRole(AriaRole.Button, new() { Name = "2026", Exact = true });
        var top = await previous.EvaluateAsync<double>("b => b.getBoundingClientRect().top");
        var friday = calendar.Locator("[data-day='2027-1-1']");
        var thursday = calendar.Locator("[data-day='2026-12-31']");
        Assert.True(await friday.EvaluateAsync<bool>("(day, eve) => day.parentElement === eve.parentElement", await thursday.ElementHandleAsync()));
        await previous.ClickAsync();
        await Assertions.Expect(thursday).ToBeInViewportAsync(new() { Ratio = 1 });
        Assert.InRange(Math.Abs(await previous.EvaluateAsync<double>("b => b.getBoundingClientRect().top") - top), 0, 1);

        // The rail puts both years before the grid. The compact card puts them after it.
        if (width >= 1280) await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.PressAsync(width >= 1280 ? "Tab" : "Shift+Tab");
        await Assertions.Expect(thursday).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Home");
        await Assertions.Expect(calendar.Locator("[data-day='2026-1-1']")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("End");
        await Assertions.Expect(thursday).ToBeFocusedAsync();
        await page.Keyboard.PressAsync(nextDay);
        await Assertions.Expect(friday).ToBeFocusedAsync();
        // The month line names the new year where January starts.
        var label = await friday.EvaluateAsync<string>("day => getComputedStyle(day.parentElement, '::before').content");
        Assert.Equal(width >= 1280 ? "\"January 2027\"" : "\"2027\"", label);
        await Assertions.Expect(friday).ToHaveAccessibleNameAsync("Friday, January 1, 2027 · 1 highlight");
        await Assertions.Expect(calendar.GetByRole(AriaRole.Button, new() { Name = "2027", Exact = true })).ToHaveAttributeAsync("aria-pressed", "true");
        await friday.PressAsync(previousDay);
        await Assertions.Expect(thursday).ToBeFocusedAsync();
        await Assertions.Expect(previous).ToHaveAttributeAsync("aria-pressed", "true");
        await thursday.PressAsync(previousWeek);
        await Assertions.Expect(calendar.Locator("[data-day='2026-1-1']")).ToBeFocusedAsync();
    }

    [Theory]
    [InlineData(1440, "light")]
    [InlineData(390, "dark")]
    public async Task CalendarTracksLocalDaysWithoutRescanningAndKeepsFocusedButtons(int width, string theme)
    {
        // Cross the former 60-week boundary and start a new day at a UTC offset.
        var start = new DateTimeOffset(2026, 11, 2, 1, 0, 0, TimeSpan.Zero);
        var events = Enumerable.Range(0, 200).Select(i => new
        {
            Id = $"calendar-{i}", Type = 6, Text = $"Story {i}\n\nStory details.",
            OccurredAt = start.AddDays(-3 * i).ToString("O")
        }).ToList();
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = 844 },
            TimezoneId = "America/Los_Angeles", Locale = "en-US",
            ColorScheme = theme == "light" ? ColorScheme.Light : ColorScheme.Dark,
            ReducedMotion = ReducedMotion.Reduce, HasTouch = width < 600
        });
        await context.RouteAsync("**/api/events", r => r.FulfillAsync(new()
        {
            ContentType = "application/json", Body = JsonSerializer.Serialize(events)
        }));
        var athletes = "[]";
        await context.RouteAsync("**/api/data/athletes", r => r.FulfillAsync(new() { ContentType = "application/json", Body = athletes }));
        var page = await context.NewPageAsync();
        // Crossing local midnight refreshes date labels. Keep the day fixed
        // while measuring updates from an unrelated athlete.
        await page.Clock.SetFixedTimeAsync(start.AddDays(8).UtcDateTime);
        await page.GotoAsync(new Uri(App.BaseAddress, "/events").ToString());
        var calendar = page.GetByRole(AriaRole.Navigation, new() { Name = "Highlights by day" });
        await Assertions.Expect(calendar.Locator(".event-pulse-grid button")).ToHaveCountAsync(200);
        // Jump before idle loading has attached this chapter or its ResizeObserver
        // has measured the month band. Larger text makes the default height inaccurate.
        await page.AddStyleTagAsync(new() { Content = "html { font-size:125% !important; }" });
        var pendingRow = page.Locator("tr.main-row[data-event-id='calendar-145']");
        Assert.Equal(0, await pendingRow.CountAsync());
        var pendingDate = start.AddDays(-3 * 145).AddHours(-8);
        await calendar.GetByRole(AriaRole.Button, new() { Name = pendingDate.Year.ToString(), Exact = true }).ClickAsync();
        var pendingDay = calendar.Locator($"button[data-day='{pendingDate.Year}-{pendingDate.Month}-{pendingDate.Day}']");
        // Choose the oldest day first, then scroll before the next batch.
        // The reader can still choose a different day immediately afterwards.
        Assert.True(await pendingDay.EvaluateAsync<bool>("""
            async button => {
                const count = () => document.querySelectorAll('#eventsTable tr.main-row').length;
                button.closest('.event-pulse-year').querySelector('button').click();
                const firstBatch = count();
                window.dispatchEvent(new WheelEvent('wheel', { deltaY: -120 }));
                // Resume after the feed's next batch would have run, including in WebKit.
                await (window.scheduler?.yield?.() ?? new Promise(resolve => setTimeout(resolve, 0)));
                return firstBatch < 200 && count() === firstBatch;
            }
            """));
        await pendingDay.EvaluateAsync("""
            button => {
                const count = () => document.querySelectorAll('#eventsTable tr.main-row').length;
                let before;
                button.addEventListener('click', () => { before = count(); }, {once:true});
                button.closest('.event-pulse').addEventListener('click', () => {
                    window.rowsAddedDuringCalendarClick = count() - before;
                }, {once:true});
            }
            """);
        await pendingDay.PressAsync("Enter");
        await Assertions.Expect(pendingDay).ToHaveAttributeAsync("aria-current", "date");
        Assert.InRange(await page.EvaluateAsync<int>("window.rowsAddedDuringCalendarClick"), 0, 40);
        Assert.InRange(await pendingRow.EvaluateAsync<double>("""
            row => row.getBoundingClientRect().top - row.parentElement.querySelector('.events-month-row').getBoundingClientRect().bottom
            """), -1, 2);

        // Home is the first day of a year: in the oldest year, the oldest Highlight.
        var oldestDate = start.AddDays(-3 * 199).AddHours(-8);
        await calendar.GetByRole(AriaRole.Button, new() { Name = oldestDate.Year.ToString(), Exact = true }).ClickAsync();
        await pendingDay.FocusAsync();
        await pendingDay.PressAsync("Home");
        var oldest = calendar.Locator("button:focus");
        var target = await oldest.GetAttributeAsync("data-day");
        Assert.Equal($"{oldestDate.Year}-{oldestDate.Month}-{oldestDate.Day}", target);
        await oldest.PressAsync("Enter");
        var row = page.Locator("tr.main-row[data-event-id='calendar-199']");
        await Assertions.Expect(row).ToBeInViewportAsync();
        Assert.Equal(target, await row.GetAttributeAsync("data-day"));

        // A day in the middle can align its first row exactly below the pinned band.
        await calendar.GetByRole(AriaRole.Button, new() { Name = "2026", Exact = true }).ClickAsync();
        var middle = calendar.Locator("button[data-day='2026-9-2']");
        await middle.FocusAsync();
        await middle.PressAsync("Space");
        await Assertions.Expect(middle).ToHaveAttributeAsync("aria-current", "date");
        var offset = await page.EvaluateAsync<double>("""
            () => document.querySelector('tr.main-row.is-current-day').getBoundingClientRect().top
                - document.querySelector('.events-month-row.is-pinned').getBoundingClientRect().bottom
            """);
        Assert.InRange(offset, -1, 2);

        await middle.EvaluateAsync("""
            el => {
                window.retainedDayButton = el;
                window.movedCalendarControls = 0;
                const observer = new MutationObserver(records => {
                    for (const change of records)
                        window.movedCalendarControls += [...change.removedNodes].filter(n => n.matches?.('.event-pulse-year, .event-pulse-year-button')).length;
                });
                observer.observe(el.closest('.event-pulse'), {subtree: true, childList: true});
            }
            """);
        events.Insert(0, new { Id = "new-calendar-day", Type = 6, Text = "New story\n\nDetails.", OccurredAt = start.AddDays(7).ToString("O") });
        await page.EvaluateAsync("() => loadEventsTable(null, false, null, true, {live:true})");
        await Assertions.Expect(calendar.Locator(".event-pulse-grid button")).ToHaveCountAsync(201);
        Assert.True(await middle.EvaluateAsync<bool>("el => el === window.retainedDayButton && document.activeElement === el"));
        Assert.Equal(0, await page.EvaluateAsync<int>("window.movedCalendarControls"));
        await Assertions.Expect(middle).ToHaveAttributeAsync("aria-current", "date");

        // A nested live edit and a scroll deep in history must not enumerate the
        // timeline. Count geometry calls across the shared reading tracker too.
        athletes = """[{"Key":"outside-feed","Name":"Unrelated athlete","CurrentPlacement":500}]""";
        await page.EvaluateAsync("""
            async () => {
                const row = document.querySelector('tr.main-row[data-event-id="calendar-160"]');
                const y = scrollY + row.getBoundingClientRect().top - 100;
                let scans = 0, reads = 0;
                for (const proto of [Document.prototype, Element.prototype]) {
                    const original = proto.querySelectorAll;
                    proto.querySelectorAll = function(selector) {
                        if (selector.includes('main-row')) scans++;
                        return original.call(this, selector);
                    };
                }
                const getRect = Element.prototype.getBoundingClientRect;
                Element.prototype.getBoundingClientRect = function() {
                    if (this.matches('tr.main-row, tr.details-row')) reads++;
                    return getRect.call(this);
                };
                await loadEventsTable(null, false, null, true, {live:true});
                row.querySelector('td').append(document.createTextNode(' '));
                // Intentional wait: cross the original 120ms mutation debounce to detect a delayed whole-feed scan.
                await new Promise(resolve => setTimeout(resolve, 180));
                // The fixed clock can run both frames before Chromium delivers
                // the native scroll that queues the reading tracker.
                window.addEventListener('scroll', () => {
                    requestAnimationFrame(() => requestAnimationFrame(() => {
                        window.calendarScrollCounts = [scans, reads];
                    }));
                }, { once: true });
                scrollTo({top:y, behavior:'instant'});
            }
            """);
        await using var sample = await page.WaitForFunctionAsync("() => window.calendarScrollCounts");
        var counts = await sample.JsonValueAsync<int[]>();
        Assert.Equal(0, counts[0]);
        Assert.InRange(counts[1], 1, 16);
        await Assertions.Expect(calendar.Locator("button[data-day='2025-7-9']")).ToHaveAttributeAsync("aria-current", "date");
    }
}
