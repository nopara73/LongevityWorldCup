using System.Text.Json;
using LongevityWorldCup.Website.Business;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadA)]
public sealed class HighlightArticleBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    // Each case publishes its own announcements, so it gets a server of its own.
    protected override bool UseIsolatedApplicationPerTest => true;

    [Theory]
    [InlineData(1440, 900, "light")]
    [InlineData(1024, 768, "dark")]
    [InlineData(390, 844, "dark")]
    [InlineData(320, 640, "light")]
    public async Task Article_IsOneLandingSheetAndItsFooterMeetsTheWindowBottom(int width, int height, string scheme)
    {
        var events = App.Services.GetRequiredService<EventDataService>();
        var headlineOnly = events.CreateCustomEvent("Announcements are now on [Reddit](https://www.reddit.com/r/longevityworldcup/)", "");
        var story = events.CreateCustomEvent("Season review",
            "The [season](https://example.com/season) closed.\n\n" + string.Join(' ', Enumerable.Repeat("A longer story keeps going past the fold.", 60)));
        using var client = App.CreateClient();
        using var feed = JsonDocument.Parse(await client.GetStringAsync("/api/events"));
        var paths = feed.RootElement.EnumerateArray().Where(e => e.TryGetProperty("ArticlePath", out _))
            .ToDictionary(e => e.GetProperty("Id").GetString()!, e => e.GetProperty("ArticlePath").GetString()!);

        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            ColorScheme = scheme == "dark" ? ColorScheme.Dark : ColorScheme.Light,
            ReducedMotion = ReducedMotion.Reduce,
            IsMobile = width < 600,
            HasTouch = width < 600
        });
        var page = await context.NewPageAsync();

        await NavigateAndSettleAsync(page, paths[headlineOnly]);
        Assert.Empty(await page.EvaluateAsync<string[]>(Measure, true));

        await NavigateAndSettleAsync(page, paths[story]);
        Assert.Empty(await page.EvaluateAsync<string[]>(Measure, false));
    }

    private const string Measure = """
        headlineOnly => {
            const issues = [];
            const box = element => element.getBoundingClientRect();
            const textStart = element => {
                const range = document.createRange();
                range.selectNodeContents(element);
                return range.getClientRects()[0].left;
            };
            const main = document.querySelector('main.highlight-article');
            const article = main.querySelector('article');
            const cover = article.firstElementChild;
            const back = article.querySelector('.highlight-byline a[href="/events"]');
            const title = document.querySelector('#highlight-title');
            const header = box(document.querySelector('#lwc-site-header'));
            const sheet = box(article);
            if (sheet.top < header.bottom - 1) issues.push(`the sheet starts ${Math.round(header.bottom - sheet.top)}px under the header`);

            if (!cover.contains(back) || !cover.contains(title)) issues.push('the cover does not hold the byline and the headline');
            if (getComputedStyle(cover).backgroundColor === getComputedStyle(article).backgroundColor) issues.push('the headline has no cover band');
            if (getComputedStyle(cover, '::before').content === 'none') issues.push('the cover has no accent bar');
            if (Math.abs(textStart(title) - textStart(back)) > 1) issues.push('the headline does not start on the byline edge');

            if (headlineOnly) {
                const link = title.querySelector('a');
                if (getComputedStyle(link).color !== getComputedStyle(title).color) issues.push('the headline link breaks out of the headline colour');
                if (getComputedStyle(link).textDecorationColor !== getComputedStyle(back).color) issues.push('the headline link has no accent underline');
                if (article.children.length !== 1 || parseFloat(getComputedStyle(cover).borderBottomWidth) !== 0)
                    issues.push('a headline-only story leaves an empty body under its cover');
            } else {
                const prose = article.querySelector('.landing-prose p');
                if (box(prose).top < box(cover).bottom) issues.push('the story does not follow below the cover');
                if (Math.abs(textStart(prose) - textStart(title)) > 1) issues.push('the story and the headline do not share one column');
            }

            const narrow = innerWidth <= 560;
            if (narrow && (Math.abs(sheet.left) > 0.5 || Math.abs(sheet.right - document.documentElement.clientWidth) > 0.5))
                issues.push(`the phone sheet runs ${Math.round(sheet.left)}..${Math.round(sheet.right)} instead of edge to edge`);
            if (narrow && Math.abs(box(main).bottom - sheet.bottom) > 1) issues.push('the phone sheet stops short of the footer');

            scrollTo(0, document.documentElement.scrollHeight);
            const footer = box(document.querySelector('body > footer.footer'));
            const gap = innerHeight - footer.bottom;
            if (Math.abs(gap) > 1) issues.push(`the footer stops ${Math.round(gap)}px above the window bottom`);
            if (headlineOnly && !narrow) {
                const settled = box(main), placed = box(article);
                if (Math.abs((placed.top - settled.top) - (settled.bottom - placed.bottom)) > 1)
                    issues.push('the short sheet is not centred in the space above the footer');
            }
            if (!headlineOnly && document.documentElement.scrollHeight <= innerHeight) issues.push('the long story should scroll');
            return issues;
        }
        """;
}
