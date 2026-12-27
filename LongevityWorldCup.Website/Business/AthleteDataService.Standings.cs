using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

public partial class AthleteDataService
{
    public JsonArray GetRankingsOrder(DateTime? asOfUtc = null)
    {
        var standings = GetPublicLeaderboard(asOfUtc ?? _clock.GetUtcNow().UtcDateTime).Standings;
        return ScoredRoster.BuildRankingsOrder(standings.Scores, standings.Order);
    }

    internal static JsonArray BuildRankingsOrder(JsonArray athletesSnapshot, DateTime asOfUtc)
        => BuildRankingsOrder(PhenoStatsCalculator.BuildAll(athletesSnapshot, asOfUtc.Date));

    internal static JsonArray BuildRankingsOrder(IReadOnlyDictionary<string, PhenoStatsCalculator.Result> scores)
        => ScoredRoster.BuildRankingsOrder(scores, CompetitionRanking.RankUltimate(scores.Values));

    public HypotheticalRankResult CalculateHypotheticalRank(double chronologicalAge, double biologicalAge, DateTime dobUtc, bool hasBortz)
    {
        var difference = CompetitionRanking.AgeDifference(chronologicalAge, biologicalAge);
        var field = GetPublicLeaderboard(_clock.GetUtcNow().UtcDateTime);
        return CompetitionRanking.PreviewInOrder(field.Standings.Order, difference, dobUtc, hasBortz);
    }

    public IReadOnlyList<AthleteForX> GetAthletesForX() =>
        GetPublicLeaderboard(_clock.GetUtcNow().UtcDateTime).Standings.SocialDirectory;

    private void PushAthleteDirectoryToEvents(ScoredRoster standings)
    {
        _eventDataService.SetAthletesForX(standings.SocialDirectory);
        // At startup and on file reload the public JSON has not yet been
        // enriched by the Badge service. The standings already have the ages.
        _eventDataService.SetAthleteBio(standings.Scores.Values.Select(score =>
            (score.Slug, score.ChronoAge, score.LowestPhenoAge, score.LowestBortzAge)).ToArray());
    }
}
