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
        => _eventDataService.SetSocialDirectory(standings.SocialDirectory, standings.Scores);
}
