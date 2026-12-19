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

    internal static async Task<JsonNode> Rpc(HttpClient client, string method, object input)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = JsonContent.Create(new { jsonrpc = "2.0", id = 1, method, @params = input })
        };
        request.Headers.Accept.ParseAdd("application/json, text/event-stream");
        using var response = await client.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{response.StatusCode} {body[..Math.Min(body.Length, 500)]}");
        if (body.StartsWith("event:") || body.StartsWith("data:"))
            body = body.Split('\n').Last(l => l.StartsWith("data:"))[5..].Trim();
        var message = JsonNode.Parse(body)!;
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
    public async Task ConfiguredPluginLinkUsesTheDirectoryAndTheLocalMark()
    {
        const string listing = "https://chatgpt.com/plugins/lwc-test";
        await using var factory = new TestWebApplicationFactory(builder => builder.UseSetting("WorldCupPlugin:ListingUrl", listing));
        using var client = Client(factory);
        var html = await client.GetStringAsync("/ruleset");
        Assert.Contains($"href=\"{listing}\"", html);
        Assert.Contains("/assets/openai-blossom-white.svg?v=", html);
        Assert.Contains($"data-mcp-url=\"{PluginHost.McpUrl}\"", html);
        Assert.DoesNotContain("{{ASSET_", html);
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
        foreach (var topic in new[] { "history", "rules", "rejuvenation-olympics", "challenge" })
            Assert.NotEmpty(Data(await Call(client, "get_guide", new { topic }))["sections"]!.AsArray());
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
        var women = Data(await Call(client, "get_standings", new { filters = "Women's", region = "Europe" }));
        Assert.InRange(women["total"]!.GetValue<int>(), 1, field.Athletes.Count - 1);
        foreach (var view in new[] { "improvement", "bortz-improvement" })
        {
            var calendar = Data(await Call(client, "get_standings", new { view, year = 2025 }));
            Assert.Equal(2025, calendar["year"]!.GetValue<int>());
            Assert.DoesNotContain("macleod", calendar.ToString(), StringComparison.OrdinalIgnoreCase);
        }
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
        Assert.Equal("https://longevityworldcup.com/pheno-age#import-results", full["amateur"]!["import"]!.ToString());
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
