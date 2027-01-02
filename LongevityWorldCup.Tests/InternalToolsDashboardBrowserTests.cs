using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;

// The two internal tools (site statistics and the Social Post Manager) share one
// dashboard language: header strip cards, uppercase section titles, accent
// underline tabs, unclipped lists and full-width preview cards.
[Collection(BrowserTestCollections.WorkloadB)]
public sealed class InternalToolsDashboardBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    private const string Statistics = "/internal/site-statistics.html";
    private const string Designer = "/internal/custom-event-designer.html";

    [Fact]
    public async Task PublicDashboardShowsAggregatesWithoutOfferingEventExports()
    {
        await using var site = await BrowserTestApp.StartAsync(signedInToTools: false);
        foreach (var width in new[] { 390, 1440 })
        {
            await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, site, new()
            {
                ViewportSize = new() { Width = width, Height = 880 },
                ColorScheme = ColorScheme.Dark
            });
            var page = await context.NewPageAsync();
            await page.GotoAsync(Statistics + "?tab=Events");
            await Assertions.Expect(page.Locator("#trafficDailyChart")).ToBeVisibleAsync();
            await Assertions.Expect(page.Locator("#aiReferralReport")).ToBeVisibleAsync();
            await Assertions.Expect(page.Locator("#statsExport")).ToBeHiddenAsync();
            await Assertions.Expect(page.Locator("#statsDiagnostics")).ToBeHiddenAsync();
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
            await page.Locator("#statsAccess").ClickAsync();
            await Assertions.Expect(page.Locator("#statsSecret")).ToBeFocusedAsync();
            await page.Keyboard.PressAsync("Escape");
            await page.GotoAsync(Designer);
            await Assertions.Expect(page.Locator("#statsLogin")).ToBeVisibleAsync();
            await Assertions.Expect(page.Locator("#designerSecretInput")).ToHaveCountAsync(0);

            await page.SetExtraHTTPHeadersAsync(new Dictionary<string, string> { ["CF-IPCountry"] = "T1" });
            await page.GotoAsync(Statistics + "?tab=Events#designer");
            await Assertions.Expect(page.Locator("#trafficDailyChart")).ToBeVisibleAsync();
            await Assertions.Expect(page.Locator("#statsAccess")).ToBeHiddenAsync();
            await Assertions.Expect(page.Locator("#statsLogin")).ToBeHiddenAsync();
            await Assertions.Expect(page.Locator("#statsExport")).ToBeHiddenAsync();
        }
    }

    [Fact]
    public async Task Designer_OnlyTheLatestGenerationCanOfferAResultForCopying()
    {
        await using var context = await NewContextAsync(390, ColorScheme.Light);
        var page = await context.NewPageAsync();
        await page.GotoAsync(Designer);
        await page.EvaluateAsync("""
            () => {
                window.jobs = [];
                window.buildDesignerSecretHash = () => new Promise((resolve, reject) => jobs.push({ resolve, reject }));
            }
            """);
        await page.GetByText("Live test checklist").ClickAsync();
        var input = page.Locator("#designerSecretInput");
        var generate = page.Locator("#generateSecretHashBtn");
        var output = page.Locator("#secretHashOutput");
        async Task Start(string example)
        {
            await input.FillAsync(example);
            await generate.ClickAsync();
        }
        await Start("first");
        await input.ClearAsync();
        await page.EvaluateAsync("jobs[0].resolve('discarded')");
        await Assertions.Expect(output).ToBeHiddenAsync();
        await Assertions.Expect(page.Locator("#copySecretHashBtn")).ToBeDisabledAsync();
        await Start("second");
        await Start("third");
        await Start("fourth");
        await page.EvaluateAsync("jobs[1].resolve('old')");
        await Assertions.Expect(generate).ToBeDisabledAsync();
        await page.EvaluateAsync("jobs[3].resolve('current')");
        await page.EvaluateAsync("jobs[2].reject(new Error('earlier failure'))");
        await Assertions.Expect(output).ToHaveValueAsync("current");
        await Assertions.Expect(page.Locator("#copySecretHashBtn")).ToBeEnabledAsync();
        await Assertions.Expect(page.Locator("#secretHashState")).ToHaveTextAsync("Hash generated.");
    }

    [Fact]
    public async Task Designer_UndoAndRedoLinkKeepTheSurroundingDraftAndPreview()
    {
        await using var context = await NewContextAsync(1440, ColorScheme.Light);
        var page = await context.NewPageAsync();
        await page.GotoAsync(Designer);
        var editor = page.Locator("#contentInput");
        await editor.PressAsync("Control+a");
        await page.Keyboard.TypeAsync("Read results today");
        await editor.EvaluateAsync("field => field.setSelectionRange(5, 12)");
        await page.Locator("#insertLinkBtn").ClickAsync();
        const string linked = "Read [results](https://example.com/) today";
        Assert.Equal(linked, await editor.InputValueAsync());
        await page.Keyboard.PressAsync("Control+z");
        Assert.Equal("Read results today", await editor.InputValueAsync());
        var preview = page.Locator("#eventContentPreview");
        await Assertions.Expect(preview).ToHaveTextAsync("Read results today");
        await Assertions.Expect(preview.Locator("a")).ToHaveCountAsync(0);
        await page.Keyboard.PressAsync("Control+Shift+z");
        Assert.Equal(linked, await editor.InputValueAsync());
        await Assertions.Expect(preview.Locator("a")).ToHaveAttributeAsync("href", "https://example.com/");
    }

    [Fact]
    public async Task Designer_UndoMentionCompletionRecoversTheTypedQuery()
    {
        await using var context = await NewContextAsync(390, ColorScheme.Light);
        var page = await context.NewPageAsync();
        await page.RouteAsync("**/api/data/athletes", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = """[{"AthleteSlug":"team-ada","Name":"Ada"}]"""
        }));
        await page.GotoAsync(Designer);
        await page.WaitForFunctionAsync("() => athleteMentionIndex.has('team-ada')");
        var editor = page.Locator("#titleInput");
        await editor.FillAsync("Welcome ");
        await page.Locator("#insertMentionBtn").ClickAsync();
        await page.Keyboard.TypeAsync("team");
        await editor.PressAsync("Enter");
        Assert.Equal("Welcome [mention](team-ada)", await editor.InputValueAsync());
        await editor.PressAsync("Control+z");
        Assert.Equal("Welcome [mention](team)", await editor.InputValueAsync());
        await editor.PressAsync("Control+Shift+z");
        await Assertions.Expect(page.Locator("#eventTitlePreview")).ToHaveTextAsync("Welcome Ada");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Designer_LateDirectoryOnlyOffersMatchesForAnActiveMention(bool dismiss)
    {
        await using var context = await NewContextAsync(390, ColorScheme.Light);
        var page = await context.NewPageAsync();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync("**/api/data/athletes", async route =>
        {
            await release.Task;
            await route.FulfillAsync(new()
            {
                ContentType = "application/json",
                Body = """[{"AthleteSlug":"team-ada","Name":"Ada"},{"AthleteSlug":"team-ben","Name":"Ben"}]"""
            });
        });
        var editor = page.Locator("#contentInput");
        try
        {
            await page.GotoAsync(Designer, new() { WaitUntil = WaitUntilState.DOMContentLoaded });
            await page.Locator("#titleInput").FillAsync("Welcome [mention](team-a");
            await editor.FillAsync("Thanks [mention](team-b");
            if (dismiss) await editor.PressAsync("Escape");
        }
        finally { release.TrySetResult(); }

        if (dismiss)
        {
            await page.WaitForFunctionAsync("() => athleteMentionIndex.has('team-ben')");
            await Assertions.Expect(page.Locator("#mentionSuggestions")).ToBeHiddenAsync();
            return;
        }

        var option = page.Locator("#mentionSuggestions .mention-option");
        await Assertions.Expect(option).ToHaveAttributeAsync("data-slug", "team-ben");
        await editor.PressAsync("Enter");
        await Assertions.Expect(editor).ToHaveValueAsync("Thanks [mention](team-ben)");
        await Assertions.Expect(page.Locator("#eventContentPreview")).ToHaveTextAsync("Thanks Ben");
    }

    [Theory]
    [InlineData(390)]
    [InlineData(1440)]
    public async Task Designer_MentionKeepsTheDraftLineAboveTheKeyboard(int width)
    {
        await using var context = await NewContextAsync(width, ColorScheme.Dark);
        var page = await context.NewPageAsync();
        await page.RouteAsync("**/api/data/athletes", route => route.FulfillAsync(new()
        {
            Json = Enumerable.Range(1, 8).Select(i => new { AthleteSlug = $"team-{i}", Name = $"Athlete {i}" })
        }));
        await page.GotoAsync(Designer);
        var editor = page.Locator("#contentInput");
        await editor.FillAsync("Hello [mention](");
        var last = page.Locator("#mentionSuggestions .mention-option").Last;
        await last.WaitForAsync();
        await editor.PressAsync("ArrowUp");
        await PhonePopupBottomBrowserTests.SetKeyboardViewportAsync(page, 310);
        await PhonePopupBottomBrowserTests.SetKeyboardViewportAsync(page, 228, 70);
        await Assertions.Expect(editor).ToBeFocusedAsync();
        await Assertions.Expect(editor).ToHaveValueAsync("Hello [mention](");
        foreach (var item in new[] { editor, last })
            Assert.True(await item.EvaluateAsync<bool>("""
                e => {
                    const box = e.getBoundingClientRect();
                    return box.top >= visualViewport.offsetTop - 1
                        && box.bottom <= visualViewport.offsetTop + visualViewport.height + 1;
                }
                """), $"Keyboard covers {item}");
    }

    [Fact]
    public async Task Designer_MentionKeyboardSelectionLetsYouContinueWritingAndTabAway()
    {
        await using var context = await NewContextAsync(1440, ColorScheme.Light);
        var page = await context.NewPageAsync();
        await page.Clock.InstallAsync();
        await page.RouteAsync("**/api/data/athletes", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = """[{"AthleteSlug":"team-ada","Name":"Ada"},{"AthleteSlug":"team-ben","Name":"Ben"}]"""
        }));
        await page.GotoAsync(Designer);
        await page.WaitForFunctionAsync("() => athleteMentionIndex.has('team-ben')");
        await PauseBrowserClockAsync(page);

        var editor = page.Locator("#contentInput");
        var suggestions = page.Locator("#mentionSuggestions");
        await editor.FillAsync("Welcome ");
        await page.Locator("#insertMentionBtn").ClickAsync();
        await Assertions.Expect(suggestions).ToBeVisibleAsync();
        await page.Keyboard.TypeAsync("team");
        await Assertions.Expect(suggestions).ToBeVisibleAsync();
        await editor.PressAsync("Escape");
        await Assertions.Expect(suggestions).ToBeHiddenAsync();
        // A queued selection from the toolbar can arrive after dismissal.
        await editor.DispatchEventAsync("select");
        await Assertions.Expect(suggestions).ToBeHiddenAsync();

        await editor.PressAsync("-");
        // Deliver the toolbar's deferred blur after the editor has regained focus.
        await page.Clock.RunForAsync(1);
        await Assertions.Expect(suggestions).ToBeVisibleAsync();
        await editor.PressAsync("ArrowDown");
        await editor.PressAsync("Enter");
        await Assertions.Expect(suggestions).ToBeHiddenAsync();
        await page.Keyboard.TypeAsync("!");
        await editor.PressAsync("Tab");
        await Assertions.Expect(editor).Not.ToBeFocusedAsync();
        await Assertions.Expect(editor).ToHaveValueAsync("Welcome [mention](team-ben)!");
        await Assertions.Expect(page.Locator("#eventContentPreview")).ToHaveTextAsync("Welcome Ben!");

        // Insert a typed mention before the existing one without borrowing its closing parenthesis.
        await editor.FocusAsync();
        await editor.EvaluateAsync("field => field.setSelectionRange(8, 8)");
        await page.Keyboard.TypeAsync("[mention](team-a");
        await editor.PressAsync("Tab");
        await page.Keyboard.TypeAsync(" and ");
        Assert.Equal("Welcome [mention](team-ada) and [mention](team-ben)!", await editor.InputValueAsync());
        await Assertions.Expect(page.Locator("#eventContentPreview")).ToHaveTextAsync("Welcome Ada and Ben!");
    }

    [Theory]
    [InlineData(1440, ColorScheme.Light)]
    [InlineData(1440, ColorScheme.Dark)]
    [InlineData(390, ColorScheme.Dark)]
    public async Task Statistics_OverviewIsBuiltFromOneCardAndTabLanguage(int width, ColorScheme scheme)
    {
        await using var context = await NewContextAsync(width, scheme);
        var page = await context.NewPageAsync();
        await RouteDashboardAsync(page, DashboardPayload(diagnostics: false));
        await page.GotoAsync(Statistics);
        await page.Locator("#trafficDailyChart").WaitForAsync();

        var layout = await page.EvaluateAsync<JsonElement>(
            """
            () => {
                const css = (selector, pseudo) => getComputedStyle(document.querySelector(selector), pseudo || null);
                const cards = ['.stats-header', '.traffic-audience', '.traffic-outcomes', '.traffic-ranked-panel', '.traffic-disclosure']
                    .map(selector => css(selector));
                return {
                    cardRadii: cards.map(style => style.borderTopLeftRadius),
                    cardBorders: cards.map(style => style.borderTopWidth),
                    headings: [...document.querySelectorAll('.traffic-list-heading')].map(heading => getComputedStyle(heading).borderBottomWidth),
                    titleCase: [...document.querySelectorAll('.traffic-overview h2')].map(title => getComputedStyle(title).textTransform),
                    activeTabBackground: css('.stats-tabs > .stats-tab.active').backgroundColor,
                    activeTabUnderline: css('.stats-tabs > .stats-tab.active', '::after').backgroundColor,
                    busy: document.querySelector('.stats-page').getAttribute('aria-busy')
                };
            }
            """);

        Assert.All(layout.GetProperty("cardRadii").EnumerateArray(), radius => Assert.Equal("12px", radius.GetString()));
        Assert.All(layout.GetProperty("cardBorders").EnumerateArray(), border => Assert.Equal("1px", border.GetString()));
        Assert.NotEmpty(layout.GetProperty("headings").EnumerateArray());
        Assert.All(layout.GetProperty("headings").EnumerateArray(), border => Assert.Equal("1px", border.GetString()));
        Assert.All(layout.GetProperty("titleCase").EnumerateArray(), value => Assert.Equal("uppercase", value.GetString()));
        Assert.Equal("rgba(0, 0, 0, 0)", layout.GetProperty("activeTabBackground").GetString());
        Assert.Equal("rgb(107, 206, 192)", layout.GetProperty("activeTabUnderline").GetString());
        Assert.Equal("false", layout.GetProperty("busy").GetString());
        await FlowActionDockBrowserTests.ExpectNoHorizontalOverflowAsync(page);
    }

    [Theory]
    [InlineData(1440)]
    [InlineData(1024)]
    [InlineData(1180)]
    [InlineData(1181)]
    [InlineData(195)]
    [InlineData(160)]
    [InlineData(390)]
    public async Task Statistics_DiagnosticsListsAreReadableAndNeverClipped(int width)
    {
        await using var context = await NewContextAsync(width, ColorScheme.Dark);
        var page = await context.NewPageAsync();
        await RouteDashboardAsync(page, DashboardPayload(diagnostics: true));
        await page.GotoAsync(Statistics + "?tab=Onboarding%20Diagnostics");
        await page.Locator("#decisionBrief .decision-card").First.WaitForAsync();
        await page.Locator("#eventSamples .sample-row").First.WaitForAsync();

        var result = await page.EvaluateAsync<JsonElement>(
            """
            () => {
                const clipped = ['#decisionBrief', '#recommendedInvestigations', '#segmentComparisons', '#trendWatch']
                    .map(selector => document.querySelector(selector))
                    .filter(host => host.scrollHeight > host.clientHeight + 1)
                    .map(host => host.id);
                const rows = ['.sample-row', '.funnel-row', '.friction-row', '.metric-tile']
                    .map(selector => document.querySelector(selector))
                    .filter(Boolean)
                    .map(row => ({ name: row.className, align: getComputedStyle(row).textAlign, background: getComputedStyle(row).backgroundColor }));
                const fonts = [...document.querySelectorAll('.metric-label, .decision-gridline strong, .funnel-rate, .sample-meta, .friction-name span, .compact-table td, .compact-table th')]
                    .map(node => parseFloat(getComputedStyle(node).fontSize));
                const headers = [...document.querySelectorAll('.compact-table th')]
                    .map(th => ({ text: th.textContent, wraps: getComputedStyle(th).whiteSpace !== 'nowrap' && th.getBoundingClientRect().height > 30 }));
                return {
                    clipped,
                    rows,
                    smallestFont: Math.min(...fonts),
                    wrappedHeaders: headers.filter(header => header.wraps).map(header => header.text),
                    tablesScroll: [...document.querySelectorAll('.compact-table')].every(table => table.parentElement.classList.contains('table-scroll') && table.parentElement.tabIndex === 0),
                    rowOverflow: [...document.querySelectorAll('.trend-row, .segment-row, .funnel-row, .panel-meta')].filter(row => row.scrollWidth > row.clientWidth + 1).map(row => row.className)
                };
            }
            """);

        Assert.Empty(result.GetProperty("clipped").EnumerateArray());
        foreach (var row in result.GetProperty("rows").EnumerateArray())
        {
            Assert.Equal("left", row.GetProperty("align").GetString());
            // Button rows never fall back to the browser's light-grey button face.
            Assert.NotEqual("rgb(239, 239, 239)", row.GetProperty("background").GetString());
        }
        Assert.True(result.GetProperty("smallestFont").GetDouble() >= 12, $"Smallest diagnostics text is {result.GetProperty("smallestFont").GetDouble()}px.");
        Assert.Empty(result.GetProperty("rowOverflow").EnumerateArray());
        Assert.Empty(result.GetProperty("wrappedHeaders").EnumerateArray());
        Assert.True(result.GetProperty("tablesScroll").GetBoolean());
        await FlowActionDockBrowserTests.ExpectNoHorizontalOverflowAsync(page);
    }

    [Fact]
    public async Task Statistics_LoadingShowsSkeletonAndErrorsBecomeACallout()
    {
        await using var context = await NewContextAsync(1440, ColorScheme.Dark);
        var page = await context.NewPageAsync();
        var release = new TaskCompletionSource();
        await page.RouteAsync("**/api/site-statistics/dashboard**", async route =>
        {
            await release.Task;
            await route.FulfillAsync(new RouteFulfillOptions { Status = 500, ContentType = "application/json", Body = "{}" });
        });
        await page.GotoAsync(Statistics, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });

        await Assertions.Expect(page.Locator(".stats-page")).ToHaveAttributeAsync("aria-busy", "true");
        var skeleton = await page.Locator("#trafficOverview").EvaluateAsync<double>(
            "host => host.innerHTML === '' ? host.getBoundingClientRect().height : 0");
        Assert.True(skeleton >= 200, $"Loading overview reserved {skeleton}px.");

        release.SetResult();
        await Assertions.Expect(page.Locator("#statsStatus.error")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator(".stats-page")).ToHaveAttributeAsync("aria-busy", "false");
        var callout = await page.Locator("#statsStatus").EvaluateAsync<JsonElement>(
            "status => ({ stripe: getComputedStyle(status).borderLeftWidth, padding: parseFloat(getComputedStyle(status).paddingTop) })");
        Assert.Equal("4px", callout.GetProperty("stripe").GetString());
        Assert.True(callout.GetProperty("padding").GetDouble() >= 12);
    }

    [Fact]
    public async Task Designer_EditingBesidePreviewsRetainsControlsAndFocusAcrossBreakpoints()
    {
        await using var context = await NewContextAsync(1440, ColorScheme.Dark);
        await context.RouteAsync("**/api/**", route => route.FulfillAsync(new() { Status = 503 }));
        var page = await context.NewPageAsync();
        await page.SetViewportSizeAsync(1440, 900);
        await page.GotoAsync(Designer);
        var editor = page.Locator("#contentInput");
        await editor.FillAsync("Results");
        await page.Locator("#sendMastodon").CheckAsync();
        await editor.FocusAsync();
        await editor.PressAsync("End");
        await page.EvaluateAsync("window.scrollTo(0, document.documentElement.scrollHeight)");
        await Assertions.Expect(page.Locator("#postEventBtn")).ToBeInViewportAsync(new() { Ratio = 1 });
        var mastodon = page.Locator(".preview-block").Filter(new() { HasText = "Mastodon Preview" });
        var copy = await mastodon.Locator("button").ElementHandleAsync();
        await page.Keyboard.TypeAsync(" today");
        Assert.True(await copy.EvaluateAsync<bool>("button => button.isConnected"));
        await Assertions.Expect(mastodon.Locator(".x-text")).ToContainTextAsync("Results today");
        await editor.PressAsync("Shift+ArrowLeft");
        await page.SetViewportSizeAsync(1440, 390);
        await Assertions.Expect(editor).ToBeInViewportAsync(new() { Ratio = 1 });
        await page.SetViewportSizeAsync(844, 390);
        await PhoneKeyboardTapBrowserTests.AssertAboveKeyboardAsync(editor, height: 164);
        await page.SetViewportSizeAsync(390, 844);
        await Assertions.Expect(editor).ToBeFocusedAsync();
        await Assertions.Expect(editor).ToBeInViewportAsync(new() { Ratio = 1 });
        Assert.True(await editor.EvaluateAsync<bool>("e => e.value.slice(e.selectionStart, e.selectionEnd) === 'y'"));
        await copy.FocusAsync();
        await page.SetViewportSizeAsync(1440, 900);
        await Assertions.Expect(mastodon.Locator("button")).ToBeFocusedAsync();
    }

    [Fact]
    public async Task Designer_MentionChoicesStayReachableInAShortEditor()
    {
        await using var context = await NewContextAsync(1200, ColorScheme.Dark);
        await context.RouteAsync("**/api/custom-event-preview/**", route => route.FulfillAsync(new() { Status = 503 }));
        await context.RouteAsync("**/api/data/athletes", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = JsonSerializer.Serialize(Enumerable.Range(1, 8).Select(i => new { AthleteSlug = $"runner-{i}", Name = $"Runner {i}" }))
        }));
        var page = await context.NewPageAsync();
        await page.SetViewportSizeAsync(1200, 485);
        await page.GotoAsync(Designer);
        var editor = page.Locator("#contentInput");
        await editor.FillAsync("[mention](runner-");
        var active = page.Locator(".mention-option.is-active");
        await Assertions.Expect(active).ToHaveAttributeAsync("data-slug", "runner-1");
        var first = await active.ElementHandleAsync();
        await page.Keyboard.PressAsync("ArrowUp");
        await Assertions.Expect(active).ToHaveAttributeAsync("data-slug", "runner-8");
        Assert.True(await first.EvaluateAsync<bool>("option => option.isConnected"));
        Assert.True(await active.EvaluateAsync<bool>("""
            option => {
                const r = option.getBoundingClientRect();
                return option.contains(document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2));
            }
            """));
        await page.SetViewportSizeAsync(1200, 340);
        await Assertions.Expect(active).ToBeInViewportAsync(new() { Ratio = 0.99f });
        await Assertions.Expect(active).ToHaveAttributeAsync("data-slug", "runner-8");
        await Assertions.Expect(editor).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(editor).ToHaveValueAsync("[mention](runner-");
        await page.SetViewportSizeAsync(390, 844);
        var title = page.Locator("#titleInput");
        await title.FillAsync("[mention](runner-");
        await title.PressAsync("ArrowUp");
        await Assertions.Expect(active).ToHaveAttributeAsync("data-slug", "runner-8");
        await PhoneKeyboardTapBrowserTests.AssertAboveKeyboardAsync(title, active);
    }

    [Theory]
    [InlineData(1440, ColorScheme.Light)]
    [InlineData(1440, ColorScheme.Dark)]
    [InlineData(1024, ColorScheme.Dark)]
    public async Task Designer_PreviewsShareOneColumnWidthInOneCardLanguage(int width, ColorScheme scheme)
    {
        await using var context = await NewContextAsync(width, scheme);
        var page = await context.NewPageAsync();
        await page.GotoAsync(Designer);
        await page.Locator("#socialPreviewList .preview-block").First.WaitForAsync();

        var layout = await page.EvaluateAsync<JsonElement>(
            """
            () => {
                const blocks = [...document.querySelectorAll('.preview-block')].filter(block => block.offsetParent);
                const column = document.querySelector('.preview-stack').getBoundingClientRect().width;
                const chips = [...document.querySelectorAll('.check')].map(chip => Math.round(chip.getBoundingClientRect().width));
                const checked = getComputedStyle(document.querySelector('#sendWebpage').closest('.check')).backgroundColor;
                const unchecked = getComputedStyle(document.querySelector('#sendThreads').closest('.check')).backgroundColor;
                return {
                    widths: blocks.map(block => Math.round(block.getBoundingClientRect().width)),
                    column: Math.round(column),
                    chipSpread: Math.max(...chips) - Math.min(...chips),
                    checkedDiffers: checked !== unchecked,
                    titleCase: getComputedStyle(document.querySelector('.preview-title h2')).textTransform,
                    headerStrip: getComputedStyle(document.querySelector('.preview-title')).borderBottomWidth,
                    outputFont: getComputedStyle(document.querySelector('#commandOutput')).fontFamily,
                    bodyFont: getComputedStyle(document.body).fontFamily
                };
            }
            """);

        var column = layout.GetProperty("column").GetInt32();
        Assert.True(layout.GetProperty("widths").GetArrayLength() >= 3);
        Assert.All(layout.GetProperty("widths").EnumerateArray(), value => Assert.InRange(value.GetInt32(), column - 1, column + 1));
        Assert.True(layout.GetProperty("chipSpread").GetInt32() <= 1, "Destination chips should form an even grid.");
        Assert.True(layout.GetProperty("checkedDiffers").GetBoolean());
        Assert.Equal("uppercase", layout.GetProperty("titleCase").GetString());
        Assert.Equal("1px", layout.GetProperty("headerStrip").GetString());
        Assert.Contains("monospace", layout.GetProperty("outputFont").GetString());
        Assert.StartsWith("Roboto", layout.GetProperty("bodyFont").GetString()!.Trim('"'));
        await FlowActionDockBrowserTests.ExpectNoHorizontalOverflowAsync(page);
    }

    [Theory]
    [InlineData(390, ColorScheme.Light)]
    [InlineData(320, ColorScheme.Dark)]
    [InlineData(195, ColorScheme.Dark)]
    [InlineData(160, ColorScheme.Dark)]
    public async Task Designer_AllDestinationsFitPhonesInOneColumn(int width, ColorScheme scheme)
    {
        await using var context = await NewContextAsync(width, scheme);
        var page = await context.NewPageAsync();
        await page.GotoAsync(Designer);
        foreach (var id in new[] { "sendThreads", "sendFacebook", "sendMastodon", "sendNostr", "sendReddit", "sendBluesky", "sendWebPush", "sendInstagram" })
            await page.Locator("#" + id).CheckAsync();
        await page.Locator("#webPushPreview").WaitForAsync();

        await page.EvaluateAsync("window.scrollTo(0, 0)");
        Assert.True(await page.EvaluateAsync<bool>("""
            () => {
                const queue = document.querySelector('#postEventBtn').closest('section');
                const last = document.querySelector('.check:last-child').getBoundingClientRect();
                return queue.getBoundingClientRect().top >= last.bottom
                    && queue.previousElementSibling.contains(document.querySelector('.checks'))
                    && queue.scrollWidth <= queue.clientWidth;
            }
            """), "Direct Queue should follow the last channel without covering any switches.");

        var layout = await page.EvaluateAsync<JsonElement>(
            """
            () => {
                const editor = document.querySelector('.editor-panel').getBoundingClientRect();
                const blocks = [...document.querySelectorAll('.preview-block')].filter(block => block.offsetParent)
                    .map(block => block.getBoundingClientRect());
                return {
                    editorWidth: Math.round(editor.width),
                    blockWidths: blocks.map(rect => Math.round(rect.width)),
                    columns: getComputedStyle(document.querySelector('.checks')).gridTemplateColumns.split(' ').length
                };
            }
            """);

        var editorWidth = layout.GetProperty("editorWidth").GetInt32();
        Assert.All(layout.GetProperty("blockWidths").EnumerateArray(), value => Assert.InRange(value.GetInt32(), editorWidth - 1, editorWidth + 1));
        Assert.Equal(width <= 280 ? 1 : 2, layout.GetProperty("columns").GetInt32());
        await FlowActionDockBrowserTests.ExpectNoHorizontalOverflowAsync(page);
    }

    [Theory]
    [InlineData("Onboarding Diagnostics")]
    [InlineData("Challenge Diagnostics")]
    [InlineData("Source Quality")]
    [InlineData("Reliability Diagnostics")]
    [InlineData("Review Queue Diagnostics")]
    [InlineData("Public Event Diagnostics")]
    public async Task Statistics_DrilldownRetainsItsViewAndKeyboardFocus(string tab)
    {
        await using var context = await NewContextAsync(1181, ColorScheme.Dark);
        var page = await context.NewPageAsync();
        await RouteDashboardAsync(page, DashboardPayload(diagnostics: true));
        await page.GotoAsync(Statistics + "?tab=" + Uri.EscapeDataString(tab));
        await page.Locator("#primaryFunnel .funnel-row").First.WaitForAsync();
        var names = await page.Locator("#primaryFunnel .funnel-name").AllTextContentsAsync();
        var selectedName = names[1];
        await page.Locator("#primaryFunnel .funnel-row").Nth(1).FocusAsync();
        await page.Keyboard.PressAsync("Enter");
        Assert.Equal(names, await page.Locator("#primaryFunnel .funnel-name").AllTextContentsAsync());
        Assert.Equal(selectedName, await page.EvaluateAsync<string>("() => document.activeElement.querySelector('.funnel-name')?.textContent || ''"));
        if (tab == "Onboarding Diagnostics")
        {
            await page.GotoAsync(Statistics + "?tab=" + Uri.EscapeDataString(tab));
            var sample = page.Locator("#eventSamples .sample-row").Nth(1);
            await sample.WaitForAsync();
            var sampleText = await sample.TextContentAsync();
            await sample.FocusAsync();
            await page.Keyboard.PressAsync("Enter");
            Assert.Equal(sampleText, await page.EvaluateAsync<string>("() => document.activeElement.textContent"));
            await page.Locator("#flowSelectors .flow-card").Nth(1).FocusAsync();
            await page.Keyboard.PressAsync("Enter");
            Assert.Equal("bortz age", await page.EvaluateAsync<string>("() => document.activeElement.querySelector('strong')?.textContent || ''"));
        }
    }

    [Theory]
    [InlineData(390)]
    [InlineData(320)]
    public async Task Statistics_LargeCountsRemainReadableInsideTheirCards(int width)
    {
        await using var context = await NewContextAsync(width, ColorScheme.Dark);
        var page = await context.NewPageAsync();
        var payload = JsonNode.Parse(DashboardPayload(diagnostics: false))!;
        payload["trafficSummary"]!["totals"]!["sessions"] = int.MaxValue;
        payload["trafficSummary"]!["totals"]!["pageViews"] = int.MaxValue;
        var longLabel = string.Concat(Enumerable.Repeat("LongSyntheticRow", 20));
        payload["trafficSummary"]!["topPages"] = JsonSerializer.SerializeToNode(new[] { new { route = "/" + longLabel, sessions = int.MaxValue, pageViews = int.MaxValue } });
        payload["trafficSummary"]!["sources"] = JsonSerializer.SerializeToNode(new[] { new { label = longLabel, sessions = int.MaxValue, pageViews = int.MaxValue, events = int.MaxValue } });
        await RouteDashboardAsync(page, payload.ToJsonString());
        await page.GotoAsync(Statistics);
        await page.Locator("#trafficDailyChart").WaitForAsync();
        var escaped = await page.Locator(".traffic-metric, .traffic-ranked-row").EvaluateAllAsync<string[]>(
            """
            metrics => metrics.flatMap(metric => {
                const box = metric.getBoundingClientRect();
                return [...metric.children].flatMap(child => {
                    const range = document.createRange();
                    range.selectNodeContents(child);
                    return [...range.getClientRects()].some(rect => rect.left < box.left - 1 || rect.right > box.right + 1)
                        ? [child.textContent] : [];
                });
            })
            """);
        Assert.Empty(escaped);
        var count = await page.Locator(".traffic-metric > strong").First.TextContentAsync();
        Assert.Equal(int.MaxValue.ToString(CultureInfo.InvariantCulture), string.Concat(count!.Where(char.IsDigit)));
        await FlowActionDockBrowserTests.ExpectNoHorizontalOverflowAsync(page);
    }

    [Fact]
    public async Task Statistics_FunnelPreservesReachAndComparesAdjacentSessionCohorts()
    {
        await using var context = await NewContextAsync(1181, ColorScheme.Dark);
        var page = await context.NewPageAsync();
        var payload = JsonNode.Parse(DashboardPayload(diagnostics: false))!;
        var at = DateTime.UtcNow.AddHours(-1).ToString("O", CultureInfo.InvariantCulture);
        object Step(string name, string session) => Event(name, "challenge", session, "/longevitymaxxing", "viewed", at, "desktop", "direct");
        payload["events"] = JsonSerializer.SerializeToNode(new[]
        {
            Step("challenge_page_viewed", "S-a"), Step("challenge_page_viewed", "S-b"),
            Step("challenge_public_state_loaded", "S-b"), Step("challenge_public_state_loaded", "S-c"), Step("challenge_public_state_loaded", "S-d"),
            Step("challenge_signup_started", "S-a"),
            Step("challenge_scored_checkin_submitted", "S-returning")
        });
        await RouteDashboardAsync(page, payload.ToJsonString());
        await page.GotoAsync(Statistics + "?tab=Challenge%20Diagnostics");
        var rows = page.Locator("#primaryFunnel .funnel-row");
        await Assertions.Expect(rows.Nth(1).Locator(".funnel-number")).ToHaveTextAsync("3");
        await Assertions.Expect(rows.Nth(1).Locator(".funnel-rate")).ToHaveTextAsync("50%");
        await Assertions.Expect(rows.Nth(1).Locator(".funnel-drop")).ToHaveTextAsync("drop 1");
        await Assertions.Expect(rows.Nth(2).Locator(".funnel-number")).ToHaveTextAsync("0");
        await Assertions.Expect(rows.Nth(2).Locator(".funnel-drop")).ToHaveTextAsync("drop 3");
        await Assertions.Expect(rows.Nth(3).Locator(".funnel-rate")).ToHaveTextAsync("0%");
        await Assertions.Expect(rows.Nth(3).Locator(".funnel-drop")).ToHaveTextAsync("drop 0");
        Assert.Equal("100%", await rows.Nth(1).Locator(".funnel-fill").EvaluateAsync<string>("e => e.style.width"));
        Assert.Equal(0, await rows.Nth(2).Locator(".funnel-fill").EvaluateAsync<double>("e => e.getBoundingClientRect().width"));
        var geometry = await rows.Nth(1).EvaluateAsync<double[]>(
            """
            row => {
                const box = selector => row.querySelector(selector).getBoundingClientRect();
                const scale = box('.funnel-bar').width;
                return [box('.funnel-cohort').width / scale, box('.funnel-leak').width / scale,
                    box('.funnel-leak').top - box('.funnel-fill').bottom];
            }
            """);
        Assert.InRange(geometry[0], 0.66, 0.67);
        Assert.InRange(geometry[1], 0.33, 0.34);
        Assert.True(geometry[2] >= 0, "Returning sessions must not cover a lost session.");
        await page.EmulateMediaAsync(new() { ForcedColors = ForcedColors.Active });
        Assert.True(await rows.Nth(1).EvaluateAsync<bool>("""
            row => {
                const color = element => getComputedStyle(element).backgroundColor;
                const bars = ['.funnel-fill', '.funnel-cohort', '.funnel-leak'].map(s => color(row.querySelector(s)));
                const keys = ['.reach-key', '.cohort-key', '.drop-key'].map(s => color(document.querySelector(s)));
                return new Set(bars).size === 3 && bars.every((bar, i) => bar === keys[i] && bar !== 'rgba(0, 0, 0, 0)');
            }
            """), "In high contrast, reach, prior cohort and drop-off must remain visible and match the legend.");
        await rows.Nth(2).ClickAsync();
        await Assertions.Expect(page.Locator("#eventSamples")).ToHaveTextAsync("No event samples.");
        var widths = await page.Locator(".funnel-fill").EvaluateAllAsync<double[]>("fills => fills.map(e => parseFloat(e.style.width))");
        Assert.All(widths, value => Assert.True(double.IsFinite(value) && value >= 0 && value <= 100));
    }

    [Theory]
    [InlineData(1440)]
    [InlineData(390)]
    public async Task Statistics_InvestigationsCompareLossesAndOpenTheFullEvidenceBelowTheStickyBar(int width)
    {
        await using var context = await NewContextAsync(width, ColorScheme.Dark);
        var page = await context.NewPageAsync();
        var events = new List<object>();
        void Add(int session, string name, string flow) =>
            events.Add(Event(name, flow, $"s{session}", "/join", "", "2026-01-10T12:00:00Z", "mobile", "direct"));

        for (var i = 0; i < 5; i++)
        {
            Add(i, "onboarding_entry_viewed", "onboarding");
            if (i < 3) Add(i, "onboarding_clock_selected", "pheno");
            if (i < 4) Add(i, "calculator_result_generated", "pheno");
        }
        Add(0, "proof_flow_opened", "application");
        Add(0, "calculator_result_generated", "pheno");
        Add(9, "onboarding_clock_selected", "bortz");
        await RouteDashboardAsync(page, JsonSerializer.Serialize(new { events }));
        await page.GotoAsync(Statistics + "?tab=Onboarding+Diagnostics");
        var join = page.Locator(".investigation-row[data-insight='join-track']");
        var proof = page.Locator(".investigation-row[data-insight='calculator-proof']");
        await Assertions.Expect(join.Locator("em")).ToHaveTextAsync("2 of 5 sessions");
        await Assertions.Expect(proof.Locator("em")).ToHaveTextAsync("3 of 4 sessions");
        const string share = "meter => meter.firstElementChild.getBoundingClientRect().width / meter.getBoundingClientRect().width";
        Assert.Equal(2d / 3, await join.Locator(".investigation-meter").EvaluateAsync<double>(share), 3);
        Assert.Equal(1d, await proof.Locator(".investigation-meter").EvaluateAsync<double>(share), 3);

        await page.Locator(".decision-card[data-insight='join-track']").ClickAsync();
        await Assertions.Expect(page.Locator("#drilldownTitle")).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator("#eventSamples .sample-row")).ToHaveCountAsync(5);
        Assert.True(await page.EvaluateAsync<bool>("""
            () => {
                const bar = document.querySelector(innerWidth > 900 ? '.stats-header' : '#statsTabs');
                const top = document.querySelector('#drilldownPanel').getBoundingClientRect().top;
                return top >= bar.getBoundingClientRect().bottom && top < innerHeight / 2;
            }
            """));
    }

    [Fact]
    public async Task Statistics_HealthySignupsDoNotRequireFailureAndMissingRatesHaveNoMark()
    {
        await using var context = await NewContextAsync(390, ColorScheme.Dark);
        var page = await context.NewPageAsync();
        var events = (from i in Enumerable.Range(1, 4)
                      from name in new[] { "challenge_signup_succeeded", "challenge_practice_checkin_submitted" }
                      select Event(name, "challenge", $"s{i}", "/", "", "2026-01-10T12:00:00Z", "mobile", "direct"));
        var previousEvents = new[]
        {
            Event("challenge_signup_succeeded", "challenge", "a", "/", "", "2026-01-01T12:00:00Z", "mobile", "direct"),
            Event("calculator_started", "pheno", "b", "/", "", "2026-01-01T12:00:00Z", "mobile", "direct")
        };
        await RouteDashboardAsync(page, JsonSerializer.Serialize(new { events, previousEvents }));
        await page.GotoAsync(Statistics + "?tab=Onboarding+Diagnostics");
        await Assertions.Expect(page.Locator(".decision-card.calm")).ToBeVisibleAsync();
        var practice = page.Locator(".trend-row").Filter(new() { HasText = "Challenge signup to practice" });
        await Assertions.Expect(practice).ToContainTextAsync("+100 pp");
        Assert.True(await practice.EvaluateAsync<bool>("""
            row => {
                const rail = row.querySelector('.trend-track').getBoundingClientRect();
                const was = row.querySelector('.trend-was').getBoundingClientRect();
                const now = row.querySelector('.trend-now').getBoundingClientRect();
                return was.left >= rail.left && was.left < rail.left + 4 && now.right <= rail.right && now.right > rail.right - 4;
            }
            """));
        var previousOnly = page.Locator(".trend-row").Filter(new() { HasText = "Calculator result conversion" });
        await Assertions.Expect(previousOnly.Locator(".trend-was")).ToBeVisibleAsync();
        await Assertions.Expect(previousOnly.Locator(".trend-now")).ToHaveCountAsync(0);
        await Assertions.Expect(previousOnly).Not.ToContainTextAsync(" pp");
    }

    [Fact]
    public async Task Statistics_IdenticallyTitledDecisionsKeepTheirEvidenceAndFocusOnRefresh()
    {
        await using var context = await NewContextAsync(1181, ColorScheme.Dark);
        var page = await context.NewPageAsync();
        var payload = JsonNode.Parse(DashboardPayload(diagnostics: false))!;
        var at = DateTime.UtcNow.AddHours(-1).ToString("O", CultureInfo.InvariantCulture);
        var events = (from flow in new[] { "pheno", "bortz" }
                      from index in Enumerable.Range(1, 3)
                      select Event("calculator_validation_failed", flow, flow + index, "/calculator", "failed", at,
                          index == 1 ? "mobile" : "desktop", "direct")).ToArray();
        payload["events"] = JsonSerializer.SerializeToNode(events);
        var desktopPayload = payload.DeepClone();
        desktopPayload["events"] = JsonSerializer.SerializeToNode(events.Where((_, i) => i % 3 != 0));
        await page.RouteAsync("**/api/site-statistics/dashboard**", route => route.FulfillAsync(new()
        {
            ContentType = "application/json",
            Body = (route.Request.Url.Contains("device=desktop", StringComparison.Ordinal) ? desktopPayload : payload).ToJsonString()
        }));
        await page.GotoAsync(Statistics + "?tab=Onboarding%20Diagnostics");
        var decisions = page.Locator(".decision-card").Filter(new() { HasText = "repeats at" });
        await Assertions.Expect(decisions).ToHaveCountAsync(2);
        var pheno = decisions.Filter(new() { HasText = "pheno" });
        await pheno.FocusAsync();
        var pairedInvestigation = page.Locator(".investigation-row.is-paired");
        await Assertions.Expect(page.Locator(".is-paired")).ToHaveCountAsync(2);
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.NoPreference });
        await pheno.EvaluateAsync("""
            button => {
                window.savedDecision = button;
                window.rowReads = 0;
                const measure = button.getBoundingClientRect;
                button.getBoundingClientRect = function () {
                    window.rowReads++;
                    return measure.call(this);
                };
            }
            """);
        await page.Locator("#statsDevice").DispatchEventAsync("change");
        await Assertions.Expect(page.Locator(".stats-page")).ToHaveAttributeAsync("aria-busy", "false");
        Assert.Equal(0, await page.EvaluateAsync<int>("window.rowReads"));
        Assert.True(await pheno.EvaluateAsync<bool>("button => button === window.savedDecision && document.activeElement === button"));
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
        await pairedInvestigation.PressAsync("Enter");
        var samples = page.Locator("#eventSamples .sample-row");
        await Assertions.Expect(samples).ToHaveCountAsync(3);
        Assert.All(await samples.AllTextContentsAsync(), text => Assert.Contains("pheno", text));
        await Assertions.Expect(page.Locator("#drilldownTitle")).ToBeFocusedAsync();
        await page.Locator("#eventSamples [data-session='pheno1']").ClickAsync();
        await page.Locator("#statsDevice").SelectOptionAsync("desktop");
        await Assertions.Expect(samples).ToHaveCountAsync(2);
        await Assertions.Expect(page.Locator("#sessionTimeline h3")).ToHaveTextAsync(new System.Text.RegularExpressions.Regex("^Session pheno[23]$"));
        await decisions.Filter(new() { HasText = "bortz" }).ClickAsync();
        Assert.All(await samples.AllTextContentsAsync(), text => Assert.Contains("bortz", text));
    }

    [Fact]
    public async Task Designer_PushPreviewRendersItsIconWithoutAnExternalFont()
    {
        await using var context = await NewContextAsync(390, ColorScheme.Dark);
        var page = await context.NewPageAsync();
        await page.GotoAsync(Designer);
        await page.Locator("#sendWebPush").CheckAsync();
        var icon = page.Locator("#webPushPreview svg.push-preview-icon");
        await Assertions.Expect(icon).ToBeVisibleAsync();
        var bounds = await icon.BoundingBoxAsync();
        Assert.NotNull(bounds);
        Assert.True(bounds.Width >= 22 && bounds.Height >= 22);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Statistics_DeferredOldViewCannotCompleteANewerFilterRequest(bool cachedDiagnostics)
    {
        await using var context = await NewContextAsync(1440, ColorScheme.Dark);
        var page = await context.NewPageAsync();
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.NoPreference });
        var release = new TaskCompletionSource();
        var newerRequested = new TaskCompletionSource();
        await page.RouteAsync("**/api/site-statistics/dashboard**", async route =>
        {
            if (route.Request.Url.Contains("range=30d", StringComparison.Ordinal))
            {
                newerRequested.TrySetResult();
                await release.Task;
            }
            await route.FulfillAsync(new() { ContentType = "application/json", Body = DashboardPayload(diagnostics: true) });
        });
        try
        {
            await page.GotoAsync(Statistics + (cachedDiagnostics ? "?tab=Onboarding%20Diagnostics" : ""));
            await Assertions.Expect(page.Locator(".stats-page")).ToHaveAttributeAsync("aria-busy", "false");
            await page.EvaluateAsync("""
                () => {
                    window.deferredStatisticsPaints = [];
                    document.startViewTransition = paint => {
                        window.deferredStatisticsPaints.push(paint);
                        return { finished: Promise.resolve(), skipTransition() {} };
                    };
                }
                """);
            if (!cachedDiagnostics) await page.Locator("#statsDiagnostics > summary").ClickAsync();
            await page.GetByRole(AriaRole.Button, new() { Name = cachedDiagnostics ? "Overview" : "Onboarding Diagnostics", Exact = true }).ClickAsync();
            await page.WaitForFunctionAsync("() => window.deferredStatisticsPaints.length === 1");
            await page.Locator("#statsRange").SelectOptionAsync("30d");
            await newerRequested.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await page.EvaluateAsync("window.deferredStatisticsPaints.shift()()");
            await Assertions.Expect(page.Locator(".stats-page")).ToHaveAttributeAsync("aria-busy", "true");
            await Assertions.Expect(page.Locator("#statsExport")).ToBeDisabledAsync();
            await Assertions.Expect(page.Locator("#statsStatus")).ToHaveTextAsync("Loading redacted analytics...");
            release.TrySetResult();
            await page.WaitForFunctionAsync("() => window.deferredStatisticsPaints.length === 1 || document.querySelector('.stats-page').getAttribute('aria-busy') === 'false'");
            await page.EvaluateAsync("() => window.deferredStatisticsPaints.shift()?.()");
            await Assertions.Expect(page.Locator(".stats-page")).ToHaveAttributeAsync("aria-busy", "false");
            await Assertions.Expect(page.Locator("#statsExport")).ToBeEnabledAsync();
            await Assertions.Expect(page.Locator("#statsStatus")).ToContainTextAsync(cachedDiagnostics ? "Updated" : "Complete Last 30 days diagnostic windows loaded");
        }
        finally { release.TrySetResult(); }
    }

    [Theory]
    [InlineData("hu-HU")]
    [InlineData("de-DE")]
    public async Task Statistics_CountOverlayKeepsThousandsInEveryBrowserLocale(string locale)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(), Locale = locale,
            ViewportSize = new() { Width = 1440, Height = 900 }
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        var payload = JsonNode.Parse(DashboardPayload(diagnostics: false))!;
        payload["trafficSummary"]!["totals"]!["sessions"] = 22100;
        await RouteDashboardAsync(page, payload.ToJsonString());
        await page.GotoAsync(Statistics);
        var figure = page.Locator(".traffic-metric strong").First;
        await Assertions.Expect(figure).ToHaveTextAsync("22,100");
        var count = await figure.EvaluateAsync<string>("e => { window.LwcCharts.count(e, 22000); return e.dataset.lwcCount; }");
        Assert.Equal("22,000", count);
        await Assertions.Expect(figure).ToHaveTextAsync("22,100");
    }

    [Theory]
    [InlineData(390)]
    [InlineData(195)]
    public async Task Statistics_NarrowTabsStayAvailableAndIndicatorFollowsWrappedTarget(int width)
    {
        await using var context = await NewContextAsync(width, ColorScheme.Dark);
        var page = await context.NewPageAsync();
        await RouteDashboardAsync(page, DashboardPayload(diagnostics: true));
        await page.GotoAsync(Statistics + "?tab=Onboarding%20Diagnostics");
        await Assertions.Expect(page.Locator(".stats-page")).ToHaveAttributeAsync("aria-busy", "false");
        await page.EvaluateAsync("scrollTo(0, 700)");
        await page.WaitForFunctionAsync("() => getComputedStyle(document.querySelector('#statsTabs')).position === 'sticky'");
        var position = await page.Locator("#statsTabs").EvaluateAsync<JsonElement>("""
            e => {
                const host = e.getBoundingClientRect();
                const target = e.querySelector('summary').getBoundingClientRect();
                return { top: host.top, indicator: parseFloat(getComputedStyle(e, '::after').top), target: target.bottom - host.top };
            }
            """);
        Assert.InRange(position.GetProperty("top").GetDouble(), -1, 1);
        Assert.InRange(position.GetProperty("target").GetDouble() - position.GetProperty("indicator").GetDouble(), 2, 6);
        await FlowActionDockBrowserTests.ExpectNoHorizontalOverflowAsync(page);
    }

    [Fact]
    public async Task Statistics_ReducedMotionCancelsAnActiveDayAnimation()
    {
        await using var context = await NewContextAsync(1440, ColorScheme.Dark);
        var page = await context.NewPageAsync();
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.NoPreference });
        await RouteDashboardAsync(page, DashboardPayload(diagnostics: false));
        await page.GotoAsync(Statistics);
        await page.Locator("#trafficDailyChart").WaitForAsync();
        await Assertions.Expect(page.Locator("#trafficOverview")).ToHaveCSSAsync("opacity", "1");
        await page.EvaluateAsync("""
            () => {
                const day = document.querySelector('#trafficDay');
                day.selectedIndex = 0;
                day.dispatchEvent(new Event('change'));
                window.dayAnimation = document.querySelector('#trafficDayDetail').getAnimations()[0];
                window.dayAnimation.pause();
            }
            """);
        await page.EmulateMediaAsync(new() { ReducedMotion = ReducedMotion.Reduce });
        await page.WaitForFunctionAsync("() => window.dayAnimation.playState === 'idle'");
        await Assertions.Expect(page.Locator("#trafficOverview")).ToHaveCSSAsync("transition-property", "none");
        await page.Locator("#statsRange").SelectOptionAsync("30d");
        await Assertions.Expect(page.Locator(".stats-page")).ToHaveAttributeAsync("aria-busy", "false");
        Assert.Empty(await page.EvaluateAsync<string[]>("() => document.querySelector('#trafficOverview').getAnimations({ subtree: true }).map(a => JSON.stringify({ state: a.playState, name: a.animationName, property: a.transitionProperty, target: a.effect.target.outerHTML.slice(0, 200) }))"));
    }

    [Fact]
    public async Task Statistics_EnlargedTextKeepsFiltersAndFiguresReadable()
    {
        await using var context = await NewContextAsync(390, ColorScheme.Dark);
        var page = await context.NewPageAsync();
        var payload = JsonNode.Parse(DashboardPayload(diagnostics: false))!;
        payload["trafficSummary"]!["totals"]!["sessions"] = 22100;
        payload["trafficSummary"]!["totals"]!["pageViews"] = 44200;
        await RouteDashboardAsync(page, payload.ToJsonString());
        await page.GotoAsync(Statistics);
        await Assertions.Expect(page.Locator(".stats-page")).ToHaveAttributeAsync("aria-busy", "false");
        await page.AddStyleTagAsync(new() { Content = ".stats-controls, .traffic-metrics { font-size: 21px; } .traffic-metric > strong { font-size: 48px; }" });
        await page.Locator("#statsSource").SelectOptionAsync("ai");
        await Assertions.Expect(page.Locator(".stats-page")).ToHaveAttributeAsync("aria-busy", "false");
        var clipped = await page.EvaluateAsync<string[]>("""
            () => {
                const canvas = document.createElement('canvas').getContext('2d');
                return [...document.querySelectorAll('.stats-controls select')].filter(select => {
                    const style = getComputedStyle(select);
                    canvas.font = style.font;
                    const text = select.selectedOptions[0].textContent;
                    return canvas.measureText(text).width > select.clientWidth - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight) + 1;
                }).map(select => select.id);
            }
            """);
        Assert.Empty(clipped);
        var wrappedFigures = await page.EvaluateAsync<string[]>("""
            () => [...document.querySelectorAll(".traffic-metric > strong")].flatMap(e => {
                const range = document.createRange();
                range.selectNodeContents(e);
                const rects = [...range.getClientRects()].map(rect => rect.toJSON());
                if (rects.length === 1) return [];
                const grid = e.closest('.traffic-metrics');
                const style = getComputedStyle(e);
                return [JSON.stringify({
                    text: e.textContent, rects, figure: e.getBoundingClientRect().toJSON(),
                    grid: grid.getBoundingClientRect().toJSON(),
                    columns: getComputedStyle(grid).gridTemplateColumns,
                    gridFont: getComputedStyle(grid).fontSize, font: style.font,
                    visibility: style.visibility, fonts: document.fonts.status,
                    busy: document.querySelector('.stats-page').getAttribute('aria-busy'),
                    viewport: [innerWidth, innerHeight]
                })];
            })
            """);
        Assert.Empty(wrappedFigures);
        await FlowActionDockBrowserTests.ExpectNoHorizontalOverflowAsync(page);
    }

    [Fact]
    public async Task Statistics_CondensingTheHeaderKeepsTheReadingPosition()
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1440, Height = 980 },
            ReducedMotion = ReducedMotion.NoPreference
        });
        var page = await context.NewPageAsync();
        await RouteDashboardAsync(page, DashboardPayload(diagnostics: false));
        await page.GotoAsync(Statistics);
        await Assertions.Expect(page.Locator(".stats-page")).ToHaveAttributeAsync("aria-busy", "false");
        await WaitForFiniteAnimationsAsync(page);

        // Changing the header's height must not move a click target between press and release.
        Task<double> ContentTopAsync() => page.Locator("#statsTabs").EvaluateAsync<double>(
            "tabs => tabs.getBoundingClientRect().top + scrollY");
        var contentTop = await ContentTopAsync();
        await page.EvaluateAsync("scrollTo({ top: 48, behavior: 'instant' })");
        var header = page.Locator(".stats-header");
        await Assertions.Expect(header).ToHaveAttributeAsync("data-condensed", "");
        await WaitForFiniteAnimationsAsync(page, ".stats-header, .stats-header *");
        Assert.Equal(48, await page.EvaluateAsync<int>("scrollY"));
        await Assertions.Expect(header).ToHaveAttributeAsync("data-condensed", "");
        Assert.Equal(contentTop, await ContentTopAsync());

        await page.EvaluateAsync("scrollTo({ top: 0, behavior: 'instant' })");
        await Assertions.Expect(header).Not.ToHaveAttributeAsync("data-condensed", "");
        await WaitForFiniteAnimationsAsync(page, ".stats-header, .stats-header *");
        Assert.Equal(contentTop, await ContentTopAsync());
    }

    [Fact]
    public async Task Statistics_CondensedHeaderKeepsTabletTouchTargets()
    {
        await using var context = await AestheticSystemBrowserTests.NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 1024, Height = 768 },
            HasTouch = true, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await RouteDashboardAsync(page, DashboardPayload(diagnostics: false));
        await page.GotoAsync(Statistics);
        await Assertions.Expect(page.Locator(".stats-page")).ToHaveAttributeAsync("aria-busy", "false");
        await page.EvaluateAsync("scrollTo(0, 650)");
        await Assertions.Expect(page.Locator(".stats-header")).ToHaveAttributeAsync("data-condensed", "");
        var heights = await page.Locator(".stats-controls select, .stats-controls button").EvaluateAllAsync<double[]>(
            "elements => elements.map(e => e.getBoundingClientRect().height)");
        Assert.All(heights, height => Assert.True(height >= 44, $"Touch target is only {height}px tall."));
    }

    private Task<IBrowserContext> NewContextAsync(int width, ColorScheme scheme)
        => AestheticSystemBrowserTests.NewContextAsync(Browser, App, new BrowserNewContextOptions
        {
            ViewportSize = new ViewportSize { Width = width, Height = width < 768 ? 844 : 900 },
            ColorScheme = scheme,
            ReducedMotion = ReducedMotion.Reduce,
            TimezoneId = "UTC"
        });

    private static Task RouteDashboardAsync(IPage page, string payload)
        => page.RouteAsync("**/api/site-statistics/dashboard**", route => route.FulfillAsync(new RouteFulfillOptions
        {
            ContentType = "application/json",
            Body = payload
        }));

    private static string DashboardPayload(bool diagnostics)
    {
        var now = DateTime.UtcNow;
        string At(double hoursAgo) => now.AddHours(-hoursAgo).ToString("O", CultureInfo.InvariantCulture);
        var events = new List<object>();
        var previous = new List<object>();
        if (diagnostics)
        {
            for (var i = 0; i < 36; i++)
            {
                var session = $"S-{i:X8}";
                var device = i % 3 == 0 ? "mobile" : "desktop";
                var source = i % 4 == 0 ? "search" : i % 5 == 0 ? "social" : "direct";
                events.Add(Event("onboarding_entry_viewed", "onboarding", session, "/join", "viewed", At(i + 1), device, source));
                if (i % 2 == 0) events.Add(Event("onboarding_clock_selected", "pheno", session, "/join", "selected", At(i + .9), device, source));
                if (i % 3 != 2) events.Add(Event("calculator_started", "pheno", session, "/pheno-age", "started", At(i + .8), device, source));
                if (i % 4 == 1) events.Add(Event("calculator_result_generated", "pheno", session, "/pheno-age", "succeeded", At(i + .7), device, source));
                if (i % 6 == 0) events.Add(Event("client_error_observed", "site", session, "/pheno-age", "failed", At(i + .6), device, source, "TypeError: an unusually long client error message"));
                if (i % 9 == 0) events.Add(Event("proof_flow_opened", "application", session, "/apply", "opened", At(i + .5), device, source));
                if (i < 20) previous.Add(Event("onboarding_entry_viewed", "onboarding", "P" + session, "/join", "viewed", At(24 * 8 + i), device, source));
                if (i < 20 && i % 2 == 0) previous.Add(Event("calculator_started", "pheno", "P" + session, "/pheno-age", "started", At(24 * 8 + i - .5), device, source));
            }
        }

        var daily = Enumerable.Range(0, 8).Select(day => new
        {
            day = now.Date.AddDays(day - 7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            sessions = 20 + day * 7, pageViews = 34 + day * 9, events = 90 + day * 11, successSessions = day % 3, successActions = day % 4
        });
        return JsonSerializer.Serialize(new
        {
            generatedAtUtc = At(0),
            filters = new { range = "7d", flow = "all", device = "all", source = "all", fromUtc = At(24 * 7), toUtc = At(0), previousFromUtc = At(24 * 14), previousToUtc = At(24 * 7), limit = 5000 },
            trafficSummary = new
            {
                totals = new { sessions = 420, pageViews = 690, events = 1800 },
                previousTotals = new { sessions = 300, pageViews = 512, events = 1300 },
                cleanTotals = new { sessions = 412, pageViews = 660, events = 1750 },
                quality = new { rawSessions = 420, cleanSessions = 412, noisySessions = 8, topSessionEvents = 60, topSessionShare = .03, repeatedPageViewSessions = 5, pageViewDominantSessions = 3, noisyPageViews = 30, noisyPageViewShare = .04 },
                daily,
                topPages = new[] { new { route = "/", sessions = 200, pageViews = 260 }, new { route = "/leaderboard", sessions = 120, pageViews = 150 }, new { route = "/join", sessions = 60, pageViews = 80 }, new { route = "/pheno-age", sessions = 40, pageViews = 52 }, new { route = "/apply", sessions = 12, pageViews = 16 } },
                sources = new[] { new { label = "direct", sessions = 240, pageViews = 380, events = 900 }, new { label = "search", sessions = 90, pageViews = 150, events = 400 }, new { label = "social", sessions = 50, pageViews = 90, events = 300 }, new { label = "referral", sessions = 30, pageViews = 50, events = 150 }, new { label = "email", sessions = 10, pageViews = 20, events = 50 } },
                referrers = new[] { new { label = "www.google.com", sessions = 80, pageViews = 140, events = 380 } },
                devices = new[] { new { label = "desktop", sessions = 300, pageViews = 500, events = 1300 }, new { label = "mobile", sessions = 120, pageViews = 190, events = 500 } },
                browsers = new[] { new { label = "Chrome", sessions = 300, pageViews = 500, events = 1300 } },
                outcomes = new { sessions = 40, actions = 52, newApplications = 4, challengeSignups = 3, calculatorResults = 30, resultUploads = 2, profileEdits = 1, unknownSubmissions = 0 }
            },
            events,
            previousEvents = previous,
            eventsPage = new { hasMore = false, nextCursor = (string?)null },
            previousEventsPage = new { hasMore = false, nextCursor = (string?)null }
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }

    private static object Event(string eventName, string flow, string session, string route, string outcome, string at, string device, string source, string? errorCode = null)
        => new
        {
            occurredAtUtc = at,
            sessionHash = session,
            actorHash = (string?)null,
            eventName,
            flow,
            route,
            component = flow == "site" ? "client" : "calculator",
            step = (string?)null,
            outcome,
            errorCode,
            durationMs = (long?)null,
            deviceClass = device,
            browserFamily = "Chromium",
            referrerDomain = source == "search" ? "www.google.com" : null,
            source,
            landingRoute = "/join",
            firstReferrerDomain = source == "search" ? "www.google.com" : null,
            firstSource = source,
            firstCampaign = (string?)null,
            firstUtmSource = (string?)null,
            firstUtmMedium = (string?)null,
            firstUtmCampaign = (string?)null,
            firstUtmTerm = (string?)null,
            firstUtmContent = (string?)null,
            metadata = new Dictionary<string, string>()
        };
}
