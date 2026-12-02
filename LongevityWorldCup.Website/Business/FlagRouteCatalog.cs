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

    public static bool TryResolve(string rawSlug, IEnumerable<string?> flags, out FlagRouteInfo route)
    {
        var decodedSlug = Uri.UnescapeDataString((rawSlug ?? string.Empty).Trim());
        var requestedKey = FlagCanonicalizer.Resolve(decodedSlug).Key;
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
        var slug = flag.Key.Replace(' ', '-');
        return new FlagRouteInfo(flag.Name, slug, $"/flag/{slug}");
    }
}

public sealed record FlagRouteInfo(string Name, string Slug, string Path);
