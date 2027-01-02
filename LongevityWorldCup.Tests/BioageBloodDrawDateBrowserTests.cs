using System.Globalization;
using LongevityWorldCup.Website.Business;
using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed class BioageBloodDrawDateBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    private const string SelectAthlete = """
        sessionStorage.setItem('selectedAthlete', JSON.stringify({
            Name:'Browser Test Athlete', DateOfBirth:{Year:1966,Month:2,Day:2}, Biomarkers:[]
        }));
        """;

    [Fact]
    public async Task BortzNewYear_PreservesTheSampleAndRefreshesTheLocalDay()
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), TimezoneId = "Pacific/Kiritimati", Locale = "hu-HU",
            ViewportSize = new() { Width = 390, Height = 844 }, ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        var year = SeasonFinalizerService.SeasonYear;
        var midnight = new DateTime(year, 12, 31, 10, 0, 0, DateTimeKind.Utc);
        await page.Clock.InstallAsync(new() { TimeDate = midnight.AddHours(-1) });
        await page.Clock.PauseAtAsync(midnight.AddMilliseconds(-1));
        await page.GotoAsync("/bortz-age");
        var date = page.Locator("#blood-draw-date");
        var stamp = page.Locator(".season-stamp--field");
        await Assertions.Expect(date).ToHaveValueAsync($"{year}-12-31");
        await Assertions.Expect(stamp).ToBeHiddenAsync();
        await page.Clock.FastForwardAsync(1);
        await Assertions.Expect(date).ToHaveValueAsync($"{year}-12-31");
        await Assertions.Expect(date).ToHaveAttributeAsync("max", $"{year + 1}-01-01");
        await Assertions.Expect(page.Locator(".blood-draw-relative-label")).ToHaveTextAsync("Yesterday");
        await Assertions.Expect(stamp).ToHaveAttributeAsync("data-state", "counts");
        await Assertions.Expect(stamp.Locator(".season-price")).ToHaveTextAsync("$100");
        await date.FillAsync($"{year + 1}-01-01");
        await Assertions.Expect(stamp).ToHaveAttributeAsync("data-state", "misses");
        await Assertions.Expect(stamp.Locator(".season-price")).ToHaveTextAsync("$10");
        await date.FillAsync($"{year}-12-30");
        await Assertions.Expect(stamp).ToHaveAttributeAsync("data-state", "counts");
        Assert.True(await stamp.EvaluateAsync<bool>("""
            stamp => {
                const date = document.querySelector('#blood-draw-date');
                const observer = new MutationObserver(() => {});
                observer.observe(stamp, { attributes: true, childList: true, subtree: true });
                date.value = date.value.slice(0, 8) + '29';
                for (const type of ['input', 'change']) date.dispatchEvent(new Event(type, { bubbles: true }));
                const changes = observer.takeRecords();
                observer.disconnect();
                return !changes.length && stamp === document.querySelector('.season-stamp--field');
            }
            """));
        await date.FillAsync("");
        await Assertions.Expect(stamp).ToBeHiddenAsync();
        await page.Locator("#dob-year").SelectOptionAsync("1980");
        await page.Locator("#lwcToStep2Btn").ClickAsync();
        await Assertions.Expect(date).ToHaveAttributeAsync("aria-invalid", "true");
        await date.FillAsync($"{year}-12-30");
        await Assertions.Expect(date).Not.ToHaveAttributeAsync("aria-invalid", "true");
        await Assertions.Expect(date).ToHaveAccessibleDescriptionAsync(
            $"This draw is in {year} and must be accepted before the season closes.");

        // Browsers without a native date control use a plain text input.
        await date.EvaluateAsync("input => input.type = 'text'");
        await date.FillAsync($"{year + 1}-01-01");
        await Assertions.Expect(stamp.Locator(".season-price")).ToHaveTextAsync("$10");
        await Assertions.Expect(page.Locator(".bioage-cal-day")).ToHaveTextAsync("1");
        await date.FillAsync($"{year}-02-30");
        await Assertions.Expect(stamp).ToBeHiddenAsync();
        await page.Locator("#lwcToStep2Btn").ClickAsync();
        await Assertions.Expect(date).ToHaveAttributeAsync("aria-invalid", "true");
        await date.FillAsync($"{year}-12-31");
        await Assertions.Expect(stamp.Locator(".season-price")).ToHaveTextAsync("$100");
        await Assertions.Expect(page.Locator(".bioage-cal-day")).ToHaveTextAsync("31");
    }

    internal static async Task AssertSentDateBoundariesAsync(IBrowser browser, BrowserTestApp app,
        IEnumerable<AestheticSystemBrowserTests.ResponsiveContainerCondition> conditions)
    {
        // Isolate the season clock and saved athlete from the other container probes.
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(browser, app,
            new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await page.AddInitScriptAsync(SelectAthlete);
        await page.Clock.SetFixedTimeAsync(SeasonFinalizerService.ClosesAtUtc.AddDays(-2));
        await page.GotoAsync("/bortz-age?update=1");
        await Assertions.Expect(page.Locator(".season-stamp--field")).ToBeVisibleAsync();
        await page.EvaluateAsync("""
            () => {
                const date = document.querySelector('#blood-draw-date').value;
                window.LwcResultWait.remember(JSON.parse(sessionStorage.selectedAthlete),
                    ['bortz'], [{ Date: date, AlbGL: 44 }], 'boundary');
            }
            """);
        await Assertions.Expect(page.Locator(".blood-draw-date-control .result-wait-mark")).ToBeVisibleAsync();
        foreach (var condition in conditions)
        {
            Assert.Equal("bioage-form", condition.Name);
            Assert.Equal("em", condition.Unit);
            Assert.True(condition is { Bound: "min", Value: 13 } or { Bound: "max", Value: 23 });
            await page.Locator("form.bioageform").EvaluateAsync("""
                async (form, boundary) => {
                    const input = form.querySelector('#blood-draw-date');
                    const mark = form.querySelector('.blood-draw-date-control .result-wait-mark');
                    const stamp = form.querySelector('.season-stamp--field');
                    form.style.cssText += ';box-sizing:content-box;max-inline-size:none';
                    const em = parseFloat(getComputedStyle(form).fontSize);
                    for (const delta of [-1, 0, 1, 0, -1]) {
                        const width = boundary * em + delta;
                        form.style.inlineSize = width + 'px';
                        await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                        const date = input.getBoundingClientRect();
                        const icon = mark.getBoundingClientRect();
                        const badge = stamp.getBoundingClientRect();
                        const inset = parseFloat(getComputedStyle(input).paddingInlineStart);
                        const clear = icon.bottom <= date.top + (date.height - parseFloat(getComputedStyle(input).fontSize)) / 2;
                        if (width < 13 * em ? !clear : icon.right > date.left + inset)
                            throw new Error('Hourglass overlaps the date at ' + width + 'px');
                        if ((badge.top >= date.bottom) !== (width <= 23 * em))
                            throw new Error('Season stamp on the wrong row at ' + width + 'px');
                    }
                }
                """, condition.Value);
        }
    }

    [Fact]
    public async Task BortzUpdate_DateAndStampStayVisibleAcrossTextAndViewportChanges()
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), ViewportSize = new() { Width = 844, Height = 390 },
            ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.AddInitScriptAsync(SelectAthlete);
        var page = await context.NewPageAsync();
        await page.Clock.SetFixedTimeAsync(SeasonFinalizerService.ClosesAtUtc.AddDays(-2));
        await page.GotoAsync("/bortz-age?update=1");
        var field = page.Locator(".season-stamp--field");
        await Assertions.Expect(field).ToBeVisibleAsync();
        foreach (var width in new[] { 844, 390, 320, 844 })
        {
            await page.SetViewportSizeAsync(width, width == 844 ? 390 : 844);
            await page.EvaluateAsync("large => document.documentElement.style.fontSize = large ? '200%' : ''", width == 390);
            await Assertions.Expect(field).ToBeVisibleAsync();
            var layout = await field.EvaluateAsync<double[]>("""
                stamp => {
                    const input = document.querySelector('#blood-draw-date').getBoundingClientRect();
                    const badge = stamp.getBoundingClientRect();
                    return [input.height, badge.top - input.bottom, input.right - badge.right, badge.left - input.left,
                        stamp.scrollWidth - stamp.clientWidth, stamp.scrollHeight - stamp.clientHeight];
                }
                """);
            Assert.True(layout[0] >= 44);
            Assert.Equal(width != 844, layout[1] >= 0);
            Assert.True(layout[2] >= (width == 844 ? 32 : 0));
            Assert.True(layout[3] >= (width == 844 ? 128 : 0));
            Assert.True(layout[4] <= 1 && layout[5] <= 1);
        }
    }

    [Fact]
    public async Task BortzUpdate_StampClosesOnTheExistingHypotheticalRankAtTheUtcCutoff()
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), TimezoneId = "America/Los_Angeles",
            ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.AddInitScriptAsync(SelectAthlete);
        var page = await context.NewPageAsync();
        var close = SeasonFinalizerService.ClosesAtUtc;
        await page.Clock.InstallAsync(new() { TimeDate = close.AddHours(-1) });
        await page.Clock.PauseAtAsync(close.AddMilliseconds(-1));
        await page.GotoAsync($"/bortz-age?update=1&fake=1&Date={SeasonFinalizerService.SeasonYear}-12-30");
        await page.WaitForSelectorAsync(".bioage-biomarker-entry-ready");
        await page.Locator("#calculateBioageButton").ClickAsync();
        var field = page.Locator(".season-stamp--field");
        var rank = page.Locator(".bioage-rank-summary .season-stamp--rank");
        await Assertions.Expect(field).ToHaveAttributeAsync("data-state", "counts");
        await Assertions.Expect(rank).ToHaveAttributeAsync("data-state", "counts");
        var place = await page.Locator(".bioage-rank-number").InnerTextAsync();
        await page.Clock.FastForwardAsync(1);
        await Assertions.Expect(field).ToHaveAttributeAsync("data-state", "misses");
        await Assertions.Expect(rank).ToHaveAttributeAsync("data-state", "misses");
        await Assertions.Expect(rank).ToHaveAccessibleNameAsync(new System.Text.RegularExpressions.Regex("closed"));
        await Assertions.Expect(page.Locator(".bioage-rank-number")).ToHaveTextAsync(place);
    }

    [Theory]
    [InlineData("pheno", "Asia/Singapore", "2026-10-14T16:30:00Z", "2026-10-15", "2026-10-14", 390)]
    [InlineData("bortz", "Asia/Singapore", "2026-10-14T16:30:00Z", "2026-10-15", "2026-10-14", 1440)]
    [InlineData("pheno", "America/Los_Angeles", "2026-03-09T06:30:00Z", "2026-03-08", "2026-03-07", 1440)]
    [InlineData("bortz", "America/Los_Angeles", "2026-03-09T06:30:00Z", "2026-03-08", "2026-03-07", 320)]
    public async Task RecentDates_UseLocalCalendarDaysAndPreserveEdits(
        string clock, string timeZone, string instant, string today, string yesterday, int width)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            Locale = "en-US",
            TimezoneId = timeZone,
            ViewportSize = new() { Width = width, Height = 900 },
            IsMobile = width < 600,
            HasTouch = width < 600,
            ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await page.Clock.SetFixedTimeAsync(DateTimeOffset.Parse(instant, CultureInfo.InvariantCulture).UtcDateTime);
        await page.GotoAsync($"/{clock}-age");
        await page.WaitForSelectorAsync(".bioage-biomarker-entry-ready");

        var date = page.Locator("#blood-draw-date");
        var relativeLabel = page.Locator(".blood-draw-relative-label");
        await Assertions.Expect(date).ToHaveValueAsync(today);
        await Assertions.Expect(date).ToBeVisibleAsync();
        await Assertions.Expect(relativeLabel).ToHaveTextAsync("Today");
        await Assertions.Expect(relativeLabel).ToBeVisibleAsync();
        await AssertRelativeLabelCenteredAsync(page);
        await date.FocusAsync();
        await Assertions.Expect(relativeLabel).ToBeHiddenAsync();
        Assert.NotEqual("rgba(0, 0, 0, 0)", await date.EvaluateAsync<string>("input => getComputedStyle(input).color"));
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, yesterday);
        await page.Locator("#dob-year").FocusAsync();
        await Assertions.Expect(date).ToHaveValueAsync(yesterday);
        await Assertions.Expect(relativeLabel).ToHaveTextAsync("Yesterday");
        await Assertions.Expect(relativeLabel).ToBeVisibleAsync();
        await AssertRelativeLabelCenteredAsync(page);
        await page.ReloadAsync();
        await Assertions.Expect(date).ToHaveValueAsync(yesterday);
        await Assertions.Expect(relativeLabel).ToHaveTextAsync("Yesterday");
        await Assertions.Expect(relativeLabel).ToBeVisibleAsync();

        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "2026-01-02");
        await page.ReloadAsync();
        await Assertions.Expect(date).ToHaveValueAsync("2026-01-02");
        await Assertions.Expect(date).ToBeVisibleAsync();
        await Assertions.Expect(relativeLabel).ToBeHiddenAsync();

        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, "");
        await page.ReloadAsync();
        await Assertions.Expect(date).ToHaveValueAsync("");
        await Assertions.Expect(date).ToBeVisibleAsync();

        await date.FillAsync(DateOnly.Parse(today, CultureInfo.InvariantCulture).AddDays(1).ToString("yyyy-MM-dd"));
        Assert.True(await date.EvaluateAsync<bool>("input => input.validity.rangeOverflow"));
        await FlowActionDockBrowserTests.FillBloodDrawDateAsync(page, today);
        await page.Locator("#dob-year").FocusAsync();
        await Assertions.Expect(date).ToHaveValueAsync(today);
        await Assertions.Expect(relativeLabel).ToHaveTextAsync("Today");
        await Assertions.Expect(relativeLabel).ToBeVisibleAsync();
        Assert.True(await date.EvaluateAsync<bool>("input => input.validity.valid"));
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= innerWidth + 1"));
    }

    private static async Task AssertRelativeLabelCenteredAsync(IPage page)
    {
        var offset = await page.Locator(".blood-draw-relative-label").EvaluateAsync<double>(
            """
            label => {
                const field = document.querySelector('#blood-draw-date').getBoundingClientRect();
                const text = label.getBoundingClientRect();
                return text.top + text.height / 2 - field.top - field.height / 2;
            }
            """);
        Assert.InRange(offset, -0.5, 0.5);
    }

    [Theory]
    [InlineData("pheno", "2026-01-02")]
    [InlineData("bortz", "2026-01-02")]
    [InlineData("pheno", "")]
    [InlineData("bortz", "")]
    public async Task SharedDateAndLegacyCrpDraft_KeepTheExplicitValues(string clock, string legacyDate)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        await context.AddInitScriptAsync(
            $$"""
            (() => {
                const clock = location.pathname.startsWith('/bortz') ? 'bortz' : 'pheno';
                sessionStorage.setItem(`bioageDraft:${clock}:v1`, JSON.stringify({
                    version: 1, clock, step: 1, fields: {
                        'dob-year': { value: '1980' },
                        'blood-draw-date': { value: '{{legacyDate}}' },
                        'crp': { value: '2.5' },
                        'crp-negative': { value: 'on', checked: true }
                    }
                }));
            })();
            """);
        var page = await context.NewPageAsync();
        await page.GotoAsync($"/{clock}-age");
        await page.WaitForSelectorAsync(".bioage-biomarker-entry-ready");
        if (legacyDate.Length > 0)
        {
            await Assertions.Expect(page.Locator("#blood-draw-date")).ToHaveValueAsync(legacyDate);
            await Assertions.Expect(page.Locator("#blood-draw-date")).ToBeVisibleAsync();
        }
        else
        {
            await Assertions.Expect(page.Locator(".blood-draw-relative-label")).ToHaveTextAsync("Today");
        }
        await Assertions.Expect(page.Locator("#crp-negative")).ToHaveCountAsync(0);
        await page.Locator("#lwcToStep2Btn").ClickAsync();
        await Assertions.Expect(page.Locator("#crp")).ToHaveValueAsync("2.5");
        await Assertions.Expect(page.Locator("#crp")).ToBeEnabledAsync();
        await Assertions.Expect(page.Locator("#crpUnit")).ToBeEnabledAsync();
        await page.Locator("#crp").FillAsync("0.7");

        await page.GotoAsync($"/{clock}-age?Date=2026-02-03&Year=1980");
        await Assertions.Expect(page.Locator("#blood-draw-date")).ToHaveValueAsync("2026-02-03");
        await Assertions.Expect(page.Locator("#blood-draw-date")).ToBeVisibleAsync();
    }
}
