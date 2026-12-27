using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

internal sealed record HighlightPoster(string AssetPath, string Url, string AltText);

public sealed record HighlightArticle(
    string Id, string Slug, string Title, string Description, string Text, DateTime OccurredAtUtc)
{
    public string Path => PathFor(Slug);
    internal static string PathFor(string slug) => "/highlights/" + slug;
    internal JsonObject? Artwork { get; init; }
    internal IReadOnlyList<HighlightPoster> Posters { get; init; } = [];
    internal IReadOnlyList<CustomEventSegment> Heading { get; init; } = [];
    internal IReadOnlyList<CustomEventSegment> Body { get; init; } = [];
}

/// <summary>Only the current public snapshot can authorize an article or its social image.</summary>
public sealed class HighlightCatalog(EventDataService events, IAthleteSnapshotProvider athletes, AssetVersionProvider versions)
{
    internal string? SlugFor(string id) => events.PublicFeed.SlugsById.GetValueOrDefault(id);

    internal SharedHighlight? FindShared(string id) =>
        events.PublicFeed.Items.FirstOrDefault(item => item.Id == id) is { } item
            ? SharedHighlight.Create(item, key => athletes.GetAthleteSnapshot(key) ?? athletes.GetArchivedProfile(key)) : null;

    internal SharedHighlight? FindGroup(string id)
    {
        if (BadgeBurst.Find(events.PublicFeed.Items, id) is not { } group) return null;
        var profile = athletes.GetAthleteSnapshot(group.AthleteSlug) ?? athletes.GetArchivedProfile(group.AthleteSlug);
        return profile is null ? null : SharedHighlight.Create(group, profile);
    }

    internal HighlightArticle? Find(string slug)
    {
        var feed = events.PublicFeed;
        if (!feed.Highlights.TryGetValue(slug, out var item)) return null;
        return Create(feed.SlugsById[item.Id], item,
            key => athletes.GetAthleteSnapshot(key) ?? athletes.GetArchivedProfile(key), versions);
    }

    // Recovery links only need the published headings, not bodies, posters or preview metadata.
    internal IEnumerable<(string Slug, string Title)> PublicTitles(Func<string, string> resolve)
    {
        foreach (var (slug, item) in events.PublicFeed.Highlights.OrderByDescending(pair => pair.Value.OccurredAtUtc))
        {
            var (title, _) = CustomEventMarkup.SplitTitleAndContent(item.Text);
            yield return (slug, Headline(CustomEventMarkup.ParseLinkedSegments(title, resolve)));
        }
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
        var headline = Headline(heading);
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
        HighlightPoster Poster(string path, string alt) => new(path, versions?.AppendVersion(path) ?? path, alt);

        return new HighlightArticle(item.Id, slug, headline, summary, item.Text, item.OccurredAtUtc)
        {
            Heading = heading,
            Body = body,
            Posters = item.Id == CompetitionRuling.MacLeod.Id.ToString("N")
                ? [
                    Poster("/assets/content-images/macleod-obituary.jpg",
                        "Tragedy at the Longevity World Cup. Connor MacLeod, 1518–2026. He was leading by 95.8 years when he died."),
                    Poster("/assets/content-images/macleod-ruling.jpg",
                        "The MacLeod ruling. Exhibit 27NJS shows the fight between Connor and Duncan. Rule 05, the MacLeod Amendment.")
                ]
                : [],
            Artwork = item.ToJson(versions)["Artwork"] as JsonObject
        };
    }

    private static string Headline(IEnumerable<CustomEventSegment> heading) =>
        Plain(heading) is { Length: > 0 } title ? title : "Longevity World Cup announcement";

    private static string Plain(IEnumerable<CustomEventSegment> parts) =>
        string.Join(' ', string.Concat(parts.Select(part => part.Text)).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
