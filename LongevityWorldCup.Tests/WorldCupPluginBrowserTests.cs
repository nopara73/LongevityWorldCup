using LongevityWorldCup.Website.ChatGpt;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed class WorldCupPluginBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData(320, "dark")]
    [InlineData(720, "light")]
    public async Task CardKeepsInputsLocalAndRequiresAnExplicitChoice(int width, string theme)
    {
        await using var context = await Browser.NewContextAsync(new() { ViewportSize = new() { Width = width, Height = 920 } });
        var page = await context.NewPageAsync();
        var resource = App.Services.GetRequiredService<PluginCard>().Read(PluginTool.Resource);
        var html = Assert.IsType<ModelContextProtocol.Protocol.TextResourceContents>(resource.Contents.Single()).Text;
        await page.SetContentAsync("""
            <style>body{margin:0}iframe{width:100%;height:900px;border:none}</style>
            <iframe></iframe>
            <script>
                const frame = document.querySelector("iframe");
                window.send = m => frame.contentWindow.postMessage({jsonrpc:"2.0", ...m}, "*");
                window.show = (data,meta) => send({method:"ui/notifications/tool-result",params:{structuredContent:data,_meta:meta}});
                window.calls = [];
                window.onmessage = ({data:m}) => {
                    if (m.method === "ui/initialize") send({id:m.id,result:{hostContext:{theme:window.theme}}});
                    if (m.method === "ui/notifications/initialized") window.ready = true;
                    if (m.method === "tools/call") {
                        calls.push(m.params);
                        send({id:m.id,result:{structuredContent:{kind:"saved",message:"Saved"}}});
                    }
                };
            </script>
            """);
        await page.EvaluateAsync("([html,theme])=>{window.theme=theme;frame.srcdoc=html}", new[] { html, theme });
        await page.WaitForFunctionAsync("window.ready");
        var card = page.Frames.Last();
        Assert.Equal(theme, await card.EvaluateAsync<string>("document.documentElement.style.colorScheme"));
        await page.EvaluateAsync("""
            show({kind:"thread",date:"2026-12-15",participant:"test",day:10,name:"Example",text:"Good morning",
                replies:[{displayName:"Player",body:"<script>alert(1)</script>"}]})
            """);
        await card.GetByText("<script>alert(1)</script>").WaitForAsync();
        var webRoot = App.Services.GetRequiredService<IWebHostEnvironment>().WebRootPath;
        var phoenix = await File.ReadAllBytesAsync(Path.Combine(webRoot, "assets", "favicon-128x128.png"));
        var logo = card.Locator("header img.main-logo-image");
        Assert.Equal("data:image/png;base64," + Convert.ToBase64String(phoenix), await logo.GetAttributeAsync("src"));
        Assert.Equal(128, await logo.EvaluateAsync<int>("async img => { await img.decode(); return img.naturalWidth; }"));
        Assert.Equal(theme == "dark" ? "invert(1)" : "none", await logo.EvaluateAsync<string>("img => getComputedStyle(img).filter"));
        Assert.Equal(0, await card.Locator("main script").CountAsync());
        await page.EvaluateAsync("show({kind:'calculator'})");
        await card.GetByText("Bortz age", new() { Exact = true }).ClickAsync();
        await card.Locator(".marker input").EvaluateAllAsync("""
            fields => {
                const panel = [45.5,44,79,5.2,1,6,30,89,13,62,4.5,5,.89,35,21,4.3,6,54,19,45,74,31,1.4];
                fields.forEach((f,i) => f.value=panel[i]);
            }
            """);
        await card.GetByText("Calculate", new() { Exact = true }).ClickAsync();
        Assert.Equal(2, await card.Locator("h2").CountAsync());
        Assert.True(await card.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
        Assert.Equal(0, await page.EvaluateAsync<int>("calls.length"));
        await card.GetByText("Preview rank").Last.ClickAsync();
        await card.GetByText("Saved").WaitForAsync();
        Assert.True(await page.EvaluateAsync<bool>("calls[0].name==='preview_rank' && calls[0].arguments.clock==='bortz' && Object.keys(calls[0].arguments).length===2 && Number.isFinite(calls[0].arguments.difference)"));
        const string join = "show({kind:'confirmation',action:'join',values:{displayName:'Player',timeZone:'UTC'}},{ticket:'test'})";
        await page.EvaluateAsync(join);
        await card.GetByText("Cancel").ClickAsync();
        Assert.Equal(1, await page.EvaluateAsync<int>("calls.length"));
        foreach (var subscribe in new[] { true, false })
        {
            await page.EvaluateAsync(join);
            await card.GetByText(subscribe ? "Join + subscribe" : "Join only").ClickAsync();
            await card.GetByText("Saved").WaitForAsync();
            Assert.Equal(subscribe, await page.EvaluateAsync<bool>("calls.at(-1).arguments.subscribe"));
        }

        foreach (var path in new[] { "/plugin/support", "/plugin/terms" })
        {
            var response = await page.GotoAsync(new Uri(App.BaseAddress, path).AbsoluteUri);
            Assert.Equal(200, response?.Status);
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
            Assert.NotEmpty(await page.Locator("h1").InnerTextAsync());
        }
    }
}
