using System.Net;
using System.Text.Json;
using LongevityWorldCup.Website;
using LongevityWorldCup.Website.Business;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class SlackWebhookClientTests
{
    [Fact]
    public async Task SendAsync_AttachesAnImageBlockWithoutLosingTheClickableLink()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var client = new SlackWebhookClient(new HttpClient(handler),
            new Config { SlackWebhookUrl = "https://hooks.slack.example.test/services/test" },
            NullLogger<SlackWebhookClient>.Instance);
        const string text = "<https://longevityworldcup.com/rejuvenation-olympics|Coming from the Rejuvenation Olympics?>";
        await client.SendAsync(text, "https://longevityworldcup.com/assets/social/rejuvenation-olympics.png", "RO × LWC artwork");
        using var payload = JsonDocument.Parse(Assert.Single(handler.Requests).Body);
        Assert.Equal(text, payload.RootElement.GetProperty("text").GetString());
        var blocks = payload.RootElement.GetProperty("blocks");
        Assert.Equal(text, blocks[0].GetProperty("text").GetProperty("text").GetString());
        Assert.Equal("image", blocks[1].GetProperty("type").GetString());
        Assert.Equal("https://longevityworldcup.com/assets/social/rejuvenation-olympics.png", blocks[1].GetProperty("image_url").GetString());
    }

    [Fact]
    public async Task SendAsync_PostsJsonPayloadToConfiguredWebhook()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var client = new SlackWebhookClient(
            new HttpClient(handler),
            new Config { SlackWebhookUrl = "https://hooks.slack.example.test/services/T000/B000/secret" },
            NullLogger<SlackWebhookClient>.Instance);

        await client.SendAsync("hello from tests");

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://hooks.slack.example.test/services/T000/B000/secret", request.RequestUri?.AbsoluteUri);
        Assert.Equal("application/json", request.ContentType);
        using var payload = JsonDocument.Parse(request.Body);
        Assert.Equal("hello from tests", payload.RootElement.GetProperty("text").GetString());
    }

    [Fact]
    public async Task SendAsync_SkipsHttpRequestWhenWebhookIsMissing()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var logger = new RecordingLogger<SlackWebhookClient>();
        var client = new SlackWebhookClient(
            new HttpClient(handler),
            new Config { SlackWebhookUrl = " " },
            logger);

        await client.SendAsync("do not send");

        Assert.Empty(handler.Requests);
        var error = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, error.Level);
        Assert.Contains("Slack webhook URL is not configured", error.Message);
        Assert.Contains("do not send", error.Message);
    }

    [Fact]
    public async Task SendAsync_ThrowsWhenSlackReturnsFailure()
    {
        var handler = new RecordingHandler(_ => new HttpResponseMessage(HttpStatusCode.BadGateway));
        var client = new SlackWebhookClient(
            new HttpClient(handler),
            new Config { SlackWebhookUrl = "https://hooks.slack.example.test/services/T000/B000/secret" },
            NullLogger<SlackWebhookClient>.Instance);

        await Assert.ThrowsAsync<HttpRequestException>(() => client.SendAsync("will fail"));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task ShutdownWaitsForInFlightDeliveryAndFlushesTheLastGroupOnlyOnce()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handler = new RecordingHandler(
            _ => new HttpResponseMessage(HttpStatusCode.OK),
            async ct =>
            {
                started.TrySetResult();
                await release.Task.WaitAsync(ct);
            });
        using var http = new HttpClient(handler);
        var client = new SlackWebhookClient(http, new Config { SlackWebhookUrl = "https://hooks.slack.example.test/events" },
            NullLogger<SlackWebhookClient>.Instance);
        await using var events = new SlackEventService(client, NullLogger<SlackEventService>.Instance);
        events.SetAthleteDirectory([("alice", "Alice", 1), ("bob", "Bob", 2)]);

        var immediate = events.SendImmediateAsync(EventType.CustomEvent, "Announcement\n\nResults");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await events.BufferAsync(EventType.NewRank, "slug[alice] rank[1] prev[bob]");
        var first = events.DisposeAsync().AsTask();
        var second = events.DisposeAsync().AsTask();
        try
        {
            Assert.False(first.IsCompleted);
            Assert.False(second.IsCompleted);
        }
        finally
        {
            release.TrySetResult();
        }

        await Task.WhenAll(immediate, first, second).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Collection(handler.Requests,
            sent => Assert.Contains("Announcement", sent.Body),
            sent => Assert.Contains("Alice", sent.Body));
    }

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> responseFactory,
        Func<CancellationToken, Task>? waitForResponse = null) : HttpMessageHandler
    {
        public List<RecordedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new RecordedRequest(
                request.Method,
                request.RequestUri,
                request.Content?.Headers.ContentType?.MediaType,
                body));
            if (waitForResponse is not null) await waitForResponse(cancellationToken);
            return responseFactory(request);
        }
    }

    private sealed record RecordedRequest(
        HttpMethod Method,
        Uri? RequestUri,
        string? ContentType,
        string Body);

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<LogEntry> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add(new LogEntry(logLevel, formatter(state, exception)));
        }
    }

    private sealed record LogEntry(LogLevel Level, string Message);
}
