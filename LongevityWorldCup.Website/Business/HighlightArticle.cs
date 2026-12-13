using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

public sealed record HighlightArticle(
    string Id, string Slug, string Title, string Description, string Text, DateTime OccurredAtUtc)
{
    public string Path => PathFor(Slug);
    internal static string PathFor(string slug) => "/highlights/" + slug;
    internal JsonObject? Artwork { get; init; }
    internal IReadOnlyList<CustomEventSegment> Heading { get; init; } = [];
    internal IReadOnlyList<CustomEventSegment> Body { get; init; } = [];
}

/// <summary>Only the current public snapshot can authorize an article or its social image.</summary>
public sealed class HighlightCatalog(EventDataService events, IAthleteSnapshotProvider athletes, AssetVersionProvider versions)
{
    internal string? SlugFor(string id) => events.PublicFeed.SlugsById.GetValueOrDefault(id);

    internal HighlightArticle? Find(string slug)
    {
        var feed = events.PublicFeed;
        if (!feed.Highlights.TryGetValue(slug, out var item)) return null;
        return Create(feed.SlugsById[item.Id], item,
            key => athletes.GetAthleteSnapshot(key) ?? athletes.GetArchivedProfile(key), versions);
    }

    internal static HighlightArticle Create(string slug, EventItem item, Func<string, JsonObject?> profileFor,
        AssetVersionProvider? versions = null)
    {
        var names = new Dictionary<string, string?>(StringComparer.Ordinal);
        string? Resolve(string mention)
        {
            var key = AthleteSlug.Normalize(mention);
            if (names.TryGetValue(key, out var name)) return name;
            var profile = profileFor(key);
            name = profile?["DisplayName"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(name)) name = profile?["Name"]?.GetValue<string>();
            return names[key] = name;
        }

        var (title, content) = CustomEventMarkup.SplitTitleAndContent(item.Text);
        var heading = CustomEventMarkup.ParseLinkedSegments(title, Resolve);
        var body = CustomEventMarkup.ParseLinkedSegments(content, Resolve);
        var headline = Plain(heading);
        if (headline.Length == 0) headline = "Longevity World Cup announcement";
        var summary = Plain(body);
        if (summary.Length == 0) summary = headline;
        if (summary.Length > 185)
        {
            var stop = summary.IndexOf(". ", StringComparison.Ordinal);
            if (stop is >= 55 and <= 180) summary = summary[..(stop + 1)];
            else
            {
                var boundary = summary.LastIndexOf(' ', 180);
                summary = summary[..(boundary > 90 ? boundary : char.IsLowSurrogate(summary[180]) ? 179 : 180)] + "…";
            }
        }
        return new HighlightArticle(item.Id, slug, headline, summary, item.Text, item.OccurredAtUtc)
        {
            Heading = heading,
            Body = body,
            Artwork = item.ToJson(versions)["Artwork"] as JsonObject
        };
    }

    private static string Plain(IEnumerable<CustomEventSegment> parts) =>
        string.Join(' ', string.Concat(parts.Select(part => part.Text)).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
