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
                const rows = Array.from({length:10}, (_,i) => ({
                    rank:i+1, name:"Sample " + (i+1), url:"https://longevityworldcup.com/sample/" + (i+1)
                }));
                const board = {structuredContent:{kind:"standings", title:"Standings", rows, total:10}};
                const reply = (i, fail) => send({id:calls[i].id, result:fail ? {isError:true} : board});
                window.onmessage = ({data:m}) => {
                    if (m.method === "ui/initialize") send({id:m.id,result:{}});
                    if (m.method === "ui/notifications/initialized") send({method:"ui/notifications/tool-result",params:board});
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
