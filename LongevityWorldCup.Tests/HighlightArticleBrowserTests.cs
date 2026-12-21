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

    [Fact]
    public async Task ComparisonInHeadline_KeepsTheFeedAndArticleReadable()
    {
        const string title = "Team results > 100 points & < 200 points";
        var events = App.Services.GetRequiredService<EventDataService>();
        var other = events.CreateCustomEvent("Season review", "");
        var story = events.CreateCustomEvent(title, "Read the full results.");

        await using var context = await NewContextAsync(Browser, App, new());
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/events");
        var headline = page.Locator($"tr[data-event-id='{story}'] .custom-event-headline");
        await Assertions.Expect(headline).ToHaveTextAsync(title);
        await Assertions.Expect(page.Locator($"tr[data-event-id='{other}'] .custom-event-headline")).ToBeVisibleAsync();
        await headline.ClickAsync();
        await Assertions.Expect(page.Locator("#highlight-title")).ToHaveTextAsync(title);
    }

    [Fact]
    public async Task SharedAthleteEvent_OpensAtTheTopAndItsDateLeadsToItsRow()
    {
        var events = App.Services.GetRequiredService<EventDataService>();
        for (var i = 0; i < 30; i++) events.CreateCustomEvent("Later story " + i, "");
        events.CreateNewRankEvents([("siim_land", new DateTime(2025, 3, 18, 12, 0, 0, DateTimeKind.Utc), 6, "michael_lustgarten")]);
        var id = events.PublicFeed.Items.Single(item => item.Type == EventType.NewRank && item.OccurredAtUtc.Year == 2025 && item.OccurredAtUtc.Month == 3).Id;

        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, ReducedMotion = ReducedMotion.Reduce, IsMobile = true, HasTouch = true
        });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/events?event=" + id);
        var row = page.Locator($"tr.main-row.is-linked[data-event-id='{id}']");
        await Assertions.Expect(row).ToHaveCountAsync(1);
        await Assertions.Expect(page.Locator("#shared-highlight-title")).ToBeInViewportAsync();
        await Assertions.Expect(row).Not.ToBeInViewportAsync();

        await page.Locator(".shared-highlight-date").TapAsync();
        await Assertions.Expect(row).ToBeInViewportAsync();
        await page.GoBackAsync();
        await Assertions.Expect(page.Locator("#shared-highlight-title")).ToBeInViewportAsync();
    }

    [Theory]
    [InlineData(1440, 900, "light")]
    [InlineData(1024, 768, "dark")]
    [InlineData(390, 844, "dark")]
    [InlineData(320, 640, "light")]
    public async Task Article_IsOneLandingSheetAndItsFooterMeetsTheWindowBottom(int width, int height, string scheme)
    {
        var events = App.Services.GetRequiredService<EventDataService>();
        var headlineOnly = events.CreateCustomEvent("LWC announcements are now on [Reddit](https://www.reddit.com/r/LongevityWorldCup/)", "");
        var story = events.CreateCustomEvent("Season review",
            "Read the [interview](https://longevityclinic.guide/athletes/zhivko-gichev/).\n\n" + string.Join(' ', Enumerable.Repeat("A longer story keeps going past the fold.", 60)));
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
        if (width == 390)
        {
            // Collapsing the browser chrome leaves the small viewport shorter than the visible one.
            var cdp = await context.NewCDPSessionAsync(page);
            await cdp.SendAsync("Emulation.setSmallViewportHeightDifferenceOverride", new() { ["difference"] = 88 });
        }
        Assert.Empty(await page.EvaluateAsync<string[]>(Measure, true));

        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync("**/assets/social/*.png", async route =>
        {
            await release.Task;
            await route.ContinueAsync();
        });
        var footer = page.Locator("body > footer.footer");
        var artwork = page.Locator(".highlight-artwork img");
        double before;
        try
        {
            await NavigateAndSettleAsync(page, paths[story]);
            Assert.False(await artwork.EvaluateAsync<bool>("img => img.complete"));
            before = await footer.EvaluateAsync<double>("el => el.getBoundingClientRect().top");
        }
        finally
        {
            release.SetResult();
        }
        await artwork.EvaluateAsync("img => img.decode()");
        var after = await footer.EvaluateAsync<double>("el => el.getBoundingClientRect().top");
        Assert.InRange(Math.Abs(after - before), 0, 1);
        Assert.Empty(await page.EvaluateAsync<string[]>(Measure, false));
    }

    [Fact]
    public async Task ArticleShareSheet_ShowsAllDestinationsWithDoubleTextOnAShortPhone()
    {
        App.Services.GetRequiredService<EventDataService>().CreateCustomEvent("Article share", "");
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 320, Height = 640 },
            ReducedMotion = ReducedMotion.Reduce,
            IsMobile = true,
            HasTouch = true
        });
        await context.AddInitScriptAsync("Object.defineProperty(navigator, 'share', {value: undefined})");
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/highlights/article-share");
        await page.AddStyleTagAsync(new() { Content = "html { font-size: 200% !important; }" });
        await page.Locator(".highlight-byline [data-lwc-share]").TapAsync();
        await page.Locator(".lwc-share__preview.is-loaded").WaitForAsync();
        var sheet = page.Locator(".lwc-share");
        await Assertions.Expect(sheet.Locator(".lwc-share__destination").Last).ToBeInViewportAsync(new() { Ratio = 1 });
        Assert.True(await sheet.EvaluateAsync<bool>("e => e.scrollHeight <= e.clientHeight && e.scrollWidth <= e.clientWidth"));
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
            if (narrow && headlineOnly && Math.abs(box(cover).bottom - box(document.querySelector('body > footer.footer')).top) > 1)
                issues.push('the phone cover leaves a blank band before the footer');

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
