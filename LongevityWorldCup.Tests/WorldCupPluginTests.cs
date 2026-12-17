using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.ChatGpt;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class WorldCupPluginTests
{
    private static HttpClient Client(TestWebApplicationFactory factory) => factory.CreateClient(new()
    {
        BaseAddress = new Uri(PluginHost.Site), AllowAutoRedirect = false, HandleCookies = true
    });

    private static async Task<JsonNode> Rpc(HttpClient client, string method, object input)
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

    private static JsonNode Data(JsonNode result)
    {
        Assert.False(result["isError"]?.GetValue<bool>() == true, result["content"]?[0]?["text"]?.ToString());
        return result["structuredContent"]!;
    }

    [Fact]
    public async Task ProtocolPublicAndProtectedTools()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = Client(factory);
        var init = await Rpc(client, "initialize", new { protocolVersion = "2025-11-25", capabilities = new { }, clientInfo = new { name = "integration", version = "1" } });
        Assert.Equal("longevity-world-cup", init["serverInfo"]!["name"]!.ToString());
        var tools = (await Rpc(client, "tools/list", new { }))["tools"]!.AsArray();
        Assert.Equal(PluginTool.All.Count, tools.Count);
        foreach (var tool in tools)
        {
            var write = tool!["name"]!.ToString().StartsWith("confirm_");
            Assert.Equal(!write, tool["annotations"]!["readOnlyHint"]!.GetValue<bool>());
            if (write) Assert.Equal("app", Assert.Single(tool["_meta"]!["ui"]!["visibility"]!.AsArray())!.ToString());
        }
        var gated = await Call(client, "get_my_progress", new { });
        Assert.NotNull(gated["_meta"]!["mcp/www_authenticate"]);
        var invalid = await Call(client, "preview_rank", new { clock = "pheno", difference = -5, birthDay = 12 });
        Assert.True(invalid["isError"]!.GetValue<bool>());
        var publicData = Data(await Call(client, "compare_athletes", new { athlete = "michael-lustgarten", opponent = "siim-land" }));
        Assert.Equal(2, publicData["athletes"]!.AsArray().Count);
        Assert.DoesNotContain("MediaContact", publicData.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DateOfBirth", publicData.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Biomarkers", publicData.ToString(), StringComparison.OrdinalIgnoreCase);
        var history = Data(await Call(client, "get_season", new { year = 2025 }));
        Assert.Equal(20, history["total"]!.GetValue<int>());
        Assert.Equal(0, Data(await Call(client, "get_season", new { year = 2099 }))["total"]!.GetValue<int>());
        var profiles = Data(await Call(client, "find_athletes", new { name = "MacLeod" }))["rows"]!.AsArray();
        Assert.Contains(profiles, r => r!["archived"]?.GetValue<bool>() == true && r["rank"] == null);
        foreach (var topic in new[] { "history", "rules", "rejuvenation-olympics", "challenge" })
            Assert.NotEmpty(Data(await Call(client, "get_guide", new { topic }))["sections"]!.AsArray());
        foreach (var page in new[] { "/plugin/terms", "/plugin/support", "/.well-known/oauth-protected-resource/mcp", "/.well-known/oauth-authorization-server" })
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(page)).StatusCode);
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
        var leader = field.Athletes.First();
        var score = leader.Metric("ultimate")!.Value;
        var tie = Data(await Call(client, "preview_rank", new { clock = "bortz", difference = score }));
        Assert.Equal(1, tie["first"]!.GetValue<int>());
        Assert.True(tie["last"]!.GetValue<int>() > 1);
        var amateur = field.Athletes.First(a => !a.IsPro);
        var pheno = Data(await Call(client, "preview_rank", new { clock = "pheno", difference = amateur.Metric("ultimate") ?? 0 }));
        Assert.Equal(amateur.Row.Rank, pheno["first"]!.GetValue<int>());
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

    private static Dictionary<string, string> Fields(string html)
        => Regex.Matches(html, "<input[^>]*name=\"([^\"]+)\"[^>]*value=\"([^\"]*)\"")
            .ToDictionary(m => m.Groups[1].Value, m => WebUtility.HtmlDecode(m.Groups[2].Value));

    private sealed class Mailbox : ILoginDelivery
    {
        public string? Code { get; private set; }
        public Task DeliverAsync(string email, string code, CancellationToken ct)
        {
            Code = code;
            return Task.CompletedTask;
        }
    }

    private static async Task<string> Connect(HttpClient client, string password, string scopes = "participation play preferences profile_request offline_access",
        Mailbox? mailbox = null, Action<string>? captureRefresh = null)
    {
        var verifier = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        const string callback = "https://chatgpt.com/connector_platform_oauth_redirect";
        var url = QueryHelpers.AddQueryString("/oauth/authorize", new Dictionary<string, string?>
        {
            ["client_id"] = PluginIdentity.Client, ["redirect_uri"] = callback, ["response_type"] = "code",
            ["code_challenge"] = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))),
            ["code_challenge_method"] = "S256", ["resource"] = PluginHost.Audience, ["scope"] = scopes, ["state"] = "test"
        });
        using var page = await client.GetAsync(url);
        var html = await page.Content.ReadAsStringAsync();
        Assert.True(page.IsSuccessStatusCode, html[..Math.Min(450, html.Length)]);
        var form = Fields(html);
        form["address"] = mailbox == null ? PluginLogins.DemoEmail : "player@example.invalid";
        form["decision"] = "send";
        using var sent = await client.PostAsync("/oauth/authorize", new FormUrlEncodedContent(form));
        var step = await sent.Content.ReadAsStringAsync();
        Assert.Contains(mailbox == null ? "Reviewer password" : "Code from your email", step);
        form = Fields(step);
        form["passcode"] = mailbox?.Code ?? password;
        form["decision"] = "link";
        using var approved = await client.PostAsync("/oauth/authorize", new FormUrlEncodedContent(form));
        Assert.Equal(HttpStatusCode.Redirect, approved.StatusCode);
        var parameters = QueryHelpers.ParseQuery(approved.Headers.Location!.Query);
        Assert.Equal("test", parameters["state"].ToString());
        using var exchange = await client.PostAsync("/oauth/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["code"] = parameters["code"].ToString(), ["client_id"] = PluginIdentity.Client,
            ["redirect_uri"] = callback, ["code_verifier"] = verifier, ["resource"] = PluginHost.Audience
        }));
        Assert.True(exchange.IsSuccessStatusCode, exchange.IsSuccessStatusCode ? null : await exchange.Content.ReadAsStringAsync());
        var tokens = (await exchange.Content.ReadFromJsonAsync<JsonObject>())!;
        var access = tokens["access_token"]!.ToString();
        captureRefresh?.Invoke(tokens["refresh_token"]!.ToString());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", access);
        return access;
    }

    private static async Task<JsonNode> Confirm(HttpClient client, string action, object input)
    {
        var preview = await Call(client, "preview_" + action, input);
        Assert.Equal("confirmation", Data(preview)["kind"]!.ToString());
        return Data(await Call(client, "confirm_" + action, new { ticket = preview["_meta"]!["ticket"]!.ToString() }));
    }

    [Fact]
    public async Task EmailJoinAndParticipationAreBoundToVerifiedAccount()
    {
        var mail = new Mailbox();
        await using var factory = new TestWebApplicationFactory(b => b.ConfigureTestServices(s => s.AddSingleton<ILoginDelivery>(mail)));
        using var client = Client(factory);
        await Connect(client, "", mailbox: mail);
        var service = factory.Services.GetRequiredService<LongevitymaxxingChallengeService>();
        const string email = "player@example.invalid";
        var join = await Call(client, "preview_join", new { displayName = "New athlete", timeZone = "UTC" });
        Assert.Null(service.LinkedParticipant(email));
        var ticket = join["_meta"]!["ticket"]!.ToString();
        Assert.True((await Call(client, "confirm_join", new { ticket }))["isError"]!.GetValue<bool>());
        Assert.Equal("Joined the Challenge.", Data(await Call(client, "confirm_join", new { ticket, subscribe = false }))["message"]!.ToString());
        Assert.True((await Call(client, "confirm_join", new { ticket, subscribe = true }))["isError"]!.GetValue<bool>());
        Assert.Equal(email, service.VerifiedSessionEmail(service.LinkedParticipant(email)!));
        await Confirm(client, "time_zone", new { timeZone = "Europe/Budapest" });
        await Confirm(client, "reminders", new { enabled = false });
        var progress = Data(await Call(client, "get_my_progress", new { }));
        Assert.False(progress["reminders"]!.GetValue<bool>());
        Assert.Equal("Europe/Budapest", progress["timeZoneId"]!.ToString());
        await Confirm(client, "reminders", new { enabled = true });
        Assert.True(Data(await Call(client, "get_my_progress", new { }))["reminders"]!.GetValue<bool>());
        Assert.True((await Call(client, "preview_profile_update", new { athlete = "siim-land", why = "Test" }))["isError"]!.GetValue<bool>());
        var threads = Data(await Call(client, "get_discussions", new { }));
        Assert.DoesNotContain(email, threads.ToString());
        var post = threads["rows"]!.AsArray().First(r => r!["systemPost"] != null)!;
        var participant = post["participant"]!.ToString();
        var systemPost = post["systemPost"]!.ToString();
        var day = 0;
        await Confirm(client, "reply", new { participant, day, systemPost, body = "Hello!" });
        var thread = Data(await Call(client, "get_thread", new { participant, day, systemPost }));
        var replyId = thread["replies"]![0]!["replyId"]!.ToString();
        await Confirm(client, "edit_reply", new { replyId, body = "Hello everyone!", original = "Hello!" });
        await Confirm(client, "delete_reply", new { replyId, original = "Hello everyone!" });
        var after = Data(await Call(client, "get_thread", new { participant, day, systemPost }));
        Assert.Empty(after["replies"]!.AsArray());
        var round = await Call(client, "preview_guess", new { athlete = "ron-lugbill" });
        Assert.DoesNotContain("actualAge", Data(round).ToString());
        var roundId = round["_meta"]!["ticket"]!.ToString();
        var guess = new { ticket = roundId, guess = 50 };
        var outcome = Data(await Call(client, "confirm_guess", guess));
        Assert.NotNull(outcome["actualAge"]);
        Assert.Equal(outcome.ToString(), Data(await Call(client, "confirm_guess", guess)).ToString());
    }

    [Fact]
    public async Task AccountScopeConfirmationReplayConcurrencyAndRevocation()
    {
        var password = Guid.NewGuid().ToString();
        await using var factory = new TestWebApplicationFactory(b => b.UseSetting("WorldCupPlugin:ReviewerPassword", password));
        using var client = Client(factory);
        string? refresh = null;
        var access = await Connect(client, password, captureRefresh: r => refresh = r);
        var state = Data(await Call(client, "get_my_progress", new { }));
        Assert.DoesNotContain("email", state.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("token", state.ToString(), StringComparison.OrdinalIgnoreCase);
        var day = state["days"]![0]!["day"]!.GetValue<int>();
        var input = new { day, sleep = 2, exercise = 2, nutrition = 1, vices = 2 };
        var first = await Call(client, "preview_check_in", input);
        Assert.DoesNotContain("ticket", Data(first).ToString());
        var ticket = first["_meta"]!["ticket"]!.ToString();
        var stale = (await Call(client, "preview_check_in", input))["_meta"]!["ticket"]!.ToString();
        Assert.True((await Call(client, "confirm_newsletter", new { ticket }))["isError"]!.GetValue<bool>());
        var saved = Data(await Call(client, "confirm_check_in", new { ticket }));
        Assert.Equal(saved.ToString(), Data(await Call(client, "confirm_check_in", new { ticket })).ToString());
        Assert.True((await Call(client, "confirm_check_in", new { ticket = stale }))["isError"]!.GetValue<bool>());
        await Confirm(client, "remarks", new { day, note = "An evening walk." });
        await Confirm(client, "remarks", new { day, original = "An evening walk.", note = "" });
        var recentDay = state["days"]!.AsArray().Last()!["day"]!.GetValue<int>();
        await Confirm(client, "check_in", new { day = recentDay, sleep = 1, exercise = 2, nutrition = 2, vices = 1 });
        await Confirm(client, "check_in", new { day = recentDay, sleep = 2, exercise = 2, nutrition = 2, vices = 1 });
        async Task<JsonNode> Correction(int sleep)
        {
            var change = await Call(client, "preview_check_in", new { day = recentDay, sleep, exercise = 2, nutrition = 2, vices = 1 });
            return change["_meta"]!["ticket"]!;
        }
        var corrections = new[] { await Correction(0), await Correction(1) };
        var attempts = await Task.WhenAll(corrections.Select(t => Call(client, "confirm_check_in", new { ticket = t.ToString() })));
        Assert.Single(attempts, r => r["isError"]?.GetValue<bool>() != true);
        Assert.Single(attempts, r => r["isError"]?.GetValue<bool>() == true);
        await Confirm(client, "newsletter", new { enabled = true });
        await Confirm(client, "newsletter", new { enabled = false });
        await Confirm(client, "profile_update", new { athlete = "siim-land", why = "Demo text" });
        Assert.Null(factory.Services.GetRequiredService<LongevitymaxxingChallengeService>().LinkedParticipant(PluginLogins.DemoEmail));
        client.DefaultRequestHeaders.Authorization = null;
        using var revoke = await client.PostAsync("/oauth/revoke", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["token"] = access, ["client_id"] = PluginIdentity.Client }));
        Assert.True(revoke.IsSuccessStatusCode);
        using var revokedRefresh = await client.PostAsync("/oauth/token", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["refresh_token"] = refresh!, ["grant_type"] = "refresh_token", ["client_id"] = PluginIdentity.Client }));
        Assert.Equal(HttpStatusCode.BadRequest, revokedRefresh.StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", access);
        Assert.True((await Call(client, "get_my_progress", new { }))["isError"]!.GetValue<bool>());
        client.DefaultRequestHeaders.Authorization = null;
        await Connect(client, password, "participation");
        Assert.True((await Call(client, "preview_check_in", input))["isError"]!.GetValue<bool>());
    }

    [Fact]
    public async Task SensitiveValuesAreRejectedAndDoNotReachLogsOrPublicDiscussions()
    {
        var probe = new LogProbe();
        await using var factory = new TestWebApplicationFactory(b => b.ConfigureLogging(l => l.AddProvider(probe)));
        using var client = Client(factory);
        var service = factory.Services.GetRequiredService<LongevitymaxxingChallengeService>();
        const string address = "canary@example.invalid";
        await service.JoinVerifiedAsync(address, "Privacy test", "UTC", default, DateTimeOffset.UtcNow.AddDays(-2));
        var token = service.LinkedParticipant(address)!;
        var day = service.GetParticipantState(token).EligibleDays.First().ChallengeDay;
        var link = service.BuildAccessUrl(token);
        service.SubmitCheckIn(new(token, day, 2, 2, 2, 2, link + " albumin 47.12345", Guid.NewGuid().ToString()));
        var response = await Call(client, "get_discussions", new { });
        Assert.Contains("[private details omitted]", Data(response).ToString());
        Assert.DoesNotContain(token, response.ToString());
        Assert.DoesNotContain(address, response.ToString());
        Assert.DoesNotContain("47.12345", response.ToString());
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
