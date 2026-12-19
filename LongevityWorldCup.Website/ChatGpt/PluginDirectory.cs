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
internal sealed record TeamScore(string View, string Name, string? Clock, int? Rank, int Eligible, double? Score, IEnumerable<Placement> Members, string Url);
internal sealed record TeamResult(string Kind, string Source, string Flag, int Athletes, string Rules, IEnumerable<TeamScore> Competitions);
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
        var tokens = (input ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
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

    internal (PublicLeaderboardSelection Group, string Url) Select(JsonElement args, LeaderboardViewDefinition view)
    {
        var flags = FlagRouteCatalog.BuildRoutes(snapshot.DistinctFlagNames()).Select(f => f.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var filters = ParseFilters(args.Optional("filters"), flags);
        for (int i = 0; i < filters.Count; i++)
        {
            if (filters[i].Equals("Pro", StringComparison.OrdinalIgnoreCase))
                filters[i] = PublicLeaderboardSnapshot.LeagueFilters["professional"];
            else if (!PublicLeaderboardSnapshot.LeagueFilters.Values.Contains(filters[i], StringComparer.OrdinalIgnoreCase) &&
                FlagRouteCatalog.TryCreate(filters[i], out var route) && flags.Contains(route.Name))
                filters[i] = route.Name;
        }
        if (PublicLeaderboardSnapshot.LeagueFilters.TryGetValue(view.Slug, out var filter)) filters.Add(filter);
        if (args.Optional("region") == "Europe")
        {
            if (filters.Any(flags.Contains)) throw new PluginInputException("Choose Europe or individual flags.");
            var included = flags.Where(Europe.Contains).ToList();
            if (included.Count == 0) throw new PluginInputException("No European flags in this field.");
            filters.AddRange(included);
        }
        bool teams = args.Flag("byFlag");
        if (filters.Any(f => !flags.Contains(f) && !PublicLeaderboardSnapshot.LeagueFilters.Values.Contains(f, StringComparer.OrdinalIgnoreCase))
            || (teams && filters.Any(flags.Contains)))
            throw new PluginInputException("Check the filter names. Flag teams compare the whole selected cohort.");
        var query = new Dictionary<string, StringValues>();
        if (filters.Count > 0) query["filters"] = string.Join(',', filters.Select(Uri.EscapeDataString));
        if (teams) query["group"] = "flags";
        var selection = snapshot.Select(view.HtmlPath, new QueryCollection(query));
        return (selection, Site + view.HtmlPath + QueryString.Create(query));
    }

    private static string FlagKey(string flag) => FlagCanonicalizer.Resolve(flag).Key;

    internal FlagList ListFlags(JsonElement args, int offset)
    {
        var counts = snapshot.Athletes.CountBy(a => FlagKey(a.Row.Flag)).ToDictionary();
        var represented = args.Flag("representedOnly");
        var names = represented
            ? FlagRouteCatalog.BuildRoutes(snapshot.Athletes.Select(a => a.Row.Flag)).Select(f => f.Name)
            : Flags.Flag;
        var search = FlagKey(args.Optional("search") ?? "");
        var options = names.Where(name => FlagCanonicalizer.NormalizeKey(name).Contains(search, StringComparison.Ordinal) ||
            FlagKey(name).Contains(search, StringComparison.Ordinal)).ToArray();
        var rows = options.Skip(offset).Take(Size).Select(name =>
        {
            int count = counts.GetValueOrDefault(FlagKey(name));
            var url = count > 0 && FlagRouteCatalog.TryCreate(name, out var route) ? Site + route.Path : null;
            return new FlagOption(name, Flags.Flag.Contains(name), count, url);
        });
        return new(Site + "/api/data/flags", offset, options.Length, rows);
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

    internal TeamResult FlagTeam(string name)
    {
        if (!FlagRouteCatalog.TryResolve(name, snapshot.Athletes.Select(a => a.Row.Flag), out var flag))
            throw new PluginInputException("No active competitors for this flag. Check list_flags for represented flags.");
        var teams = PublicLeaderboardSnapshot.Views.Select(view =>
        {
            var team = FlagLeaderboard.Build(snapshot.Order(view), view).FirstOrDefault(t => t.Flag.Slug == flag.Slug);
            var path = LeaderboardViewCatalog.Find(view)!.HtmlPath;
            return new TeamScore(view, FlagLeaderboard.Label(view), team?.View, team?.Rank, team?.TotalAthletes ?? 0, team?.Score,
                team?.Athletes.Select(Row) ?? [], Site + path + "?group=flags");
        });
        return new("team", Site + flag.Path, flag.Name, snapshot.Athletes.Count(a => FlagKey(a.Row.Flag) == FlagKey(flag.Name)),
            FlagLeaderboard.Explanation("ultimate") + " Fewer than three scorers means no team rank. Member ranks are Ultimate ranks.", teams);
    }

    private (IReadOnlyList<PublicAthlete> Members, string Url) Cohort(JsonElement args)
    {
        var (group, url) = Select(args, LeaderboardViewCatalog.Find("ultimate")!);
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
