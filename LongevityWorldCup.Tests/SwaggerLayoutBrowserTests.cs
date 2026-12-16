using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadA)]
public sealed class SwaggerLayoutBrowserTests(
    PlaywrightBrowserFixture browserFixture,
    BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData(1440, 900, "light")]
    [InlineData(390, 844, "dark")]
    public async Task ApiDocsAreASitePageWithChaptersOfRowsInOneCard(int width, int height, string theme)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            ViewportSize = new() { Width = width, Height = height },
            ColorScheme = theme == "dark" ? ColorScheme.Dark : ColorScheme.Light,
            ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/swagger/index.html");
        await page.Locator("#model-PublicEventApiDocument").WaitForAsync();

        await Assertions.Expect(page.Locator("#lwc-site-header")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("footer.footer")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator(".swagger-ui .topbar")).ToBeHiddenAsync();
        Assert.EndsWith("/swagger/index.html", await page.Locator("link[rel=canonical]").GetAttributeAsync("href"));
        Assert.Equal(theme == "dark", await page.EvaluateAsync<bool>("document.documentElement.classList.contains('dark-mode')"));

        // [cover, toolbar, chapters and schemas inside the one card; operations touch; schemas touch; rows span their list;
        //  the title, servers and chapter heads share the card's inset].
        var layout = await page.EvaluateAsync<int[]>("""
            () => {
                const card = document.querySelector('.api-docs-document').getBoundingClientRect();
                const inside = e => { const r = e.getBoundingClientRect(); return r.left >= card.left - 1 && r.right <= card.right + 1 && r.top >= card.top - 1 && r.bottom <= card.bottom + 1; };
                const parts = ['.information-container', '.scheme-container', '.filter-container', '.opblock-tag-section', 'section.models'].flatMap(s => [...document.querySelectorAll(s)]);
                const contiguous = rows => rows.every((row, i) => i === 0 || Math.abs(row.getBoundingClientRect().top - rows[i - 1].getBoundingClientRect().bottom) <= 1.5);
                const spanList = rows => rows.every(row => { const r = row.getBoundingClientRect(), list = row.closest('.operation-tag-content, section.models .no-margin').getBoundingClientRect(); return Math.abs(r.left - list.left) <= 1.5 && Math.abs(r.right - list.right) <= 1.5; });
                const operations = [...document.querySelectorAll('.operation-tag-content')].map(list => [...list.querySelectorAll(':scope > span > .opblock')]);
                const schemas = [...document.querySelectorAll('section.models .model-container')];
                return [
                    parts.length >= 5 && parts.every(inside) ? 1 : 0,
                    operations.length >= 2 && operations.every(contiguous) ? 1 : 0,
                    schemas.length > 10 && contiguous(schemas) ? 1 : 0,
                    operations.every(spanList) && spanList(schemas) ? 1 : 0,
                    ['.servers select', '.opblock-tag', 'section.models h4'].every(s => [...document.querySelectorAll(s)].every(e => Math.abs(e.getBoundingClientRect().left - document.querySelector('.info .title').getBoundingClientRect().left) <= 1.5)) ? 1 : 0
                ];
            }
            """);
        Assert.Equal(new[] { 1, 1, 1, 1, 1 }, layout);
    }

    [Fact]
    public async Task DeepLinkOpensBelowTheStickyHeader()
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            ViewportSize = new() { Width = 390, Height = 844 },
            ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/swagger/index.html#/Events/listEvents");
        var operation = page.Locator("#operations-Events-listEvents.is-open");
        await operation.Locator(".renderedMarkdown table").WaitForAsync();
        await page.Locator("#site-sticky-header.visible").WaitForAsync();
        // Swagger scrolls its own wrapper over several frames.
        Assert.True(await operation.EvaluateAsync<bool>("""
            async operation => {
                let previous, stable = 0;
                for (let frame = 0; frame < 120 && stable < 3; frame++) {
                    await new Promise(requestAnimationFrame);
                    stable = scrollY === previous ? stable + 1 : 0;
                    previous = scrollY;
                }
                const method = operation.querySelector('.opblock-summary-method').getBoundingClientRect();
                return stable === 3 && method.top >= document.querySelector('#site-sticky-header').getBoundingClientRect().bottom
                    && method.bottom <= innerHeight;
            }
            """), "Opening an operation link should leave its method and path in view.");
    }

    [Fact]
    public async Task HistoryReturnsToTheLinkedOperationEvenAfterFilteringItOut()
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            ViewportSize = new() { Width = 390, Height = 844 }
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/swagger/index.html");
        var events = page.Locator("#operations-Events-listEvents");
        var flags = page.Locator("#operations-Data-listFlags");
        await events.Locator(".opblock-summary-control").ClickAsync();
        await flags.Locator(".opblock-summary-control").ClickAsync();
        await page.Locator(".operation-filter-input").FillAsync("data");
        await Assertions.Expect(events).ToBeHiddenAsync();

        await page.GoBackAsync();
        await Assertions.Expect(page).ToHaveURLAsync(App.BaseAddress + "swagger/index.html#/Events/listEvents");
        await Assertions.Expect(events.Locator(".opblock-body")).ToBeVisibleAsync();
        await Assertions.Expect(events.Locator(".opblock-summary-method")).ToBeInViewportAsync(new() { Ratio = 1 });

        await page.GoForwardAsync();
        await Assertions.Expect(page).ToHaveURLAsync(App.BaseAddress + "swagger/index.html#/Data/listFlags");
        await Assertions.Expect(flags.Locator(".opblock-summary-method")).ToBeInViewportAsync(new() { Ratio = 1 });
    }

    [Fact]
    public async Task CollapsingASectionTakesOneHistoryEntry()
    {
        await using var context = await Browser.NewContextAsync(new() { BaseURL = App.BaseAddress.ToString() });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/swagger/index.html");
        var events = page.Locator("#operations-Events-listEvents");
        var toggle = page.Locator("#operations-tag-Events .expand-operation");
        await events.Locator(".opblock-summary-control").ClickAsync();
        await toggle.PressAsync("Enter");
        await Assertions.Expect(events).ToBeHiddenAsync();

        await page.GoBackAsync();
        await Assertions.Expect(events.Locator(".opblock-body")).ToBeVisibleAsync();
        await page.GoForwardAsync();
        await Assertions.Expect(toggle).ToHaveAttributeAsync("aria-expanded", "false");
    }

    [Fact]
    public async Task FilteringAndExpandingDoNotRemeasureUnchangedControlsOnTouch()
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            ViewportSize = new() { Width = 390, Height = 844 },
            HasTouch = true,
            IsMobile = true,
            ReducedMotion = ReducedMotion.Reduce
        });
        await BrowserTestApp.RouteExternalResourcesAsync(context);
        var page = await context.NewPageAsync();
        await page.GotoAsync("/swagger/index.html");
        var schema = page.Locator("#model-PublicEventApiDocument .model-box-control").First;
        await schema.WaitForAsync();
        var filter = page.Locator(".operation-filter-input");
        await filter.FocusAsync();
        await schema.EvaluateAsync("""
            async button => {
                await document.fonts.ready;
                await new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)));
                const measure = button.getBoundingClientRect.bind(button);
                window.controlReads = 0;
                button.getBoundingClientRect = () => { window.controlReads++; return measure(); };
                const server = document.querySelector('.servers select');
                const rects = server.getClientRects.bind(server);
                server.getClientRects = () => { window.controlReads++; return rects(); };
            }
            """);
        await page.Keyboard.TypeAsync("events");
        await Assertions.Expect(page.Locator(".opblock")).ToHaveCountAsync(1);
        await Assertions.Expect(filter).ToBeFocusedAsync();
        var operation = page.Locator("#operations-Events-listEvents");
        await operation.Locator(".opblock-summary-control").TapAsync();
        await operation.Locator(".renderedMarkdown table").WaitForAsync();
        await page.EvaluateAsync("new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve)))");
        Assert.Equal(0, await page.EvaluateAsync<int>("window.controlReads"));
    }

    [Fact]
    public async Task AccessFactsAndResponseSchemaFitWithEnlargedPhoneText()
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            ViewportSize = new() { Width = 320, Height = 640 },
            ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/swagger/index.html");
        await page.AddStyleTagAsync(new() { Content = "html { font-size: 200%; }" });

        var facts = page.Locator(".info .description li");
        await facts.First.WaitForAsync();
        await page.EvaluateAsync("document.fonts.ready");
        Assert.Equal(3, await facts.CountAsync());
        Assert.True(await facts.EvaluateAllAsync<bool>("""
            facts => facts.every(fact => {
                const card = fact.closest('.info').getBoundingClientRect();
                const range = document.createRange();
                range.selectNodeContents(fact);
                return [...range.getClientRects()].every(r => r.left >= card.left && r.right <= card.right + 1);
            })
            """), "Each access fact should be readable inside the hero.");

        var server = page.Locator(".servers select");
        Assert.True(await page.EvaluateAsync<bool>("""
            () => [...document.querySelectorAll('.opblock-tag, section.models h4, .servers select')].every(e =>
                e.scrollWidth <= e.clientWidth + 1 && e.scrollHeight <= e.clientHeight + 1)
            """), "Chapter headings and the server must stay within their controls at double text size.");
        Assert.True(await server.EvaluateAsync<bool>("""
            select => {
                const style = getComputedStyle(select);
                const canvas = document.createElement('canvas').getContext('2d');
                canvas.font = style.font;
                const width = canvas.measureText(select.selectedOptions[0].textContent).width;
                const available = select.clientWidth - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight);
                const line = parseFloat(style.lineHeight);
                const height = select.clientHeight - parseFloat(style.paddingTop) - parseFloat(style.paddingBottom);
                return width <= available || (style.whiteSpace === 'normal' && height >= line * 2 - 1);
            }
            """), "The selected server should have enough space to display its address and description.");

        var path = page.Locator("#operations-Data-previewHypotheticalRank .opblock-summary-path a span");
        Assert.True(await path.EvaluateAsync<bool>("""
            label => {
                const segment = document.createRange();
                segment.selectNodeContents(label.firstChild);
                return segment.getClientRects().length === 1;
            }
            """), "The /api segment should fit on one line when the method badge and path reflow.");

        var operation = page.Locator("#operations-Data-calculatePhenoAge");
        await operation.Locator(".opblock-summary-control").ClickAsync();
        await operation.Locator(".responses-table table.model").First.WaitForAsync();
        Assert.True(await operation.Locator(".responses-inner").EvaluateAsync<bool>(
            "element => element.scrollWidth <= element.clientWidth + 1"),
            "The response schema should fit the phone without horizontal scrolling.");

        var model = page.Locator("#model-BortzAgeCalculationRequest");
        var title = model.Locator(".model-box-control").First;
        await title.ClickAsync();
        Assert.True(await title.Locator("> .model-toggle").IsVisibleAsync());
        var property = model.Locator("tr.property-row").First.GetByRole(AriaRole.Button, new() { Name = "[...]", Exact = true });
        await property.ClickAsync();
        Assert.True(await model.Locator("tr.property-row").First.Locator(".prop-type").IsVisibleAsync(),
            "A nested property should retain its disclosure label and expand to show its type.");
    }

    [Fact]
    public async Task EventReferenceTextIsReadableOnTheDarkOperationCard()
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            ViewportSize = new() { Width = 390, Height = 844 },
            ColorScheme = ColorScheme.Dark,
            ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/swagger/index.html");
        var operation = page.Locator("#operations-Events-listEvents");
        await operation.Locator(".opblock-summary-control").ClickAsync();
        var cells = operation.Locator(".renderedMarkdown tbody td");
        await cells.First.WaitForAsync();
        var ratios = await cells.EvaluateAllAsync<double[]>("""
            cells => {
                const luminance = color => color.match(/[\d.]+/g).slice(0, 3)
                    .map(n => Number(n) / 255)
                    .map(v => v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4)
                    .reduce((sum, v, i) => sum + v * [0.2126, 0.7152, 0.0722][i], 0);
                return cells.map(cell => {
                    let surface = cell;
                    while (getComputedStyle(surface).backgroundColor === 'rgba(0, 0, 0, 0)')
                        surface = surface.parentElement;
                    const bg = luminance(getComputedStyle(surface).backgroundColor);
                    const fg = luminance(getComputedStyle(cell).color);
                    return (Math.max(bg, fg) + 0.05) / (Math.min(bg, fg) + 0.05);
                });
            }
            """);
        Assert.All(ratios, ratio => Assert.True(ratio >= 4.5, $"Event reference text contrast was {ratio:F2}:1."));
    }

    [Theory]
    [InlineData(390)]
    [InlineData(1440)]
    public async Task KeyboardCanReachAVisibleCopyPathButton(int width)
    {
        await using var context = await Browser.NewContextAsync(new()
        {
            BaseURL = App.BaseAddress.ToString(),
            ViewportSize = new() { Width = width, Height = 844 },
            ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/swagger/index.html");
        var summary = page.Locator("#operations-Data-listFlags .opblock-summary");
        await summary.Locator(".opblock-summary-path a").FocusAsync();
        await page.Keyboard.PressAsync("Tab");

        var copy = summary.GetByRole(AriaRole.Button, new() { Name = "Copy path to clipboard" });
        Assert.True(await copy.EvaluateAsync<bool>("""
            button => {
                const box = button.getBoundingClientRect();
                const hit = document.elementFromPoint(box.left + box.width / 2, box.top + box.height / 2);
                return button === document.activeElement && button.matches(':focus-visible')
                    && getComputedStyle(button).outlineStyle !== 'none'
                    && box.width >= 24 && box.height >= 24 && button.contains(hit);
            }
            """), "Keyboard focus should land on a visible copy target independently of pointer hover.");
    }
}
