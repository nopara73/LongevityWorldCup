using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

// A count milestone is a chance to show the field. The key describes the
// finding, so adding one athlete cannot replay the same podiums.
internal sealed record InstagramSnapshot(int Count, string Key, IReadOnlyList<PublicAthlete> Bortz,
    IReadOnlyList<PublicAthlete> Pheno, IReadOnlyList<(string Flag, int Count)> Teams)
{
    internal static InstagramSnapshot? For(EventItem item, PublicLeaderboardSnapshot field, Func<string, bool> covered)
    {
        if (item.Type != EventType.AthleteCountMilestone ||
            !EventHelpers.TryExtractAthleteCount(item.Text, out var count) || count <= 0 ||
            AthleteCountMilestoneMemeService.IsMemeMilestone(count)) return null;

        var bortz = field.Order("bortz").Take(3).ToArray();
        var pheno = field.Order("pheno").Take(3).ToArray();
        if (bortz.Length == 3 && pheno.Length == 3)
        {
            var overlap = SharedAthletes(bortz, pheno).Order(StringComparer.Ordinal);
            var key = "instagram-podiums:" + string.Join('|', overlap);
            if (!covered(key)) return new(count, key, bortz, pheno, []);
        }

        // Count entrants, not points in the Flag League. Keep ties at the cutoff.
        var flags = field.Athletes.Where(a => !string.IsNullOrWhiteSpace(a.Row.Flag))
            .GroupBy(a => a.Row.Flag).Select(g => (Flag: g.Key, Count: g.Count()))
            .OrderByDescending(g => g.Count).ThenBy(g => g.Flag, StringComparer.Ordinal).ToArray();
        if (flags.Length < 3) return null;
        var take = Math.Min(5, flags.Length);
        while (take > 0 && take < flags.Length && flags[take - 1].Count == flags[take].Count) take--;
        if (take < 3) return null;
        var teams = flags.Take(take).ToArray();
        var teamKey = "instagram-entrants:" + string.Join('|', teams.Select(t => t.Flag));
        return covered(teamKey) ? null : new(count, teamKey, [], [], teams);
    }

    internal string Caption(Func<string, string> name)
    {
        var intro = FormattableString.Invariant($"{Count:N0} athletes on the leaderboard.");
        if (Teams.Count > 0)
            return $"{intro}\n\nMost entrants by flag\n" + string.Join("\n", Teams.Select(t => $"{t.Flag}  {t.Count}"));
        var both = SharedAthletes(Bortz, Pheno).Select(name).ToArray();
        var line = both.Length switch
        {
            0 => "Nobody made the top three on both clocks.",
            1 => $"{both[0]} is the only athlete in the top three on both Pheno and Bortz.",
            2 => $"{both[0]} and {both[1]} made the top three on both Pheno and Bortz.",
            _ => "The same three athletes lead both Pheno and Bortz."
        };
        return $"{intro}\n\n{line}";
    }

    internal string AltText => Teams.Count > 0 ? Caption(s => s) :
        $"{Count} athletes. Top three by age reduction. Bortz in order, {Names(Bortz)}. Pheno in order, {Names(Pheno)}.";

    private static IEnumerable<string> SharedAthletes(IEnumerable<PublicAthlete> bortz, IEnumerable<PublicAthlete> pheno) =>
        bortz.Select(a => a.Row.Slug).Intersect(pheno.Select(a => a.Row.Slug));

    private static string Names(IEnumerable<PublicAthlete> athletes) =>
        string.Join(", ", athletes.Select(a => a.Row.DisplayName));
}
