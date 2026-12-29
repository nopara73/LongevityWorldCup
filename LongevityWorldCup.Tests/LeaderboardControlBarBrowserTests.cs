using LongevityWorldCup.Website.Business;
using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;
using static LongevityWorldCup.Tests.FlowActionDockBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadD)]
public sealed class LeaderboardControlBarBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    private async Task<(IBrowserContext Context, IPage Page)> OpenAsync(
        int width, int height, bool dark, string path = "/leaderboard", int? rosterLimit = null)
    {
        var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = width, Height = height },
            ColorScheme = dark ? ColorScheme.Dark : ColorScheme.Light,
            ReducedMotion = ReducedMotion.Reduce
        });
        if (rosterLimit is int limit)
            await RouteAthleteFixtureAsync(context, athletes =>
            {
                while (athletes.Count > limit) athletes.RemoveAt(athletes.Count - 1);
            });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, path);
        await Assertions.Expect(page.Locator("#leaderboardStatus")).ToHaveTextAsync("Leaderboard loaded.");
        await Assertions.Expect(page.Locator("#leaderboardOrderToggle")).ToBeEnabledAsync();
        return (context, page);
    }

    [Theory]
    [InlineData("/leaderboard", 1024, 768, false)]
    [InlineData("/", 1024, 768, true)]
    [InlineData("/leaderboard", 768, 1024, false)]
    [InlineData("/leaderboard", 320, 640, false)]
    [InlineData("/", 320, 640, true)]
    public async Task Toolbar_ControlsStayReachableWhenChangingGrouping(string path, int width, int height, bool dark)
    {
        var (context, page) = await OpenAsync(width, height, dark, path);
        await using var _ = context;

        await Assertions.Expect(page.Locator("#view-ultimate")).ToHaveAccessibleNameAsync("Ultimate ranking");
        await Assertions.Expect(page.Locator(".leaderboard-view-switcher")).ToHaveAccessibleNameAsync("Ranking");
        if (path == "/")
        {
            var position = await page.Locator("#athleteLeaderboard thead th").First.EvaluateAsync<string>("head => getComputedStyle(head).position");
            Assert.DoesNotContain(position, new[] { "sticky", "fixed" });
        }
        else if (width >= 1024)
        {
            var tooSmall = await page.EvaluateAsync<string[]>("""
                () => ['#athleteSearch', '.leaderboard-group-switcher .view-badge', '#leaderboardOrderToggle',
                       '.leaderboard-controls .sidebar-toggle', '.leaderboard-metric-link', '#athleteLeaderboard tr[data-athlete-name]']
                    .filter(selector => document.querySelector(selector).getBoundingClientRect().height < 44)
                """);
            Assert.Empty(tooSmall);
        }
        await AssertOrderComposerAsync(page, width);

        await page.Locator("label[for='group-flags']").ClickAsync();
        await Assertions.Expect(page.Locator("#group-flags")).ToBeCheckedAsync();
        await Assertions.Expect(page.Locator("#leaderboardOrderToggle")).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator(".leaderboard-controls .sidebar-toggle")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#athleteSearch")).ToBeVisibleAsync();
        await ExpectNoHorizontalOverflowAsync(page);
    }

    private static async Task AssertOrderComposerAsync(IPage page, int width)
    {
        await AssertKeyboardOrderAsync(page);
        var statusBefore = await ReadElementRectAsync(page, ".leaderboard-controls-status");
        var documentTopBefore = statusBefore.Top + await page.EvaluateAsync<double>("scrollY");

        await page.Locator("#leaderboardOrderToggle").ClickAsync();
        await Assertions.Expect(page.Locator("#leaderboardOrderPanel")).ToBeVisibleAsync();
        var result = await page.EvaluateAsync<double[]>(
            """
            () => {
                const panel = document.querySelector('#leaderboardOrderPanel');
                const p = panel.getBoundingClientRect();
                const search = document.querySelector('#athleteSearch').getBoundingClientRect();
                const status = document.querySelector('.leaderboard-controls-status').getBoundingClientRect();
                const rows = [...panel.querySelectorAll('.leaderboard-order-row')].map(r => r.getBoundingClientRect());
                return [p.top - search.bottom, status.top - p.bottom, Math.abs(rows[0].top - rows[1].top)];
            }
            """);
        Assert.True(result[0] >= -1 && result[1] >= -1, "The order panel overlaps the search or result count.");
        if (width > 768) Assert.True(result[2] <= 1, "The ordering fields should fit on one line.");
        else Assert.True(result[2] >= 40, "The ordering fields should stack on narrow screens.");
        await ExpectNoHorizontalOverflowAsync(page);

        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(page.Locator("#leaderboardOrderPanel")).ToBeHiddenAsync();
        var statusAfter = await ReadElementRectAsync(page, ".leaderboard-controls-status");
        var documentTopAfter = statusAfter.Top + await page.EvaluateAsync<double>("scrollY");
        Assert.True(Math.Abs(documentTopAfter - documentTopBefore) <= 1,
            "Closing the strip restores the board's document position, including when the homepage scrolls to its controls.");
    }

    [Theory]
    [InlineData("/leaderboard", 320)]
    [InlineData("/", 320)]
    [InlineData("/leaderboard", 768)]
    public async Task NativeSelections_KeepEveryCatalogLabelReadableAtEnlargedText(string path, int width)
    {
        // The catalog is shared by all athletes. Keep the real sort and render a small board for each label.
        const int rosterLimit = 6;
        var (context, page) = await OpenAsync(width, 844, true, path, rosterLimit);
        await using var _ = context;
        var visibleRows = page.Locator("#athleteLeaderboard tbody tr[data-athlete-name]:visible");
        Assert.InRange(await visibleRows.CountAsync(), 1, rosterLimit);
        await page.SetRootFontSizeAsync(200);
        await page.Locator("#leaderboardOrderToggle").ClickAsync();
        var primary = page.Locator("#leaderboardOrderPrimary");
        await Assertions.Expect(primary).ToHaveAccessibleNameAsync("Order by");
        var values = await primary.Locator("option").EvaluateAllAsync<string[]>("options => options.map(option => option.value)");
        Assert.Equal(LeaderboardOrdering.Fields.Select(field => field.Key).Order(), values.Order());
        // Measure each native selection alongside its rendered label without a round trip per option.
        var errors = await primary.EvaluateAsync<string[]>("""
            select => {
                const errors = [];
                for (const value of Array.from(select.options, option => option.value)) {
                    select.value = value;
                    select.dispatchEvent(new Event('change', { bubbles: true }));
                    const label = select.parentElement.querySelector('.order-selected-value');
                    const bounds = select.getBoundingClientRect();
                    const chevron = select.parentElement.querySelector('.order-select-chevron').getBoundingClientRect();
                    const range = document.createRange();
                    range.selectNodeContents(label);
                    if (select.value !== value || label.textContent !== select.selectedOptions[0].textContent ||
                        label.getAttribute('aria-hidden') !== 'true') errors.push(value + ' has the wrong label');
                    if ([...range.getClientRects()].some(r => r.width > 0 &&
                        (r.left < bounds.left - 1 || r.right > Math.min(chevron.left, bounds.right) + 1 ||
                         r.top < bounds.top - 1 || r.bottom > bounds.bottom + 1))) errors.push(value + ' is clipped');
                }
                return errors;
            }
            """);
        Assert.True(errors.Length == 0, $"{path} at {width}px: {string.Join(", ", errors)}");
        await ExpectNoHorizontalOverflowAsync(page);
    }

    [Theory]
    [InlineData("/", 390)]
    [InlineData("/leaderboard", 1440)]
    public async Task RankingArrows_VisitTheVisibleLabelsWithoutShiftingThem(string path, int width)
    {
        var (context, page) = await OpenAsync(width, 900, false, path);
        await using var _ = context;
        await page.Locator("#view-ultimate").FocusAsync();
        const string readLabels = """
            () => [...document.querySelectorAll('.leaderboard-view-switcher .view-badge')].map(label => {
                const range = document.createRange();
                range.selectNodeContents(label);
                return range.getBoundingClientRect().left;
            })
            """;
        var initial = await page.EvaluateAsync<double[]>(readLabels);
        Assert.Equal(4, initial.Length);
        foreach (var view in new[] { "bortz", "pheno", "crowd", "ultimate" })
        {
            await page.Keyboard.PressAsync("ArrowRight");
            var selected = page.Locator($"#view-{view}");
            await Assertions.Expect(selected).ToBeFocusedAsync();
            await Assertions.Expect(selected).ToBeCheckedAsync();
            var positions = await page.EvaluateAsync<double[]>(readLabels);
            Assert.Equal(initial.Length, positions.Length);
            for (var i = 0; i < initial.Length; i++)
                Assert.InRange(Math.Abs(positions[i] - initial[i]), 0, 1);
        }
    }

    private static async Task AssertKeyboardOrderAsync(IPage page)
    {
        await page.Locator("#view-ultimate").FocusAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.Locator("#athleteSearch")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.Locator("#group-flags")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.Locator("#leaderboardOrderToggle")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.Locator(".leaderboard-controls .sidebar-toggle")).ToBeFocusedAsync();
    }

    [Theory]
    [InlineData("/leaderboard", 844, 390)]
    [InlineData("/", 640, 240)]
    public async Task ShortLandscape_TabTraversalKeepsEveryNativeControlVisible(string path, int width, int height)
    {
        var (context, page) = await OpenAsync(width, height, false, path + "?sort=pheno&then=age");
        await using var _ = context;
        await page.EvaluateAsync("document.documentElement.style.fontSize = '200%'");
        await page.Locator("#leaderboardOrderToggle").ClickAsync();
        await page.Keyboard.PressAsync("Shift+Tab");

        async Task ExpectVisibleFocusAsync(string id)
        {
            var control = page.Locator("#" + id);
            await Assertions.Expect(control).ToBeFocusedAsync();
            await Assertions.Expect(control).ToBeInViewportAsync(new() { Ratio = 1 });
            var bounds = (await control.BoundingBoxAsync())!;
            var sticky = await page.EvaluateAsync<double>("parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--site-sticky-height')) || 0");
            Assert.True(bounds.Y >= sticky - 1, $"{id} begins at {bounds.Y}px behind the {sticky}px header.");
        }

        var sequence = new[]
        {
            "leaderboardOrderSwap", "leaderboardOrderPrimary", "leaderboardOrderDirection",
            "leaderboardOrderPrimaryClear", "leaderboardOrderSecondary", "leaderboardThenDirection",
            "leaderboardOrderSecondaryClear"
        };
        for (var i = 0; i < sequence.Length; i++)
        {
            await ExpectVisibleFocusAsync(sequence[i]);
            if (i + 1 < sequence.Length) await page.Keyboard.PressAsync("Tab");
        }
        await page.Keyboard.PressAsync("Escape");
        await ExpectVisibleFocusAsync("leaderboardOrderToggle");
    }

    [Theory]
    [InlineData("/", 844, 390, 100)]
    [InlineData("/leaderboard", 844, 390, 200)]
    [InlineData("/", 640, 320, 200)]
    public async Task ShortLandscape_OpeningTallStripKeepsNativeFocusBelowStickyHeader(string path, int width, int height, int textPercent)
    {
        var (context, page) = await OpenAsync(width, height, false, path);
        await using var _ = context;
        await page.EvaluateAsync("size => document.documentElement.style.fontSize = `${size}%`", textPercent);
        await page.Locator("#leaderboardOrderToggle").ClickAsync();
        var primary = page.Locator("#leaderboardOrderPrimary");
        await Assertions.Expect(primary).ToBeFocusedAsync();
        var position = await primary.EvaluateAsync<double[]>("""
            select => {
                const rect = select.getBoundingClientRect();
                const sticky = parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--site-sticky-height')) || 0;
                return [rect.top, rect.bottom, sticky, innerHeight];
            }
            """);
        Assert.True(position[0] >= position[2], $"Focused field begins at {position[0]}px behind the {position[2]}px header.");
        Assert.True(position[1] <= position[3], $"Focused field ends at {position[1]}px below the {position[3]}px viewport.");
        await page.Keyboard.PressAsync("Escape");
        var toggle = page.Locator("#leaderboardOrderToggle");
        await Assertions.Expect(toggle).ToBeFocusedAsync();
        var trigger = (await toggle.BoundingBoxAsync())!;
        Assert.True(trigger.Y >= position[2], $"Returned focus is at {trigger.Y}px behind the {position[2]}px header.");
        Assert.True(trigger.Y + trigger.Height <= height, "Returned focus must fit in the viewport.");
    }
}
