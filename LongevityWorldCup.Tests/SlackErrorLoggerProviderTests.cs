using System.Net;
using System.Text.Json;
using System.Threading.Channels;
using LongevityWorldCup.Website.Business;
using Microsoft.Extensions.Logging;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class SlackErrorLoggerProviderTests
{
    private const string Url = "https://hooks.example.test/errors";

    [Fact]
    public async Task AlertIdentifiesTheFailureWithoutSendingRequestValuesOrExceptionText()
    {
        var webhook = new Webhook();
        using var provider = new SlackErrorLoggerProvider(Url, TimeProvider.System, webhook);
        var logger = provider.CreateLogger("Submissions");
        logger.LogWarning("Warning");
        logger.LogError(new InvalidOperationException("private body"), "Could not send to {Address}", "private@example.test");

        var alert = await webhook.NextAsync();

        Assert.Contains("Submissions", alert);
        Assert.Contains("Could not send", alert);
        Assert.Contains(nameof(InvalidOperationException), alert);
        Assert.DoesNotContain("private", alert);
    }

    [Fact]
    public async Task ConcurrentOccurrencesShareOneAlertUntilTheWindowExpires()
    {
        var webhook = new Webhook();
        var clock = new Clock();
        using var provider = new SlackErrorLoggerProvider(Url, clock, webhook);
        var logger = provider.CreateLogger("Requests");

        Parallel.For(0, 100, i => logger.LogError("Failed request {TraceId}", i));
        logger.LogCritical("Different error");
        Assert.Contains("Failed request", await webhook.NextAsync());
        Assert.Contains("Different error", await webhook.NextAsync());

        clock.Advance(TimeSpan.FromMinutes(5));
        logger.LogError("Failed request {TraceId}", 0);
        logger.LogCritical("Window advanced");
        Assert.Contains("Failed request", await webhook.NextAsync());
        Assert.Contains("Window advanced", await webhook.NextAsync());
    }

    [Fact]
    public async Task SlowWebhookDoesNotStartOneRequestPerErrorAndStopsWithTheProvider()
    {
        var webhook = new Webhook(hold: true);
        using var provider = new SlackErrorLoggerProvider(Url, TimeProvider.System, webhook);
        var logger = provider.CreateLogger("Requests");
        logger.LogError("Initial failure");
        await webhook.NextAsync();

        for (var i = 1; i <= 500; i++) logger.LogError(new EventId(i), "Another failure");

        Assert.Equal(1, webhook.Calls);
        provider.Dispose();
        await webhook.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(logger.IsEnabled(LogLevel.Error));
        Assert.Equal(1, webhook.Calls);
    }

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UnixEpoch;
        public void Advance(TimeSpan delay) => _now += delay;
        public override DateTimeOffset GetUtcNow() => _now;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _now.Ticks;
    }

    private sealed class Webhook(bool hold = false) : HttpMessageHandler
    {
        private readonly Channel<string> _messages = Channel.CreateUnbounded<string>();
        private int _calls;
        public int Calls => Volatile.Read(ref _calls);
        public TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<string> NextAsync() => _messages.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            _messages.Writer.TryWrite(body.RootElement.GetProperty("text").GetString()!);
            if (hold)
            {
                using var registration = cancellationToken.Register(() => Cancelled.TrySetResult());
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}
