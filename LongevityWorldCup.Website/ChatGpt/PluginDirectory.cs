using System.Runtime.CompilerServices;
using System.Text.Json;
using LongevityWorldCup.Website.Business;
using Microsoft.Extensions.Primitives;
using static LongevityWorldCup.Website.ChatGpt.PluginHost;
using static LongevityWorldCup.Website.ChatGpt.PluginQueries;

namespace LongevityWorldCup.Website.ChatGpt;

internal sealed record FlagOption(string Name, bool Selectable, int Athletes, string? Url);
internal sealed record FlagList(string Source, int Offset, int Total, IEnumerable<FlagOption> Rows);
internal sealed record DivisionInfo(string Name, string League, int Athletes, int Pro, int Amateur, string Url);
internal sealed record DivisionList(string Source, IEnumerable<DivisionInfo> Divisions);
internal sealed record LeagueInfo(string Slug, string Name, string Metric, string Rules, int Athletes, Placement? Leader, string Url);
internal sealed record LeagueList(string Source, IEnumerable<LeagueInfo> Leagues);
internal sealed record FieldSummary(string Source, int Total, int Pro, int Amateur, int NewAthletes, int Flags,
    IReadOnlyDictionary<string, int> Divisions, IReadOnlyDictionary<string, int> Generations, IReadOnlyDictionary<string, int> ByFlag);

// Keep one full-precision website snapshot across all parts of a response.
internal sealed partial class PluginDirectory(PublicLeaderboardSnapshot snapshot)
{
    // A flag represents the team chosen by the athlete, never inferred residence or citizenship.
    private static readonly HashSet<string> Europe = new(
        ("Europe|European Union|Aland Islands|Albania|Andorra|Andalusia|Austria|Basque Country|Belarus|Belgium|Bosnia and Herzegovina|" +
        "Bulgaria|Catalonia|Croatia|Czech Republic|Czechia|Denmark|England|Estonia|Faroe Islands|Finland|France|Germany|Gibraltar|" +
        "Greece|Guernsey|Hungary|Iceland|Ireland|Isle of Man|Italy|Jersey|Kosovo|Latvia|Liechtenstein|Lithuania|Luxembourg|" +
        "Malta|Moldova|Monaco|Montenegro|Netherlands|North Macedonia|Northern Ireland|Norway|Poland|Portugal|Romania|Russia|" +
        "San Marino|Scotland|Serbia|Slovakia|Slovenia|Spain|Sweden|Switzerland|Ukraine|United Kingdom|Vatican City|Wales").Split('|'),
        StringComparer.OrdinalIgnoreCase);

    // A name returned by list_flags can itself contain commas. Match the longest
    // known label before treating the remaining tokens as independent filters.
    private static List<string> ParseFilters(string? input, IEnumerable<string> flags)
    {
        if (string.IsNullOrWhiteSpace(input)) return [];
        var tokens = input.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var labels = flags.Where(f => f.Contains(','))
            .Select(f => new { Name = f, Parts = f.Split(',', StringSplitOptions.TrimEntries) })
            .OrderByDescending(f => f.Parts.Length).ToArray();
        var filters = new List<string>();
        for (int i = 0; i < tokens.Length;)
        {
            var match = labels.FirstOrDefault(f =>
                tokens.Skip(i).Take(f.Parts.Length).SequenceEqual(f.Parts, StringComparer.OrdinalIgnoreCase));
            filters.Add(match?.Name ?? tokens[i]);
            i += match?.Parts.Length ?? 1;
        }
        return filters;
    }

    private static readonly IReadOnlyDictionary<string, string> LeagueLabels = BuildLeagueLabels();

    private static string FilterKey(string text) => FlagCanonicalizer.NormalizeKey(text).Replace(" ", "");

