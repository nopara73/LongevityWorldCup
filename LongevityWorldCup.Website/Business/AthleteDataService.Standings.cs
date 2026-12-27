using System.Text.Json.Nodes;

namespace LongevityWorldCup.Website.Business;

public partial class AthleteDataService
{
    public JsonArray GetRankingsOrder(DateTime? asOfUtc = null) =>
        GetPublicLeaderboard(asOfUtc).Standings.BuildRankingsOrder();

    public HypotheticalRankResult CalculateHypotheticalRank(double chronologicalAge, double biologicalAge, DateTime dobUtc, bool hasBortz)
    {
        var difference = CompetitionRanking.AgeDifference(chronologicalAge, biologicalAge);
        var field = GetPublicLeaderboard();
        return CompetitionRanking.PreviewInOrder(field.Standings.Order, difference, dobUtc, hasBortz);
    }

    public IReadOnlyList<AthleteForX> GetAthletesForX() => GetSocialDirectory().Athletes;

    internal SocialAthleteDirectory GetSocialDirectory() =>
        GetPublicLeaderboard().Standings.SocialDirectory;

    private void PushAthleteDirectoryToEvents(ScoredRoster standings)
    {
        _eventDataService.SetSocialDirectory(standings.SocialDirectory);
        // At startup and on file reload the public JSON has not yet been
        // enriched by the Badge service. The standings already have the ages.
        _eventDataService.SetAthleteBio(standings.Scores.Values.Select(score =>
            (score.Slug, score.ChronoAge, score.LowestPhenoAge, score.LowestBortzAge)).ToArray());
    }
}
