using System.Text;
using System.Text.Json;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.ChatGpt;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Xunit;
using static LongevityWorldCup.Tests.AestheticSystemBrowserTests;
using static LongevityWorldCup.Tests.WorldCupPluginTests;

namespace LongevityWorldCup.Tests;

[Collection(BrowserTestCollections.WorkloadB)]
public sealed class WorldCupPluginBrowserTests(PlaywrightBrowserFixture browserFixture, BrowserTestAppFixture appFixture)
    : BrowserIntegrationTest(browserFixture, appFixture)
{
    [Theory]
    [InlineData(320, "dark", "pheno")]
    [InlineData(1280, "light", "bortz")]
    public async Task PanelToRankAndApplicationKeepsMeasurementsOffMcp(int width, string theme, string clock)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = width, Height = 920 }, ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        using var client = App.CreateClient();
        var tools = (await Rpc(client, "tools/list", new { }))["tools"]!.AsArray();
        await page.SetContentAsync("""
            <style>body{margin:0}iframe{width:100%;height:900px;border:none}</style>
            <script>
                const frame = document.createElement("iframe");
                window.send = m => frame.contentWindow.postMessage({jsonrpc:"2.0", ...m}, "*");
                window.show = (data,meta) => send({method:"ui/notifications/tool-result",params:{structuredContent:data,_meta:meta}});
                window.calls = [];
                window.onmessage = ({data:m}) => {
                    if (m.method === "ui/initialize") send({id:m.id,result:{hostContext:{theme:window.theme},hostCapabilities:{message:{text:{}}}}});
                    if (m.method === "ui/notifications/initialized") frame.dataset.ready = "true";
                    if (m.method === "ui/message") {
                        window.promptSent = m.params;
                        send({id:m.id,result:{}});
                    }
                    if (m.method === "tools/call") {
                        calls.push(m.params);
                        if (m.params.name === "check_entry") return send({id:m.id,result:{structuredContent:window.requirements}});
                        if (m.params.name === "get_flag_team") return send({id:m.id,result:{structuredContent:window.team}});
                        const reply = () => send({id:m.id,result:{structuredContent:{kind:"rank",first:5,last:6,track:"Amateur",trackFirst:2,trackLast:3,
                            trackTotal:9,total:12,rows:[],clock:m.params.arguments.clock,difference:m.params.arguments.difference,
                            source:"https://longevityworldcup.com/leaderboard?utm_source=mcp",
                            calculator:"https://longevityworldcup.com/"+m.params.arguments.clock+"-age?utm_source=mcp"}}});
                        if (window.delayRank) window.releaseRank = reply;
                        else reply();
                    }
                };
            </script>
            """);
        // A host mounts a card from the tool descriptor, before it knows how the answer will be worded.
        async Task Present(string name, object args)
        {
            var data = Data(await Call(client, name, args));
            var tool = tools.Single(t => t!["name"]!.ToString() == name)!;
            if (tool["_meta"]?["ui"]?["resourceUri"]?.GetValue<string>() is not { } uri) return;
            var html = (await Rpc(client, "resources/read", new { uri }))["contents"]![0]!["text"]!.ToString();
            await page.EvaluateAsync("([html,theme])=>{window.theme=theme;frame.srcdoc=html;document.body.append(frame)}", new[] { html, theme });
            await page.Locator("iframe[data-ready]").WaitForAsync();
            await page.EvaluateAsync("data=>show(data)", data.Deserialize<JsonElement>());
        }

        await Present("get_guide", new { topic = "markers" });
        Assert.Empty(page.MainFrame.ChildFrames);
        await Present("check_entry", new
        {
            markers = BiomarkerPanelRequirements.Bortz.Select(m => m.Id).Where(id => id != "albumin"),
            drawYear = 2026
        });
        var card = Assert.Single(page.MainFrame.ChildFrames);
        Assert.Equal(theme, await card.EvaluateAsync<string>("document.documentElement.style.colorScheme"));
        await card.GetByText("One marker to go").WaitForAsync();
        Assert.Equal(new[] { "8 / 9", "21 / 22" }, await card.Locator(".track .meter strong").AllTextContentsAsync());
        Assert.Equal(2, await card.GetByText("Albumin", new() { Exact = true }).CountAsync());
        await page.EvaluateAsync("data=>show(data)", new { kind = "censor", source = "https://longevityworldcup.com/plugin/censor",
            instructions = "Review privately", rules = JsonSerializer.SerializeToElement(ProofPrivacy.Shared, PluginHost.Json) });
        await card.GetByText("What to hide").WaitForAsync();
        Assert.Equal("https://longevityworldcup.com/plugin/censor", await card.Locator(".review").GetAttributeAsync("href"));
        Assert.Equal(0, await card.Locator("input,textarea,form").CountAsync());
        Assert.True(await card.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
        var markers = BiomarkerPanelRequirements.Pheno.Select(m => m.Id).ToList();
        var entry = PluginEntry.Check(JsonSerializer.SerializeToElement(new { markers }), DateTime.UtcNow);
        await page.EvaluateAsync("data=>show(data)", JsonSerializer.SerializeToElement(entry, PluginHost.Json));
        await card.GetByText("Amateur panel complete").WaitForAsync();
        Assert.Equal(0, await card.Locator("input,textarea,form").CountAsync());
        Assert.Equal("https://longevityworldcup.com/pheno-age?utm_source=mcp#import-results", await card.Locator(".review").GetAttributeAsync("href"));
        Assert.True(await card.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
        await card.GetByText("Ask ChatGPT for my file").ClickAsync();
        await card.GetByText("Requested in chat").WaitForAsync();
        Assert.True(await page.EvaluateAsync<bool>("promptSent.role === 'user' && promptSent.content.length===1 && promptSent.content[0].text.includes('Amateur')"));
        var webRoot = App.Services.GetRequiredService<IWebHostEnvironment>().WebRootPath;
        var phoenix = await File.ReadAllBytesAsync(Path.Combine(webRoot, "assets", "favicon-128x128.png"));
        var logo = card.Locator("header img.main-logo-image");
        Assert.Equal("data:image/png;base64," + Convert.ToBase64String(phoenix), await logo.GetAttributeAsync("src"));
        Assert.Equal(128, await logo.EvaluateAsync<int>("async img => { await img.decode(); return img.naturalWidth; }"));
        Assert.Equal(theme == "dark" ? "invert(1)" : "none", await logo.EvaluateAsync<string>("img => getComputedStyle(img).filter"));
        Assert.Equal(0, await card.Locator("main script").CountAsync());
        await page.EvaluateAsync("""
            show({kind:"calculator",source:"https://longevityworldcup.com/pheno-age?utm_source=mcp",pro:"https://longevityworldcup.com/bortz-age?utm_source=mcp"})
            """);
        var input = card.Locator("textarea").First;
        await input.FillAsync("Age 45 years\nAlbumin 44 g/L\nAlbumin 45 g/L");
        await card.GetByText("Calculate", new() { Exact = true }).ClickAsync();
        await card.GetByText("Check line 3", new() { Exact = false }).WaitForAsync();
        await input.FillAsync("""
            Age 45 years
            Albumin 5.6 g/dL
            Creatinine 79.12345 µmol/L
            Glucose 5.2 mmol/L
            CRP 0.1 mg/dL
            Lymphocytes 1800 cells/µL
            WBC 6000 cells/µL
            MCV 89 fL
            RDW 13 %
            ALP 62 U/L
            Urea 4.5 mmol/L
            Total cholesterol 5 mmol/L
            Cystatin C 0.89 mg/L
            HbA1c 35 mmol/mol
            GGT 21 U/L
            RBC 4.3 10¹²/L
            Monocytes 6 %
            Neutrophils 54 %
            ALT 19 U/L
            SHBG 45 nmol/L
            Vitamin D 74 nmol/L
            MCH 31 pg
            ApoA1 1.4 g/L
            """);
        await card.GetByText("Calculate", new() { Exact = true }).ClickAsync();
        Assert.Equal(2, await card.Locator("h2").CountAsync());
        var index = clock == "pheno" ? 0 : 1;
        var breakdown = card.Locator(".breakdown").Nth(index);
        await breakdown.Locator("summary").ClickAsync();
        Assert.Equal(index == 0 ? 6 : 4, await breakdown.Locator("b").CountAsync());
        Assert.Contains(index == 0 ? "Inflammation" : "0.360", await breakdown.InnerTextAsync());
        Assert.True(await card.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
        await card.GetByText("Prepare results").Nth(index).ClickAsync();
        var panel = await card.Locator("textarea[readonly]").InputValueAsync();
        Assert.StartsWith("LWC/1 " + clock, panel);
        Assert.DoesNotContain("\nage ", panel);
        Assert.Contains("albumin 56 g/L", panel);
        Assert.Contains("lymphocyte 30 %", panel);
        Assert.Equal(clock == "pheno" ? 10 : 23, panel.Split('\n').Length);
        Assert.True(await card.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
        Assert.Equal(0, await page.EvaluateAsync<int>("calls.length"));
        await card.GetByText("Preview rank").Nth(index).ClickAsync();
        await card.GetByText("#5–6 of 12 · Ultimate").WaitForAsync();
        var review = card.Locator(".rank-actions .review");
        await Assertions.Expect(review).ToBeVisibleAsync();
        var entryUrl = new Uri((await review.GetAttributeAsync("href"))!);
        Assert.Equal(PluginHost.Site + "/" + clock + "-age?utm_source=mcp#paste-results", entryUrl.AbsoluteUri);
        Assert.True(await card.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
        var screenshots = Environment.GetEnvironmentVariable("LWC_AI_SCREENSHOTS");
        if (!string.IsNullOrEmpty(screenshots))
        {
            Directory.CreateDirectory(screenshots);
            await card.Locator("main").ScreenshotAsync(new() { Path = Path.Combine(screenshots, $"mcp-rank-{width}.png") });
        }
        await card.EvaluateAsync("""
            blocked => Object.defineProperty(navigator, 'clipboard', { value: { async writeText(text) {
                if (blocked) throw new Error('blocked');
                window.copied = text;
            } } })
            """, index == 0);
        await card.GetByText("Copy results").ClickAsync();
        if (index == 0)
            Assert.Equal(panel, await card.Locator(".rank-actions textarea").InputValueAsync());
        else
            Assert.Equal(panel, await card.EvaluateAsync<string>("window.copied"));
        Assert.Equal(clock, await page.EvaluateAsync<string>("calls[0].arguments.clock"));
        Assert.True(await page.EvaluateAsync<bool>("calls.length===1 && calls[0].name==='preview_rank' && Object.keys(calls[0].arguments).length===2 && Number.isFinite(calls[0].arguments.difference)"));

        await card.GetByText("Back to results").ClickAsync();
        Assert.Equal(panel, await card.Locator("textarea[readonly]").InputValueAsync());

        var requirements = PluginEntry.Check(JsonSerializer.SerializeToElement(new { }), DateTime.UtcNow);
        await page.EvaluateAsync("data => { window.requirements = data; }", JsonSerializer.SerializeToElement(requirements, PluginHost.Json));
        var preview = card.GetByText("Preview rank").Nth(index);
        await preview.ClickAsync();
        // A slow clipboard denial must not take the review link away from a keyboard user.
        await card.EvaluateAsync("() => { navigator.clipboard.writeText = () => new Promise((_, reject) => window.deny = reject); }");
        await card.GetByText("Copy results").ClickAsync();
        await review.FocusAsync();
        await card.EvaluateAsync("() => window.deny()");
        await Assertions.Expect(review).ToBeFocusedAsync();
        await card.GetByText("How to apply").ClickAsync();
        await card.GetByText("Check entry requirements").ClickAsync();
        await card.GetByText("How to enter").WaitForAsync();
        Assert.True(await page.EvaluateAsync<bool>("calls[2].name === 'check_entry' && !Object.keys(calls[2].arguments).length"));
        Assert.True(await card.GetByText("Back to results").IsVisibleAsync());
        await card.GetByText("Back to results").ClickAsync();
        Assert.Equal(panel, await card.Locator("textarea[readonly]").InputValueAsync());

        // Editing a draw supersedes even a successful preview for the old numbers.
        await page.EvaluateAsync("window.delayRank = true");
        var pendingPreview = await preview.ElementHandleAsync();
        await preview.ClickAsync();
        await page.WaitForFunctionAsync("() => !!window.releaseRank");
        await card.GetByText("Edit numbers").ClickAsync();
        await input.FillAsync((await input.InputValueAsync()).Replace("Age 45 years", "Age 51 years"));
        await card.GetByText("Calculate", new() { Exact = true }).ClickAsync();
        var updated = await card.Locator("h2").AllTextContentsAsync();
        Assert.Equal(2, updated.Count);
        await page.EvaluateAsync("releaseRank()");
        await card.WaitForFunctionAsync("button => !button.disabled", pendingPreview);
        Assert.Equal(updated, await card.Locator("h2").AllTextContentsAsync());

        using (var scope = App.Services.CreateScope())
        {
            var queries = scope.ServiceProvider.GetRequiredService<PluginQueries>();
            var projection = queries.Run("preview_rank", JsonSerializer.SerializeToElement(new { clock, difference = -8 }));
            await page.EvaluateAsync("data=>show(data)", JsonSerializer.SerializeToElement(projection, PluginHost.Json));
            Assert.Equal(PluginHost.Site + "/league/" + clock + "?utm_source=mcp", await card.Locator(".track a").GetAttributeAsync("href"));
            await Assertions.Expect(review).ToBeVisibleAsync();
            Assert.Equal(entryUrl.AbsoluteUri.Replace("#paste-results", "#import-results"), await review.GetAttributeAsync("href"));
            Assert.Equal(0, await card.GetByText("Copy results").CountAsync());
            Assert.True(await card.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
            var team = queries.Run("get_flag_team", JsonSerializer.SerializeToElement(new { flag = "USA" }));
            await page.EvaluateAsync("data=>show(data)", JsonSerializer.SerializeToElement(team, PluginHost.Json));
            var scorers = card.Locator(".scorers").First;
            await scorers.Locator("summary").ClickAsync();
            Assert.Equal(3, await scorers.Locator("div a").CountAsync());
            Assert.True(await card.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
            var pair = queries.Run("compare_flags", JsonSerializer.SerializeToElement(new { flag = "USA", opponent = "Hungary" }));
            await page.EvaluateAsync("data=>show(data)", JsonSerializer.SerializeToElement(pair, PluginHost.Json));
            await card.GetByRole(AriaRole.Table).WaitForAsync();
            Assert.Equal(6, await card.Locator("tbody tr").CountAsync());
            Assert.True(await card.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));

            var selection = new { flag = "USA", opponent = "Hungary", view = "pheno", filters = "Women" };
            var filtered = queries.Run("compare_flags", JsonSerializer.SerializeToElement(selection));
            var details = queries.Run("get_flag_team", JsonSerializer.SerializeToElement(new { flag = "United States", view = "pheno", filters = "Women" }));
            await page.EvaluateAsync("""
                ([args, result, team]) => {
                    window.team = team;
                    send({method:'ui/notifications/tool-input',params:{arguments:args}});
                    show(result);
                }
                """, new[] { JsonSerializer.SerializeToElement(selection), JsonSerializer.SerializeToElement(filtered, PluginHost.Json),
                    JsonSerializer.SerializeToElement(details, PluginHost.Json) });
            await card.WaitForFunctionAsync("() => document.querySelectorAll('tbody tr').length === 1");
            var open = card.GetByRole(AriaRole.Button, new() { Name = "Show scorers for United States" });
            await open.ClickAsync();
            await card.Locator(".scorers").WaitForAsync();
            Assert.True(await page.EvaluateAsync<bool>("calls.at(-1).arguments.filters === 'Women' && calls.at(-1).arguments.view === 'pheno' && !('opponent' in calls.at(-1).arguments)"));
            await card.GetByText("Back to results").ClickAsync();
            await open.WaitForAsync();
            Assert.True(await open.EvaluateAsync<bool>("node => document.activeElement === node"));
            var shortTeams = queries.Run("get_standings", JsonSerializer.SerializeToElement(new { byFlag = true, teamStatus = "oneShort" }));
            await page.EvaluateAsync("data=>show(data)", JsonSerializer.SerializeToElement(shortTeams, PluginHost.Json));
            await card.Locator("article .scorer-count").First.WaitForAsync();
            Assert.Equal(2, await card.Locator("article").First.Locator(".filled").CountAsync());
            Assert.Equal(0, await card.Locator("article strong").CountAsync());
            Assert.True(await card.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
            var roster = queries.Run("list_athletes", JsonSerializer.SerializeToElement(new { sort = "tests" }));
            await page.EvaluateAsync("data=>show(data)", JsonSerializer.SerializeToElement(roster, PluginHost.Json));
            await card.GetByRole(AriaRole.Heading, new() { Name = "Athletes", Exact = true }).WaitForAsync();
            await card.GetByText("Show 5 more").ClickAsync();
            Assert.Equal(10, await card.Locator("article").CountAsync());
            Assert.True(await card.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
        }
        var requests = new System.Collections.Concurrent.ConcurrentQueue<string>();
        page.Request += (_, request) => requests.Enqueue(request.Url + request.PostData);
        await NavigateAndSettleAsync(page, entryUrl.PathAndQuery + entryUrl.Fragment);
        var box = page.Locator(".result-import");
        var paste = box.Locator("textarea");
        await Assertions.Expect(paste).ToBeVisibleAsync();
        await Assertions.Expect(box.GetByText("Paste", new() { Exact = true })).ToHaveAttributeAsync("aria-expanded", "true");
        foreach (var invalid in new[] { panel.Replace("g/L\ncreatinine", "g/dL\ncreatinine"),
                     panel.Replace("albumin 56", "albumin 400"), panel + "\nbirthDate 2000", panel.Replace("glucose", "albumin"), panel.Replace(clock, "other") })
        {
            await paste.FillAsync(invalid);
            Assert.True(await box.GetByRole(AriaRole.Alert).IsVisibleAsync());
            Assert.Empty(await page.Locator("#albumin").InputValueAsync());
        }
        if (index == 0) await paste.FillAsync(panel);
        else
        {
            var chooser = await page.RunAndWaitForFileChooserAsync(() => box.GetByText("Open file").ClickAsync());
            await chooser.SetFilesAsync(new FilePayload { Name = "results.txt", MimeType = "text/plain", Buffer = Encoding.UTF8.GetBytes(panel) });
        }
        await box.GetByText("results loaded", new() { Exact = false }).WaitForAsync();
        Assert.Equal("56", await page.Locator("#albumin").InputValueAsync());
        Assert.Equal("g/L", await page.Locator("#albuminUnit option:checked").InnerTextAsync());
        Assert.Empty(await page.Locator("#blood-draw-date").InputValueAsync());
        Assert.DoesNotContain("#", page.Url);
        Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
        await page.Locator("#dob-year").SelectOptionAsync("1981");
        await page.Locator("#dob-month").SelectOptionAsync("2");
        await page.Locator("#dob-day").SelectOptionAsync("3");
        await page.Locator("#blood-draw-date").FillAsync("2026-02-03");
        await page.Locator("#lwcToStep2Btn").ClickAsync();
        await page.WaitForSelectorAsync($"#{clock}AgeResult.show");
        var websiteAge = await page.EvaluateAsync<double>(clock == "pheno" ? "lastCalculatedPhenoAge" : "lastCalculatedBortzAge");
        Assert.Equal(clock == "pheno" ? 34.0 : 41.4, Math.Round(websiteAge, 1));
        await page.Locator("#continueButton").ClickAsync();
        await page.WaitForURLAsync("**/apply*");
        await page.Locator("html:not([data-initial-view]) #nextButton").WaitForAsync(new() { State = WaitForSelectorState.Attached });
        Assert.True(await page.EvaluateAsync<bool>("""
            () => {
                const draw = collectApplicantData().biomarkers[0];
                return draw.AlbGL === 56 && draw.CreatUmolL === 79.12345 && draw.CrpMgL === 1 &&
                    draw.Wbc1000cellsuL === 6 && draw.LymPc === 30 && draw.Date === "2026-02-03";
            }
            """));
        var started = page.WaitForResponseAsync(r => r.Url.EndsWith("/api/site-statistics/event", StringComparison.Ordinal)
            && (r.Request.PostData?.Contains("\"eventName\":\"application_started\"", StringComparison.Ordinal) ?? false));
        await page.Locator("#name").FillAsync("Fixture athlete");
        using var payload = JsonDocument.Parse((await started).Request.PostData!);
        Assert.Equal("mcp", payload.RootElement.GetProperty("firstUtmSource").GetString());
        Assert.DoesNotContain(requests, r => r.Contains("79.12345") || r.Contains("LWC/1") || r.Contains("/mcp") || r.Contains("Fixture athlete"));

        foreach (var path in new[] { "/plugin/support", "/plugin/terms" })
        {
            var response = await page.GotoAsync(new Uri(App.BaseAddress, path).AbsoluteUri);
            Assert.Equal(200, response?.Status);
            Assert.True(await page.EvaluateAsync<bool>("document.documentElement.scrollWidth <= innerWidth"));
            Assert.NotEmpty(await page.Locator("h1").InnerTextAsync());
        }
    }

    [Theory]
    [InlineData("/plugin/censor", "#choose")]
    [InlineData("/pheno-age#import-results", ".result-import button")]
    public async Task FilePicker_RotationKeepsTheFocusedButtonReachable(string path, string selector)
    {
        await using var context = await NewContextAsync(Browser, App, new()
        {
            ViewportSize = new() { Width = 390, Height = 844 }, ReducedMotion = ReducedMotion.Reduce
        });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, path);
        var picker = page.Locator(selector).First;
        await Assertions.Expect(picker).ToBeEnabledAsync();
        await picker.FocusAsync();
        await page.Keyboard.PressAsync("Tab");
        await page.Keyboard.PressAsync("Shift+Tab");
        await Assertions.Expect(picker).ToBeFocusedAsync();
        await page.SetViewportSizeAsync(844, 345);
        await page.WaitForFunctionAsync("""
            selector => {
                const button = document.querySelector(selector);
                const { left, width, top, bottom } = button.getBoundingClientRect();
                return button === document.activeElement && [top + 2, bottom - 2].every(y =>
                    button.contains(document.elementFromPoint(left + width / 2, y)));
            }
            """, selector);
    }

    [Theory]
    [InlineData(320, 100)]
    [InlineData(320, 200)]
    [InlineData(390, 200)]
    [InlineData(720, 200)]
    [InlineData(1280, 100)]
    public async Task LocalProofCropControlsStayInsideTheEditor(int width, int textSize)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = width, Height = 812 } });
        var page = await context.NewPageAsync();
        await page.GotoAsync(new Uri(App.BaseAddress, "/plugin/censor").AbsoluteUri);
        var png = await page.EvaluateAsync<string>("""
            percent => {
                document.documentElement.style.fontSize = percent + '%';
                const canvas = document.createElement('canvas');
                canvas.width = 420;
                canvas.height = 540;
                return canvas.toDataURL().split(',')[1];
            }
            """, textSize);
        await page.Locator("#file").SetInputFilesAsync(new FilePayload
        {
            Name = "report.png", MimeType = "image/png", Buffer = Convert.FromBase64String(png)
        });
        await page.Locator("#crop").ClickAsync();
        await Assertions.Expect(page.Locator("#review")).ToHaveTextAsync("Apply crop");
        await page.EvaluateAsync("document.fonts.ready.then(() => true)");
        var fits = await page.Locator("#work").EvaluateAsync<bool>("""
            (work, normalText) => {
                const box = work.getBoundingClientRect();
                const pager = work.querySelector('.censor-pager').getBoundingClientRect();
                return [...work.querySelectorAll('.censor-pager button, #crop, #review')].every(control => {
                    const r = control.getBoundingClientRect();
                    return r.left >= box.left && r.right <= box.right && r.width >= 44 && r.height >= 44
                        && control.scrollWidth <= control.clientWidth + 1
                        && (!normalText || (r.top < pager.bottom && r.bottom > pager.top));
                });
            }
            """, textSize == 100);
        Assert.True(fits, "The page controls and both crop actions must fit without clipping.");
        await page.Locator(".proof-edit-stage").PressAsync("Enter");
        await page.Locator("#review").ClickAsync();
        await Assertions.Expect(page.Locator("#crop")).ToHaveTextAsync("Uncrop");
    }

    [Fact]
    public async Task LocalProofReviewFitsTheWholePageAndReturnsToTheEditor()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await page.GotoAsync(new Uri(App.BaseAddress, "/plugin/censor").AbsoluteUri);
        await page.Locator("#file").SetInputFilesAsync(await TallReportAsync(page));
        var stage = page.Locator(".proof-edit-stage");
        var preview = page.Locator(".preview");
        foreach (var (width, height, percent) in new[] { (390, 844, 100), (320, 568, 200), (320, 640, 200), (720, 450, 100), (640, 320, 200), (1440, 900, 100) })
        {
            await page.SetViewportSizeAsync(width, height);
            await page.EvaluateAsync("size => document.documentElement.style.fontSize = size + '%'", percent);
            await page.Locator("#review").ClickAsync();
            await page.Locator("dialog[open]").WaitForAsync();
            await Assertions.Expect(preview).ToBeVisibleAsync();
            await DialogKeyboardBrowserTests.AssertTabLoopAsync(preview, page.Locator("#download"));
            await page.EvaluateAsync("document.fonts.ready.then(() => true)");
            var fits = await preview.EvaluateAsync<bool>("""
                view => {
                    const image = view.querySelector('img').getBoundingClientRect();
                    const box = view.getBoundingClientRect();
                    const dialog = view.closest('dialog');
                    const fits = el => el.scrollWidth <= el.clientWidth + 1 && el.scrollHeight <= el.clientHeight + 1;
                    return image.width > 0 && image.height > 0 && image.left >= box.left && image.right <= box.right
                        && image.top >= box.top && image.bottom <= box.bottom && fits(view) && fits(dialog) && fits(dialog.querySelector("header"))
                        && [...dialog.querySelectorAll('footer, button, a')].every(el => {
                            const r = el.getBoundingClientRect();
                            return fits(el) && r.top >= 0 && r.bottom <= innerHeight && r.left >= 0 && r.right <= innerWidth;
                        });
                }
                """);
            Assert.True(fits, $"Check all four edges and footer controls at {width}x{height}, {percent}% text.");
            await preview.PressAsync("Enter");
            Assert.True(await preview.EvaluateAsync<bool>("view => view.scrollHeight > view.clientHeight"));
            await preview.PressAsync("Space");
            await Assertions.Expect(preview).ToHaveJSPropertyAsync("scrollTop", 0);
            await page.Locator("#edit").ClickAsync();
            await Assertions.Expect(stage).ToBeFocusedAsync();
            await stage.PressAsync("Enter");
        }
        await page.Locator("#review").ClickAsync();
        await page.Locator("dialog[open]").WaitForAsync();
        await Assertions.Expect(preview).ToBeVisibleAsync();

        var background = await page.EvaluateAsync<double>("scrollY");
        await preview.PressAsync("Enter");
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.Locator("#edit")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("PageDown");
        Assert.True(await preview.EvaluateAsync<bool>("view => view.scrollTop > 0"));
        await page.Keyboard.PressAsync("Tab");
        await Assertions.Expect(page.Locator("#download")).ToBeFocusedAsync();
        await page.Keyboard.PressAsync("Home");
        await Assertions.Expect(preview).ToHaveJSPropertyAsync("scrollTop", 0);
        Assert.Equal(background, await page.EvaluateAsync<double>("scrollY"));
        await page.Keyboard.PressAsync("Escape");
        await Assertions.Expect(stage).ToBeFocusedAsync();
        await Assertions.Expect(page.Locator("dialog img[src], #download[href]")).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task LocalProofNudgesKeepUnchangedToolbarAndHints()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await context.NewPageAsync();
        await page.GotoAsync(new Uri(App.BaseAddress, "/plugin/censor").AbsoluteUri);
        await page.Locator("#file").SetInputFilesAsync(await TallReportAsync(page));
        var stage = page.Locator(".proof-edit-stage");
        // The stage is mounted while the page decodes. It takes focus once it can accept Enter.
        await Assertions.Expect(stage).ToBeFocusedAsync();
        await stage.PressAsync("Enter");
        await stage.PressAsync("Alt+ArrowRight");
        var unchanged = await stage.EvaluateAsync<bool>("""
            stage => {
                const rect = stage.querySelector('rect[data-area]');
                const start = rect.x.baseVal.value;
                const observer = new MutationObserver(() => {});
                for (const el of document.querySelectorAll('nav, #caption, #suggest'))
                    observer.observe(el, {childList: true, attributes: true, subtree: true});
                for (let i = 0; i < 5; i++)
                    stage.dispatchEvent(new KeyboardEvent('keydown', {key: 'ArrowRight', altKey: true}));
                const changes = observer.takeRecords();
                observer.disconnect();
                return Math.abs(rect.x.baseVal.value - start - 5) < .01 && !changes.length;
            }
            """);
        Assert.True(unchanged, "Fine adjustments should only move the selection.");
    }

    [Fact]
    public async Task LocalProofNavigationDiscardsAnUnfinishedDecode()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await context.NewPageAsync();
        await page.GotoAsync(new Uri(App.BaseAddress, "/plugin/censor").AbsoluteUri);
        await page.EvaluateAsync("""
            () => {
                const decode = window.createImageBitmap;
                window.createImageBitmap = async file => {
                    const bitmap = await decode(file);
                    window.dispatchEvent(new PageTransitionEvent('pagehide', { persisted: true }));
                    window.navigatedDuringDecode = true;
                    return bitmap;
                };
            }
            """);
        await page.Locator("#file").SetInputFilesAsync(await TallReportAsync(page));
        await page.WaitForFunctionAsync("() => window.navigatedDuringDecode");
        await Assertions.Expect(page.Locator("#work[inert]")).ToHaveCountAsync(0);
        await Assertions.Expect(page.Locator("#picker")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("#surface img, dialog img[src], #download[href]")).ToHaveCountAsync(0);
    }

    private static async Task<FilePayload> TallReportAsync(IPage page)
    {
        var png = await page.EvaluateAsync<string>("""
            () => {
                const canvas = document.createElement('canvas');
                canvas.width = 450;
                canvas.height = 1330;
                return canvas.toDataURL().split(',')[1];
            }
            """);
        return new FilePayload { Name = "tall.png", MimeType = "image/png", Buffer = Convert.FromBase64String(png) };
    }

    [Fact]
    public async Task LocalProofExportFlattensOnlyTheSelectedAreaAndClearsTheOriginal()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ViewportSize = new() { Width = 375, Height = 812 } });
        var page = await context.NewPageAsync();
        var response = await page.GotoAsync(new Uri(App.BaseAddress, "/plugin/censor").AbsoluteUri);
        Assert.Contains("connect-src 'none'", await response!.HeaderValueAsync("content-security-policy"));
        Assert.StartsWith("/js/proof-censor.js?v=", await page.Locator("script[type=module]").GetAttributeAsync("src"));
        Assert.StartsWith("/css/proof-censor.css?v=", await page.Locator("link[href^='/css/proof-censor.css']").GetAttributeAsync("href"));
        await page.EvaluateAsync("document.fonts.ready.then(()=>true)");
        var requests = new System.Collections.Concurrent.ConcurrentBag<string>();
        page.Request += (_, r) => { if (r.Url.StartsWith("http")) requests.Add(r.Url); };
        var png = await page.EvaluateAsync<string>("""
            () => {
                const c = document.createElement('canvas');
                c.width = 420; c.height = 540;
                const g = c.getContext('2d');
                g.fillStyle = '#316793'; g.fillRect(0,0,c.width,c.height);
                return c.toDataURL().split(',')[1];
            }
            """);
        await page.Locator("#file").SetInputFilesAsync(new FilePayload { Name = "private-original.png",
            MimeType = "image/png", Buffer = Convert.FromBase64String(png) });
        await page.Locator(".proof-edit-sheet img").WaitForAsync();
        await page.Locator(".proof-edit-stage").PressAsync("Enter");
        await page.Locator("#review").ClickAsync();
        await page.Locator("dialog[open]").WaitForAsync();
        Assert.True(await page.EvaluateAsync<bool>("""
            () => {
                const r = document.querySelector('rect[data-area]').getBBox();
                const img = document.querySelector('dialog img');
                if (img.naturalWidth !== 420 || img.naturalHeight !== 540 || !r.width || !r.height) return false;
                const c = document.createElement('canvas');
                c.width = 420; c.height = 540;
                const g = c.getContext('2d'); g.drawImage(img,0,0);
                const pixels = g.getImageData(0,0,420,540).data;
                for (let y=0; y<540; ++y) for (let x=0; x<420; ++x) {
                    const i=(y*420+x)*4;
                    const mask=x>=Math.floor(r.x) && x<Math.ceil(r.x+r.width) && y>=Math.floor(r.y) && y<Math.ceil(r.y+r.height);
                    if (pixels[i] !== (mask?0:49) || pixels[i+1] !== (mask?0:103) || pixels[i+2] !== (mask?0:147) || pixels[i+3] !== 255) return false;
                }
                return document.documentElement.scrollWidth <= innerWidth;
            }
            """));
        var file = await page.RunAndWaitForDownloadAsync(() => page.Locator("#download").ClickAsync());
        Assert.Equal("proof_1.png", file.SuggestedFilename);
        await page.Locator("#edit").ClickAsync();
        await page.Locator("#clear").ClickAsync();
        Assert.Equal(0, await page.Locator(".proof-edit-sheet, dialog img[src], #download[href]").CountAsync());
        Assert.Empty(requests);
    }

    [Fact]
    public async Task LocalProofPdfKeepsMasksOnTheirOwnPage()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await context.NewPageAsync();
        await page.SetContentAsync("<div style='break-after:page'>Patient ID: T123456<p>Albumin 42 g/L</p></div>Second sheet");
        var pdf = await page.PdfAsync(new() { Width = "4in", Height = "5in" });
        await page.GotoAsync(new Uri(App.BaseAddress, "/plugin/censor").AbsoluteUri);
        await page.Locator("#file").SetInputFilesAsync(new FilePayload { Name = "private.pdf", MimeType = "application/pdf", Buffer = pdf });
        await page.GetByText("1 / 2").WaitForAsync();
        Assert.Empty(await page.Locator("rect[data-area]").AllAsync());
        await page.GetByText("Mask 1 possible ID").ClickAsync();
        Assert.Single(await page.Locator("rect[data-area]").AllAsync());
        await page.Locator(".proof-edit-undo").ClickAsync();
        await page.GetByText("Mask 1 possible ID").ClickAsync();
        await page.SetViewportSizeAsync(844, 330);
        await page.Locator("#next").PressAsync("Enter");
        await page.GetByText("2 / 2").WaitForAsync();
        var stage = page.Locator(".proof-edit-stage");
        await Assertions.Expect(stage).ToBeFocusedAsync();
        await Assertions.Expect(stage).ToBeInViewportAsync(new() { Ratio = 1 });
        Assert.Empty(await page.Locator("rect[data-area]").AllAsync());
        await page.Locator("#back").ClickAsync();
        await page.GetByText("1 / 2").WaitForAsync();
        Assert.Single(await page.Locator("rect[data-area]").AllAsync());
    }

    [Fact]
    public async Task LocalProofPdfKeepsEditedPageWhenTheNextPageCannotRender()
    {
        await using var context = await NewContextAsync(Browser, App, new());
        var page = await context.NewPageAsync();
        await page.SetContentAsync("""
            <style>
                @page { size: 5in 6in; }
                @page large { size: 16in 24in; }
                .large { page: large; break-before: page; }
            </style>
            <div>Patient ID: T123456</div>
            <div class="large">Oversized scan</div>
            """);
        var pdf = await page.PdfAsync(new() { PreferCSSPageSize = true });
        await page.GotoAsync(new Uri(App.BaseAddress, "/plugin/censor").AbsoluteUri);
        var choose = page.Locator("#choose");
        await Assertions.Expect(choose).ToBeEnabledAsync();
        await choose.FocusAsync();
        await page.Locator("#file").SetInputFilesAsync(new FilePayload { Name = "broken.pdf", MimeType = "application/pdf", Buffer = "invalid"u8.ToArray() });
        await Assertions.Expect(page.Locator("#status")).ToContainTextAsync("Unable to prepare");
        await Assertions.Expect(choose).ToBeFocusedAsync();
        await page.Locator("#file").SetInputFilesAsync(new FilePayload { Name = "mixed.pdf", MimeType = "application/pdf", Buffer = pdf });
        await page.GetByText("Mask 1 possible ID").ClickAsync();
        await page.Locator("#next").ClickAsync();
        await page.GetByText("Unable to prepare this page", new() { Exact = false }).WaitForAsync();

        Assert.True(await page.Locator("#work").IsVisibleAsync());
        Assert.Equal("1 / 2", await page.Locator("#counter").InnerTextAsync());
        Assert.Single(await page.Locator("rect[data-area]").AllAsync());
        await page.Locator("#review").ClickAsync();
        await page.Locator("dialog[open]").WaitForAsync();
        Assert.Equal("proof_1.png", await page.Locator("#download").GetAttributeAsync("download"));
        Assert.DoesNotContain("No details hidden", await page.Locator("#notice").InnerTextAsync());
        await page.Locator("#edit").ClickAsync();
        await page.Locator(".proof-edit-undo").ClickAsync();
        await page.GetByText("Mask 1 possible ID").WaitForAsync();
    }

    private const string PhenoPanel = """
        LWC/1 pheno
        albumin 44 g/L
        creatinine 78 µmol/L
        glucose 5.1 mmol/L
        crp 0.6 mg/L
        wbc 6 10⁹/L
        lymphocyte 35 %
        mcv 90 fL
        rdw 13 %
        alp 70 U/L
        """;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ImportIgnoresAnEarlierFileAfterAnotherSelectionOrPaste(bool paste)
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/pheno-age#paste-results");
        var box = page.Locator(".result-import");
        await page.EvaluateAsync("""
            () => {
                const read = File.prototype.text;
                window.reads = [];
                File.prototype.text = function () {
                    const control = {};
                    reads.push(control);
                    return control.done = new Promise(resolve => control.finish = () => resolve(read.call(this)));
                };
            }
            """);
        async Task ChooseAsync(string panel)
        {
            var chooser = await page.RunAndWaitForFileChooserAsync(() => box.GetByText("Open file").ClickAsync());
            await chooser.SetFilesAsync(new FilePayload { Name = "results.txt", MimeType = "text/plain", Buffer = Encoding.UTF8.GetBytes(panel) });
        }

        await ChooseAsync(PhenoPanel);
        var replacement = PhenoPanel.Replace("albumin 44", "albumin 45");
        if (paste)
            await box.Locator("textarea").FillAsync("LWC/1 pheno\nalbumin 45 g/L");
        else
            await ChooseAsync(replacement);

        await page.EvaluateAsync("() => { reads[0].finish(); return reads[0].done; }");
        Assert.Empty(await page.Locator("#albumin").InputValueAsync());
        if (paste)
        {
            await Assertions.Expect(box.GetByRole(AriaRole.Alert)).ToBeVisibleAsync();
            await box.Locator("textarea").FillAsync(replacement);
        }
        else
            await page.EvaluateAsync("() => { reads[1].finish(); return reads[1].done; }");
        await Assertions.Expect(page.Locator("#albumin")).ToHaveValueAsync("45");
    }

    [Fact]
    public async Task ImportDoesNotEraseADrawDateEditedWhileTheFileWasOpening()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/pheno-age#import-results");
        await page.EvaluateAsync("""
            () => {
                const read = File.prototype.text;
                File.prototype.text = function () {
                    return window.pendingRead = new Promise(resolve => window.finishRead = () => resolve(read.call(this)));
                };
            }
            """);
        var picker = await page.RunAndWaitForFileChooserAsync(() => page.Locator(".result-import").GetByText("Open file").ClickAsync());
        await picker.SetFilesAsync(new FilePayload { Name = "panel.txt", MimeType = "text/plain", Buffer = Encoding.UTF8.GetBytes(PhenoPanel) });
        var date = page.Locator("#blood-draw-date");
        await date.FillAsync("2026-02-12");
        await page.EvaluateAsync("() => { window.finishRead(); return window.pendingRead; }");
        Assert.Equal("2026-02-12", await date.InputValueAsync());
        Assert.Empty(await page.Locator("#albumin").InputValueAsync());
        await Assertions.Expect(date).ToBeFocusedAsync();
    }

    [Fact]
    public async Task ImportDoesNotMergeOrSilentlyOverwriteABrowserDraft()
    {
        await using var context = await NewContextAsync(Browser, App, new() { ReducedMotion = ReducedMotion.Reduce });
        var page = await context.NewPageAsync();
        await NavigateAndSettleAsync(page, "/pheno-age");
        await page.Locator("#dob-year").SelectOptionAsync("1980");
        await page.Locator("#blood-draw-date").FillAsync("2025-05-05");
        await page.Locator("#lwcToStep2Btn").ClickAsync();
        await page.Locator("#wbc").FillAsync("4.2");
        await page.ReloadAsync();
        await Assertions.Expect(page.Locator("#wbc")).ToHaveValueAsync("4.2");
        await page.EvaluateAsync("location.hash='import-results'");
        var box = page.Locator(".result-import");
        await box.GetByText("Paste", new() { Exact = true }).ClickAsync();
        var paste = box.Locator("textarea");
        var confirmations = 0;
        page.Dialog += async (_, dialog) =>
        {
            if (++confirmations == 1) await dialog.DismissAsync();
            else await dialog.AcceptAsync();
        };
        await paste.FillAsync(PhenoPanel);
        Assert.Equal(1, confirmations);
        Assert.Equal("4.2", await page.Locator("#wbc").InputValueAsync());
        Assert.Equal("2025-05-05", await page.Locator("#blood-draw-date").InputValueAsync());
        Assert.Empty(await page.Locator("#albumin").InputValueAsync());
        await paste.FillAsync(PhenoPanel);
        Assert.Equal(2, confirmations);
        Assert.Equal("44", await page.Locator("#albumin").InputValueAsync());

        // Opening the import link in this tab again must replace the receipt with fresh controls.
        await page.EvaluateAsync("location.hash='import-results'");
        await Assertions.Expect(box.GetByText("Paste", new() { Exact = true })).ToBeVisibleAsync();
        await page.GoBackAsync();
        await Assertions.Expect(box).ToHaveCountAsync(0);
        await page.GoForwardAsync();
        await box.GetByText("Paste", new() { Exact = true }).ClickAsync();
        await paste.FillAsync(PhenoPanel.Replace("albumin 44", "albumin 45"));
        Assert.Equal(3, confirmations);
        Assert.Single(await page.Locator(".result-import.is-loaded").AllAsync());
        await page.ReloadAsync();
        await Assertions.Expect(page.Locator("#wbc")).ToHaveValueAsync("6");
        Assert.Equal("45", await page.Locator("#albumin").InputValueAsync());
        Assert.Empty(await page.Locator("#blood-draw-date").InputValueAsync());
        Assert.Equal(0, await page.Locator(".result-import").CountAsync());
    }
}
