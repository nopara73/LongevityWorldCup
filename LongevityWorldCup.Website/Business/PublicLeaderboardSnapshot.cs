using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

/// <summary>
/// One coherent, full-precision snapshot for the initial HTML. The browser still
/// owns interactive filtering, badges, charts and live updates.
/// </summary>
public sealed class PublicLeaderboardSnapshot
{
    public static readonly string[] Views = ["ultimate", "bortz", "pheno", "improvement", "bortz-improvement", "crowd"];
    public static readonly IReadOnlyDictionary<string, string> LeagueFilters = new Dictionary<string, string>
    {
        ["amateur"] = "Amateur", ["professional"] = "Professional", ["womens"] = "Women's",
        ["mens"] = "Men's", ["open"] = "Open", ["16th-century"] = "16th Century", ["silent-generation"] = "Silent Generation",
        ["baby-boomers"] = "Baby Boomers", ["gen-x"] = "Gen X", ["millennials"] = "Millennials",
        ["gen-z"] = "Gen Z", ["gen-alpha"] = "Gen Alpha", ["prosperan"] = "Prosperan"
    };

    public IReadOnlyList<PublicAthlete> Athletes { get; }
    private readonly Dictionary<string, Lazy<IReadOnlyList<PublicAthlete>>> _leagueOrders;
    private readonly Lazy<IReadOnlyList<LeaderboardSnapshotRow>> _ultimateRows;
    internal IReadOnlyList<LeaderboardSnapshotRow> UltimateRows => _ultimateRows.Value;
    private readonly JsonArray _archivedProfiles;
    internal ScoredRoster Standings { get; }
    internal IEnumerable<PhenoStatsCalculator.Result> Scores => Standings.Scores.Values;
    internal IReadOnlyList<ArchivedProfile> Archives { get; }
    internal JsonArray Source { get; }
    internal DateTime AsOf { get; }

    public PublicLeaderboardSnapshot(JsonArray athletes, DateTime asOf, JsonArray? archivedProfiles = null)
    {
        Source = athletes;
        AsOf = asOf;
        _archivedProfiles = archivedProfiles ?? [];
        Archives = _archivedProfiles.OfType<JsonObject>()
            .Where(profile => profile["Disqualification"] is JsonObject)
            .Select(profile => LeaderboardSnapshotBuilder.BuildArchivedProfile(profile, asOf))
            .OrderBy(profile => profile.DisplayName, StringComparer.OrdinalIgnoreCase).ToArray();
        Standings = new ScoredRoster(athletes, asOf);
        var stats = Standings.Scores;
        var order = Standings.Order;
        // Reuse the public snapshot's asset URLs, name selection and contact privacy policy.
        var rankedJson = new JsonArray(order.Select(candidate => (JsonNode)new JsonObject
        {
            ["AthleteSlug"] = candidate.Slug,
            ["Name"] = candidate.Name,
            ["AgeDifference"] = candidate.EffectiveReduction,
            ["ChronologicalAge"] = stats[candidate.Slug].ChronoAge,
            ["LowestPhenoAge"] = stats[candidate.Slug].LowestPhenoAge,
            ["LowestBortzAge"] = stats[candidate.Slug].LowestBortzAge
        }).ToArray());
        var rows = LeaderboardSnapshotBuilder.Build(rankedJson, athletes).Rows;
        var source = athletes.OfType<JsonObject>().ToDictionary(a => a["AthleteSlug"]!.GetValue<string>(), StringComparer.OrdinalIgnoreCase);
        Athletes = rows.Select(row =>
        {
            var athlete = new PublicAthlete(row, stats[row.Slug], source[row.Slug]);
            return athlete with { Row = row with { OrderValues = LeaderboardOrdering.Values(athlete) } };
        }).ToList().AsReadOnly();

        // Precision depends on both neighbors, including the athlete immediately
        // outside a preview or podium. Compute it on the complete field once.
        _ultimateRows = new(() => RankedRows(Athletes, "ultimate").AsReadOnly());

        // Keep just the catalog's fixed fields. User filters, search and column
        // sorting belong to each selection and never become cache keys.
        var bySlug = Athletes.ToDictionary(a => a.Row.Slug, StringComparer.OrdinalIgnoreCase);
        _leagueOrders = LeaderboardViewCatalog.Views.Where(view => view.Slug != "ultimate").ToDictionary(
            view => view.Slug,
            view => new Lazy<IReadOnlyList<PublicAthlete>>(() =>
                LeaderboardViewCatalog.SelectRows(view.HtmlPath, rows, stats)
                    .Select(row => bySlug[row.Slug]).ToList().AsReadOnly()),
            StringComparer.OrdinalIgnoreCase);
    }