    private static Dictionary<string, string> BuildLeagueLabels()
    {
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (slug, label) in PublicLeaderboardSnapshot.LeagueFilters)
        {
            labels[FilterKey(slug)] = label;
            labels[FilterKey(label)] = label;
        }
        labels["men"] = labels["mens"];
        labels["women"] = labels["womens"];
        labels["pro"] = labels["professional"];
        return labels;
    }

    internal (PublicLeaderboardSelection Group, string Url) Select(JsonElement args, LeaderboardViewDefinition view, bool byFlag = false)
    {
        var flags = snapshot.FlagRoutes;
        var filters = new List<string>();
        var europe = args.Optional("region") == "Europe";
        foreach (var value in ParseFilters(args.Optional("filters"), flags.Values.Select(flag => flag.Name)))
        {
            if (LeagueLabels.TryGetValue(FilterKey(value), out var label))
                filters.Add(label);
            else if (FlagRouteCatalog.TryCreate(value, out var route) && flags.TryGetValue(route.Slug, out var flag))
            {
                if (europe) throw new PluginInputException("Choose Europe or individual flags.");
                if (byFlag) throw new PluginInputException("Use get_flag_team or compare_flags for named teams. Omit individual flags from filters.");
                filters.Add(flag.Name);
            }
            else throw new PluginInputException("Unknown filter. Use list_leagues for categories or list_flags with representedOnly for flag names.");
        }
        if (PublicLeaderboardSnapshot.LeagueFilters.TryGetValue(view.Slug, out var required)) filters.Add(required);
        if (europe)
        {
            if (byFlag) throw new PluginInputException("Omit region to compare flag teams, or omit byFlag for individual European standings.");
            var included = flags.Values.Select(flag => flag.Name).Where(Europe.Contains).ToList();
            if (included.Count == 0) throw new PluginInputException("No European flags in this field.");
            filters.AddRange(included);
        }
        var query = new Dictionary<string, StringValues>();
        if (filters.Count > 0) query["filters"] = string.Join(',', filters.Distinct().Select(Uri.EscapeDataString));
        if (byFlag) query["group"] = "flags";
        var selection = snapshot.Select(view.HtmlPath, new QueryCollection(query));
        // The website unions choices within a category and drops a track filter when both
        // tracks are selected. An explicit league must never silently widen that way.
        if (required != null)
        {
            var group = selection.ActiveFilters.FirstOrDefault(f => f.Value == required).Group;
            if (group == null || selection.ActiveFilters.Count(f => f.Group == group) != 1)
                throw new PluginInputException($"Filters conflict with {view.Name}. Use the ultimate view to combine categories in filters.");
        }
        return (selection, Site + view.HtmlPath + QueryString.Create(query).Add("utm_source", "mcp"));
    }

    private static string FlagKey(string flag) => FlagCanonicalizer.Resolve(flag).Key;

    private sealed record FlagLabel(string Name)
    {
        public string Key { get; } = FlagKey(Name);
        private string Literal { get; } = FlagCanonicalizer.NormalizeKey(Name);
        public bool Matches(string term) =>
            Literal.Contains(term, StringComparison.Ordinal) || Key.Contains(term, StringComparison.Ordinal);
    }

    private static readonly FlagLabel[] SelectableFlags = Flags.Flag.Select(name => new FlagLabel(name)).ToArray();

    // Team tools count current competitors only. The public flag routes
    // used for browsing also include archived profiles.
    private sealed class ActiveTeams
    {
        public IReadOnlyDictionary<string, int> Counts { get; }
        public IReadOnlyDictionary<string, FlagRouteInfo> Routes { get; }
        public FlagLabel[] Names { get; }

        public ActiveTeams(PublicLeaderboardSnapshot field)
        {
            var flags = field.Athletes.Select(a => a.Row.Flag).ToArray();
            Counts = flags.CountBy(FlagKey).ToDictionary();
            var routes = FlagRouteCatalog.BuildRoutes(flags);
            Routes = routes.ToDictionary(route => FlagKey(route.Name));
            Names = routes.Select(route => new FlagLabel(route.Name)).ToArray();
        }
    }

    private static readonly ConditionalWeakTable<PublicLeaderboardSnapshot, ActiveTeams> TeamIndex = new();
    private ActiveTeams Teams => TeamIndex.GetValue(snapshot, static roster => new ActiveTeams(roster));

    internal FlagRouteInfo ResolveTeam(string name) =>
        Teams.Routes.TryGetValue(FlagKey(Uri.UnescapeDataString(name.Trim())), out var team) ? team
            : throw new PluginInputException("No active competitors for this flag. Check list_flags with representedOnly.");

    internal int TeamSize(string name) => Teams.Counts.GetValueOrDefault(FlagKey(name));

    internal FlagList ListFlags(JsonElement args, int offset)
    {
        var represented = args.Flag("representedOnly");
        var teams = Teams;
        var names = represented ? teams.Names : SelectableFlags;
        var search = FlagKey(args.Optional("search") ?? "");
        if (search.Length > 0)
            names = names.Where(name => name.Matches(search)).ToArray();
        var rows = names.Skip(offset).Take(Size).Select(label =>
        {
            var count = teams.Counts.GetValueOrDefault(label.Key);
            var url = teams.Routes.TryGetValue(label.Key, out var route) ? Site + route.Path : null;
            return new FlagOption(label.Name, !represented || Flags.Flag.Contains(label.Name), count, url);
        });
        return new(Site + "/api/data/flags", offset, names.Length, rows);
    }

    internal DivisionList ListDivisions() => new(Site + "/api/data/divisions", Divisions.Division.Select(name =>
    {
        var slug = PublicLeaderboardSnapshot.LeagueFilters.Single(p => p.Value == name).Key;
        var members = snapshot.Athletes.Where(a => a.Row.Division.Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
        var pro = members.Count(a => a.IsPro);
        return new DivisionInfo(name, slug, members.Length, pro, members.Length - pro, Site + LeaderboardViewCatalog.Find(slug)!.HtmlPath);
    }));

    internal LeagueList ListLeagues() => new(Board, LeaderboardViewCatalog.Views.Select(view =>
    {
        var rows = snapshot.Select(view.HtmlPath, QueryCollection.Empty).Snapshot.Rows;
        return new LeagueInfo(view.Slug, view.Name, view.Metric, view.Rules, rows.Count,
            rows.Count > 0 ? Row(rows[0]) : null, Site + view.HtmlPath);
    }));

    private (IReadOnlyList<PublicAthlete> Members, string Url) Cohort(JsonElement args)
    {
        var (group, url) = Select(args, LeaderboardViewCatalog.Find("ultimate")!);
        if (group.Snapshot.Rows.Count == snapshot.Athletes.Count) return (snapshot.Athletes, url);
        var slugs = group.Snapshot.Rows.Select(r => r.Slug).ToHashSet(StringComparer.Ordinal);
        return (snapshot.Athletes.Where(a => slugs.Contains(a.Row.Slug)).ToArray(), url);
    }

    internal static bool IsNew(PublicAthlete athlete) => athlete.Source["IsNew"]?.GetValue<bool>() == true;

    internal FieldSummary Summary(JsonElement args)
    {
        var (members, source) = Cohort(args);
        Dictionary<string, int> Counts(Func<PublicAthlete, string> key) => members.CountBy(key)
            .OrderByDescending(g => g.Value).ThenBy(g => g.Key, StringComparer.Ordinal).ToDictionary();
        var flags = Counts(a => FlagCanonicalizer.GetCanonicalName(a.Row.Flag));
        var pro = members.Count(a => a.IsPro);
        return new(source, members.Count, pro, members.Count - pro, members.Count(IsNew), flags.Keys.Count(k => k.Length > 0),
            Counts(a => a.Row.Division), Counts(a => a.Row.Generation), flags);
    }
}
