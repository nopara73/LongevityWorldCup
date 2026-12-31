using LongevityWorldCup.Website.Business;
using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed class BioageDateCardsBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData("/pheno-age", "scroll")]
    [InlineData("/bortz-age", "scroll")]
    [InlineData("/pheno-age", "validation")]
    [InlineData("/bortz-age", "validation")]
    public async Task Calculator_KeepsTheLatestInteractionBeforeTheNextFrame(string path, string action)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            // The compact nine-marker sheet needs a shorter viewport to allow a 580px scroll.
            BaseURL = App.BaseAddress.ToString(), ViewportSize = new() { Width = 390, Height = action == "scroll" ? 650 : 844 },
            IsMobile = true, HasTouch = true, ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync(path);
        await page.WaitForSelectorAsync(".bioage-biomarker-entry-ready");
        await page.SelectOptionAsync("#dob-year", "2000");
        await page.Locator("#blood-draw-date").FillAsync("2024-02-29");
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        if (action == "scroll")
        {
            var chosen = await page.EvaluateAsync<int>("""
                () => {
                    document.getElementById('lwcToStep2Btn').click();
                    scrollTo({ top: 580, behavior: 'instant' });
                    return scrollY;
                }
                """);
            Assert.True(chosen > 500);
            await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
            Assert.InRange(await page.EvaluateAsync<int>("scrollY"), chosen - 1, chosen + 1);
            await page.EvaluateAsync("""
                () => {
                    document.getElementById('lwcDot1').click();
                    document.getElementById('lwcDot2').click();
                }
                """);
            await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
            await Assertions.Expect(page.Locator("#lwc-step-1.lwc-step--visible")).ToHaveCountAsync(0);
            await Assertions.Expect(page.Locator("#lwc-step-2.lwc-step--visible")).ToBeVisibleAsync();
            return;
        }

        await page.Locator("#lwcToStep2Btn").ClickAsync();
        var fields = page.Locator("#lwc-step-2 .biomarker-card input[type=text]");
        await fields.First.WaitForAsync();
        await fields.First.EvaluateAsync("e => e.form.reportValidity()");
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        await Assertions.Expect(fields.First).ToBeFocusedAsync();
        Assert.True(await fields.Nth(1).EvaluateAsync<bool>("""
            next => {
                next.form.reportValidity();
                next.focus();
                return document.activeElement === next;
            }
            """));
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        await Assertions.Expect(fields.Nth(1)).ToBeFocusedAsync();
    }

    [Theory]
    [InlineData("/pheno-age", 1440, 900)]
    [InlineData("/bortz-age", 390, 844)]
    public async Task FreshDatesAndActions_KeepTheirFirstPaintPositions(string path, int width, int height)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), ViewportSize = new() { Width = width, Height = height },
            IsMobile = width < 600, HasTouch = width < 600, ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await context.RouteAsync("**/js/bioage-dates.js*", async route =>
        {
            await release.Task;
            await route.ContinueAsync();
        });
        var page = await context.NewPageAsync();
        if (path == "/bortz-age")
            await page.Clock.SetFixedTimeAsync(SeasonFinalizerService.ClosesAtUtc.AddDays(-2));
        const string positions = """
            () => ['#dobFieldset', '#blood-draw-date', '.bioage-cal', '#bioageStepOneBackButton', '#lwcToStep2Btn']
                .flatMap(selector => {
                    const box = document.querySelector(selector).getBoundingClientRect();
                    return [box.x, box.y, box.width, box.height].map(Math.round);
                })
            """;
        int[] before;
        try
        {
            await page.GotoAsync(path, new() { WaitUntil = WaitUntilState.Commit });
            await page.WaitForFunctionAsync("() => document.readyState === 'interactive'");
            await Assertions.Expect(page.Locator("#lwcToStep2Btn")).ToBeVisibleAsync();
            await page.EvaluateAsync("() => document.fonts.ready");
            before = await page.EvaluateAsync<int[]>(positions);
        }
        finally { release.TrySetResult(); }

        await page.WaitForFunctionAsync("() => !!window.LwcBioageDates && !!document.querySelector('.bioage-cal-day')?.textContent");
        var after = await page.EvaluateAsync<int[]>(positions);
        for (var i = 0; i < before.Length; i++) Assert.InRange(Math.Abs(after[i] - before[i]), 0, 1);

        if (path == "/bortz-age")
            await Assertions.Expect(page.Locator(".season-stamp--field")).ToBeVisibleAsync();

        // Either part of the calendar should activate the same native input.
        var draw = page.Locator("#blood-draw-date");
        await draw.EvaluateAsync("e => { e.openings = 0; e.showPicker = () => e.openings++; }");
        if (width < 600) await page.Locator(".bioage-cal-day").TapAsync();
        else await page.Locator(".bioage-cal-month").ClickAsync();
        await Assertions.Expect(draw).ToBeFocusedAsync();
        await Assertions.Expect(draw).ToHaveAccessibleNameAsync("Blood draw date");
        Assert.Equal(1, await draw.EvaluateAsync<int>("e => e.openings"));
    }

    [Theory]
    [InlineData("/pheno-age")]
    [InlineData("/bortz-age")]
    public async Task UpdateMode_KeepsItsCompactDateFieldWithoutTheEntryCalendar(string path)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), ViewportSize = new() { Width = 390, Height = 844 }
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.AddInitScriptAsync("""
            sessionStorage.setItem('selectedAthlete', JSON.stringify({
                Name:'Browser Test Athlete', DateOfBirth:{Year:1980,Month:5,Day:20}, Biomarkers:[]
            }));
            """);
        var page = await context.NewPageAsync();
        await page.GotoAsync(path + "?update=1");
        await page.WaitForSelectorAsync(".bioage-biomarker-entry-ready");
        await Assertions.Expect(page.Locator("#lwc-step-2 #blood-draw-date")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator(".bioage-cal, .bioage-date-glide")).ToHaveCountAsync(0);
        var draw = page.Locator("#blood-draw-date");
        await draw.FillAsync("2024-02-29");
        await draw.PressAsync("Alt+ArrowDown");
        await Assertions.Expect(page.Locator("#blood-draw-date:open")).ToHaveCountAsync(1);
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(draw).ToBeFocusedAsync();
        await Assertions.Expect(draw).ToBeInViewportAsync(new() { Ratio = 1 });
        await page.WaitForFunctionAsync("() => Object.keys(sessionStorage).some(key => key.startsWith('bioageDraft:') && sessionStorage.getItem(key)?.includes('2024-02-29'))");
        await page.ReloadAsync();
        await page.WaitForSelectorAsync(".bioage-biomarker-entry-ready");
        await Assertions.Expect(page.Locator("#blood-draw-date")).ToHaveValueAsync("2024-02-29");
        await Assertions.Expect(page.Locator(".bioage-cal")).ToHaveCountAsync(0);
    }

    [Theory]
    [InlineData("/pheno-age", "America/Los_Angeles")]
    [InlineData("/bortz-age", "Pacific/Apia")]
    public async Task Calendar_RestoresImmediatelyAndCancelsSupersededFlips(string path, string timezone)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), TimezoneId = timezone,
            ViewportSize = new() { Width = 390, Height = 844 }
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await page.Clock.InstallAsync();
        await page.GotoAsync(path);
        await page.WaitForSelectorAsync(".bioage-biomarker-entry-ready");
        await page.Clock.RunForAsync(4000); // Restores can arrive after the old polling window.
        await page.EvaluateAsync("""
            () => {
                document.querySelector('#dob-year').value = '1980';
                document.querySelector('#blood-draw-date').value = '2011-12-30';
                window.LwcBioageFlow.completeInitialView();
            }
            """);
        // This civil date was skipped by Apia's time-zone change; it must still echo exactly.
        await Assertions.Expect(page.Locator(".bioage-cal-day")).ToHaveTextAsync("30");
        await Assertions.Expect(page.Locator(".bioage-cal-month")).ToHaveTextAsync("Dec");
        await page.EvaluateAsync("""
            () => {
                const field = document.querySelector('#blood-draw-date');
                field.value = '2024-02-29'; field.dispatchEvent(new Event('input', {bubbles:true}));
                field.value = '2024-03-01'; window.LwcBioageFlow.completeInitialView();
            }
            """);
        await Assertions.Expect(page.Locator(".bioage-cal-day")).ToHaveTextAsync("1");
        Assert.Equal(0, await page.Locator(".bioage-cal").EvaluateAsync<int>("e => e.getAnimations({ subtree: true }).length"));
        await page.Clock.RunForAsync(1000);
        await Assertions.Expect(page.Locator(".bioage-cal-day")).ToHaveTextAsync("1");
        await page.Locator("#blood-draw-date").FillAsync("");
        await Assertions.Expect(page.Locator(".bioage-cal")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator(".bioage-cal-day")).ToHaveTextAsync("");
        await page.Locator("#blood-draw-date").FillAsync("2024-02-29");
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
        await Assertions.Expect(page.Locator(".bioage-cal-day")).ToHaveTextAsync("29");
        Assert.Equal(0, await page.Locator(".bioage-cal").EvaluateAsync<int>("e => e.getAnimations({ subtree: true }).length"));
    }

    [Theory]
    [InlineData("/pheno-age")]
    [InlineData("/bortz-age")]
    public async Task Continue_ShowsOneErrorBesideTheDateUntilEitherDateChanges(string path)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), ReducedMotion = ReducedMotion.Reduce,
            ViewportSize = new() { Width = 320, Height = 568 }
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync(path);
        await page.WaitForSelectorAsync(".bioage-biomarker-entry-ready");
        var year = page.Locator("#dob-year");
        var draw = page.Locator("#blood-draw-date");
        var error = page.Locator(".bioage-date-error");
        var invalid = page.Locator("#lwc-step-1 [aria-invalid=true]");

        async Task CheckError(ILocator field, string message)
        {
            await page.Locator("#lwcToStep2Btn").PressAsync("Enter");
            await Assertions.Expect(field).ToBeFocusedAsync();
            await Assertions.Expect(invalid).ToHaveCountAsync(1);
            await Assertions.Expect(field).ToHaveAttributeAsync("aria-invalid", "true");
            await Assertions.Expect(error).ToHaveCountAsync(1);
            await Assertions.Expect(error).ToHaveTextAsync(message);
            await Assertions.Expect(page.Locator("#custom-alert")).ToBeHiddenAsync();
            Assert.True(await field.EvaluateAsync<bool>("""
                field => {
                    const message = document.getElementById(field.getAttribute('aria-describedby'));
                    const gap = message.getBoundingClientRect().top - field.getBoundingClientRect().bottom;
                    return message.matches('.bioage-date-error') && gap >= -1 && gap <= 24
                        && message.scrollWidth <= message.clientWidth + 1;
                }
                """), "The error should follow the field without a blank calendar row.");
        }

        async Task CheckCleared()
        {
            await Assertions.Expect(error).ToHaveCountAsync(0);
            await Assertions.Expect(invalid).ToHaveCountAsync(0);
            await Assertions.Expect(page.Locator("#lwc-step-1 [aria-describedby$='-error']")).ToHaveCountAsync(0);
        }

        await CheckError(year, "Please select your birth year.");
        await CheckError(year, "Please select your birth year.");
        await draw.FillAsync("");
        await CheckCleared();
        await year.SelectOptionAsync("1980");
        await CheckError(draw, "Please enter the date when your blood was drawn.");
        await draw.FillAsync("2999-01-01");
        await CheckCleared();
        await CheckError(draw, "Blood draw date cannot be in the future.");
        await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
        Assert.True(await draw.EvaluateAsync<bool>("""
            input => {
                const style = getComputedStyle(input);
                const room = input.clientWidth - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight);
                const canvas = document.createElement('canvas').getContext('2d');
                canvas.font = style.font;
                return room >= canvas.measureText('2999. 01. 01.').width + parseFloat(style.fontSize) * 1.5;
            }
            """), "The native date segments and picker must fit at double text size.");
        await page.EvaluateAsync("document.documentElement.style.removeProperty('font-size')");
        await year.SelectOptionAsync("1981");
        await CheckCleared();
        await Assertions.Expect(draw).ToHaveValueAsync("2999-01-01");
        await draw.FillAsync("1980-01-01");
        await CheckError(year, "Your birth date must be on or before your blood draw date.");
        await draw.FillAsync("2026-09-01");
        await CheckCleared();
        await Assertions.Expect(year).ToHaveValueAsync("1981");
        await page.Locator("#lwcToStep2Btn").ClickAsync();
        await Assertions.Expect(page.Locator("#lwc-step-2")).ToBeVisibleAsync();
    }

    [Theory]
    [InlineData("/pheno-age")]
    [InlineData("/bortz-age")]
    public async Task ContinueGlow_UsesTheSameDateBoundsAsTheCalculator(string path)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync(path);
        await page.WaitForSelectorAsync(".bioage-biomarker-entry-ready");
        await page.SelectOptionAsync("#dob-year", "2000");
        var date = page.Locator("#blood-draw-date");
        foreach (var value in new[] { "1999-12-31", "2999-01-01", "", "2024-02-29" })
        {
            await date.FillAsync(value);
            var states = await page.EvaluateAsync<bool[]>("""
                () => [document.querySelector('#lwcToStep2Btn').classList.contains('is-armed'),
                    window.LwcBioageFlow.hasValidDates(document.querySelector('form.bioageform'))]
                """);
            Assert.Equal(value == "2024-02-29", states[0]);
            Assert.Equal(states[1], states[0]);
        }
        await page.Locator("#lwcToStep2Btn").ClickAsync();
        await Assertions.Expect(page.Locator("#lwc-step-2")).ToBeVisibleAsync();
        await page.Locator("#lwcToStep1Btn").ClickAsync();
        await Assertions.Expect(date).ToHaveValueAsync("2024-02-29");
    }
}
