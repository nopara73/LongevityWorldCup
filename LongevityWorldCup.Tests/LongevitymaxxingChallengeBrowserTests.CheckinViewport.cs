using System.Globalization;
using System.Text.Json;
using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

public sealed partial class LongevitymaxxingChallengeBrowserTests
{
    [Theory]
    [InlineData(320, 640, ColorScheme.Light)]
    [InlineData(384, 690, ColorScheme.Dark)]
    [InlineData(760, 900, ColorScheme.Light)]
    [InlineData(1280, 720, ColorScheme.Dark)]
    public async Task CheckInDialog_FitsAllFourHabitsWithoutScrollingThroughTheQuestions(int width, int height, ColorScheme theme)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            ColorScheme = theme,
            ReducedMotion = ReducedMotion.Reduce,
            TimezoneId = "UTC"
        });
        var state = JsonSerializer.SerializeToNode(BuildParticipantState(
            eligibleDayDate: DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)))!.AsObject();
        var page = await OpenCheckInWorkspaceAsync(context, state, direct: true);
        await page.EvaluateAsync("document.fonts.ready");
        var dialog = page.Locator(".lmx-checkin-dialog-panel");
        await Assertions.Expect(dialog).ToBeVisibleAsync();
        var form = dialog.Locator(".lmx-checkin-card");
        await CaptureCheckInViewportAsync(page, $"dialog-{width}-{height}-{theme}");
        await AssertHabitControlsFitAsync(page, form, width, height);
        await AnswerAllHabitsAsync(form);
        await Assertions.Expect(form.Locator("button[type='submit']")).ToBeEnabledAsync();
        Assert.InRange(await dialog.EvaluateAsync<int>("e => e.scrollTop"), 0, 1);
        await AssertHabitControlsFitAsync(page, form, width, height);
    }

    [Theory]
    [InlineData(320, 640, ColorScheme.Light)]
    [InlineData(384, 690, ColorScheme.Dark)]
    [InlineData(760, 900, ColorScheme.Light)]
    [InlineData(1100, 720, ColorScheme.Light)]
    [InlineData(1440, 900, ColorScheme.Light)]
    public async Task RegularCheckIn_FitsAllFourHabitsWithSavedDaysAndRemarksBelow(int width, int height, ColorScheme theme)
    {
        var state = CheckInWorkspaceState();
        state["eligibleDays"]!.AsArray().RemoveAt(0);
        state["eligibleDays"]!.AsArray().Last()!["date"] = DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        foreach (var day in state["eligibleDays"]!.AsArray()) day!["existing"] = SavedCheckIn("Published remark.");
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            ColorScheme = theme,
            ReducedMotion = ReducedMotion.Reduce,
            TimezoneId = "UTC"
        });
        var page = await OpenCheckInWorkspaceAsync(context, state);
        await page.Locator("#lmxCheckinTab").ClickAsync();
        await page.EvaluateAsync("document.fonts.ready");
        await Assertions.Expect(page.Locator(".lmx-checkin-dialog-panel")).ToHaveCountAsync(0);
        var form = page.Locator(".lmx-checkin-card");
        await Assertions.Expect(form).ToBeVisibleAsync();
        await WaitForCheckInScrollToSettleAsync(page);
        // The dashboard precedes the form in the stacked mobile layout.
        if (width <= 1080)
            await form.EvaluateAsync("""
                e => {
                    const first = e.querySelector('.lmx-question');
                    const headerBottom = Math.max(0,
                        document.querySelector('header')?.getBoundingClientRect().bottom || 0,
                        document.querySelector('#site-sticky-header')?.getBoundingClientRect().bottom || 0);
                    scrollTo({top: scrollY + first.getBoundingClientRect().top - headerBottom - 8, behavior: 'instant'});
                }
                """);
        await WaitForCheckInScrollToSettleAsync(page);
        await CaptureCheckInViewportAsync(page, $"regular-{width}-{height}-{theme}");
        await AssertHabitControlsFitAsync(page, form, width, height);
        await AnswerAllHabitsAsync(form);
        await Assertions.Expect(form.Locator("button[type='submit']")).ToBeEnabledAsync();
        await AssertHabitControlsFitAsync(page, form, width, height);

        await form.Locator("textarea").FillAsync("A remark that may be reached by scrolling below the four habits.");
        await Assertions.Expect(form.Locator("button[type='submit']")).ToBeEnabledAsync();
    }

    [Theory]
    [InlineData(390, 844, true, true)]
    [InlineData(320, 640, true, true)]
    [InlineData(1280, 720, true, true)]
    [InlineData(1440, 900, false, false)]
    [InlineData(844, 390, true, false)]
    public async Task CheckIn_StandsThePlantsOnOneShelfAndWakesEachWithItsAnswer(int width, int height, bool direct, bool shelf)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await OpenCheckInWorkspaceAsync(context, direct: direct);
        var form = page.Locator(".lmx-checkin-card");
        await form.Locator(".lmx-plant-visual").First.WaitForAsync();
        var layout = await form.EvaluateAsync<JsonElement>("""
            form => {
                const fields = form.querySelector('.lmx-checkin-fields').getBoundingClientRect();
                const questions = [...form.querySelectorAll('.lmx-question')];
                const plants = questions.map(question => question.querySelector('.lmx-plant-visual').getBoundingClientRect());
                return {
                    shelved: plants.every(plant => plant.bottom <= questions[0].getBoundingClientRect().top + 1),
                    apart: plants.every((plant, i) => plant.left >= fields.left - 1 && plant.right <= fields.right + 1
                        && (!i || plant.left >= plants[i - 1].right - 1)),
                    inside: questions.every((question, i) => {
                        const row = question.getBoundingClientRect();
                        return plants[i].top >= row.top - 1 && plants[i].bottom <= row.bottom + 1;
                    }),
                    asleep: questions.every(question => Number(getComputedStyle(question.querySelector('.lmx-plant-visual')).opacity) < 1),
                    belowSave: innerHeight - form.querySelector('.lmx-checkin-actions').getBoundingClientRect().bottom
                };
            }
            """);
        Assert.Equal(shelf, layout.GetProperty("shelved").GetBoolean());
        Assert.Equal(shelf, layout.GetProperty("apart").GetBoolean());
        Assert.True(layout.GetProperty("asleep").GetBoolean());
        // The inline card, and a screen too short for a shelf, keep every plant inside its own question.
        Assert.Equal(!shelf, layout.GetProperty("inside").GetBoolean());
        // A phone's sheet ends with Save instead of blank space under it.
        if (width <= 620) Assert.InRange(layout.GetProperty("belowSave").GetDouble(), 0, 24);
        foreach (var (key, answer) in new[] { ("sleep", "yes"), ("exercise", "no"), ("nutrition", "somewhat"), ("vices", "yes") })
        {
            await AnswerHabitAsync(form, key, answer);
            await Assertions.Expect(form.Locator($".lmx-question[data-key='{key}'] .lmx-plant-visual")).ToHaveCSSAsync("opacity", "1");
        }
        Assert.Equal(0, await form.EvaluateAsync<int>("form => form.getAnimations({subtree: true}).filter(animation => animation.effect.target.closest('.lmx-plant')).length"));
    }

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(844, 390)]
    [InlineData(320, 568)]
    [InlineData(195, 422)]
    public async Task PracticeCheckIn_ReservesSaveAndScrollsOnlyTheFieldsWhenNeeded(int width, int height)
    {
        var state = CheckInWorkspaceState();
        foreach (var day in state["eligibleDays"]!.AsArray()) day!["countsForScore"] = false;
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await OpenCheckInWorkspaceAsync(context, state, direct: true);
        await page.EvaluateAsync("document.fonts.ready");
        var dialog = page.Locator(".lmx-checkin-dialog-panel");
        await Assertions.Expect(dialog.Locator(".lmx-practice-note")).ToBeVisibleAsync();
        var save = dialog.Locator(".lmx-checkin-card button[type=submit]");
        var bounds = await save.BoundingBoxAsync();
        Assert.NotNull(bounds);
        Assert.InRange(bounds.Y + bounds.Height, bounds.Height, height);
        Assert.True(await dialog.EvaluateAsync<bool>("e => e.scrollHeight <= e.clientHeight && e.scrollWidth <= e.clientWidth"));
        var fields = dialog.Locator(".lmx-checkin-fields");
        if (width == 1280)
            Assert.True(await fields.EvaluateAsync<bool>("e => e.scrollHeight <= e.clientHeight"));
        var note = fields.Locator("textarea");
        await note.FocusAsync();
        await Assertions.Expect(note).ToBeInViewportAsync();
        await Assertions.Expect(save).ToBeInViewportAsync(new() { Ratio = 1 });
        Assert.Contains("interactive-widget=resizes-content", await page.Locator("meta[name=viewport]").GetAttributeAsync("content"));
    }

    [Fact]
    public async Task CheckIn_ChangingResettingAndRestoringOneAnswerOnlyUpdatesItsPlant()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await OpenCheckInWorkspaceAsync(context, direct: true);
        var form = page.Locator(".lmx-checkin-card");
        await using var observations = await form.EvaluateHandleAsync("""
            form => {
                const plants = [...form.querySelectorAll('.lmx-plant')];
                const touched = new Set();
                plants.forEach((plant, index) => {
                    const observer = new MutationObserver(() => touched.add(index));
                    observer.observe(plant, { attributes: true, subtree: true, childList: true });
                });
                return () => {
                    const keys = plants.flatMap((plant, i) => touched.has(i) || !plant.isConnected
                        ? [plant.closest('.lmx-question').dataset.key] : []);
                    touched.clear();
                    return keys;
                };
            }
            """);
        await AnswerHabitAsync(form, "sleep", "yes");
        Assert.Equal(new[] { "sleep" }, await observations.EvaluateAsync<string[]>("read => read()"));
        await form.GetByRole(AriaRole.Button, new() { Name = "Reset this check-in", Exact = true }).ClickAsync();
        Assert.Equal(new[] { "sleep" }, await observations.EvaluateAsync<string[]>("read => read()"));
        await form.GetByRole(AriaRole.Button, new() { Name = "Undo reset", Exact = true }).ClickAsync();
        Assert.Equal(new[] { "sleep" }, await observations.EvaluateAsync<string[]>("read => read()"));
    }

    private static Task WaitForCheckInScrollToSettleAsync(IPage page) => page.EvaluateAsync("""
        () => new Promise(resolve => {
            let previous = NaN;
            let stableFrames = 0;
            const check = () => {
                stableFrames = Math.abs(scrollY - previous) < 0.1 ? stableFrames + 1 : 0;
                previous = scrollY;
                if (stableFrames >= 4) resolve();
                else requestAnimationFrame(check);
            };
            requestAnimationFrame(check);
        })
        """);

    private static async Task AssertHabitControlsFitAsync(IPage page, ILocator form, int width, int height)
    {
        // Measure all the tap targets together once the form has settled.
        await WaitForFiniteAnimationsAsync(page, ".lmx-checkin-card, .lmx-checkin-card *");
        var issues = await form.EvaluateAsync<string[]>("""
            form => {
                const issues = [];
                const top = form.closest('.lmx-checkin-dialog-panel') ? 0 : Math.max(0,
                    document.querySelector('header')?.getBoundingClientRect().bottom || 0,
                    document.querySelector('#site-sticky-header')?.getBoundingClientRect().bottom || 0);
                const footer = form.querySelector('.lmx-checkin-actions').getBoundingClientRect();
                const questions = form.querySelectorAll('.lmx-question');
                const targets = form.querySelectorAll(".lmx-answer-option, button[type='submit']");
                if (document.documentElement.scrollWidth > innerWidth) issues.push('page overflow');
                if (questions.length !== 4) issues.push('expected 4 habits, got ' + questions.length);
                if (targets.length !== 13) issues.push('expected 13 tap targets, got ' + targets.length);
                for (const question of questions) {
                    const box = question.getBoundingClientRect();
                    if (box.left < 0 || box.right > innerWidth + 1 || box.top < top || box.bottom > Math.min(innerHeight, footer.top) + 1)
                        issues.push(question.dataset.key + ' is clipped or behind the footer');
                }
                // The label owns the tap region. Its decorative face animates inside it.
                for (const target of targets) {
                    const box = target.getBoundingClientRect();
                    const name = target.closest('.lmx-question')?.dataset.key ?? 'save';
                    if (box.width < 43.99 || box.height < 43.99)
                        issues.push(name + ' target is ' + box.width + 'x' + box.height);
                    if (box.left < 0 || box.right > innerWidth + 1 || box.top < 0 || box.bottom > innerHeight + 1)
                        issues.push(name + ' target is outside the viewport');
                }
                return issues;
            }
            """);
        Assert.True(issues.Length == 0, $"{width}x{height}: {string.Join("; ", issues)}");
    }

    private static async Task CaptureCheckInViewportAsync(IPage page, string name)
    {
        var capture = Environment.GetEnvironmentVariable("LWC_CHECKIN_CAPTURE_DIR");
        if (!string.IsNullOrWhiteSpace(capture))
        {
            Directory.CreateDirectory(capture);
            await page.ScreenshotAsync(new() { Path = Path.Combine(capture, $"checkin-fit-{name}.png") });
        }
    }
}
