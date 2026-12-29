using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed class HomeStoryBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData(1440, 900, ColorScheme.Light)]
    [InlineData(1024, 768, ColorScheme.Dark)]
    [InlineData(390, 844, ColorScheme.Light)]
    [InlineData(390, 844, ColorScheme.Dark)]
    public async Task HallOfFameAndFaq_AreOneReadingBlockWithEveryAnswerInReach(int width, int height, ColorScheme scheme)
    {
        var (context, page) = await OpenHomepageAsync(width, height, scheme);
        await using var _ = context;

        var block = await page.EvaluateAsync<BlockMeasurement>(
            """
            () => {
                const hall = document.querySelector('#hall-of-fame');
                const faq = document.querySelector('#faq');
                const h = hall.getBoundingClientRect();
                const f = faq.getBoundingClientRect();
                const answers = [...faq.querySelectorAll('.homepage-faq-answer')];
                const toggles = [...faq.querySelectorAll('.homepage-faq-toggle')];
                return {
                    Seam: f.top - h.bottom,
                    EdgeDrift: Math.max(Math.abs(f.left - h.left), Math.abs(f.right - h.right)),
                    SeamRadius: parseFloat(getComputedStyle(hall).borderBottomLeftRadius) + parseFloat(getComputedStyle(faq).borderTopLeftRadius),
                    Questions: answers.length,
                    AnswersInView: answers.filter(answer => answer.getBoundingClientRect().height > 0).length,
                    VisibleToggles: toggles.filter(toggle => toggle.getClientRects().length > 0).length,
                    AnswerEdges: new Set(answers.map(answer => Math.round(answer.getBoundingClientRect().left))).size
                };
            }
            """);

        Assert.InRange(block.Seam, -1, 1);
        Assert.InRange(block.EdgeDrift, 0, 1);
        Assert.Equal(0, block.SeamRadius);
        // Wide screens show every answer beside its question. Phones list the
        // questions with the first answer open, and each row opens its own.
        var phone = width <= 600;
        Assert.Equal(4, block.Questions);
        Assert.Equal(phone ? 1 : 4, block.AnswersInView);
        Assert.Equal(phone ? 4 : 0, block.VisibleToggles);
        Assert.Equal(1, block.AnswerEdges);
        await FlowActionDockBrowserTests.ExpectNoHorizontalOverflowAsync(page);
        if (!phone) return;

        var last = page.GetByRole(AriaRole.Button, new() { Name = "How do I join?" });
        await last.HoverAsync();
        Assert.True(await last.EvaluateAsync<bool>("b => b.getBoundingClientRect().width <= b.parentElement.clientWidth + 1"));
        await Assertions.Expect(last).ToHaveAttributeAsync("aria-expanded", "false");
        await last.PressAsync("Enter");
        await Assertions.Expect(last).ToHaveAttributeAsync("aria-expanded", "true");
        await Assertions.Expect(page.Locator("#faq a[href='/play']")).ToBeVisibleAsync();

        // A season can omit a placing without promoting the next champion.
        var winners = page.Locator(".archive-mobile-card-winner");
        var bronze = winners.Last.Locator(".archive-face");
        var ring = await bronze.EvaluateAsync<string>("e => getComputedStyle(e).borderColor");
        await winners.Nth(1).EvaluateAsync("e => e.remove()");
        await Assertions.Expect(bronze).ToHaveCSSAsync("border-color", ring);
    }

    [Fact]
    public async Task Faq_BackRestoresOpenAnswersAndKeepsTheFocusedLinkOnRotation()
    {
        await using var context = await HomepageChromeRegressionBrowserTests.NewContextAsync(Browser, App, ReducedMotion.Reduce);
        var page = await context.NewPageAsync();
        await page.SetViewportSizeAsync(390, 844);
        await page.GotoAsync("/#faq");
        var questions = page.Locator("#faq button");
        var join = page.Locator("#faq a[href='/play']");
        await questions.Nth(1).PressAsync("Space");
        await questions.Last.PressAsync("Enter");
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(join).ToBeFocusedAsync();
        await join.PressAsync("Enter");
        await page.WaitForURLAsync("**/play");
        await page.GoBackAsync();
        await Assertions.Expect(questions.Nth(1)).ToHaveAttributeAsync("aria-expanded", "true");
        await Assertions.Expect(questions.Last).ToHaveAttributeAsync("aria-expanded", "true");
        await Assertions.Expect(join).ToBeFocusedAsync();

        await questions.Last.PressAsync("Space");
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.Locator("#faq a[href='/ruleset#faq']")).ToBeFocusedAsync();
        await questions.Last.FocusAsync();
        await page.SetViewportSizeAsync(844, 390);
        await Assertions.Expect(page.Locator("#faq .homepage-faq-answer[hidden]")).ToHaveCountAsync(0);
        await Assertions.Expect(page.GetByRole(AriaRole.Heading, new() { Name = "How do I join?" })).ToBeFocusedAsync();
        await join.FocusAsync();
        await page.SetViewportSizeAsync(390, 844);
        await Assertions.Expect(questions.Last).ToHaveAttributeAsync("aria-expanded", "true");
        await Assertions.Expect(join).ToBeFocusedAsync();
    }

    [Fact]
    public async Task HallOfFame_TabletsKeepTheFacesBesideTheirNames()
    {
        var (context, page) = await OpenHomepageAsync(767, 1024, ColorScheme.Dark);
        await using var _ = context;
        foreach (var width in new[] { 767, 768, 769 })
        {
            await page.SetViewportSizeAsync(width, 1024);
            var beside = await page.Locator(".archive-table .archive-face").EvaluateAllAsync<bool[]>(
                """
                faces => faces.map(face => {
                    const box = face.getBoundingClientRect();
                    const name = face.parentElement.querySelector('a').getBoundingClientRect();
                    return box.width > 0 && box.right <= name.left && box.bottom > name.top;
                })
                """);
            Assert.Equal(new[] { true, true, true }, beside);
        }
    }

    [Theory]
    [InlineData(1440, 900, ColorScheme.Light)]
    [InlineData(1440, 900, ColorScheme.Dark)]
    [InlineData(768, 1024, ColorScheme.Light)]
    [InlineData(390, 844, ColorScheme.Dark)]
    public async Task Finale_JoinsContributeAndNewsletterOnABandThatMeetsTheFooter(int width, int height, ColorScheme scheme)
    {
        var (context, page) = await OpenHomepageAsync(width, height, scheme);
        await using var _ = context;

        var finale = await page.EvaluateAsync<FinaleMeasurement>(
            """
            () => {
                const pair = document.querySelector('.homepage-panel-pair');
                const contribute = document.querySelector('#contribute').getBoundingClientRect();
                const newsletter = document.querySelector('#newsletter').getBoundingClientRect();
                const footer = document.querySelector('.footer').getBoundingClientRect();
                const probe = document.createElement('div');
                probe.style.background = 'var(--lwc-surface-accent)';
                document.body.append(probe);
                const accent = getComputedStyle(probe).backgroundColor;
                probe.remove();
                const style = getComputedStyle(pair);
                const sideBySide = Math.abs(contribute.top - newsletter.top) < 1;
                return {
                    FooterGap: footer.top - pair.getBoundingClientRect().bottom,
                    BandIsAccent: style.backgroundColor === accent,
                    BandBleeds: style.boxShadow.startsWith(accent) && style.clipPath.startsWith('inset'),
                    Join: sideBySide ? newsletter.left - contribute.right : newsletter.top - contribute.bottom,
                    PanelsShareEdges: sideBySide
                        ? Math.abs(contribute.bottom - newsletter.bottom)
                        : Math.abs(contribute.left - newsletter.left) + Math.abs(contribute.right - newsletter.right),
                    NewsletterTopAligned: getComputedStyle(document.querySelector('#newsletter .newsletter-panel')).alignContent === 'start'
                };
            }
            """);

        Assert.InRange(finale.FooterGap, -1, 1);
        Assert.True(finale.BandIsAccent, "The finale must sit on the accent band.");
        Assert.True(finale.BandBleeds, "The finale band must run the full window width.");
        Assert.InRange(finale.Join, -1, 1);
        Assert.InRange(finale.PanelsShareEdges, 0, 1);
        Assert.True(finale.NewsletterTopAligned, "The newsletter must read from the top like Contribute.");
        await FlowActionDockBrowserTests.ExpectNoHorizontalOverflowAsync(page);
    }

    [Theory]
    [InlineData(1440, 900)]
    [InlineData(390, 844)]
    public async Task CardFeet_ShareTheBoardsMutedStrip(int width, int height)
    {
        var (context, page) = await OpenHomepageAsync(width, height, ColorScheme.Light);
        await using var _ = context;

        var backgrounds = await page.EvaluateAsync<string[]>(
            """
            () => ['.full-rankings-action', '#hall-of-fame .homepage-section-footer', '#faq .homepage-section-footer']
                .map(selector => getComputedStyle(document.querySelector(selector)).backgroundColor)
            """);

        Assert.All(backgrounds, background => Assert.Equal(backgrounds[0], background));
    }

    [Theory]
    [InlineData(1440, 0)]
    [InlineData(390, 0)]
    [InlineData(1440, 3)]
    [InlineData(390, 3)]
    public async Task ReturningVisit_KeepsTheActBreakAfterTheBoard(int width, int visits)
    {
        await using var context = await HomepageChromeRegressionBrowserTests.NewContextAsync(Browser, App, ReducedMotion.Reduce);
        await context.AddInitScriptAsync($"localStorage.setItem('lwcHomepageVisitCount:v1', '{visits}');");
        var page = await context.NewPageAsync();
        await page.SetViewportSizeAsync(width, 900);
        await page.GotoAsync("/", new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        var gaps = await page.EvaluateAsync<double[]>(
            """
            () => {
                const main = document.querySelector('main.homepage-main');
                const rect = selector => main.querySelector(selector).getBoundingClientRect();
                const highlights = rect('.lwc-highlights-countdown-wrapper');
                const heading = rect('.game-description');
                const headingToPodium = rect('.podium').top - heading.bottom;
                const boardBottom = rect('.full-rankings-action').bottom;
                const hallTop = rect('#hall-of-fame').top;
                return main.dataset.homepageVisitLayout === 'repeat'
                    ? [heading.top - highlights.bottom, hallTop - boardBottom, headingToPodium]
                    : [highlights.top - boardBottom, hallTop - highlights.bottom, headingToPodium];
            }
            """);
        var gap = width <= 768 ? 16 : 24;
        Assert.Equal(visits >= 3 ? "repeat" : "default", await page.Locator("main").GetAttributeAsync("data-homepage-visit-layout"));
        var shortcut = page.Locator("header[role=banner]").GetByRole(AriaRole.Link, new() { Name = "Leaderboard", Exact = true });
        if (visits >= 3 && width <= 991)
        {
            await Assertions.Expect(shortcut).ToBeInViewportAsync();
            await Assertions.Expect(shortcut).ToHaveAttributeAsync("href", "/leaderboard");
        }
        else
            await Assertions.Expect(shortcut).ToHaveCountAsync(0);
        Assert.InRange(gaps[0], gap - 1, gap + 1);
        Assert.InRange(gaps[1], gap * 2 - 1, gap * 2 + 1);
        Assert.Equal(0d, gaps[2]);
    }

    [Theory]
    [InlineData("/history")]
    [InlineData("/ruleset")]
    [InlineData("/leaderboard")]
    [InlineData("/play")]
    [InlineData("/events")]
    [InlineData("/longevitymaxxing")]
    public async Task SharedFooter_PreservesTheExistingPageGap(string path)
    {
        await using var context = await HomepageChromeRegressionBrowserTests.NewContextAsync(Browser, App, ReducedMotion.Reduce);
        var page = await context.NewPageAsync();
        await page.GotoAsync(path, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
        var footer = page.Locator(".footer");
        Assert.Null(await footer.GetAttributeAsync("style"));
        Assert.Equal(24, await footer.EvaluateAsync<double>("element => parseFloat(getComputedStyle(element).marginTop)"));
    }

    [Theory]
    [InlineData(1440)]
    [InlineData(768)]
    [InlineData(769)]
    [InlineData(601)]
    public async Task HallOfFame_EnlargedScoresFitTheirCells(int width)
    {
        var (context, page) = await OpenHomepageAsync(width, 900, ColorScheme.Light);
        await using var _ = context;
        await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        var scores = page.Locator(".archive-table .age-reduction:visible, .archive-mobile-card-age-reduction:visible");
        await Assertions.Expect(scores).ToHaveCountAsync(3);
        Assert.True(await page.Locator(".archive-table-wrapper").EvaluateAsync<bool>("e => e.scrollWidth <= e.clientWidth + 1"));
        var clipped = await scores.EvaluateAllAsync<string[]>(
            """
            scores => scores.filter(score => {
                const box = score.closest('td, .archive-mobile-card-winner').getBoundingClientRect();
                const range = document.createRange();
                range.selectNodeContents(score);
                return [...range.getClientRects()].some(text => text.left < box.left - 1 || text.right > box.right + 1);
            }).map(score => score.textContent)
            """);
        Assert.Empty(clipped);
    }

    private async Task<(IBrowserContext, IPage)> OpenHomepageAsync(int width, int height, ColorScheme scheme)
    {
        var context = await HomepageChromeRegressionBrowserTests.NewContextAsync(Browser, App, ReducedMotion.Reduce);
        var page = await context.NewPageAsync();
        await page.EmulateMediaAsync(new PageEmulateMediaOptions { ColorScheme = scheme });
        await page.SetViewportSizeAsync(width, height);
        await page.GotoAsync("/", new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await HomepageChromeRegressionBrowserTests.SettleLayoutAsync(page);
        return (context, page);
    }

    private sealed class BlockMeasurement
    {
        public double Seam { get; set; }
        public double EdgeDrift { get; set; }
        public double SeamRadius { get; set; }
        public int Questions { get; set; }
        public int AnswersInView { get; set; }
        public int VisibleToggles { get; set; }
        public int AnswerEdges { get; set; }
    }

    private sealed class FinaleMeasurement
    {
        public double FooterGap { get; set; }
        public bool BandIsAccent { get; set; }
        public bool BandBleeds { get; set; }
        public double Join { get; set; }
        public double PanelsShareEdges { get; set; }
        public bool NewsletterTopAligned { get; set; }
    }
}
