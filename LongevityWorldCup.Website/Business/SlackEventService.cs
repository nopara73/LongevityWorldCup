using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

public sealed class SlackEventService : IDisposable, IAsyncDisposable
{
    private readonly SlackWebhookClient _slack;
    private readonly ILogger<SlackEventService> _log;
    private readonly object _lockObj = new();
    private List<(EventType Type, string Raw)> _buffer = [];
    private Timer? _timer;
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(5);
    private readonly CancellationTokenSource _stop = new();
    private Task _pending = Task.CompletedTask;
    private Task? _shutdown;
    private Dictionary<string, (string Name, int? Rank)> _athDir = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, (double? ChronoAge, double? LowestPhenoAge, double? LowestBortzAge)> _bio = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _podcastBySlug = new(StringComparer.OrdinalIgnoreCase);

    private readonly AssetVersionProvider? _versions;

    public SlackEventService(SlackWebhookClient slack, ILogger<SlackEventService> log, AssetVersionProvider? versions = null)
    {
        _slack = slack;
        _versions = versions;
        _log = log;
    }

    public void SetAthleteDirectory(IReadOnlyList<(string Slug, string Name, int? CurrentRank)> items)
    {
        var map = new Dictionary<string, (string Name, int? Rank)>(StringComparer.OrdinalIgnoreCase);
        foreach (var i in items) map[i.Slug] = (i.Name, i.CurrentRank);
        lock (_lockObj) _athDir = map;
    }

    public void SetAthleteBio(IReadOnlyList<(string Slug, double? ChronologicalAge, double? LowestPhenoAge, double? LowestBortzAge)> items)
    {
        var map = new Dictionary<string, (double? ChronoAge, double? LowestPhenoAge, double? LowestBortzAge)>(StringComparer.OrdinalIgnoreCase);
        foreach (var i in items) map[i.Slug] = (i.ChronologicalAge, i.LowestPhenoAge, i.LowestBortzAge);
        lock (_lockObj) _bio = map;
    }

