namespace LongevityWorldCup.Website.Business;

public static class FlagRouteCatalog
{
    public static IReadOnlyList<FlagRouteInfo> BuildRoutes(IEnumerable<string?> flags)
    {
        return flags
            .Select(FlagCanonicalizer.Resolve)
            .Where(flag => flag.Key.Length > 0)
            .GroupBy(flag => flag.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group => CreateRoute(group.MinBy(flag => flag.Name, StringComparer.OrdinalIgnoreCase)))
            .OrderBy(route => route.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    // The rules and 404 lists use catalog order. Requests look up one slug.
    internal static IReadOnlyDictionary<string, FlagRouteInfo> IndexRoutes(IEnumerable<string?> flags)
    {
        IDictionary<string, FlagRouteInfo> routes = new OrderedDictionary<string, FlagRouteInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var route in BuildRoutes(flags))
            routes.Add(route.Slug, route);
        return routes.AsReadOnly();
    }

    internal static string SlugFor(string? flag) => Slug(FlagCanonicalizer.Resolve(flag).Key);

    private static string Slug(string key) => key.Replace(' ', '-');

    private static string RequestedKey(string rawSlug) =>
        FlagCanonicalizer.Resolve(Uri.UnescapeDataString((rawSlug ?? string.Empty).Trim())).Key;

    internal static bool TryResolve(string rawSlug, IReadOnlyDictionary<string, FlagRouteInfo> routes, out FlagRouteInfo route) =>
        routes.TryGetValue(Slug(RequestedKey(rawSlug)), out route!);

    public static bool TryResolve(string rawSlug, IEnumerable<string?> flags, out FlagRouteInfo route)
    {
        var requestedKey = RequestedKey(rawSlug);
        if (requestedKey.Length == 0)
        {
            route = default!;
            return false;
        }

        (string Name, string Key)? match = null;
        foreach (var candidate in flags.Select(FlagCanonicalizer.Resolve))
        {
            if (string.Equals(candidate.Key, requestedKey, StringComparison.OrdinalIgnoreCase) &&
                (match is null || StringComparer.OrdinalIgnoreCase.Compare(candidate.Name, match.Value.Name) < 0))
            {
                match = candidate;
            }
        }

        route = match is { } best ? CreateRoute(best) : null!;
        return route is not null;
    }

    public static bool TryCreate(string? flag, out FlagRouteInfo route)
    {
        var canonical = FlagCanonicalizer.Resolve(flag);
        route = canonical.Key.Length > 0 ? CreateRoute(canonical) : null!;
        return route is not null;
    }

    private static FlagRouteInfo CreateRoute((string Name, string Key) flag)
    {
        var slug = Slug(flag.Key);
        return new FlagRouteInfo(flag.Name, slug, $"/flag/{slug}");
    }
}

public sealed record FlagRouteInfo(string Name, string Slug, string Path);
