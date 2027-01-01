namespace LongevityWorldCup.Website.Business;

// Profiles and PLAY both show unfiltered places. Walk the Ultimate order once
// per publication so every group keeps the same tie breakers as its board.
internal sealed record ProfileRanks(
    int Division, int Generation, int Combination, int Exclusive,
    (FlagRouteInfo Route, int Rank)? Flag, int? PhenoPace, int? BortzPace)
{
    internal static IReadOnlyDictionary<string, ProfileRanks> Build(IReadOnlyList<PublicAthlete> field)
    {
        var divisions = new Dictionary<string, int>();
        var generations = new Dictionary<string, int>();
        var combinations = new Dictionary<(string Division, string Generation), int>();
        var leagues = new Dictionary<string, int>();
        var flags = new Dictionary<string, int>();
        var pheno = PaceRanks(a => a.Stats.PhenoPaceOfAging);
        var bortz = PaceRanks(a => a.Stats.BortzPaceOfAging);
        var ranks = new Dictionary<string, ProfileRanks>(field.Count, StringComparer.Ordinal);
        foreach (var athlete in field)
        {
            var row = athlete.Row;
            ranks.Add(row.Slug, new ProfileRanks(
                Next(divisions, row.Division),
                Next(generations, row.Generation),
                Next(combinations, (row.Division, row.Generation)),
                Next(leagues, row.ExclusiveLeague),
                FlagRouteCatalog.TryCreate(row.Flag, out var flag) ? (flag, Next(flags, flag.Slug)) : null,
                pheno.GetValueOrDefault(row.Slug),
                bortz.GetValueOrDefault(row.Slug)));
        }
        return ranks;

        static int Next<T>(Dictionary<T, int> places, T key) where T : notnull =>
            places[key] = places.GetValueOrDefault(key) + 1;

        // OrderBy is stable. Equal paces retain their Ultimate order.
        Dictionary<string, int?> PaceRanks(Func<PublicAthlete, double?> pace) => field
            .Where(a => pace(a) is double value && double.IsFinite(value))
            .OrderBy(pace)
            .Select((a, index) => (a.Row.Slug, Rank: index + 1))
            .ToDictionary(pair => pair.Slug, pair => (int?)pair.Rank);
    }
}