    public void SetEpisodeUrls(IReadOnlyList<(string Slug, string EpisodeUrl)> items)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var i in items)
        {
            if (!string.IsNullOrWhiteSpace(i.EpisodeUrl)) map[i.Slug] = i.EpisodeUrl.Trim();
        }

        lock (_lockObj) _podcastBySlug = map;
    }

    public Task SendImmediateAsync(EventType type, string rawText)
    {
        lock (_lockObj)
        {
            ObjectDisposedException.ThrowIf(_shutdown is not null, this);
            return EnqueueLocked(async ct =>
            {
                var text = BuildMessage(type, rawText);
                if (string.IsNullOrWhiteSpace(text)) return;

                var artwork = type == EventType.CustomEvent ? CustomEventArtwork.ForLinkedPage(rawText) : null;
                await _slack.SendAsync(text, artwork?.PublicUrl(_versions), artwork?.AltText, ct);
            });
        }
    }

    public Task BufferAsync(EventType type, string rawText)
    {
        lock (_lockObj)
        {
            ObjectDisposedException.ThrowIf(_shutdown is not null, this);
            _buffer.Add((type, rawText));
            if (_timer is null)
                _timer = new Timer(OnTimer, _buffer, Window, Timeout.InfiniteTimeSpan);
            else
                _timer.Change(Window, Timeout.InfiniteTimeSpan);
        }

        return Task.CompletedTask;
    }

    private void OnTimer(object? state)
    {
        lock (_lockObj)
        {
            if (ReferenceEquals(state, _buffer)) FlushLocked();
        }
    }

    private void FlushLocked()
    {
        _timer?.Dispose();
        _timer = null;
        if (_buffer.Count == 0) return;
        var batch = _buffer;
        _buffer = [];
        EnqueueLocked(ct => SendBatchAsync(batch, ct));
    }

    private Task EnqueueLocked(Func<CancellationToken, Task> send)
    {
        var previous = _pending;
        return _pending = SendInOrderAsync();

        async Task SendInOrderAsync()
        {
            // Even a synchronously completing handler must run outside the buffer lock.
            await previous.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
            if (_stop.IsCancellationRequested) return;

            try
            {
                await send(_stop.Token);
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
            catch (Exception ex)
            {
                _log.LogError(ex, "Slack Event delivery failed.");
            }
        }
    }

    private async Task SendBatchAsync(List<(EventType Type, string Raw)> toSend, CancellationToken ct)
    {
        var groups = new Dictionary<string, List<(EventType Type, string Raw)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in toSend)
        {
            if (!EventHelpers.TryExtractSlug(item.Raw, out var slug) || string.IsNullOrWhiteSpace(slug))
                continue;
            if (!groups.TryGetValue(slug, out var list))
            {
                list = new List<(EventType, string)>();
                groups[slug] = list;
            }

            list.Add(item);
        }

        Dictionary<string, (double? ChronoAge, double? LowestPhenoAge, double? LowestBortzAge)> bio;
        Dictionary<string, string> podcastBySlug;
        lock (_lockObj)
        {
            bio = _bio;
            podcastBySlug = _podcastBySlug;
        }

        double? GetChrono(string s) => bio.TryGetValue(s, out var v) ? v.ChronoAge : null;
        double? GetPheno(string s) => bio.TryGetValue(s, out var v) ? v.LowestPhenoAge : null;
        double? GetBortz(string s) => bio.TryGetValue(s, out var v) ? v.LowestBortzAge : null;
        string? GetPodcast(string s) => podcastBySlug.TryGetValue(s, out var url) ? url : null;

        foreach (var kv in groups)
        {
            ct.ThrowIfCancellationRequested();
            var list = kv.Value;
            if (list.Count == 0) continue;

            string message;
            if (list.Count == 1)
            {
                var single = list[0];
                message = SlackMessageBuilder.ForEventText(single.Type, single.Raw, SlugToNameResolve, getEpisodeUrlForSlug: GetPodcast, getChronoAgeForSlug: GetChrono);
            }
            else
            {
                message = SlackMessageBuilder.ForMergedGroup(list, SlugToNameResolve, GetChrono, GetPheno, GetBortz, GetPodcast);
            }

            if (string.IsNullOrWhiteSpace(message)) continue;
            try
            {
                await _slack.SendAsync(message, cancellationToken: ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                _log.LogError(ex, "Slack buffered send failed for slug {Slug} with {EventCount} event(s).", kv.Key, list.Count);
            }
        }
    }

    internal string BuildMessage(EventType type, string rawText)
    {
        return SlackMessageBuilder.ForEventText(type, rawText, SlugToNameResolve, getEpisodeUrlForSlug: GetEpisodeUrlForSlug, getChronoAgeForSlug: GetChronoAgeForSlug);
    }

    private double? GetChronoAgeForSlug(string slug)
    {
        lock (_lockObj)
        {
            return _bio.TryGetValue(slug, out var v) ? v.ChronoAge : null;
        }
    }

    private string? GetEpisodeUrlForSlug(string slug)
    {
        lock (_lockObj)
        {
            return _podcastBySlug.TryGetValue(slug, out var url) ? url : null;
        }
    }

    private string SlugToNameResolve(string slug)
    {
        lock (_lockObj)
        {
            if (_athDir.TryGetValue(slug, out var v) && !string.IsNullOrWhiteSpace(v.Name)) return v.Name;
        }

        var spaced = slug.Replace('_', '-').Replace('-', ' ');
        return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(spaced);
    }

    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    public ValueTask DisposeAsync()
    {
        lock (_lockObj)
        {
            if (_shutdown is not null) return new(_shutdown);

            // SlackProcessed was committed before these Events entered the buffer.
            // Give the last group a chance to reach Slack during a graceful restart.
            FlushLocked();
            _stop.CancelAfter(Window);
            return new(_shutdown = FinishAsync());
        }
    }

    private async Task FinishAsync()
    {
        try
        {
            await _pending.ConfigureAwait(false);
        }
        finally
        {
            _stop.Dispose();
        }
    }
}
