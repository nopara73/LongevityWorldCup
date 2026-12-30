using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.ChatGpt;
using LongevityWorldCup.Website.Middleware;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class WorldCupPluginTests
{
    internal static HttpClient Client(TestWebApplicationFactory factory) => factory.CreateClient(new()
    {
        BaseAddress = new Uri(PluginHost.Site), AllowAutoRedirect = false, HandleCookies = true
    });

    private static async Task<HttpResponseMessage> PostRpc(HttpClient client, object message)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = JsonContent.Create(message)
        };
        request.Headers.Accept.ParseAdd("application/json, text/event-stream");
        return await client.SendAsync(request);
    }

    private static async Task<JsonNode> ReadRpcMessage(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode} {body[..Math.Min(body.Length, 500)]}");
        if (body.StartsWith("event:") || body.StartsWith("data:"))
            body = body.Split('\n').Last(l => l.StartsWith("data:"))[5..].Trim();
        return JsonNode.Parse(body)!;
    }

    internal static async Task<JsonNode> Rpc(HttpClient client, string method, object input)
    {
        using var response = await PostRpc(client, new { jsonrpc = "2.0", id = 1, method, @params = input });
        var message = await ReadRpcMessage(response);
        Assert.Null(message["error"]);
        return message["result"]!;
    }

    internal static Task<JsonNode> Call(HttpClient c, string name, object args) =>
        Rpc(c, "tools/call", new { name, arguments = args });

    internal static JsonNode Data(JsonNode result)
    {
        Assert.False(result["isError"]?.GetValue<bool>() == true, result["content"]?[0]?["text"]?.ToString());
        return result["structuredContent"]!;
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://chatgpt.com/")]
    [InlineData("http://chatgpt.com/plugins/example")]
    [InlineData("https://chatgpt.com.example.org/plugins/example")]
    [InlineData("https://name@chatgpt.com/plugins/example")]
    public void MissingOrInvalidListingOmitsTheChatGptIcon(string? url)
        => Assert.Empty(HtmlInjectionMiddleware.PluginDirectoryLink(url));

    [Fact]
    public async Task ConfiguredPluginLinkUsesTheDirectoryAndTheWorldCupPhoenix()
    {
        const string listing = "https://chatgpt.com/plugins/lwc-test";
        await using var factory = new TestWebApplicationFactory(builder => builder.UseSetting("WorldCupPlugin:ListingUrl", listing));
        using var client = Client(factory);
        var html = await client.GetStringAsync("/ruleset");
        var start = html.IndexOf($"href=\"{listing}\"", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var link = html[start..html.IndexOf("</a>", start, StringComparison.Ordinal)];
        Assert.Contains("/assets/favicon-dark-192x192.png?v=", link);
        Assert.Contains(">ChatGPT</span>", link);
        Assert.Contains($"data-mcp-url=\"{PluginHost.McpUrl}\"", html);
        Assert.DoesNotContain("{{ASSET_", html);
    }

    [Fact]
    public async Task BrowserNavigationOffersSetupWithoutRedirectingStreamableHttpClients()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = Client(factory);
        using var browser = new HttpRequestMessage(HttpMethod.Get, "/mcp");
        browser.Headers.Accept.ParseAdd("text/html,application/xhtml+xml,*/*;q=0.8");
        using var redirect = await client.SendAsync(browser);
        Assert.Equal(HttpStatusCode.Found, redirect.StatusCode);
        Assert.Equal("/plugin/support#mcp", redirect.Headers.Location?.ToString());
        Assert.Contains(PluginHost.McpUrl, await client.GetStringAsync(redirect.Headers.Location));
        using var stream = new HttpRequestMessage(HttpMethod.Get, "/mcp");
        stream.Headers.Accept.ParseAdd("text/event-stream");
        using var response = await client.SendAsync(stream);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Contains("/mcp/server-card", string.Join(",", response.Headers.GetValues("Link")));
    }

    [Fact]
    public async Task InvalidInitializeParamsReturnBadRequestWithTheOriginalId()
    {
        var probe = new LogProbe();
        await using var factory = new TestWebApplicationFactory(b => b.ConfigureLogging(l => l.AddProvider(probe)));
        factory.UseKestrel(0);
        using var client = factory.CreateClient();
        var empty = new { jsonrpc = "2.0", id = 7, method = "initialize", @params = new { } };
        using var noAccept = await client.PostAsJsonAsync("/mcp", empty);
        Assert.Equal(HttpStatusCode.NotAcceptable, noAccept.StatusCode);

        foreach (var message in new object[]
        {
            empty,
            new { jsonrpc = "2.0", id = "init", method = "initialize",
                @params = new { protocolVersion = "2025-11-25", capabilities = new { }, clientInfo = new { name = "private-client" } } },
            new { jsonrpc = "2.0", id = 8, method = "initialize" },
            new { jsonrpc = "2.0", id = 9, method = "initialize", @params = (object?)null },
            new { jsonrpc = "2.0", id = 10, method = "initialize",
                @params = new { protocolVersion = "2025-11-25", capabilities = (object?)null, clientInfo = new { name = "test", version = "1" } } }
        })
        {
            using var response = await PostRpc(client, message);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
            var error = await response.Content.ReadFromJsonAsync<JsonNode>();
            Assert.Equal("2.0", error!["jsonrpc"]!.GetValue<string>());
            Assert.True(JsonNode.DeepEquals(JsonSerializer.SerializeToNode(message)!["id"], error["id"]));
            Assert.Equal(-32602, error["error"]!["code"]!.GetValue<int>());
            Assert.DoesNotContain("private-client", error.ToString());
        }
        Assert.DoesNotContain(probe.Messages, line => line.Contains("JsonException") || line.Contains("private-client"));
        var valid = await Rpc(client, "initialize", new
        {
            protocolVersion = "2025-11-25", capabilities = new { }, clientInfo = new { name = "test", version = "1" }
        });
        Assert.Equal(PluginHost.ServerName, valid["serverInfo"]!["name"]!.ToString());
    }

    private static JsonObject HandshakeFreeMetadata() => new()
    {
        ["io.modelcontextprotocol/protocolVersion"] = "2026-07-28",
        ["io.modelcontextprotocol/clientInfo"] = new JsonObject { ["name"] = "test", ["version"] = "1" },
        ["io.modelcontextprotocol/clientCapabilities"] = new JsonObject()
    };

    [Fact]
    public async Task InvalidToolNamesReturnInvalidParamsBeforeDispatch()
    {
        var probe = new LogProbe();
        await using var factory = new TestWebApplicationFactory(b => b.ConfigureLogging(l => l.AddProvider(probe)));
        using var client = Client(factory);
        foreach (var input in new object[]
        {
            new { name = (string?)null }, new { }, new { name = " " }, new { name = 1 },
            new { name = new[] { "private-tool" } }, new { name = new { value = "private-tool" } }
        })
        {
            using var response = await PostRpc(client, new { jsonrpc = "2.0", id = "call", method = "tools/call", @params = input });
            var message = await ReadRpcMessage(response);
            Assert.Equal("call", message["id"]!.GetValue<string>());
            Assert.DoesNotContain(probe.Messages, line => line.Contains("ArgumentNullException"));
            Assert.NotNull(message["error"]);
            Assert.Equal(-32602, message["error"]!["code"]!.GetValue<int>());
            Assert.Null(message["result"]);
            Assert.DoesNotContain("private-tool", message.ToString());
        }
        Assert.Contains(probe.Messages, line => line.Contains("Operation=mcp-tool"));
        Assert.DoesNotContain(probe.Messages, line => line.Contains("JsonException") || line.Contains("private-tool"));
    }

    [Fact]
    public async Task RejectedResourceReadsReturnProtocolErrorsWithoutLoggingTheUri()
    {
        var probe = new LogProbe();
        await using var factory = new TestWebApplicationFactory(b => b.ConfigureLogging(l => l.AddProvider(probe)));
        using var client = Client(factory);

        async Task Reject(object? input, int code)
        {
            using var response = await PostRpc(client, new { jsonrpc = "2.0", id = "read", method = "resources/read", @params = input });
            var message = await ReadRpcMessage(response);
            Assert.Equal("read", message["id"]!.GetValue<string>());
            Assert.Equal(code, message["error"]!["code"]!.GetValue<int>());
            Assert.Null(message["result"]);
            Assert.DoesNotContain("private-resource", message.ToString());
        }

        const string uri = "ui://longevity-world-cup/private-resource.html";
        await Reject(new { uri }, -32002);
        await Reject(new { uri = "file:///private-resource" }, -32002);
        await Reject(null, -32602);
        await Reject(new { }, -32602);
        await Reject(new { uri = 1 }, -32602);

        client.DefaultRequestHeaders.Add("MCP-Protocol-Version", "2026-07-28");
        client.DefaultRequestHeaders.Add("Mcp-Method", "resources/read");
        client.DefaultRequestHeaders.Add("Mcp-Name", uri);
        await Reject(new { uri, _meta = HandshakeFreeMetadata() }, -32602);
        Assert.Contains(probe.Messages, line => line.Contains("Operation=mcp-resource"));
        Assert.DoesNotContain(probe.Messages, line => line.Contains("ReadResource") || line.Contains("private-resource"));
    }

    [Fact]
    public async Task InitializeStaysRemovedForTheHandshakeFreeProtocol()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = Client(factory);
        client.DefaultRequestHeaders.Add("MCP-Protocol-Version", "2026-07-28");
        client.DefaultRequestHeaders.Add("Mcp-Method", "initialize");
        using var response = await PostRpc(client, new { jsonrpc = "2.0", id = 1, method = "initialize", @params = new { _meta = HandshakeFreeMetadata() } });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<JsonNode>();
        Assert.Equal(-32601, error!["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public async Task DiscoveryLinksLeadToTheRunningServerAndItsCurrentTools()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = Client(factory);
        var home = await client.GetStringAsync("/");
        Assert.Contains("rel=\"llms\" href=\"/llms.txt\"", home);
        Assert.Contains("rel=\"llms-full\" href=\"/llms-full.txt\"", home);
        Assert.Contains("rel=\"agent-manifest\" href=\"/.well-known/agent-card.json\"", home);
        Assert.Contains("rel=\"api\" href=\"/swagger/v1/swagger.json\"", home);
        Assert.Contains("rel=\"service-desc\" href=\"/swagger/v1/swagger.json\"", home);
        Assert.Contains($"rel=\"mcp\" href=\"{PluginHost.McpUrl}\"", home);
        Assert.Contains($"href=\"{PluginHost.McpUrl}/server-card\"", home);
        Assert.DoesNotContain("{{MCP_URL}}", home);
        var calculators = new[] { PluginHost.Site + "/pheno-age", PluginHost.Site + "/bortz-age" };
        var summary = await client.GetStringAsync("/llms.txt");
        var full = await client.GetStringAsync("/llms-full.txt");
        Assert.Contains("## Positioning Notes", full);
        foreach (var text in new[] { summary, full })
        {
            Assert.Contains("## Definition", text);
            Assert.Contains(PluginHost.Site + "/privacy", text);
        }
        foreach (var text in new[] { summary, full, await client.GetStringAsync("/ai/index.md") })
        {
            Assert.All(calculators, url => Assert.Contains(url, text));
            Assert.Contains($"({PluginHost.McpUrl})", text);
            Assert.Contains("Streamable HTTP", text);
            Assert.Contains("tools/list", text);
            Assert.Contains("/plugin/support#mcp", text);
        }
        var agent = JsonNode.Parse(await client.GetStringAsync("/.well-known/agent-card.json"))!;
        foreach (var url in calculators)
            Assert.Single(agent["publicPages"]!.AsArray(), page => page!["url"]!.ToString() == url);
        var mcp = agent["mcp"]!;
        Assert.Equal(PluginHost.McpUrl, agent["resources"]!["mcp"]!.ToString());
        Assert.Equal(PluginHost.McpUrl, mcp["url"]!.ToString());
        Assert.Equal("none", mcp["authentication"]!.ToString());
        using var catalog = await client.GetAsync("/.well-known/ai-catalog.json");
        Assert.Equal("application/ai-catalog+json", catalog.Content.Headers.ContentType!.MediaType);
        var entry = Assert.Single(JsonNode.Parse(await catalog.Content.ReadAsStringAsync())!["entries"]!.AsArray())!;
        Assert.Equal(mcp["serverCard"]!.ToString(), entry["url"]!.ToString());
        using var response = await client.GetAsync(entry["url"]!.ToString());
        Assert.Equal("application/mcp-server-card+json", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal(response.Content.Headers.ContentType.MediaType, entry["type"]!.ToString());
        var card = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        var registry = JsonNode.Parse(await client.GetStringAsync("/server.json"))!;
        Assert.True(JsonNode.DeepEquals(registry, JsonNode.Parse(await client.GetStringAsync("/.well-known/mcp.json"))));
        Assert.NotEqual(registry["$schema"]!.ToString(), card["$schema"]!.ToString());
        Assert.True(JsonNode.DeepEquals(registry["remotes"], card["remotes"]));
        var remote = Assert.Single(card["remotes"]!.AsArray())!;
        Assert.Equal("streamable-http", remote["type"]!.ToString());
        Assert.Equal(PluginHost.McpUrl, remote["url"]!.ToString());
        var init = await Rpc(client, "initialize", new { protocolVersion = "2025-11-25", capabilities = new { }, clientInfo = new { name = "discovery", version = "1" } });
        var info = init["serverInfo"]!;
        Assert.EndsWith("/" + info["name"], card["name"]!.ToString());
        foreach (var field in new[] { "title", "version", "description", "websiteUrl", "icons" })
        {
            Assert.NotNull(info[field]);
            Assert.True(JsonNode.DeepEquals(card[field], info[field]), $"Mismatched serverInfo.{field}");
        }
        var tools = (await Rpc(client, "tools/list", new { }))["tools"]!.AsArray().Select(t => t!["name"]!.ToString()).ToArray();
        Assert.Equal(tools, mcp["tools"]!.AsArray().Select(t => t!.ToString()));
        Assert.All(tools, name => Assert.Contains($"`{name}`", full));
        var sitemap = await client.GetStringAsync("/sitemap.xml");
        Assert.Contains(entry["url"]!.ToString(), sitemap);
        Assert.Contains(PluginHost.Site + "/plugin/support", sitemap);
        Assert.DoesNotContain($">{PluginHost.McpUrl}<", sitemap);
    }

    [Fact]
    public async Task AnonymousReadOnlyCompetitionTools()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = Client(factory);
        var init = await Rpc(client, "initialize", new { protocolVersion = "2025-11-25", capabilities = new { }, clientInfo = new { name = "integration", version = "1" } });
        Assert.Equal("longevity-world-cup", init["serverInfo"]!["name"]!.ToString());
        var tools = (await Rpc(client, "tools/list", new { }))["tools"]!.AsArray();
        Assert.Equal(PluginTool.All.Count, tools.Count);
        foreach (var tool in tools)
        {
            Assert.True(tool!["annotations"]!["readOnlyHint"]!.GetValue<bool>());
            Assert.Equal("noauth", Assert.Single(tool["_meta"]!["securitySchemes"]!.AsArray())!["type"]!.ToString());
            Assert.False(tool["inputSchema"]!["additionalProperties"]!.GetValue<bool>());
            Assert.Equal("object", tool["outputSchema"]!["type"]!.ToString());
            Assert.NotNull(tool["outputSchema"]!["properties"]!["source"]);
        }
        JsonNode Tool(string name) => tools.Single(t => t!["name"]!.ToString() == name)!;
        foreach (var (name, list, expected) in new[]
        {
            ("find_athletes", "rows", "archived"), ("get_standings", "rows", "members"),
            ("compare_athletes", "athletes", "rankedTestDate"), ("get_challenge", "rows", "checkedInDays")
        })
        {
            var items = Tool(name)["outputSchema"]!["properties"]![list]!["items"];
            Assert.Contains(expected, items!.ToString());
        }
        var days = Tool("get_highlights")["inputSchema"]!["properties"]!["days"]!;
        Assert.Equal(1, days["minimum"]!.GetValue<int>());
        Assert.Equal(365, days["maximum"]!.GetValue<int>());
        var badDays = await Call(client, "get_highlights", new { days = 366 });
        Assert.True(badDays["isError"]!.GetValue<bool>());
        Assert.Contains("days", badDays["content"]![0]!["text"]!.ToString());
        var badClock = await Call(client, "preview_rank", new { clock = "oops", difference = -5 });
        Assert.Contains("pheno", badClock.ToString());
        Assert.DoesNotContain("oops", badClock.ToString());
        foreach (var name in new[] { "get_my_progress", "preview_join", "get_discussions", "confirm_check_in", "preview_guess" })
            Assert.True((await Call(client, name, new { }))["isError"]!.GetValue<bool>());
        var invalid = await Call(client, "preview_rank", new { clock = "pheno", difference = -5, birthDay = 12 });
        Assert.True(invalid["isError"]!.GetValue<bool>());
        var publicData = Data(await Call(client, "compare_athletes", new { athlete = "michael-lustgarten", opponent = "siim-land" }));
        Assert.Equal(2, publicData["athletes"]!.AsArray().Count);
        Assert.DoesNotContain("MediaContact", publicData.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DateOfBirth", publicData.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Biomarkers", publicData.ToString(), StringComparison.OrdinalIgnoreCase);
        var history = Data(await Call(client, "get_season", new { year = 2025 }));
        Assert.Equal(20, history["total"]!.GetValue<int>());
        var finish = Data(await Call(client, "get_season", new { year = 2025, athlete = "michael-lustgarten" }));
        Assert.Equal(1, Assert.Single(finish["rows"]!.AsArray())!["rank"]!.GetValue<int>());
        var absent = Data(await Call(client, "get_season", new { year = 2025, athlete = "unlisted" }));
        Assert.True(absent["published"]!.GetValue<bool>());
        Assert.Empty(absent["rows"]!.AsArray());
        Assert.Equal(0, Data(await Call(client, "get_season", new { year = 2099 }))["total"]!.GetValue<int>());
        var profiles = Data(await Call(client, "find_athletes", new { name = "MacLeod" }))["rows"]!.AsArray();
        Assert.Contains(profiles, r => r!["archived"]?.GetValue<bool>() == true && r["rank"] == null);
        foreach (var topic in new[] { "history", "rules", "challenge" })
            Assert.NotEmpty(Data(await Call(client, "get_guide", new { topic }))["sections"]!.AsArray());
        var transition = Data(await Call(client, "get_guide", new { topic = "rejuvenation-olympics" }))["sections"]!
            .AsArray().Select(section => section!.GetValue<string>()).ToArray();
        Assert.Contains("This is blood sport.", transition);
        Assert.Contains("Coming from the Rejuvenation Olympics?", transition);
        foreach (var page in new[] { "/plugin/terms", "/plugin/support" })
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(page)).StatusCode);
        foreach (var page in new[] { "/oauth/authorize", "/.well-known/oauth-protected-resource/mcp", "/.well-known/oauth-authorization-server" })
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(page)).StatusCode);
        var events = factory.Services.GetRequiredService<EventDataService>();
        events.CreateCustomEvent("Public competition news", "A result");
        events.CreateCustomEvent("Private competition news", "Hidden", visibleOnWebsite: false);
        var news = Data(await Call(client, "get_highlights", new { }));
        Assert.Contains("Public competition news", news.ToString());
        Assert.DoesNotContain("Private competition news", news.ToString());
        Assert.DoesNotContain("TestResultAccepted", news.ToString());
        Assert.NotNull(Data(await Call(client, "get_challenge", new { }))["scoringWindow"]);
    }

    [Fact]
    public async Task SearchAndAthleteToolsAgreeOnPublicNamesAndRouteSlugs()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = Client(factory);
        async Task<JsonNode> Read(string tool, object input) => Data(await Call(client, tool, input));

        var search = await Read("find_athletes", new { name = "Lustgarten,   Michael" });
        var slug = Assert.Single(search["rows"]!.AsArray())!["slug"]!.ToString();
        Assert.Equal("michael-lustgarten", slug);
        var exact = await Read("find_athletes", new { name = "David" });
        Assert.Equal("david", exact["rows"]![0]!["slug"]!.ToString());
        var alias = await Read("find_athletes", new { name = "Duncan McLeod" });
        var archived = Assert.Single(alias["rows"]!.AsArray())!;
        Assert.Equal("duncan-macleod", archived["slug"]!.ToString());
        Assert.True(archived["archived"]!.GetValue<bool>());
        Assert.Null(archived["rank"]);

        var comparison = await Read("compare_athletes", new { athlete = "Michael Lustgarten", opponent = "Siim Land" });
        var bySlug = await Read("compare_athletes", new { athlete = slug, opponent = "siim_land" });
        Assert.True(JsonNode.DeepEquals(bySlug, comparison));
        Assert.Equal(slug, (await Read("get_standings", new { around = "Michael Lustgarten, PhD" }))["around"]!.ToString());
        Assert.Equal(slug, (await Read("get_rank_changes", new { athlete = "Lustgarten, Michael" }))["rows"]![0]!["slug"]!.ToString());
        Assert.EndsWith("/athlete/" + slug, (await Read("list_events", new { athlete = "Michael Lustgarten" }))["source"]!.ToString());
        var finish = await Read("get_season", new { year = 2025, athlete = "Michael Lustgarten" });
        var winner = Assert.Single(finish["rows"]!.AsArray())!;
        Assert.Equal(1, winner["rank"]!.GetValue<int>());
        Assert.Equal(slug, winner["slug"]!.ToString());
        Assert.Equal(PluginHost.Site + "/athlete/" + slug, winner["url"]!.ToString());
        var archive = await Read("compare_athletes", new { athlete = "Duncan MacLeod" });
        Assert.True(JsonNode.DeepEquals(archived, archive["athletes"]![0]));
        Assert.Empty(archive["headToHead"]!.AsArray());
        var partial = await Call(client, "compare_athletes", new { athlete = "Michael" });
        Assert.True(partial["isError"]!.GetValue<bool>());
        Assert.Contains("find_athletes", partial["content"]![0]!["text"]!.ToString());
        var duplicate = await Call(client, "compare_athletes", new { athlete = "Michael Lustgarten", opponent = slug });
        Assert.True(duplicate["isError"]!.GetValue<bool>());
    }

    [Fact]
    public void AmbiguousFoldedNamesRequireAChoiceButSlugsRemainDefinitive()
    {
        PluginAthleteQuery.Identity[] people = [new("rene_one", "René García"), new("rene_two", "Rene Garcia")];
        Assert.Throws<PluginInputException>(() => new PluginAthleteQuery("Garcia, Rene").Resolve(people));
        Assert.Equal("rene_two", new PluginAthleteQuery("rene-two").Resolve(people));
        Assert.Equal("rene_one", new PluginAthleteQuery("Rene Garcia").Resolve(people.Take(1)));
    }

    [Fact]
    public async Task ComparisonUsesRankedTestsAndOnlyReportsGapsBetweenComparableScores()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = Client(factory);
        var provider = factory.Services.GetRequiredService<IAthleteSnapshotProvider>();
        var field = new PublicLeaderboardSnapshot(provider.GetAthletesSnapshot(), DateTime.UtcNow.Date);
        var pro = field.Athletes.First(a => a.IsPro && a.Stats.PhenoRankResult != null);
        var amateur = field.Athletes.First(a => !a.IsPro && a.Stats.PhenoRankResult != null);
        var pair = Data(await Call(client, "compare_athletes", new { athlete = amateur.Row.RouteSlug, opponent = pro.Row.RouteSlug }));
        var first = pair["athletes"]![0]!;
        Assert.Equal(amateur.Stats.PhenoRankResult!.DateUtc.ToString("yyyy-MM-dd"), first["rankedTestDate"]!["pheno"]!.ToString());
        Assert.Null(first["rankedTestDate"]!["bortz"]);
        Assert.Equal(pro.Stats.BortzRankResult!.DateUtc.ToString("yyyy-MM-dd"), pair["athletes"]![1]!["rankedTestDate"]!["bortz"]!.ToString());
        var gaps = pair["headToHead"]!.AsArray().OfType<JsonObject>().ToDictionary(g => g["league"]!.ToString());
        Assert.DoesNotContain("bortz", gaps.Keys);
        var ultimate = gaps["ultimate"];
        Assert.Equal(pro.Row.RouteSlug, ultimate["aheadSlug"]!.ToString());
        Assert.Equal(amateur.Row.Rank - pro.Row.Rank, ultimate["placesApart"]!.GetValue<int>());
        Assert.True(ultimate["decidedByTrack"]!.GetValue<bool>());
        Assert.Null(ultimate["yearsToTie"]);
        var pheno = gaps["pheno"];
        Assert.False(pheno["decidedByTrack"]!.GetValue<bool>());
        Assert.Equal(Math.Abs(pro.Stats.PhenoRankResult!.AgeReduction - amateur.Stats.PhenoRankResult.AgeReduction),
            pheno["yearsToTie"]!.GetValue<double>());
    }

    [Fact]
    public void FlagGapsPreserveSharedRanksAndNeverSubtractDifferentClocks()
    {
        var teams = FlagLeaderboard.Build(new[] { "Australia", "Hungary", "Germany" }.SelectMany(flag =>
            Enumerable.Range(1, 3).Select(n => FlagLeaderboardTests.Athlete(flag + n, flag, -20, flag == "Germany" ? null : -10))), "ultimate");
        var field = new PluginQueries.FlagField("ultimate", "Ultimate", "/leaderboard?group=flags", teams);
        var tie = field.Compare(teams[1].Flag, teams[0].Flag);
        Assert.Equal("tied", tie.Status);
        Assert.Equal(0, tie.PlacesApart);
        Assert.Equal(0d, tie.YearsToTie);
        Assert.Null(tie.Ahead);
        var different = field.Compare(teams[2].Flag, teams[0].Flag);
        Assert.Equal("clockPriority", different.Status);
        Assert.Equal("Australia", different.Ahead);
        Assert.Equal(2, different.PlacesApart);
        Assert.Null(different.YearsToTie);
    }

    [Fact]
    public async Task ViewsAndHypotheticalsUseTheWebField()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = Client(factory);
        var provider = factory.Services.GetRequiredService<IAthleteSnapshotProvider>();
        var field = new PublicLeaderboardSnapshot(provider.GetAthletesSnapshot(), DateTime.UtcNow.Date, provider.GetArchivedProfiles());
        foreach (var view in LeaderboardViewCatalog.Views)
        {
            var expected = field.Select(view.HtmlPath, Microsoft.AspNetCore.Http.QueryCollection.Empty).Snapshot.Rows;
            var result = Data(await Call(client, "get_standings", new { view = view.Slug }));
            Assert.Equal(expected.Count, result["total"]!.GetValue<int>());
            Assert.Equal(expected.Take(10).Select(a => a.RouteSlug), result["rows"]!.AsArray().Select(r => r!["slug"]!.ToString()));
            Assert.Equal(expected.Take(10).Select(a => a.EffectiveAgeReductionYears),
                result["rows"]!.AsArray().Select(r => r!["score"]?.GetValue<double>()));
            var teams = field.Select(view.HtmlPath, new Microsoft.AspNetCore.Http.QueryCollection(
                new Dictionary<string, Microsoft.Extensions.Primitives.StringValues> { ["group"] = "flags" })).FlagTeams;
            var teamPage = Data(await Call(client, "get_standings", new { view = view.Slug, byFlag = true }));
            Assert.Equal(teams.Count, teamPage["total"]!.GetValue<int>());
            Assert.Equal(teams.Take(10).Select(t => (t.Flag.Name, t.Rank, t.Score)),
                teamPage["rows"]!.AsArray().Select(r => (r!["name"]!.ToString(), r["rank"]?.GetValue<int>(), r["score"]!.GetValue<double>())));
        }
        var target = field.Athletes[17].Row;
        var centered = Data(await Call(client, "get_standings", new { around = target.RouteSlug }));
        Assert.Equal(12, centered["offset"]!.GetValue<int>());
        Assert.Equal(target.RouteSlug, centered["rows"]![5]!["slug"]!.ToString());
        Assert.True((await Call(client, "get_standings", new { around = "connor-macleod" }))["isError"]!.GetValue<bool>());
        var leader = field.Athletes.First();
        var score = leader.Metric("ultimate")!.Value;
        var tie = Data(await Call(client, "preview_rank", new { clock = "bortz", difference = score }));
        Assert.Equal(1, tie["first"]!.GetValue<int>());
        Assert.True(tie["last"]!.GetValue<int>() > 1);
        Assert.Null(tie["projection"]);
        var amateur = field.Athletes.First(a => !a.IsPro);
        var pheno = Data(await Call(client, "preview_rank", new { clock = "pheno", difference = amateur.Metric("ultimate") ?? 0 }));
        Assert.Equal(amateur.Row.Rank, pheno["first"]!.GetValue<int>());
        Assert.Equal(1, pheno["trackFirst"]!.GetValue<int>());
        Assert.Equal(field.Athletes.Count(a => !a.IsPro) + 1, pheno["trackTotal"]!.GetValue<int>());
        Assert.Null(pheno["nextAhead"]);
        var last = Data(await Call(client, "preview_rank", new { clock = "pheno", difference = 100 }));
        Assert.True(last["yearsToTie"]!.GetValue<double>() > 0);
        Assert.Equal(field.Athletes.Last().Row.RouteSlug, last["nextAhead"]!["slug"]!.ToString());
        Assert.True(pheno["last"]!.GetValue<int>() > amateur.Row.Rank);
        foreach (var clock in new[] { "pheno", "bortz" })
        {
            var rows = field.Select(LeaderboardViewCatalog.Find(clock)!.HtmlPath, Microsoft.AspNetCore.Http.QueryCollection.Empty).Snapshot.Rows;
            var difference = rows[rows.Count / 2].EffectiveAgeReductionYears!.Value;
            var projected = Data(await Call(client, "preview_rank", new { clock, difference }));
            var league = projected["clockLeague"]!;
            var first = rows.First(r => r.EffectiveAgeReductionYears == difference).Rank;
            var lastEqual = rows.Last(r => r.EffectiveAgeReductionYears == difference).Rank;
            Assert.Equal(first, league["first"]!.GetValue<int>());
            Assert.Equal(lastEqual + 1, league["last"]!.GetValue<int>());
            Assert.Equal(rows.Count + 1, league["total"]!.GetValue<int>());
            Assert.Equal(rows[first - 2].RouteSlug, league["nextAhead"]!["slug"]!.ToString());
            Assert.Equal(difference - rows[first - 2].EffectiveAgeReductionYears, league["yearsToTie"]!.GetValue<double>());
            if (clock == "pheno") Assert.True(league["total"]!.GetValue<int>() > projected["trackTotal"]!.GetValue<int>());
            else Assert.Equal(projected["trackFirst"]!.GetValue<int>(), first);
        }
        var women = Data(await Call(client, "get_standings", new { filters = "Women's", region = "Europe" }));
        Assert.InRange(women["total"]!.GetValue<int>(), 1, field.Athletes.Count - 1);
        foreach (var view in new[] { "improvement", "bortz-improvement" })
        {
            var calendar = Data(await Call(client, "get_standings", new { view, year = 2025 }));
            Assert.Equal(2025, calendar["year"]!.GetValue<int>());
            Assert.DoesNotContain("macleod", calendar.ToString(), StringComparison.OrdinalIgnoreCase);
        }

        // A year-specific tool request must not remove panels from the live leaderboard.
        Assert.True(JsonNode.DeepEquals(field.Source, provider.GetPublicLeaderboard(field.AsOf).Source));
    }

    [Fact]
    public async Task OnlySuccessfulToolCallsContributeToAnonymousMcpCounts()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = Client(factory);
        var stats = factory.Services.GetRequiredService<SiteStatisticsService>();
        await Rpc(client, "tools/list", new { });
        await Rpc(client, "resources/read", new { uri = PluginTool.PreviousResource });
        Assert.True((await Call(client, "not_a_tool", new { }))["isError"]!.GetValue<bool>());
        Assert.True((await Call(client, "preview_rank", new { clock = "invalid" }))["isError"]!.GetValue<bool>());
        Assert.True((await Call(client, "check_entry", new { drawYear = 9999 }))["isError"]!.GetValue<bool>());
        Assert.Empty((await stats.GetDashboardAsync(new())).AiReferrals.McpUsage.ByTool);

        async Task<JsonNode> Run(string agent, string name, object input)
        {
            client.DefaultRequestHeaders.UserAgent.Clear();
            client.DefaultRequestHeaders.UserAgent.ParseAdd(agent);
            return Data(await Call(client, name, input));
        }
        var rank = await Run("Example-Private/2.0", "preview_rank", new { clock = "bortz", difference = -2.3456 });
        Assert.Equal("https://longevityworldcup.com/bortz-age?utm_source=mcp#import-results", rank["import"]!.ToString());
        Assert.Contains("Join the leaderboard", rank["next"]!.ToString());
        await Run("LWC-Release-Check/1", "check_entry", new { });
        await Run("ProofBench/1", "check_entry", new { });
        await Run("codex_cli_rs/1", "censor_proof", new { });
        var dashboard = await stats.GetDashboardAsync(new());
        Assert.Empty(dashboard.Events);
        var usage = dashboard.AiReferrals.McpUsage;
        Assert.Equal(new McpCounts("Total", 1, 1, 1, 1), usage.Totals);
        Assert.Contains(new McpCounts("get_proof_redaction_guide", 0, 1, 0, 0), usage.ByTool);
        Assert.Contains(new McpCounts("check_entry", 0, 0, 1, 1), usage.ByTool);
        Assert.Equal(1, usage.ByDay.Sum(d => d.Other));
        var raw = JsonSerializer.Serialize(usage);
        Assert.DoesNotContain("2.3456", raw);
        Assert.DoesNotContain("Example-Private", raw);
        Assert.DoesNotContain("bortz", raw);
        Assert.Equal(usage.Totals, (await stats.GetDashboardAsync(new())).AiReferrals.McpUsage.Totals);
    }

    [Fact]
    public async Task MarkerReferenceReturnsTheCompetitionListsWithoutAssessingAPanel()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = Client(factory);
        var tools = (await Rpc(client, "tools/list", new { }))["tools"]!.AsArray();
        var guide = tools.Single(t => t!["name"]!.ToString() == "get_guide")!;
        Assert.Null(guide["_meta"]!["ui"]);
        Assert.Null(guide["_meta"]!["openai/outputTemplate"]);
        Assert.Contains(guide["inputSchema"]!["properties"]!["topic"]!["enum"]!.AsArray(), v => v!.ToString() == "markers");

        var data = Data(await Call(client, "get_guide", new { topic = "markers" }));
        Assert.Equal(PluginHost.Site + "/ruleset", data["source"]!.ToString());
        Assert.Null(data["kind"]);
        Assert.DoesNotContain("missing", data.ToString(), StringComparison.OrdinalIgnoreCase);
        var sections = data["sections"]!.AsArray();
        foreach (var (track, panel, calculator) in new[] {
            ("Amateur", BiomarkerPanelRequirements.Pheno, PluginEntry.Amateur),
            ("Pro", BiomarkerPanelRequirements.Bortz, PluginEntry.Pro) })
        {
            var list = sections.Single(s => s!.ToString().StartsWith(track, StringComparison.Ordinal))!.ToString();
            Assert.Contains($"{panel.Count} markers", list);
            Assert.Contains(calculator + PluginEntry.Import, list);
            foreach (var marker in panel) Assert.Contains($"({marker.Id})", list);
        }
        var invalid = await Call(client, "get_guide", new { topic = "markers", markers = new[] { "albumin" } });
        Assert.True(invalid["isError"]!.GetValue<bool>());
    }

    [Fact]
    public async Task CheckEntryRequiresOnePanelAndOnlyAcceptsMarkerIds()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = Client(factory);
        var pheno = BiomarkerPanelRequirements.Pheno.Select(m => m.Id).ToArray();
        var bortz = BiomarkerPanelRequirements.Bortz.Select(m => m.Id).ToArray();
        Assert.Equal(9, pheno.Length);
        Assert.Equal(22, bortz.Length);
        var partial = Data(await Call(client, "check_entry", new { markers = pheno.Where(m => m != "crp") }));
        Assert.Equal("CRP", Assert.Single(partial["amateur"]!["missing"]!.AsArray())!.ToString());
        Assert.Equal("missingMarkers", partial["amateur"]!["status"]!.ToString());
        Assert.Equal(14, partial["pro"]!["missing"]!.AsArray().Count);
        var full = Data(await Call(client, "check_entry", new { markers = pheno }));
        Assert.Equal("panelReady", full["amateur"]!["status"]!.ToString());
        Assert.Equal(13, full["pro"]!["missing"]!.AsArray().Count);
        Assert.Equal("https://longevityworldcup.com/pheno-age?utm_source=mcp#import-results", full["amateur"]!["import"]!.ToString());
        foreach (var invalid in new object[] { new { markers = new[] { "albumin", "albumin" } },
            new { markers = new[] { "creatinine 74" } }, new { markers = new[] { "age" } },
            new { markers = new[] { pheno, pheno } }, new { drawYear = 9999 }, new { birthDate = "1973-04-05" } })
            Assert.True((await Call(client, "check_entry", invalid))["isError"]!.GetValue<bool>());

        var close = SeasonFinalizerService.ClosesAtUtc;
        var season = SeasonFinalizerService.SeasonYear;
        string Status(object input, DateTime now) => JsonSerializer.SerializeToNode(
            PluginEntry.Check(JsonSerializer.SerializeToElement(input), now), PluginHost.Json)!["pro"]!["status"]!.ToString();
        Assert.Equal("checkDrawYear", Status(new { markers = bortz }, close.AddSeconds(-1)));
        Assert.Equal("outsideSeason", Status(new { markers = bortz, drawYear = season - 1 }, close.AddSeconds(-1)));
        Assert.Equal("panelReady", Status(new { markers = bortz, drawYear = season }, close.AddSeconds(-1)));
        Assert.Equal("seasonClosed", Status(new { markers = bortz, drawYear = season }, close));
    }

    [Fact]
    public async Task SensitiveValuesAreRejectedAndDoNotReachLogsOrPublicResults()
    {
        var probe = new LogProbe();
        await using var factory = new TestWebApplicationFactory(b => b.ConfigureLogging(l => l.AddProvider(probe)));
        using var client = Client(factory);
        const string address = "canary@example.invalid";
        const string token = "canary-private-token";
        const string link = "https://longevityworldcup.com/access?token=" + token;
        var events = factory.Services.GetRequiredService<EventDataService>();
        events.CreateCustomEvent("Test " + address, link + " albumin 47.12345", visibleOnWebsite: true);
        var response = Data(await Call(client, "get_highlights", new { })).ToString();
        Assert.Contains("[private details omitted]", response);
        Assert.DoesNotContain(token, response);
        Assert.DoesNotContain(address, response);
        Assert.DoesNotContain("47.12345", response);
        foreach (var item in new[] { link, address, "glucose 47.12345 mg/dL", "Bearer canary-secret" })
        {
            var error = await Call(client, "find_athletes", new { name = item });
            Assert.True(error["isError"]!.GetValue<bool>());
            Assert.DoesNotContain(item, error.ToString());
        }
        Assert.DoesNotContain(probe.Messages, line => line.Contains(token) || line.Contains(address) ||
            line.Contains("47.12345") || line.Contains("canary-secret"));
    }

    [Fact]
    public async Task ExpensiveLookupsShareABudgetWhileGuidesAndDiscoveryStayAvailable()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = Client(factory);
        for (var i = 0; i < 60; i++) Data(await Call(client, "list_divisions", new { }));
        var rejection = await Call(client, "list_leagues", new { });
        Assert.True(rejection["isError"]!.GetValue<bool>());
        Assert.Contains("minute", rejection["content"]![0]!["text"]!.ToString());
        Data(await Call(client, "open_calculator", new { }));
        Assert.NotNull((await Rpc(client, "tools/list", new { }))["tools"]);
    }

    [Fact]
    public void RepeatedRejectionsAcrossAddressesLogOnlyTheCategoryAndCount()
    {
        var probe = new LogProbe();
        using var factory = LoggerFactory.Create(builder => builder.AddProvider(probe));
        var clock = new ScheduledTimeProvider(DateTimeOffset.UtcNow);
        using var events = new SecurityEvents(factory.CreateLogger<SecurityEvents>(), clock);
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        for (var i = 0; i < 7; i++)
        {
            context.Connection.RemoteIpAddress = IPAddress.Parse($"192.0.2.{i + 1}");
            context.Request.Headers.UserAgent = $"private-client-{i}";
            events.Rejected(context, "mcp-resource", -32002, "private-target");
        }
        Assert.Single(probe.Messages, line => line.Contains("three clients"));
        Assert.DoesNotContain(probe.Messages, line => line.Contains("private-") || line.Contains("192.0.2."));
    }

    private sealed class LogProbe : ILoggerProvider, ILogger
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Messages { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error, Func<TState, Exception?, string> formatter)
            => Messages.Enqueue(formatter(state, error) + error);
        public void Dispose() { }
    }
}
