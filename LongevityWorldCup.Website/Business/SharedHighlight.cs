using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

/// <summary>One athlete or competition event, told in full for whoever opens its link.</summary>
internal sealed partial record SharedHighlight(string Id, EventType Type, DateTime OccurredAtUtc, string Sentence)
{
    internal string Path => "/events?event=" + Uri.EscapeDataString(Id);
    internal string Headline => Names().Replace(Sentence, "${name}");
    internal IReadOnlyList<string> Details { get; init; } = [];
    internal string? Link { get; init; }
    internal string? AthleteSlug { get; init; }
    internal int? Place { get; init; }
    internal IReadOnlyDictionary<string, JsonObject> Profiles { get; init; } = new Dictionary<string, JsonObject>();

    // The feed's own sentence, with each athlete's name held between private-use marks until it is linked.
    internal static string Mark(string slug, string name) => $"\uE000{slug}\uE001{name}\uE002";

    [GeneratedRegex("\uE000(?<slug>[^\uE001]*)\uE001(?<name>[^\uE002]*)\uE002")]
    internal static partial Regex Names();

    internal static SharedHighlight? Create(EventItem item, Func<string, JsonObject?> profileFor)
    {
        // Announcements have articles of their own.
        if (!item.VisibleOnWebsite || item.Type is EventType.General or EventType.CustomEvent) return null;
        var profiles = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        var fallback = EventFeedText.AthleteNames([]);
        var text = EventFeedText.Describe(item, mention =>
        {
            var key = Business.AthleteSlug.Normalize(mention);
            if (!profiles.TryGetValue(key, out var profile) && profileFor(key) is { } found) profiles[key] = profile = found;
            var name = profile?["DisplayName"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(name)) name = profile?["Name"]?.GetValue<string>();
            return Mark(key, string.IsNullOrWhiteSpace(name) ? fallback(key) : name.Trim());
        });
        var lines = (text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length == 0) return null;

        EventHelpers.TryExtractSlug(item.Text, out var slug);
        return new SharedHighlight(item.Id, item.Type, item.OccurredAtUtc, lines[0].TrimEnd('.'))
        {
            Details = lines.Skip(1).Where(line => !IsUrl(line)).ToArray(),
            // A milestone or donation ends in the page it is about.
            Link = lines.Skip(1).FirstOrDefault(IsUrl),
            AthleteSlug = string.IsNullOrWhiteSpace(slug) ? null : Business.AthleteSlug.Normalize(slug),
            Place = item.Type == EventType.NewRank && EventHelpers.TryExtractRank(item.Text, out var rank) ? rank : null,
            Profiles = profiles
        };

        static bool IsUrl(string line) => line.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
    }
}
