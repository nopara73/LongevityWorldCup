using LongevityWorldCup.Website.ChatGpt;
using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed class WorldCupCardNavigationBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Fact]
    public async Task ViewButtons_KeepFocusThroughDelayedResultsAndRetries()
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, IsMobile = true, HasTouch = true
        });
        var (page, card) = await OpenStandingsAsync(context);
        var views = card.Locator("nav button");
        var pheno = views.Nth(1);
        var bortz = views.Nth(2);
        await views.First.FocusAsync();
        await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.DownAsync("Enter");
        await page.WaitForFunctionAsync("() => calls.length === 1");
        await Assertions.Expect(pheno).ToBeFocusedAsync();
        await Assertions.Expect(pheno).ToBeDisabledAsync();
        await page.EvaluateAsync("() => reply(0)");
        await Assertions.Expect(pheno).ToHaveAttributeAsync("aria-pressed", "true");
        await Assertions.Expect(pheno).ToBeFocusedAsync();
        await page.Keyboard.DownAsync("Enter");
        await page.Keyboard.UpAsync("Enter");
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(bortz).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Space");
        await page.WaitForFunctionAsync("() => calls.length >= 2");
        Assert.Equal(new[] { "pheno", "bortz" },
            await page.EvaluateAsync<string[]>("() => calls.map(c => c.params.arguments.view)"));
        await page.EvaluateAsync("() => reply(1, true)");
        await card.GetByRole(AriaRole.Alert).WaitForAsync();
        await Assertions.Expect(bortz).ToBeEnabledAsync();
        await Assertions.Expect(bortz).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Enter");
        await page.WaitForFunctionAsync("() => calls.length === 3");
        await page.Keyboard.PressAsync("Shift+Tab");
        await page.EvaluateAsync("() => reply(2)");
        await Assertions.Expect(bortz).ToHaveAttributeAsync("aria-pressed", "true");
        await Assertions.Expect(pheno).ToBeFocusedAsync();
    }

    [Fact]
    public async Task Paging_ContinuesAtTheFirstNewRowWithoutOpeningItsProfile()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var (page, card) = await OpenStandingsAsync(context);
        var rows = card.Locator("article a");
        await rows.Last.FocusAsync();
        await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.DownAsync("Enter");
        await Assertions.Expect(card.GetByText("Sample 6", new() { Exact = true })).ToBeFocusedAsync();
        await page.Keyboard.DownAsync("Enter");
        await page.Keyboard.UpAsync("Enter");
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(card.GetByText("Sample 7", new() { Exact = true })).ToBeFocusedAsync();

        await rows.Last.FocusAsync();
        await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.PressAsync("Enter");
        await page.WaitForFunctionAsync("() => calls.length === 1");
        await page.EvaluateAsync("() => reply(0)");
        await Assertions.Expect(card.GetByText("Sample 11", new() { Exact = true })).ToBeFocusedAsync();
        await card.GetByText("Previous").PressAsync("Enter");
        await page.WaitForFunctionAsync("() => calls.length === 2");
        await page.EvaluateAsync("() => reply(1)");
        await Assertions.Expect(card.GetByText("Sample 1", new() { Exact = true })).ToBeFocusedAsync();
        Assert.False(await page.EvaluateAsync<bool>("() => opened"));
    }

    [Fact]
    public async Task Preview_ReturnsTheKeyboardToItsClockWithTheDrawIntact()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var (page, card) = await OpenStandingsAsync(context);
        await page.EvaluateAsync("""
            () => send({method:"ui/notifications/tool-result", params:{structuredContent:{kind:"calculator"}}})
            """);
        const string draw = "Age 42 years\nAlbumin 44 g/L\nCreatinine 77 µmol/L\nGlucose 5 mmol/L\nCRP 0.1 mg/dL\n"
            + "Lymphocytes 30 %\nWBC 6 10⁹/L\nMCV 90 fL\nRDW 13 %\nALP 61 U/L";
        await card.Locator("textarea").FillAsync(draw);
        await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.PressAsync("Enter");
        var preview = card.GetByText("Preview rank");
        await preview.PressAsync("Enter");
        await page.WaitForFunctionAsync("() => calls.length === 1");
        Assert.Equal("clock,difference", await page.EvaluateAsync<string>("() => Object.keys(calls[0].params.arguments).sort().join()"));
        await page.EvaluateAsync("""
            () => send({id:calls[0].id, result:{structuredContent:{
                kind:"rank", clock:"pheno", first:3, last:3, total:10, track:"Amateur",
                trackFirst:1, trackLast:1, trackTotal:4, rows:[], difference:calls[0].params.arguments.difference,
                calculator:"https://longevityworldcup.com/pheno-age"
            }}})
            """);
        await Assertions.Expect(card.Locator("h1")).ToBeFocusedAsync();
        await card.GetByText("Back to results").PressAsync("Enter");
        await Assertions.Expect(preview).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(card.GetByText("Prepare results")).ToBeFocusedAsync();
        Assert.Equal(draw, await card.Locator("textarea").InputValueAsync());
    }

    private async Task<(IPage Page, IFrame Card)> OpenStandingsAsync(IBrowserContext context)
    {
        using var client = App.CreateClient();
        var result = await WorldCupPluginTests.Rpc(client, "resources/read", new { uri = PluginTool.Resource });
        var page = await context.NewPageAsync();
        await page.SetContentAsync("""
            <style>body{margin:0}iframe{border:0;width:100%;height:100vh}</style>
            <iframe></iframe>
            <script>
                const frame = document.querySelector("iframe"), calls = [];
                const send = msg => frame.contentWindow.postMessage({jsonrpc:"2.0", ...msg}, "*");
                let opened = false;
                const board = (offset = 0) => {
                    const rows = Array.from({length:10}, (_,i) => ({
                        rank:i+1+offset, name:"Sample " + (i+1+offset), url:"https://longevityworldcup.com/sample/" + (i+1+offset)
                    }));
                    return {structuredContent:{kind:"standings", title:"Standings", rows, offset, total:20}};
                };
                const reply = (i, fail) => send({id:calls[i].id, result:fail ? {isError:true} : board(calls[i].params.arguments.offset)});
                window.onmessage = ({data:m}) => {
                    if (m.method === "ui/initialize") send({id:m.id,result:{}});
                    if (m.method === "ui/notifications/initialized") send({method:"ui/notifications/tool-result",params:board()});
                    if (m.method === "ui/open-link") { opened = true; send({id:m.id,result:{}}); }
                    if (m.method === "tools/call") calls.push(m);
                };
            </script>
            """);
        await page.EvaluateAsync("html => { frame.srcdoc = html; }", result["contents"]![0]!["text"]!.ToString());
        var card = Assert.Single(page.MainFrame.ChildFrames);
        await card.Locator("nav").WaitForAsync();
        return (page, card);
    }
}
