using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

public enum FillerType
{
    Top3Leaderboard = 0,
    // Retained only so historical database rows keep their meaning. This filler is no longer scheduled.
    CrowdGuesses = 1,
    Newcomers = 2,
    DomainTop = 3,
    HistoryDocument = 4,
    Ruleset = 5,
    GitHubRepository = 6,
    Donation = 7,
    StatisticalInsight = 8,
    ImprovementRoundup = 9
}

public class XFillerPostLogService(DatabaseManager db)
    : FillerPostLogStore(db, "XFillerPostLog", SocialPlatform.X)
{
    public (FillerType Type, string PayloadText) GetSuggestedNextFiller()
    {
        var candidates = GetSuggestedFillersOrdered();
        return candidates.Count > 0 ? candidates[0] : (FillerType.Top3Leaderboard, "league[ultimate]");
    }
}
