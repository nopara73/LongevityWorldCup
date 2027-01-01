using System.Text.RegularExpressions;
using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadA)]
public sealed class DocumentationTimelineBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData(1440, 100, false)]
    [InlineData(1440, 100, true)]
    [InlineData(820, 100, false)]
    [InlineData(390, 100, true)]
    [InlineData(320, 100, false)]
    [InlineData(390, 200, false)]
    public async Task HistoryTimeline_SetsEachDateApartWithoutChangingHeadingsOrLinks(int width, int textPercent, bool dark)
    {
        var markdown = await File.ReadAllTextAsync(Path.Combine(RepositoryRoot(), "LongevityWorldCup.Documentation", "LongevitySportHistory.md"));
        var datedHeadings = Regex.Matches(markdown, "^### (\\d{4}.*)$", RegexOptions.Multiline).Select(m => m.Groups[1].Value.Trim()).ToArray();
        Assert.NotEmpty(datedHeadings);

        await using var context = await Browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = App.BaseAddress.ToString(),
            ViewportSize = new ViewportSize { Width = width, Height = 900 },
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light,
            ReducedMotion = ReducedMotion.Reduce
        });
        // The page's screenshots are hosted on GitHub; keep the test hermetic.
        await context.RouteAsync(url => !url.StartsWith(App.BaseAddress.ToString(), StringComparison.Ordinal), route => route.AbortAsync());
        var page = await context.NewPageAsync();
        await page.GotoAsync("/history", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.EvaluateAsync("percent => document.documentElement.style.fontSize = `${percent}%`", textPercent);
        await page.EvaluateAsync("() => document.fonts.ready");

        var headings = await page.Locator(".documentation-timeline-entry > h3").EvaluateAllAsync<string[]>("headings => headings.map(h => h.textContent)");
        Assert.Equal(datedHeadings, headings);
        Assert.Equal(1, await page.Locator(".documentation-timeline").CountAsync());

        var problems = await page.EvaluateAsync<string[]>(
            """
            () => {
                const issues = [];
                const rail = document.querySelector('.documentation-timeline');
                const railLine = getComputedStyle(rail, '::before');
                const railLeft = rail.getBoundingClientRect().left + parseFloat(railLine.left) + parseFloat(railLine.width) / 2;
                for (const entry of document.querySelectorAll('.documentation-timeline-entry')) {
                    const heading = entry.querySelector('h3');
                    const date = heading.querySelector('.documentation-timeline-date');
                    const title = heading.querySelector('.documentation-timeline-title');
                    const name = heading.textContent;
                    const dateBox = date.getBoundingClientRect(), titleBox = title.getBoundingClientRect();
                    if (!heading.id) issues.push(`${name}: lost its id`);
                    if (!dateBox.width || !titleBox.width) issues.push(`${name}: date or title hidden`);
                    if (dateBox.bottom > titleBox.top + 1) issues.push(`${name}: date is not above the title`);
                    const share = entry.querySelector('.documentation-share');
                    const box = share?.getBoundingClientRect();
                    if (!box || box.width < 44 || box.height < 44 || box.left <= dateBox.right ||
                        box.top < heading.getBoundingClientRect().top - 1 || box.bottom > titleBox.top ||
                        share.dataset.shareUrl !== '/history#' + encodeURIComponent(heading.id))
                        issues.push(`${name}: Share must have its own space beside the date and link to this entry`);
                    // The marker sits on the rail, level with the date.
                    const marker = getComputedStyle(entry, '::before');
                    const entryBox = entry.getBoundingClientRect();
                    const markerLeft = entryBox.left + parseFloat(marker.left);
                    const markerCenterX = markerLeft + parseFloat(marker.width) / 2;
                    const markerCenterY = entryBox.top + parseFloat(marker.top) + parseFloat(marker.height) / 2;
                    if (Math.abs(markerCenterX - railLeft) > 1.5) issues.push(`${name}: marker is off the rail`);
                    if (markerCenterY < dateBox.top - 2 || markerCenterY > dateBox.bottom + 2) issues.push(`${name}: marker is not level with the date`);
                    const hollow = marker.backgroundColor !== marker.borderTopColor;
                    const announced = /announced/i.test(date.textContent);
                    if (hollow !== announced || (marker.borderTopStyle === 'dashed') !== announced)
                        issues.push(`${name}: announced marker does not match`);
                    const link = document.querySelector(`.documentation-nav a[href="#${CSS.escape(heading.id)}"]`);
                    if (!link) issues.push(`${name}: contents link missing`);
                    else if (link.textContent !== name) issues.push(`${name}: contents link text changed to ${link.textContent}`);
                }
                if (document.documentElement.scrollWidth > innerWidth + 1) issues.push('page overflows');
                return issues;
            }
            """);
        Assert.True(problems.Length == 0, $"{width}px / {textPercent}% / {(dark ? "dark" : "light")}: {string.Join(", ", problems)}");
    }

    [Fact]
    public async Task HistoryTimeline_PrintsTheSameDatesAndMarkersWithOrWithoutScripts()
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await AestheticSystemBrowserTests.NavigateAndSettleAsync(page, "/history");
        await page.Locator(".documentation-timeline-entry").Nth(4).ScrollIntoViewIfNeededAsync();
        await page.EmulateMediaAsync(new() { Media = Media.Print });
        Assert.Empty(await page.Locator(".documentation-timeline > :not(.documentation-timeline-entry)").EvaluateAllAsync<string[]>(
            "els=>els.filter(e=>getComputedStyle(e).display!=='none').map(e=>e.className)"));
        await using var staticContext = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new() { JavaScriptEnabled = false });
        var staticPage = await staticContext.NewPageAsync();
        await staticPage.GotoAsync("/history");
        Assert.Equal(await page.Locator(".documentation-timeline-entry h3").AllTextContentsAsync(), await staticPage.Locator(".documentation-timeline-entry h3").AllTextContentsAsync());
        await staticPage.EmulateMediaAsync(new() { Media = Media.Print });
        Assert.Equal(await TimelinePrintStylesAsync(staticPage), await TimelinePrintStylesAsync(page));
    }

    private static Task<string[]> TimelinePrintStylesAsync(IPage page) => page.Locator(".documentation-timeline-entry").EvaluateAllAsync<string[]>("""
        entries => entries.map(entry => {
            const marker = getComputedStyle(entry,'::before');
            const heading = getComputedStyle(entry.querySelector('h3'));
            const date = getComputedStyle(entry.querySelector('.documentation-timeline-date'));
            return JSON.stringify({scale:marker.scale,shadow:marker.boxShadow,marker:marker.backgroundColor,
                opacity:heading.opacity,dateBackground:date.backgroundColor,dateColor:date.color,dateBorder:date.borderTopStyle});
        })
        """);

    [Fact]
    public async Task FinalStandings_FollowLateLayoutChangesUntilTheReaderTakesOver()
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            ViewportSize = new() { Width = 390, Height = 844 }
        });
        await context.RouteAsync(url => !url.StartsWith(App.BaseAddress.ToString(), StringComparison.Ordinal), route => route.AbortAsync());
        var page = await context.NewPageAsync();
        await page.GotoAsync("/history#season-2025-rank-18");
        var row = page.Locator("#season-2025-rank-18");
        await Assertions.Expect(row).ToBeInViewportAsync(new() { Ratio = 1 });
        await page.AddStyleTagAsync(new() { Content = "html { overflow-anchor:none } .documentation-timeline { padding-top:1000px }" });
        await Assertions.Expect(row).ToBeInViewportAsync(new() { Ratio = 1 });
        await page.Keyboard.PressAsync("Home");
        await page.WaitForFunctionAsync("() => scrollY === 0");
        await page.AddStyleTagAsync(new() { Content = ".documentation-timeline { padding-top:500px }" });
        await page.EvaluateAsync("() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
        Assert.Equal(0, await page.EvaluateAsync<int>("scrollY"));

        // Visiting a chapter from Contents should not send Back to the original rank.
        var winner = page.Locator("#season-2025-rank-1 a");
        await winner.FocusAsync();
        await Assertions.Expect(winner).ToBeInViewportAsync();
        await page.Locator(".documentation-nav-toggle").ClickAsync();
        // Reveal the earlier chapter in Contents so Playwright doesn't scroll the article to click it.
        await page.Keyboard.PressAsync("Home");
        await page.Locator(".documentation-nav a[href='#2023---rejuvenation-olympics']").ClickAsync();
        await Assertions.Expect(page.Locator("[id='2023---rejuvenation-olympics']")).ToBeFocusedAsync();
        await page.GoBackAsync(new() { WaitUntil = WaitUntilState.Commit });
        await Assertions.Expect(row).ToHaveAttributeAsync("aria-current", "location");
        await Assertions.Expect(page.Locator("#season-2025-rank-1")).ToBeFocusedAsync();
        await Assertions.Expect(winner).ToBeInViewportAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(winner).ToBeFocusedAsync();
    }

    [Theory]
    [InlineData(18)]
    [InlineData(1)]
    public async Task FinalStandings_BackAfterRotationReturnsToTheRowBeingRead(int rank)
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 360, Height = 800 },
            HasTouch = true, IsMobile = true, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/history#season-2025-rank-18");
        var linked = page.Locator("#season-2025-rank-18");
        await Assertions.Expect(linked).ToBeInViewportAsync(new() { Ratio = 1 });
        var reading = page.Locator($"#season-2025-rank-{rank}");
        if (rank == 1)
        {
            await page.Keyboard.PressAsync("Home");
            await page.WaitForFunctionAsync("() => scrollY === 0");
            await reading.EvaluateAsync("row => row.scrollIntoView({ block: 'center', behavior: 'instant' })");
        }
        await Assertions.Expect(reading).ToBeInViewportAsync(new() { Ratio = 1 });
        await page.Locator(".documentation-nav-toggle").TapAsync();
        await page.Locator(".documentation-nav a[href='#2023---rejuvenation-olympics']").TapAsync();
        var chapter = page.Locator("[id='2023---rejuvenation-olympics']");
        await Assertions.Expect(chapter).ToBeFocusedAsync();
        await page.SetViewportSizeAndWaitForLayoutAsync(800, 360);
        await page.GoBackAsync(new() { WaitUntil = WaitUntilState.Commit });

        await Assertions.Expect(linked).ToHaveAttributeAsync("aria-current", "location");
        await Assertions.Expect(reading).ToBeFocusedAsync();
        await Assertions.Expect(reading).ToBeInViewportAsync(new() { Ratio = 1 });
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(reading.Locator("a")).ToBeFocusedAsync();

        // A row aligned to the viewport edge should survive a second traversal.
        await page.GoForwardAsync(new() { WaitUntil = WaitUntilState.Commit });
        await Assertions.Expect(linked).Not.ToHaveAttributeAsync("aria-current", "location");
        await Assertions.Expect(chapter).ToBeFocusedAsync();
        await page.GoBackAsync(new() { WaitUntil = WaitUntilState.Commit });
        await Assertions.Expect(reading).ToBeFocusedAsync();
    }

    [Theory]
    [InlineData("/about")]
    [InlineData("/ruleset")]
    [InlineData("/privacy")]
    public async Task OtherDocumentationPages_HaveNoTimeline(string path)
    {
        await using var context = await Browser.NewContextAsync(new BrowserNewContextOptions { BaseURL = App.BaseAddress.ToString() });
        await context.RouteAsync(url => !url.StartsWith(App.BaseAddress.ToString(), StringComparison.Ordinal), route => route.AbortAsync());
        var page = await context.NewPageAsync();
        await page.GotoAsync(path, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        Assert.Equal(0, await page.Locator(".documentation-timeline, .documentation-nav-timeline").CountAsync());
        Assert.Equal(0, await page.Locator("script[src*='history-timeline'], link[href*='history-timeline']").CountAsync());
        Assert.True(await page.Locator(".documentation-document h2").CountAsync() > 0);
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "LongevityWorldCup.sln")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
