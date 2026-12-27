namespace LongevityWorldCup.Website.Business;

public sealed partial class LongevitymaxxingChallengeService
{
    private LongevitymaxxingCharacterAllowance GetCharacterAllowance(ParticipantRecord participant, DateTimeOffset now)
    {
        var settings = BuildSettings();
        var window = GetLeaderboardScoringWindow(settings, now);
        var checkIns = GetCheckInsFor([participant.Id], window.EndDay, standingsOnly: true);
        return GetCharacterAllowance(settings, participant, checkIns.GetValueOrDefault(participant.Id) ?? [], now);
    }

    private LongevitymaxxingCharacterAllowance GetCharacterAllowance(
        ChallengeSettings settings,
        ParticipantRecord participant,
        IReadOnlyDictionary<int, CheckInRecord> byDay,
        DateTimeOffset now)
    {
        var window = GetLeaderboardScoringWindow(settings, now);
        var score = new ParticipantScores(settings, participant, byDay, window.StartDay, window.EndDay);
        var athlete = participant.AthleteSlug is null
            ? AthleteTieBreak.None
            : GetAthleteTieBreak(GetAthleteTieBreaks(), participant.AthleteSlug);
        return new(score.TotalPoints, athlete.AthletesBehind);
    }
}
