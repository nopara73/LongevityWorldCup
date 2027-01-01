using LongevityWorldCup.Website.Middleware;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class SubmissionGuardTests
{
    private const string Newsletter = "/api/home/subscribe";
    private const string Signup = "/api/longevitymaxxing/signup";
    private static HttpClient Browser(TestWebApplicationFactory factory) =>
        factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), HandleCookies = true });

    private static async Task<HttpResponseMessage> Issue(HttpClient client, string path, string? answer = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, SubmissionGuard.IssuePath);
        request.Headers.Add("X-Lwc-Form", path);
        if (answer is not null) request.Headers.Add("X-Lwc-Answer", answer);
        return await client.SendAsync(request);
    }

    internal static async Task<string> Ticket(HttpClient client, string path, string? answer = null)
    {
        using var response = await Issue(client, path, answer);
        return (await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>()).GetProperty("ticket").GetString()!;
    }

    private static async Task<HttpResponseMessage> Post(HttpClient client, string path, string ticket, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-Lwc-Ticket", ticket);
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task TicketsExpireAndOnlyOneConcurrentRequestCanReachTheRightActionInTheRightBrowser()
    {
        var clock = new ScheduledTimeProvider(DateTimeOffset.UtcNow);
        await using var factory = new TestWebApplicationFactory(b =>
            b.ConfigureTestServices(s => s.AddSingleton<TimeProvider>(clock))) { UseFormTickets = true };
        using var client = Browser(factory);
        using var other = Browser(factory);
        var old = await Ticket(client, Newsletter);
        var current = await Ticket(client, Newsletter);
        var body = new { email = "first@example.com" };
        await Ticket(other, Newsletter);
        async Task Rejected(HttpClient browser, string path, string value)
        {
            using var result = await Post(browser, path, value, body);
            Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
            Assert.Contains("refresh", await result.Content.ReadAsStringAsync());
        }
        await Rejected(other, Newsletter, current);
        await Rejected(client, Signup, current);
        await Rejected(client, Newsletter, old);
        var responses = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => Post(client, Newsletter, current, body)));
        var replies = await Task.WhenAll(responses.Select(r => r.Content.ReadAsStringAsync()));
        Assert.Single(replies, r => r.Contains("deliverable"));
        Assert.Single(replies, r => r.Contains("refresh"));
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Issue(client, Newsletter)).StatusCode);
        clock.Advance(TimeSpan.FromSeconds(16));
        using var check = await Issue(client, Newsletter);
        var question = (await check.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("question").GetString()!;
        var answer = question.Split(" + ").Sum(int.Parse).ToString();
        var expires = await Ticket(client, Newsletter, answer);
        clock.Advance(TimeSpan.FromSeconds(91));
        await Rejected(client, Newsletter, expires);
    }

    [Theory]
    [InlineData(Signup)]
    [InlineData("/api/longevitymaxxing/resend")]
    public async Task ChallengeLinkRequiresBothTicketAndDeliveryId(string path)
    {
        await using var factory = new TestWebApplicationFactory { UseFormTickets = true };
        using var client = Browser(factory);
        var body = new { email = "visitor@ripelane.com", displayName = "Visitor", timeZoneId = "UTC" };
        var ticket = await Ticket(client, path);
        using var missing = await Post(client, path, ticket, body);
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Contains("refresh", await missing.Content.ReadAsStringAsync());

        client.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
        using var replayed = await Post(client, path, ticket, body);
        Assert.Contains("refresh", await replayed.Content.ReadAsStringAsync());

        using var browser = Browser(factory);
        browser.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
        using var validated = await Post(browser, path, await Ticket(browser, path), body);
        Assert.Contains("Valid email is required.", await validated.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task OnlyConfirmedRepeatSpamFinishesQuietlyBeforeUploadsAndStatistics()
    {
        await using var factory = new TestWebApplicationFactory { UseFormTickets = true };
        using var client = Browser(factory);
        using var other = Browser(factory);
        using var first = await Post(client, Newsletter, await Ticket(client, Newsletter), new { email = "leop.01@maildrop.cc" });
        Assert.Equal(HttpStatusCode.BadRequest, first.StatusCode);
        client.DefaultRequestHeaders.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
        using var repeat = await Post(client, Signup, await Ticket(client, Signup),
            new { email = "LEOP+02@Maildrop.cc", displayName = "Test", timeZoneId = "UTC" });
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        Assert.Contains("Check your email.", await repeat.Content.ReadAsStringAsync());
        // Even invalid JSON cannot reach model binding. Nothing was uploaded or paid.
        using var ignored = await client.PostAsync("/api/application/application", new StringContent("not JSON"));
        var receipt = await ignored.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(receipt.GetProperty("success").GetBoolean());
        Assert.False(receipt.GetProperty("paymentRequired").GetBoolean());
        Assert.Equal(JsonValueKind.Null, receipt.GetProperty("invoiceId").ValueKind);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/site-statistics/event",
            SiteStatisticsServiceTests.BrowserPageView("sample"))).StatusCode);
        var stats = await client.GetFromJsonAsync<JsonElement>("/api/site-statistics/dashboard");
        Assert.Equal(0, stats.GetProperty("trafficSummary").GetProperty("totals").GetProperty("events").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await other.PostAsJsonAsync("/api/application/application", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/home/unsubscribe", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/application/payment-status", new { })).StatusCode);
    }

    [Fact]
    public async Task SignedOperatorWaitFollowsTheBrowserAndAlsoSurvivesCookieDeletion()
    {
        var clock = new ScheduledTimeProvider(DateTimeOffset.UtcNow);
        await using var factory = new TestWebApplicationFactory(b =>
            b.ConfigureTestServices(s => s.AddSingleton<TimeProvider>(clock))) { UseFormTickets = true };
        async Task<Microsoft.AspNetCore.Http.HttpResponse> Attempt(string ip, string? cookie = null)
        {
            var ctx = await factory.Server.SendAsync(context =>
            {
                context.Connection.RemoteIpAddress = IPAddress.Parse(ip);
                context.Request.Scheme = "https";
                context.Request.Host = new("localhost");
                context.Request.Method = "POST";
                context.Request.Path = "/api/internal-tools/session";
                context.Request.ContentType = "application/json";
                if (cookie is not null) context.Request.Headers.Cookie = cookie;
                var body = """{"secret":"invalid"}"""u8.ToArray();
                context.Request.ContentLength = body.Length;
                context.Request.Body = new MemoryStream(body);
            });
            return ctx.Response;
        }
        const string first = "192.0.2.5", next = "192.0.2.6";
        for (var i = 0; i < 2; i++) Assert.Equal(401, (await Attempt(first)).StatusCode);
        var third = await Attempt(first);
        var token = third.Headers.SetCookie.ToString().Split(';')[0];
        Assert.StartsWith("LwcOperatorWait=", token);
        Assert.Equal(429, (await Attempt(first)).StatusCode);
        Assert.Equal(429, (await Attempt(next, token)).StatusCode);
        Assert.Equal(401, (await Attempt(next, token[..25])).StatusCode);
        clock.Advance(TimeSpan.FromSeconds(16));
        Assert.Equal(401, (await Attempt(first, token)).StatusCode);
    }
}