    public PublicLeaderboardSelection Select(string path, IQueryCollection query)
    {
        var slug = path.StartsWith("/league/", StringComparison.OrdinalIgnoreCase) ? path[8..].Trim('/') : "";
        var rawView = query["view"].FirstOrDefault();
        if (string.IsNullOrEmpty(rawView)) rawView = slug;
        var view = rawView?.ToLowerInvariant() == "pheno-improvement" ? "improvement" : rawView?.ToLowerInvariant();
        if (!Views.Contains(view)) view = "ultimate";
        var filtersParam = query["filters"].FirstOrDefault();
        var filters = !string.IsNullOrEmpty(filtersParam)
            ? filtersParam.Split(',').Select(DecodeFilter).ToArray()
            : LeagueFilters.TryGetValue(slug, out var label) ? [label] : Array.Empty<string>();
        if (string.IsNullOrEmpty(filtersParam) && path.StartsWith("/flag/", StringComparison.OrdinalIgnoreCase)
            && FlagRouteCatalog.TryResolve(path[6..].Trim('/'), DistinctFlagNames(), out var flag))
            filters = [flag.Name];

        var divisions = MatchValues(filters, a => a.Row.Division, ["Women's", "Men's", "Open"]);
        var generations = MatchValues(filters, a => a.Row.Generation, ["16th Century", "Silent Generation", "Baby Boomers", "Gen X", "Millennials", "Gen Z", "Gen Alpha"]);
        var exclusive = MatchValues(filters, a => a.Row.ExclusiveLeague, ["Prosperan"]);
        var byFlag = string.Equals(query["group"].FirstOrDefault(), "flags", StringComparison.OrdinalIgnoreCase);
        var ordering = LeaderboardOrderState.Parse(query);
        // Flag competitions compare the whole cohort, even on an old flag-filtered URL.
        var (flagNames, selectedFlags) = MatchFlags(byFlag ? [] : filters);
        var tracks = filters.Where(f => f.Equals("professional", StringComparison.OrdinalIgnoreCase) || f.Equals("amateur", StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        bool MatchesCohort(bool isPro, string division, string generation, string exclusiveLeague) =>
            (tracks.Length != 1 || isPro == tracks[0].Equals("professional", StringComparison.OrdinalIgnoreCase)) &&
            (divisions.Count == 0 || divisions.Contains(division)) &&
            (generations.Count == 0 || generations.Contains(generation)) &&
            (exclusive.Count == 0 || exclusive.Contains(exclusiveLeague));
        bool MatchesFlag(string flag) => flagNames is null || flagNames.Contains(flag);
        // Keep the field before applying a country. The standing compares this
        // country with its peers without selecting and ranking all rows again.
        var field = Order(view!).Where(a => MatchesCohort(a.IsPro, a.Row.Division, a.Row.Generation, a.Row.ExclusiveLeague)).ToList();
        var cohort = flagNames is null ? field : field.Where(a => MatchesFlag(a.Row.Flag)).ToList();
        // Search is applied by the client. A generation or flag can also surface
        // archived profiles even when it has no remaining competitors.
        var showArchives = !byFlag && (generations.Count > 0 || flagNames is not null)
            && string.IsNullOrWhiteSpace(query["search"]) && view is "ultimate" or "pheno" or "bortz";
        IReadOnlyList<LeaderboardSnapshotRow> rows;
        if (view == "ultimate" && cohort.Count == Athletes.Count && !ordering.IsCustom)
            rows = UltimateRows;
        else
        {
            var selection = RankedRows(cohort, view!);
            if (!byFlag) LeaderboardOrdering.Sort(selection, ordering);
            rows = selection;
        }
        var railTitle = view switch
        {
            "bortz" => "Bortz Age League", "pheno" => "Pheno Age League",
            "improvement" => "Pheno Improvement League", "bortz-improvement" => "Bortz Improvement League",
            "crowd" => "Crowd Age League", _ => "Ultimate League"
        };
        var flagLabel = selectedFlags.Count == 1
            ? selectedFlags[0].Name
            : selectedFlags.Count > 1 ? $"{selectedFlags.Count} Flags" : "";
        var cohortTitle = string.Join(' ', new[]
        {
            flagLabel,
            exclusive.Count == 1 ? exclusive.First() : exclusive.Count > 1 ? "Exclusive Leagues" : "",
            GenerationLabel(generations), DivisionLabel(divisions),
            tracks.Length == 1 ? tracks[0].Equals("professional", StringComparison.OrdinalIgnoreCase) ? "Pro" : "Amateur" : ""
        }.Where(s => s.Length > 0));
        var leagueTitle = !byFlag && cohortTitle.Length > 0 ? cohortTitle == "Exclusive Leagues" ? cohortTitle : cohortTitle + " League" : "";
        var documentTitle = "";
        if (leagueTitle.Length > 0)
        {
            documentTitle = view == "ultimate" ? leagueTitle : leagueTitle + " · " + railTitle[..^7];
            railTitle = leagueTitle;
            if (view == "ultimate" && selectedFlags.Count > 0 && exclusive.Count == 0 && generations.Count == 0 && divisions.Count == 0 && tracks.Length != 1)
            {
                railTitle = flagLabel;
                documentTitle = selectedFlags.Count == 1 ? "Leaderboard: " + flagLabel : flagLabel + " Leaderboard";
            }
        }
        var isDefault = view == "ultimate" && divisions.Count == 0 && generations.Count == 0 && exclusive.Count == 0 && selectedFlags.Count == 0 && tracks.Length != 1;
        if (byFlag)
        {
            var cohortLabel = string.Join(' ', new[] { GenerationLabel(generations), DivisionLabel(divisions) }.Where(s => s.Length > 0));
            if (exclusive.Count > 0) cohortLabel = exclusive.Count == 1 ? exclusive.First() : "Exclusive Leagues";
            else if (cohortLabel.Length == 0 && tracks.Length == 1)
                cohortLabel = tracks[0].Equals("professional", StringComparison.OrdinalIgnoreCase) ? "Pro" : "Amateur";
            var clockLabel = view == "ultimate" && cohortLabel.Length > 0 ? "" : FlagLeaderboard.Label(view!);
            railTitle = string.Join(' ', new[] { cohortLabel, clockLabel, view == "ultimate" ? "Flag League" : "by Flag" }.Where(s => s.Length > 0));
        }
        var activeFilters = new List<(string Group, string Value)>();
        if (tracks.Length == 1)
            activeFilters.Add(("leagueTrack", tracks[0].Equals("professional", StringComparison.OrdinalIgnoreCase) ? "Professional" : "Amateur"));
        activeFilters.AddRange(divisions.Select(value => ("division", value)));
        activeFilters.AddRange(generations.Select(value => ("generation", value)));
        activeFilters.AddRange(exclusive.Select(value => ("exclusiveLeague", value)));
        activeFilters.AddRange(selectedFlags.Select(flag => ("flag", flag.Name)));
        return new PublicLeaderboardSelection(view!, new LeaderboardSnapshot(rows), railTitle, isDefault && !byFlag && !ordering.IsCustom)
        {
            ActiveFilters = activeFilters,
            Archives = showArchives ? Archives.Where(a => (view != "bortz" || a.IsPro) &&
                MatchesCohort(a.IsPro, a.Division, a.Generation, a.ExclusiveLeague) && MatchesFlag(a.Flag)).ToArray() : [],
            Flag = selectedFlags.Count == 1 ? selectedFlags[0] : null,
            FlagField = selectedFlags.Count == 1 ? field : [],
            Ordering = ordering,
            LeagueTitle = leagueTitle,
            EmblemClasses = leagueTitle.Length == 0 ? [] : LeagueEmblem.Classes(
                tracks, divisions, generations, exclusive, selectedFlags.Select(flag => flag.Name)),
            DocumentTitle = documentTitle,
            ByFlag = byFlag,
            FlagTeams = byFlag ? FlagLeaderboard.Build(cohort, view!) : []
        };
    }

    public IReadOnlyList<PublicAthlete> Order(string view) =>
        _leagueOrders.TryGetValue(view, out var order) ? order.Value : Athletes;

    // Card artwork can reference a profile without a current placement.
    internal JsonObject? FindProfile(string? slug)
    {
        var normalized = AthleteSlug.Normalize(slug);
        return Source.OfType<JsonObject>().FirstOrDefault(profile =>
            AthleteSlug.Normalize(profile["AthleteSlug"]?.GetValue<string>()) == normalized);
    }

    // The profile renderer attaches its copy to a new JSON array.
    internal JsonObject? GetArchivedProfile(string slug) =>
        (JsonObject?)AthleteDataService.FindAthleteBySlug(_archivedProfiles, slug)?.DeepClone();

    internal (PublicAthlete Athlete, int Rank)? Standing(string slug, string view)
    {
        var normalized = AthleteSlug.Normalize(slug);
        var field = Order(view);
        for (var i = 0; i < field.Count; i++)
            if (AthleteSlug.Normalize(field[i].Row.Slug) == normalized)
                return (field[i], i + 1);
        return null;
    }

    internal CrowdAgeLeaderboardEntry? CrowdEntry(string slug)
    {
        if (Standing(slug, "crowd") is not { } standing) return null;
        var athlete = standing.Athlete;
        return new(AthleteSlug.Normalize(slug), athlete.Source["DisplayName"]?.GetValue<string>() ?? athlete.Stats.Name,
            standing.Rank, athlete.Stats.CrowdAge!.Value, athlete.Metric("crowd")!.Value, athlete.Stats.CrowdCount);
    }

    internal AgeImprovementLeaderboardEntry? ImprovementEntry(string slug, string clock)
    {
        if (!string.Equals(clock, "pheno", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(clock, "bortz", StringComparison.OrdinalIgnoreCase)) return null;
        var normalized = AthleteSlug.Normalize(slug);
        var row = AgeImprovementRanking.Rank(Scores, clock)
            .FirstOrDefault(candidate => AthleteSlug.Normalize(candidate.Slug) == normalized);
        return row is null ? null : row with { Slug = normalized };
    }

    // A card showing a biological age needs an actual test result. The Pheno
    // League also ranks athletes who only have the fallback score.
    internal IReadOnlyList<BiologicalAgeLeaderboardEntry> BiologicalAges(string clock) =>
        AthleteDataService.BuildBiologicalAgeLeaderboard(clock, Scores);

    internal BiologicalAgeLeaderboardEntry? BiologicalAgeEntry(string slug, string clock)
    {
        var normalized = AthleteSlug.Normalize(slug);
        return BiologicalAges(clock).FirstOrDefault(row => row.Slug == normalized);
    }

    private HashSet<string> MatchValues(string[] filters, Func<PublicAthlete, string> getValue, string[] namedValues)
    {
        if (filters.Length == 0) return new(StringComparer.OrdinalIgnoreCase);
        return Athletes.Select(getValue).Concat(namedValues).Where(value => !string.IsNullOrEmpty(value) && filters.Contains(value, StringComparer.OrdinalIgnoreCase)).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    internal IEnumerable<string> DistinctFlagNames() =>
        Athletes.Select(a => a.Row.Flag).Concat(Archives.Select(a => a.Flag)).Distinct(StringComparer.Ordinal);

    private (HashSet<string>? Names, IReadOnlyList<FlagRouteInfo> Routes) MatchFlags(string[] filters)
    {
        if (filters.Length == 0) return (null, []);

        var requestedSlugs = filters.Select(FlagKey).ToHashSet(StringComparer.Ordinal);
        requestedSlugs.Remove(string.Empty);
        var names = DistinctFlagNames().Where(name => requestedSlugs.Contains(FlagKey(name))).ToArray();
        if (names.Length == 0) return (null, []);

        // Match rows by their original spelling, while aliases share one public route and label.
        return (names.ToHashSet(StringComparer.Ordinal), FlagRouteCatalog.BuildRoutes(names));
    }

    private static string FlagKey(string value) => FlagRouteCatalog.TryCreate(value, out var route) ? route.Slug : "";
    private static string SelectionKey(HashSet<string> values) => string.Join('|', values.Select(v => v.ToLowerInvariant()).Order(StringComparer.Ordinal));
    private static string GenerationLabel(HashSet<string> values) => values.Count switch
    {
        0 => "", 1 => values.First(), _ => SelectionKey(values) switch
        {
            "baby boomers|silent generation" => "Heritage", "baby boomers|gen x" => "Senior",
            "gen x|millennials" => "Prime", "gen z|millennials" => "Rising", "gen alpha|gen z" => "Next-gen", _ => "Multi-generation"
        }
    };
    private static string DivisionLabel(HashSet<string> values) => values.Count switch
    {
        0 => "", 1 => values.First(), >= 3 => "All Divisions", _ => SelectionKey(values) switch
        {
            "men's|women's" => "Mixed", "men's|open" => "Inclusive Men's", "open|women's" => "Inclusive Women's", _ => "Multi-division"
        }
    };
    internal static string DecodeFilter(string value)
    {
        for (var i = 0; i < 2; i++) value = Uri.UnescapeDataString(value);
        return value.Trim();
    }

    private static List<LeaderboardSnapshotRow> RankedRows(IReadOnlyList<PublicAthlete> cohort, string view)
    {
        var rows = new List<LeaderboardSnapshotRow>(cohort.Count);
        if (cohort.Count == 0) return rows;
        string? previous = null;
        var metric = cohort[0].Metric(view);
        string? current = PublicHtmlFormat.Fixed(metric, 1);
        for (var i = 0; i < cohort.Count; i++)
        {
            var athlete = cohort[i];
            var hasNext = i + 1 < cohort.Count;
            var nextMetric = hasNext ? cohort[i + 1].Metric(view) : null;
            var next = hasNext ? PublicHtmlFormat.Fixed(nextMetric, 1) : null;
            rows.Add(athlete.Row with
            {
                Rank = i + 1,
                AthleteName = athlete.Stats.Name,
                EffectiveAgeReductionYears = metric,
                MetricDecimals = current == previous || current == next ? 2 : 1
            });
            previous = current;
            current = next;
            metric = nextMetric;
        }
        return rows;
    }
}

public sealed record PublicAthlete(LeaderboardSnapshotRow Row, PhenoStatsCalculator.Result Stats, JsonObject Source)
{
    public bool IsPro => Stats.BortzAgeReduction is double value && double.IsFinite(value);
    public double? Metric(string view) => view switch
    {
        "pheno" => Stats.AgeReduction,
        "improvement" => AgeImprovementRanking.Metric(Stats, "pheno"),
        "bortz-improvement" => AgeImprovementRanking.Metric(Stats, "bortz"),
        "crowd" => Stats.CrowdAge - Stats.ChronoAge,
        _ => Stats.BortzAgeReduction ?? Stats.AgeReduction
    };
}

public sealed record PublicLeaderboardSelection(string View, LeaderboardSnapshot Snapshot, string RailTitle, bool IsDefault)
{
    internal IReadOnlyList<ArchivedProfile> Archives { get; init; } = [];
    public IReadOnlyList<(string Group, string Value)> ActiveFilters { get; init; } = [];
    public IReadOnlyList<string> Filters => ActiveFilters.Select(filter => filter.Value).Order(StringComparer.OrdinalIgnoreCase).ToArray();
    public FlagRouteInfo? Flag { get; init; }
    internal IReadOnlyList<PublicAthlete> FlagField { get; init; } = [];
    public IReadOnlyList<string> EmblemClasses { get; init; } = [];
    public string LeagueTitle { get; init; } = "";
    public string DocumentTitle { get; init; } = "";
    public bool ByFlag { get; init; }
    public LeaderboardOrderState Ordering { get; init; } = new();
    public LeaderboardOrderState DisplayOrdering => ByFlag ? new() : Ordering;
    public IReadOnlyList<FlagLeaderboardTeam> FlagTeams { get; init; } = [];
    public string MetricLabel => View switch { "improvement" => "Improvement", "bortz-improvement" => "Bortz improvement", _ => "Age reduction" };
}
