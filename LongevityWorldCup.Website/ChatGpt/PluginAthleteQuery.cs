using LongevityWorldCup.Website.Business;
using static LongevityWorldCup.Website.Business.FlagCanonicalizer;

namespace LongevityWorldCup.Website.ChatGpt;

// Use the same accent and separator folding as public flags, without applying flag aliases.
// Partial terms and aliases are for discovery only. A lookup must identify one athlete.
internal sealed class PluginAthleteQuery
{
    internal readonly record struct Identity(string Slug, string? Display, string? Name = null, string? Aliases = null);
    private enum Match { Slug, FullName, WordStarts, Substring }

    private readonly string slug;
    private readonly string key;
    private readonly string? reversed;
    private readonly string[] terms;

    internal PluginAthleteQuery(string input)
    {
        slug = AthleteSlug.Normalize(input);
        key = NormalizeKey(input);
        if (key.Length == 0) throw new PluginInputException("Provide an athlete name or slug. Use list_athletes to browse.");
        terms = key.Split(' ');
        var parts = input.Split(',', StringSplitOptions.TrimEntries);
        if (parts is [var last, var first]) reversed = NormalizeKey(first + " " + last);
    }

    private bool Exact(string value) => value == key || value == reversed;

    private Match? Score(Identity person, bool exactOnly)
    {
        if (person.Slug == slug) return Match.Slug;
        var route = NormalizeKey(person.Slug);
        var label = NormalizeKey(person.Display);
        var canonical = NormalizeKey(person.Name);
        if (Exact(route) || Exact(label) || Exact(canonical)) return Match.FullName;
        if (exactOnly) return null;
        var words = $" {route} {label} {canonical} {NormalizeKey(person.Aliases)}";
        if (!terms.All(term => words.Contains(term, StringComparison.Ordinal))) return null;
        return terms.All(term => words.Contains(" " + term, StringComparison.Ordinal)) ? Match.WordStarts : Match.Substring;
    }

    private static IEnumerable<Identity> Profiles(PublicLeaderboardSnapshot field) =>
        field.Athletes.Select(a => new Identity(a.Row.Slug, a.Row.DisplayName, a.Stats.Name))
            .Concat(field.Archives.Select(a => new Identity(a.Slug, a.DisplayName, Aliases: a.SearchAliases)));

    internal string[] Find(PublicLeaderboardSnapshot field) => Profiles(field)
        .Select(person => (person.Slug, Match: Score(person, exactOnly: false)))
        .Where(r => r.Match.HasValue).OrderBy(r => r.Match).Select(r => r.Slug).ToArray();

    internal string Resolve(PublicLeaderboardSnapshot field) => Resolve(Profiles(field))
        ?? throw new PluginInputException("No exact athlete match. Use find_athletes and choose a public slug.");

    internal string? Resolve(IEnumerable<Identity> people)
    {
        string? match = null;
        bool ambiguous = false;
        foreach (var person in people)
        {
            var score = Score(person, exactOnly: true);
            if (score == Match.Slug) return slug;
            if (score != Match.FullName) continue;
            ambiguous |= match != null && match != person.Slug;
            match = person.Slug;
        }
        if (ambiguous) throw new PluginInputException("More than one athlete matches. Use find_athletes and choose a public slug.");
        return match;
    }
}
