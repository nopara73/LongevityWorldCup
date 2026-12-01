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
    [InlineData(360, 640, ColorScheme.Dark)]
    [InlineData(384, 690, ColorScheme.Dark)]
    [InlineData(390, 700, ColorScheme.Light)]
    [InlineData(412, 740, ColorScheme.Dark)]
    [InlineData(760, 900, ColorScheme.Light)]
    [InlineData(1280, 720, ColorScheme.Dark)]
    public async Task CheckInDialog_FitsAllFourHabitsWithoutScrollingThroughTheQuestions(int width, int height, ColorScheme theme)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            ColorScheme = theme,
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
    [InlineData(390, 700, ColorScheme.Light)]
    [InlineData(760, 900, ColorScheme.Light)]
    [InlineData(1100, 720, ColorScheme.Light)]
    [InlineData(1280, 720, ColorScheme.Dark)]
    [InlineData(1440, 900, ColorScheme.Light)]
    [InlineData(1920, 1080, ColorScheme.Light)]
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
        // Answer feedback briefly scales the faces and Save button. Measure
        // their settled layout after both initial loading and the fourth answer.
        await WaitForFiniteAnimationsAsync(page);
        Assert.False(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth > innerWidth"));
        var questions = form.Locator(".lmx-question");
        Assert.Equal(4, await questions.CountAsync());
        var footer = await form.Locator(".lmx-checkin-actions").BoundingBoxAsync();
        Assert.NotNull(footer);
        var visibleTop = await form.EvaluateAsync<double>("e => e.closest('.lmx-checkin-dialog-panel') ? 0 : Math.max(0, document.querySelector('header')?.getBoundingClientRect().bottom || 0, document.querySelector('#site-sticky-header')?.getBoundingClientRect().bottom || 0)");
        foreach (var question in await questions.AllAsync())
        {
            var box = await question.BoundingBoxAsync();
            Assert.NotNull(box);
            Assert.InRange(box.X, 0, width - box.Width + 1);
            Assert.InRange(box.Y, visibleTop, height - box.Height + 1);
            Assert.True(box.Y + box.Height <= footer.Y + 1,
                $"The {width}x{height} check-in footer at {footer.Y}px covers a habit ending at {box.Y + box.Height}px.");
        }
        // The label owns the tap region; its decorative face animates inside it.
        var targets = await form.Locator(".lmx-answer-option, button[type='submit']").AllAsync();
        Assert.Equal(13, targets.Count);
        foreach (var target in targets)
        {
            var box = await target.BoundingBoxAsync();
            Assert.NotNull(box);
            // DOM rectangles can report a 44px target a fraction of a pixel below 44.
            Assert.True(Math.Round(box.Width, 2) >= 44 && Math.Round(box.Height, 2) >= 44,
                $"Tap target is {box.Width}x{box.Height}.");
            Assert.InRange(box.X, 0, width - box.Width + 1);
            Assert.InRange(box.Y, 0, height - box.Height + 1);
        }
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
