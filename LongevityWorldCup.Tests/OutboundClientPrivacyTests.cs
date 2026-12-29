using System.Net;
using LongevityWorldCup.Website;
using LongevityWorldCup.Website.Business;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class OutboundClientPrivacyTests
{
    [Theory]
    [InlineData(nameof(SlackWebhookClient), "/services/team/private-webhook")]
    [InlineData(nameof(BtcpayInvoiceClient), "/api/v1/stores/store/invoices/private-invoice")]
    [InlineData(nameof(LongevitymaxxingChallengeService), "/avatar/private-email-hash")]
    public async Task PrivatePathsStayOutOfHttpClientLogs(string client, string path)
    {
        var logs = new HttpLogs(client);
        var handler = new Responses((HttpStatusCode.OK, "ok"));
        await using var factory = new TestWebApplicationFactory(builder => builder.ConfigureTestServices(services =>
        {
            services.AddLogging(logging => logging.AddFilter("System.Net.Http", LogLevel.Trace).AddProvider(logs));
            services.AddHttpClient(client).ConfigurePrimaryHttpMessageHandler(() => handler);
        }));
        var handlers = factory.Services.GetRequiredService<IHttpMessageHandlerFactory>();
        using var http = new HttpClient(handlers.CreateHandler(client));
        using var response = await http.GetAsync("https://provider.example.test" + path);
        Assert.Equal(1, handler.Calls);
        Assert.DoesNotContain(logs.Log.Messages, message => message.Contains("private-", StringComparison.Ordinal));
    }

    [Fact]
    public async Task FacebookLogsTheFailureWithoutEchoingTheProviderOrTheTokenResponse()
    {
        var handler = new Responses(
            (HttpStatusCode.Unauthorized, """{"error":{"code":190,"message":"private-data"}}"""),
            (HttpStatusCode.OK, """{"access_token":"private-token"}"""),
            (HttpStatusCode.OK, """{"data":[{"access_token":"private-page-token","id":1}]}"""));
        using var http = new HttpClient(handler);
        var log = new EmailTestLogger<FacebookApiClient>();
        var client = new FacebookApiClient(http, new Config
        {
            FacebookPageId = "page",
            FacebookPageAccessToken = "page-token",
            FacebookUserAccessToken = "user-token",
            FacebookAppId = "test",
            FacebookAppSecret = "app-secret"
        }, log);

        Assert.Null(await client.SendPostAsync("Test announcement"));

        Assert.Equal(3, handler.Calls);
        Assert.Contains(log.Messages, m => m.Contains("Unauthorized", StringComparison.Ordinal));
        Assert.Contains(log.Messages, m => m.Contains("page token refresh", StringComparison.Ordinal));
        Assert.DoesNotContain(log.Messages, m => m.Contains("private-", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThreadsExcludesProviderDetailsFromCreationAndStatusFailures(bool created)
    {
        var handler = new Responses(created
                ? (HttpStatusCode.OK, """{"id":"container-1"}""")
                : (HttpStatusCode.BadRequest, """{"error":{"code":100,"message":"private-data"}}"""),
            (HttpStatusCode.OK, """{"status":"ERROR","error_message":"private-details"}"""));
        using var http = new HttpClient(handler);
        var log = new EmailTestLogger<ThreadsApiClient>();
        var client = new ThreadsApiClient(http, new Config { ThreadsAccessToken = "token" }, log, _ => Task.CompletedTask);

        Assert.Null(await client.SendPostAsync("Test announcement"));

        Assert.Equal(created ? 2 : 1, handler.Calls);
        Assert.Contains(log.Messages, m => m.Contains(created ? "ERROR" : "BadRequest", StringComparison.Ordinal));
        Assert.DoesNotContain(log.Messages, m => m.Contains("private-", StringComparison.Ordinal));
    }

    private sealed class Responses(params (HttpStatusCode Status, string Body)[] responses) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var (status, body) = responses[Calls++];
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }

    private sealed class HttpLogs(string client) : ILoggerProvider
    {
        public EmailTestLogger<SlackWebhookClient> Log { get; } = new();
        public ILogger CreateLogger(string categoryName) =>
            categoryName.StartsWith($"System.Net.Http.HttpClient.{client}.", StringComparison.Ordinal)
                ? Log : NullLogger.Instance;
        public void Dispose() { }
    }
}
