using System.Text.Json.Nodes;

namespace LongevityWorldCup.Website.Business;

// The public routes include archived athletes. Only copy link fields from the
// published roster. A redirect or a missing link should never require scoring it.
internal sealed class PublicProfileDirectory
{
    internal sealed record Link(string Slug, string Name, string? DisplayName, string? Portrait);

    private readonly HashSet<string> _slugs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lazy<IReadOnlyDictionary<string, FlagRouteInfo>> _flags;

    public bool Contains(string slug) => _slugs.Contains(slug);
    public IReadOnlyList<Link> Links { get; }
    public IReadOnlyDictionary<string, FlagRouteInfo> Flags => _flags.Value;

    public PublicProfileDirectory(IEnumerable<JsonObject> profiles)
    {
        var flags = new List<string?>();
        var links = new List<Link>();
        foreach (var profile in profiles)
        {
            flags.Add(Text(profile["Flag"]));
            if (Text(profile["AthleteSlug"]) is not { } slug) continue;
            _slugs.Add(slug);
            if (Text(profile["Name"]) is not { } name) continue;
            links.Add(new(slug, name, Text(profile["DisplayName"]),
                Text(profile["ProfilePicThumb"]) ?? Text(profile["ProfilePicLeaderboardThumb"]) ?? Text(profile["ProfilePic"])));
        }
        Links = links.AsReadOnly();
        _flags = new(() => FlagRouteCatalog.IndexRoutes(flags.Distinct(StringComparer.Ordinal)));
    }

    private static string? Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue(out string? text) && !string.IsNullOrWhiteSpace(text) ? text : null;
}
