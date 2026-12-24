using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

public sealed class SlackEventService : IDisposable
{
    private readonly SlackWebhookClient _slack;
    private readonly ILogger<SlackEventService> _log;
    private readonly object _lockObj = new();
    private readonly List<(EventType Type, string Raw)> _buffer = new();
    private Timer? _timer;
    private readonly TimeSpan _window = TimeSpan.FromSeconds(5);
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

    public void SetPodcastLinks(IReadOnlyList<(string Slug, string PodcastLink)> items)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var i in items)
        {
            if (!string.IsNullOrWhiteSpace(i.PodcastLink)) map[i.Slug] = i.PodcastLink.Trim();
        }

        lock (_lockObj) _podcastBySlug = map;
    }

    public async Task SendImmediateAsync(EventType type, string rawText)
    {
        try
        {
            var text = BuildMessage(type, rawText);
            var artwork = type == EventType.CustomEvent ? CustomEventArtwork.ForLinkedPage(rawText) : null;
            if (!string.IsNullOrWhiteSpace(text)) await _slack.SendAsync(text, artwork?.PublicUrl(_versions), artwork?.AltText);
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Slack immediate send failed for event type {EventType}.", type);
        }
    }

    public Task BufferAsync(EventType type, string rawText)
    {
        lock (_lockObj)
        {
            _buffer.Add((type, rawText));
            if (_timer is null)
            {
                _timer = new Timer(OnTimer, null, _window, Timeout.InfiniteTimeSpan);
            }
            else
            {
                _timer.Change(_window, Timeout.InfiniteTimeSpan);
            }
        }

        return Task.CompletedTask;
    }

    private void OnTimer(object? _)
    {
        _ = FlushInternalAsync();
    }

    private async Task FlushInternalAsync()
    {
        List<(EventType Type, string Raw)> toSend;
        lock (_lockObj)
        {
            if (_buffer.Count == 0)
            {
                _timer?.Dispose();
                _timer = null;
                return;
            }

            toSend = new List<(EventType Type, string Raw)>(_buffer);
            _buffer.Clear();
            _timer?.Dispose();
            _timer = null;
        }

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
            var list = kv.Value;
            if (list.Count == 0) continue;

            string message;
            if (list.Count == 1)
            {
                var single = list[0];
                message = SlackMessageBuilder.ForEventText(single.Type, single.Raw, SlugToNameResolve, getPodcastLinkForSlug: GetPodcast, getChronoAgeForSlug: GetChrono);
            }
            else
            {
                message = SlackMessageBuilder.ForMergedGroup(list, SlugToNameResolve, GetChrono, GetPheno, GetBortz, GetPodcast);
            }

            if (string.IsNullOrWhiteSpace(message)) continue;
            try
            {
                await _slack.SendAsync(message);
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Slack buffered send failed for slug {Slug} with {EventCount} event(s).", kv.Key, list.Count);
            }
        }
    }

    private string BuildMessage(EventType type, string rawText)
    {
        return SlackMessageBuilder.ForEventText(type, rawText, SlugToNameResolve, getPodcastLinkForSlug: GetPodcastLinkForSlug, getChronoAgeForSlug: GetChronoAgeForSlug);
    }

    private double? GetChronoAgeForSlug(string slug)
    {
        lock (_lockObj)
        {
            return _bio.TryGetValue(slug, out var v) ? v.ChronoAge : null;
        }
    }

    private string? GetPodcastLinkForSlug(string slug)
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

    public void Dispose()
    {
        lock (_lockObj)
        {
            _timer?.Dispose();
            _timer = null;
            _buffer.Clear();
        }

        GC.SuppressFinalize(this);
    }
}
