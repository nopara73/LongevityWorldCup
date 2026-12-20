using System.Text.Json;
using LongevityWorldCup.Website.Business;
using static LongevityWorldCup.Website.ChatGpt.PluginHost;

namespace LongevityWorldCup.Website.ChatGpt;

internal sealed record TeamQualification(int Ranked, int OneShort, int TwoShort)
{
    internal static TeamQualification Count(IReadOnlyList<FlagLeaderboardTeam> teams) =>
        new(teams.Count(t => t.Rank.HasValue), teams.Count(t => t.ScorersNeeded == 1), teams.Count(t => t.ScorersNeeded == 2));
}

internal sealed record TeamScore(string View, string Name, string? Clock, int? Rank, int Eligible, double? Score,
    IEnumerable<Placement> Members, string Url, int ScorersNeeded, int RankedTeams);
internal sealed record TeamResult(string Kind, string Source, string Flag, int Athletes, string Rules,
    IEnumerable<TeamScore> Competitions, string AsOf, int? Year);
internal sealed record TeamStanding(string Flag, string? Clock, int? Rank, double? Score, int Eligible, int ScorersNeeded);
internal sealed record FlagMatch(string View, string Name, string Url, int RankedTeams, TeamStanding[] Teams,
    string Status, string? Ahead, int? PlacesApart, double? YearsToTie);
internal sealed record FlagComparison(string Kind, string Source, string AsOf, int? Year, string Rules,
    IReadOnlyList<FlagMatch> Competitions);

internal sealed partial class PluginQueries
{
    internal sealed record FlagField(string View, string Name, string Url, IReadOnlyList<FlagLeaderboardTeam> Teams)
    {
        private int RankedTeams => Teams.Count(t => t.Rank.HasValue);
        private FlagLeaderboardTeam? Find(FlagRouteInfo flag) => Teams.FirstOrDefault(t => t.Flag.Slug == flag.Slug);

        public TeamScore Score(FlagRouteInfo flag)
        {
            var team = Find(flag);
            return new(View, Name, team?.View, team?.Rank, team?.EligibleAthletes ?? 0, team?.Score,
                team?.Athletes.Select(Row) ?? [], Url, team?.ScorersNeeded ?? FlagLeaderboard.RequiredScorers, RankedTeams);
        }

        public FlagMatch Compare(FlagRouteInfo first, FlagRouteInfo second)
        {
            TeamStanding Standing(FlagRouteInfo flag)
            {
                var team = Find(flag);
                return new(flag.Name, team?.View, team?.Rank, team?.Rank == null ? null : team.Score,
                    team?.EligibleAthletes ?? 0, team?.ScorersNeeded ?? FlagLeaderboard.RequiredScorers);
            }
            var left = Standing(first);
            var right = Standing(second);
            TeamStanding[] pair = [left, right];
            if (left.Rank is not int a || right.Rank is not int b)
                return new(View, Name, Url, RankedTeams, pair, "incomplete", null, null, null);

            // Compare official ranks. Only totals from the same scoring clock are comparable.
            var ahead = a < b ? left.Flag : b < a ? right.Flag : null;
            var sameClock = left.Clock == right.Clock;
            return new(View, Name, Url, RankedTeams, pair, !sameClock ? "clockPriority" : a == b ? "tied" : "score",
                ahead, Math.Abs(a - b), sameClock ? Math.Abs(left.Score!.Value - right.Score!.Value) : null);
        }
    }

    private object FlagTeams(JsonElement args)
    {
        var (field, year, asOf) = RankingField(args);
        var directory = new PluginDirectory(field);
        var flags = field.Athletes.Select(a => a.Row.Flag).ToArray();
        FlagRouteInfo Resolve(string name) => FlagRouteCatalog.TryResolve(name, flags, out var flag) ? flag
            : throw new PluginInputException("No active competitors for this flag. Check list_flags with representedOnly.");
        var first = Resolve(args.Text("flag"));
        var second = args.Optional("opponent") is { } opponent ? Resolve(opponent) : null;
        if (first.Slug == second?.Slug)
            throw new PluginInputException("Choose two different flags. Use get_flag_team for a single flag.");

        string[] views = args.Optional("view") is { } view ? [view] : PublicLeaderboardSnapshot.Views;
        var competitions = views.Select(slug =>
        {
            var (selection, url) = directory.Select(args, LeaderboardViewCatalog.Find(slug)!, byFlag: true);
            var name = selection.ActiveFilters.Count == 0 ? FlagLeaderboard.Label(slug) : selection.RailTitle;
            return new FlagField(slug, name, url, selection.FlagTeams);
        }).ToArray();
        const string rules = "Teams need three eligible scorers on the same clock. Lower totals win. In Ultimate, complete bortz teams precede complete pheno teams.";
        if (second == null)
        {
            var key = FlagCanonicalizer.Resolve(first.Name).Key;
            return new TeamResult("team", Site + first.Path, first.Name, flags.Count(f => FlagCanonicalizer.Resolve(f).Key == key),
                rules + " Unranked scores are partial totals. Member ranks are Ultimate ranks.",
                competitions.Select(c => c.Score(first)), asOf, year);
        }

        return new FlagComparison("flagComparison", competitions.Length == 1 ? competitions[0].Url : Board + "?group=flags",
            asOf, year, rules + " Equal totals share rank. Gaps use unrounded totals from ranked teams on the same clock.",
            competitions.Select(c => c.Compare(first, second)).ToArray());
    }
}
