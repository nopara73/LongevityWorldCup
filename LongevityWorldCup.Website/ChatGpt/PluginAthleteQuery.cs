using System.Runtime.CompilerServices;
using LongevityWorldCup.Website.Business;
using static LongevityWorldCup.Website.Business.FlagCanonicalizer;

namespace LongevityWorldCup.Website.ChatGpt;

// Use the same accent and separator folding as public flags, without applying flag aliases.
// Partial terms and aliases are for discovery only. A lookup must identify one athlete.
internal sealed class PluginAthleteQuery
{
    // Only the roster supplies these keys. Keep them with its snapshot so a
    // reload replaces the index without retaining names submitted in queries.
    private static readonly ConditionalWeakTable<PublicLeaderboardSnapshot, Identity[]> Index = new();

    internal readonly struct Identity
    {
        public string Slug { get; }
        public string Route { get; }
        public string Display { get; }
        public string Name { get; }
        public string Words { get; }

        public Identity(string slug, string? display, string? name = null, string? aliases = null)
        {
            Slug = slug;
            Route = NormalizeKey(slug);
            Display = NormalizeKey(display);
            Name = NormalizeKey(name);
            Words = $" {Route} {Display} {Name} {NormalizeKey(aliases)}";
        }
    }

    private enum Match { Slug, FullName, WordStarts, Substring }

    private readonly string slug;
    private readonly string key;
    private readonly string? reversed;
    private readonly (string Text, string Prefix)[] terms;

    internal PluginAthleteQuery(string input)
    {
        slug = AthleteSlug.Normalize(input);
        key = NormalizeKey(input);
        if (key.Length == 0) throw new PluginInputException("Provide an athlete name or slug. Use list_athletes to browse.");
        terms = key.Split(' ').Select(term => (term, " " + term)).ToArray();
        var parts = input.Split(',', StringSplitOptions.TrimEntries);
        if (parts is [var last, var first]) reversed = NormalizeKey(first + " " + last);
    }

    private bool Exact(string value) => value == key || value == reversed;

    private Match? Score(Identity person, bool exactOnly)
    {
        if (person.Slug == slug) return Match.Slug;
        if (Exact(person.Route) || Exact(person.Display) || Exact(person.Name)) return Match.FullName;
        if (exactOnly) return null;
        var wordStarts = true;
        foreach (var term in terms)
        {
            if (!person.Words.Contains(term.Text, StringComparison.Ordinal)) return null;
            wordStarts &= person.Words.Contains(term.Prefix, StringComparison.Ordinal);
        }
        return wordStarts ? Match.WordStarts : Match.Substring;
    }

    private static Identity[] Profiles(PublicLeaderboardSnapshot field) => Index.GetValue(field, static snapshot =>
        snapshot.Athletes.Select(a => new Identity(a.Row.Slug, a.Row.DisplayName, a.Stats.Name))
            .Concat(snapshot.Archives.Select(a => new Identity(a.Slug, a.DisplayName, aliases: a.SearchAliases))).ToArray());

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
