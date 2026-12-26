using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;
using static LongevityWorldCup.Tests.FlowActionDockBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed class NotFoundPageBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    internal static async Task AssertContainerBoundariesAsync(IPage page, ResponsiveContainerCondition[] conditions)
    {
        Assert.Equal([14d, 18d], conditions.Select(c => c.Value).Order());
        Assert.All(conditions, c =>
        {
            Assert.Null(c.Name);
            Assert.Equal("max", c.Bound);
            Assert.Equal("em", c.Unit);
        });
        await page.SetViewportSizeAsync(1280, 800);
        await NavigateAndSettleAsync(page, "/league/gen");
        var list = page.Locator(".not-found-near");
        await Assertions.Expect(list.Locator("a")).ToHaveCountAsync(4);
        foreach (var font in new[] { 16, 32 })
        foreach (var condition in conditions)
        foreach (var delta in new[] { -1, 0, 1 })
        {
            var width = condition.Value * font + delta;
            var result = await list.EvaluateAsync<double[]>("""
                (list, { font, width }) => {
                    list.style.fontSize = font + 'px';
                    list.style.width = width + 'px';
                    const link = list.querySelector('a');
                    const mark = link.querySelector('.not-found-near__mark').getBoundingClientRect();
                    const name = link.querySelector('.not-found-near__name').getBoundingClientRect();
                    const rem = parseFloat(getComputedStyle(document.documentElement).fontSize);
                    return [list.getBoundingClientRect().width, parseFloat(getComputedStyle(link).gap) / rem,
                        name.top >= mark.bottom ? 1 : 0, list.scrollWidth - list.clientWidth];
                }
                """, new { font, width });
            Assert.Equal(width, result[0], 1);
            Assert.Equal(width <= 18 * font ? 0.5 : 0.75, result[1], 2);
            Assert.Equal(width <= 14 * font ? 1 : 0, result[2]);
            Assert.InRange(result[3], 0, 1);
        }
    }

    [Fact]
    public async Task MissedLinks_OfferPublicChoicesWithoutLeavingThe404()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await context.NewPageAsync();
        var offers = page.Locator(".not-found-near__link");
        async Task Visit(string path)
        {
            var response = await page.GotoAsync(path);
            Assert.NotNull(response);
            Assert.Equal(404, response.Status);
            Assert.Equal("no-store", response.Headers["cache-control"]);
            Assert.Contains("noindex", response.Headers["x-robots-tag"]);
            await page.EvaluateAsync("async () => { await window.modulesReady; }");
        }

        await Visit("/athlete/martn-helst%C3%A1b.");
        await Assertions.Expect(offers).ToHaveAttributeAsync("href", "/athlete/martin-helstab");
        await Visit("/athlete/martin");
        // The directory order for tied matches differs across filesystems.
        await Assertions.Expect(offers).ToHaveCountAsync(2);
        await Assertions.Expect(page.Locator(".not-found-near__link[href='/athlete/martin-helstab']")).ToHaveTextAsync("Martin Helstáb");
        await Assertions.Expect(page.Locator(".not-found-near__link[href='/athlete/martin-kysucky']")).ToHaveTextAsync("Martin Kysucky");
        await offers.First.FocusAsync();
        Assert.True(await offers.First.EvaluateAsync<bool>("""
            link => {
                const row = link.parentElement;
                row.getAnimations().forEach(animation => animation.currentTime = 0);
                return document.activeElement === link && Number(getComputedStyle(row).opacity) > 0;
            }
            """));

        foreach (var path in new[] { "/athlete/zz", "/athlete/mar", "/league/nope", "/athlete/%3Cimg%20src%3Dx%20onerror%3Dalert(1)%3E" })
        {
            await Visit(path);
            await Assertions.Expect(page.Locator(".not-found-near, img[src=x]")).ToHaveCountAsync(0);
        }
    }

    [Theory]
    [InlineData("/no-such-page", 1440, 900)]
    [InlineData("/athletes/nobody-here/at-all", 1280, 720)]
    [InlineData("/helstab-kihivas", 390, 844)]
    [InlineData("/no-such-page", 320, 640)]
    [InlineData("/no-such-page", 560, 320)]
    [InlineData("/athletes/nobody-here/at-all", 640, 360)]
    [InlineData("/athletes/nobody-here/at-all", 667, 375)]
    [InlineData("/no-such-page", 719, 375)]
    [InlineData("/no-such-page", 720, 375)]
    [InlineData("/no-such-page", 844, 390)]
    public async Task MissingPages_ShowHeroldAndHomeAsOneCardInTheFirstScreen(string path, int width, int height)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            ReducedMotion = ReducedMotion.Reduce,
            IsMobile = width < 600,
            HasTouch = width < 600
        });
        var page = await context.NewPageAsync();
        var response = await page.GotoAsync(path);
        Assert.Equal(404, response?.Status);
        await page.Locator(".not-found-visual img").EvaluateAsync("image => image.decode()");
        await page.EvaluateAsync("async () => { await document.fonts.ready; await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))); }");

        var layout = await page.EvaluateAsync<double[]>(
            """
            () => {
                const image = document.querySelector('.not-found-visual img');
                const rect = element => document.querySelector(element).getBoundingClientRect();
                const card = rect('.not-found-card'), visual = image.getBoundingClientRect(), title = rect('.not-found-title'), home = rect('.not-found-actions .option-button');
                return [image.naturalWidth, card.left, card.right, card.top, card.bottom, visual.left, visual.right, visual.top, visual.bottom,
                    title.left, title.top, home.left, home.right, home.top, home.bottom, innerHeight];
            }
            """);
        var scenario = $"{path} at {width}x{height}";
        Assert.True(layout[0] > 0, $"{scenario}: Herold's photo did not load.");
        // Home sits inside the one card; Herold's round seat straddles the card's
        // top edge, centred over the title (the shared fan-cam stage).
        Assert.True(layout[11] >= layout[1] - 1 && layout[12] <= layout[2] + 1 && layout[13] >= layout[3] - 1 && layout[14] <= layout[4] + 1,
            $"{scenario}: the Home action should sit in the card.");
        Assert.True(layout[5] >= layout[1] - 1 && layout[6] <= layout[2] + 1 && layout[7] < layout[3] && layout[8] > layout[3],
            $"{scenario}: the photo should sit astride the card's top edge.");
        Assert.True(Math.Abs((layout[5] + layout[6]) / 2 - (layout[1] + layout[2]) / 2) <= 2, $"{scenario}: the photo should be centred on the card.");
        Assert.True(layout[8] <= layout[10], $"{scenario}: the photo should sit above the title.");
        Assert.True(layout[6] - layout[5] >= 90 && layout[8] - layout[7] >= 90, $"{scenario}: the photo collapsed to {layout[6] - layout[5]}x{layout[8] - layout[7]}px.");
        Assert.True(layout[14] <= layout[15], $"{scenario}: Home should be in the first screen ({layout[14]}px of {layout[15]}px).");
        await ExpectNoHorizontalOverflowAsync(page);
    }

    [Fact]
    public async Task RetiredCalculatorLink_DisablesAnalyticsAndCanReturnHome()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        var response = await page.GotoAsync("/mortality-age#sex=1&sbp=115&apob=90");

        Assert.Equal(404, response?.Status);
        Assert.True(await page.EvaluateAsync<bool>("() => window.LwcDisableGoogleAnalytics === true"));
        await Assertions.Expect(page.Locator("#mortalityAgeForm")).ToHaveCountAsync(0);
        var home = page.Locator(".not-found-actions").GetByRole(AriaRole.Link, new() { Name = "Home", Exact = true });
        await Assertions.Expect(home).ToHaveAttributeAsync("href", "/");
        await home.ClickAsync();
        await page.WaitForURLAsync(App.BaseAddress.ToString());
        await Assertions.Expect(page.Locator(".not-found-main")).ToHaveCountAsync(0);
    }

    [Theory]
    [InlineData(320, 740, false)]
    [InlineData(320, 740, true)]
    [InlineData(640, 360, false)]
    [InlineData(1440, 900, true)]
    public async Task Scoreboard_KeepsItsAccessibleTitleAndWholeDigitGlyphs(int width, int height, bool reduced)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            ReducedMotion = reduced ? ReducedMotion.Reduce : ReducedMotion.NoPreference
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/no-such-page");
        await Assertions.Expect(page.Locator("h1")).ToHaveAccessibleNameAsync("404 not found");
        await page.EvaluateAsync("() => document.fonts.ready");
        // Inspect the final animation frame, including the moving reel's real glyph.
        await page.Locator(".nf-score").EvaluateAsync("e => e.getAnimations({subtree:true}).forEach(a => a.finish())");
        Assert.True(await page.Locator(".nf-score").EvaluateAsync<bool>("""
            score => [...score.querySelectorAll('.nf-reel')].every(reel => {
                const range = document.createRange(); range.selectNodeContents(reel);
                const tile = reel.parentElement.getBoundingClientRect();
                return [...range.getClientRects()].every(r => r.left >= tile.left - 1 && r.right <= tile.right + 1
                    && r.top >= tile.top - 1 && r.bottom <= tile.bottom + 1);
            })
            """));
        if (reduced)
            Assert.Equal("none", await page.Locator(".nf-reel").First.EvaluateAsync<string>("e => getComputedStyle(e, '::before').display"));
    }
}
