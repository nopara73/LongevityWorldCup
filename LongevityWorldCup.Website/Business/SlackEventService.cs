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
    private sealed record Roster(
        Func<string, string> Name,
        Func<string, string?> Episode,
        Func<string, (double? ChronoAge, double? LowestPhenoAge, double? LowestBortzAge)> Measurements)
    {
        public double? ChronoAge(string slug) => Measurements(slug).ChronoAge;
        public double? PhenoAge(string slug) => Measurements(slug).LowestPhenoAge;
        public double? BortzAge(string slug) => Measurements(slug).LowestBortzAge;
    }

    private volatile Roster _roster = new(SocialAthleteDirectory.Empty.DisplayName, _ => null, _ => default);

    private readonly AssetVersionProvider? _versions;

    public SlackEventService(SlackWebhookClient slack, ILogger<SlackEventService> log, AssetVersionProvider? versions = null)
    {
        _slack = slack;
        _versions = versions;
        _log = log;
    }

    // Slack uses the unrounded scores, including before the first badge refresh.
    // Publish them together with the names and links for the same standings.
    internal void SetDirectory(SocialAthleteDirectory directory, IReadOnlyDictionary<string, PhenoStatsCalculator.Result>? scores)
    {
        (double?, double?, double?) Measurements(string slug)
        {
            if (scores is null)
                return (directory.ChronoAge(slug), directory.LowestPhenoAge(slug), directory.LowestBortzAge(slug));

            var stats = scores.GetValueOrDefault(slug);
            return (stats?.ChronoAge, stats?.LowestPhenoAge, stats?.LowestBortzAge);
        }
        string? Episode(string slug) =>
            directory.Podcast(slug) is { } url && !string.IsNullOrWhiteSpace(url) ? url.Trim() : null;

        lock (_lockObj) _roster = new(directory.DisplayName, Episode, Measurements);
    }

    public void SetAthleteDirectory(IReadOnlyList<(string Slug, string Name, int? CurrentRank)> items)
    {
        var names = new Dictionary<string, string>(items.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var i in items) names[i.Slug] = i.Name;
        string Name(string slug) => names.TryGetValue(slug, out var name) && !string.IsNullOrWhiteSpace(name)
            ? name : SocialAthleteDirectory.Empty.DisplayName(slug);

        lock (_lockObj) _roster = _roster with { Name = Name };
    }

    public void SetAthleteBio(IReadOnlyList<(string Slug, double? ChronologicalAge, double? LowestPhenoAge, double? LowestBortzAge)> items)
    {
        var bio = new Dictionary<string, (double?, double?, double?)>(items.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var i in items) bio[i.Slug] = (i.ChronologicalAge, i.LowestPhenoAge, i.LowestBortzAge);
        lock (_lockObj) _roster = _roster with { Measurements = slug => bio.GetValueOrDefault(slug) };
    }

    public void SetEpisodeUrls(IReadOnlyList<(string Slug, string EpisodeUrl)> items)
    {
        var urls = new Dictionary<string, string>(items.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var i in items)
            if (!string.IsNullOrWhiteSpace(i.EpisodeUrl)) urls[i.Slug] = i.EpisodeUrl.Trim();
        lock (_lockObj) _roster = _roster with { Episode = slug => urls.GetValueOrDefault(slug) };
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

        var roster = _roster;
        foreach (var kv in groups)
        {
            ct.ThrowIfCancellationRequested();
            var list = kv.Value;
            if (list.Count == 0) continue;

            string message;
            if (list.Count == 1)
            {
                var single = list[0];
                message = SlackMessageBuilder.ForEventText(single.Type, single.Raw, roster.Name, roster.Episode, roster.ChronoAge);
            }
            else
            {
                message = SlackMessageBuilder.ForMergedGroup(list, roster.Name, roster.ChronoAge, roster.PhenoAge, roster.BortzAge, roster.Episode);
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
        var roster = _roster;
        return SlackMessageBuilder.ForEventText(type, rawText, roster.Name, roster.Episode, roster.ChronoAge);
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
