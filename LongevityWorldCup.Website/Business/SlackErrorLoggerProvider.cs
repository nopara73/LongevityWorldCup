using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging.Abstractions;

namespace LongevityWorldCup.Website.Business;

public sealed class SlackErrorLoggerProvider : ILoggerProvider, IAsyncDisposable
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(5);
    private const int Capacity = 128;
    private readonly TimeProvider _time;
    private readonly HttpClient _client;
    private readonly string? _webhookUrl;
    private readonly Lock _gate = new();
    private readonly HashSet<string> _recent = new(StringComparer.Ordinal);
    private readonly Queue<(long Timestamp, string Key)> _expiry = new();
    private readonly Channel<string> _alerts = Channel.CreateBounded<string>(
        new BoundedChannelOptions(Capacity) { SingleReader = true });
    private readonly Task _dispatch;
    private int _disposed;

    public SlackErrorLoggerProvider(string? webhookUrl) : this(webhookUrl, TimeProvider.System,
        new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    { }

    internal SlackErrorLoggerProvider(string? webhookUrl, TimeProvider time, HttpMessageHandler handler)
    {
        _time = time;
        _webhookUrl = webhookUrl;
        _client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
        _dispatch = string.IsNullOrWhiteSpace(webhookUrl) ? Task.CompletedTask : DispatchAsync();
    }

    public ILogger CreateLogger(string categoryName) => string.IsNullOrWhiteSpace(_webhookUrl)
        ? NullLogger.Instance : new SlackErrorLogger(this, categoryName);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _alerts.Writer.TryComplete();
        _client.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        Dispose();
        await _dispatch.ConfigureAwait(false);
    }

    private void Enqueue(string alert)
    {
        // Do not delay a request or grow memory and HTTP work during an outage.
        // All occurrences are still recorded separately in the local log.
        lock (_gate)
        {
            var timestamp = _time.GetTimestamp();
            while (_expiry.TryPeek(out var head) && _time.GetElapsedTime(head.Timestamp, timestamp) >= Window)
                _recent.Remove(_expiry.Dequeue().Key);

            if (_recent.Contains(alert)) return;
            var utc = _time.GetUtcNow().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            if (!_alerts.Writer.TryWrite($"{alert}\nUTC: {utc}")) return;

            if (_recent.Count == Capacity) _recent.Remove(_expiry.Dequeue().Key);
            _recent.Add(alert);
            _expiry.Enqueue((timestamp, alert));
        }
    }

    private async Task DispatchAsync()
    {
        await foreach (var text in _alerts.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            if (Volatile.Read(ref _disposed) != 0) break;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, _webhookUrl)
                {
                    Content = JsonContent.Create(new { text, mrkdwn = false, unfurl_links = false, unfurl_media = false })
                };
                using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
            }
            catch
            {
                // A failed alert must not create a recursive error or stop the next one.
            }
        }
    }

    private sealed class SlackErrorLogger(SlackErrorLoggerProvider provider, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel level) => level is LogLevel.Error or LogLevel.Critical
            && Volatile.Read(ref provider._disposed) == 0;

        public void Log<TState>(LogLevel level, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(level)) return;

            // Render the template only. Arguments, exception messages and stack traces
            // may contain contact details, credentials and request-specific paths.
            var summary = Describe(state);
            if (summary is null && exception is null && eventId.Id == 0) return;
            var alert = $"{level} in {category}";
            if (eventId.Id != 0) alert += $" (event {eventId.Id})";
            if (summary is not null) alert += "\n" + summary;
            if (exception is not null) alert += "\n" + exception.GetType().FullName;
            provider.Enqueue(alert.Length > 2900 ? alert[..2900] : alert);
        }

        private string? Describe<TState>(TState state)
        {
            if (state is not IReadOnlyList<KeyValuePair<string, object?>> { Count: > 0 } fields ||
                fields[^1] is not { Key: "{OriginalFormat}", Value: string template }) return null;

            // Keep the diagnostic codes that distinguish otherwise identical alerts.
            var threads = category == typeof(ThreadsApiClient).FullName;
            foreach (var (key, value) in fields)
            {
                var code = (key, value) switch
                {
                    ("StatusCode" or "Status", HttpStatusCode or int) => value.ToString(),
                    ("PostKind", "text" or "image") when threads => (string)value,
                    ("FailureKind", ThreadsApiClient.ThreadsFailureKind kind) when threads => kind.ToString(),
                    ("GraphCode" or "GraphSubcode", int number) when threads => number.ToString(CultureInfo.InvariantCulture),
                    ("GraphCode" or "GraphSubcode", null) when threads => "unavailable",
                    ("CreationId", _) when threads => "[see server log]",
                    ("ErrorType" or "ExceptionType", string { Length: <= 128 } type)
                        when type.EndsWith("Exception", StringComparison.Ordinal) && type.All(char.IsAsciiLetterOrDigit) => type,
                    _ => null
                };
                if (code is not null)
                    template = template.Replace("{" + key + "}", code, StringComparison.Ordinal);
            }
            return template;
        }
    }
}
