using System.Globalization;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Tools;
using Microsoft.Data.Sqlite;

namespace LongevityWorldCup.Website.Business;

public sealed partial class LongevitymaxxingChallengeService
{
    private const int RawDailyMaxScore = 8;
    private const int PracticeCheckInDay = 1;
    private const int LeaderboardScoringWindowDays = 14;
    private const double FinalDayScoreMultiplier = 1.4d;

    // Standings and the public board do not need account tokens or email addresses.
    private IReadOnlyList<ParticipantProfile> GetLeaderboardProfiles()
        => _db.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = """
                SELECT Id, DisplayName, TimeZoneId, AthleteSlug, StoppedEmailsAtUtc, CreatedAtUtc
                FROM LongevitymaxxingParticipants WHERE ConfirmedAtUtc IS NOT NULL;
                """;
            using var reader = cmd.ExecuteReader();
            var rows = new List<ParticipantProfile>();
            while (reader.Read())
            {
                rows.Add(new ParticipantProfile(reader.GetString(0), reader.GetString(1), reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3),
                    reader.IsDBNull(4) ? null : ParseNullableDateTimeOffset(reader.GetString(4)),
                    ParseNullableDateTimeOffset(reader.GetString(5))!.Value));
            }
            return rows;
        });

    // The plugin and published advice need the same ranks without loading
    // discussions, warming pictures or constructing the lifetime grid.
    internal (string ChallengeName, LongevitymaxxingScoringWindow ScoringWindow,
        IReadOnlyList<LongevitymaxxingLeaderboardRow> Leaderboard) GetStandings(DateTimeOffset now)
    {
        var settings = BuildSettings();
        var window = GetLeaderboardScoringWindow(settings, EnsureUtc(now));
        var participants = GetLeaderboardProfiles();
        var checkIns = GetCheckInsFor(participants.Select(p => p.Id).ToArray(), window.EndDay, standingsOnly: true);
        return (ChallengeName, window, BuildLeaderboard(settings, participants, checkIns, window.EndDay));
    }

    public IReadOnlyList<LongevitymaxxingChallengeResultEventRow> GetFinalResultEventRows(DateTimeOffset? nowUtc = null)
    {
        var now = EnsureUtc(nowUtc ?? DateTimeOffset.UtcNow);
        var settings = BuildSettings();
        var finalResultsAvailableAtUtc = GetFinalResultsAvailableAtUtc(settings);
        if (now < finalResultsAvailableAtUtc)
            return [];

        var participants = GetLeaderboardProfiles()
            .Where(participant => GetJoinedLocalDate(participant) <= settings.EndDate)
            .ToList();
        if (participants.Count == 0)
            return [];

        var participantById = participants.ToDictionary(p => p.Id, StringComparer.Ordinal);
        var checkIns = GetCheckInsFor(participantById.Keys, settings.DurationDays, standingsOnly: true);
        var leaderboard = BuildLeaderboard(settings, participants, checkIns, settings.DurationDays);
        var occurredAtUtc = finalResultsAvailableAtUtc.UtcDateTime;

        // The one-time original challenge awards retain their published ordinal placements.
        return leaderboard
            .Select((row, index) =>
            {
                participantById.TryGetValue(row.ParticipantId, out var participant);
                return new LongevitymaxxingChallengeResultEventRow(
                    row.ParticipantId,
                    row.DisplayName,
                    participant?.AthleteSlug,
                    index + 1,
                    row.CheckedInDays,
                    row.TotalPoints,
                    row.CheckedInDays >= settings.DurationDays,
                    settings.DurationDays,
                    occurredAtUtc);
            })
            .Where(row => row.CheckedInDays > 0)
            .Where(row => row.Placement <= 3 || (row.Completed && !string.IsNullOrWhiteSpace(row.AthleteSlug)))
            .ToList();
    }

    private IReadOnlyList<LongevitymaxxingLeaderboardRow> BuildLeaderboard(
        ChallengeSettings settings,
        IReadOnlyList<ParticipantProfile> participants,
        IReadOnlyDictionary<string, Dictionary<int, CheckInRecord>> checkIns,
        int endDay,
        int visibleDayCount = 0)
    {
        if (participants.Count == 0)
            return [];

        var startDay = GetLeaderboardWindowStartDay(endDay);
        var maximumWindowPoints = Enumerable.Range(startDay, endDay - startDay + 1)
            .Sum(day => GetScoredPoints(day, RawDailyMaxScore, settings.DurationDays, PracticeCheckInDay));
        var scores = participants.ToDictionary(p => p.Id,
            p => new ParticipantScores(settings, p, checkIns.GetValueOrDefault(p.Id) ?? [], startDay, endDay),
            StringComparer.Ordinal);
        var best = new CategoryTotals(
            scores.Values.Max(s => s.Sleep), scores.Values.Max(s => s.Exercise),
            scores.Values.Max(s => s.Nutrition), scores.Values.Max(s => s.Vices));
        var athleteTieBreaks = GetAthleteTieBreaks();
        var rows = participants.Select(p =>
        {
            var score = scores[p.Id];
            var athleteTieBreak = GetAthleteTieBreak(athleteTieBreaks, p.AthleteSlug);

            return (
                Row: new LongevitymaxxingLeaderboardRow(
                    p.Id,
                    p.DisplayName,
                    BuildAthleteUrl(p.AthleteSlug),
                    visibleDayCount > 0 ? BuildCachedProfilePictureUrl(p) : null,
                    score.CheckedInDays,
                    score.TotalPoints,
                    score.CurrentStreak,
                    visibleDayCount > 0 ? Enumerable.Range(1, visibleDayCount).Select(score.DayCell).ToList() : [],
                    score.BuildBadges(best),
                    score.LatestCheckIn?.ToString("o"),
                    p.StoppedEmailsAtUtc is not null,
                    score.ChallengeInactive)
                {
                    CharacterAllowance = new(score.TotalPoints, athleteTieBreak.AthletesBehind),
                    HasFullMarks = score.CheckedInDays == LeaderboardScoringWindowDays
                        && maximumWindowPoints > 0 && score.TotalPoints == maximumWindowPoints
                },
                TieBreak: athleteTieBreak,
                score.LatestCheckIn);
        })
        .OrderByDescending(r => r.Row.TotalPoints)
        .ThenByDescending(r => r.Row.CheckedInDays)
        .ThenByDescending(r => r.Row.CurrentStreak)
        .ThenByDescending(r => r.TieBreak.IsOnLeaderboard)
        .ThenBy(r => r.TieBreak.CurrentPlacement ?? int.MaxValue)
        .ThenBy(r => r.TieBreak.DateOfBirthUtc ?? DateTime.MaxValue)
        .ThenBy(r => r.LatestCheckIn ?? DateTimeOffset.MaxValue)
        .ThenBy(r => r.Row.DisplayName, StringComparer.OrdinalIgnoreCase)
        .Select(r => r.Row)
        .ToList();

        // Secondary sort keys keep tied rows in a stable order; only points determine rank.
        var rank = 0;
        for (var index = 0; index < rows.Count; index++)
        {
            if (index == 0 || rows[index].TotalPoints != rows[index - 1].TotalPoints)
                rank = index + 1;
            // Mask legacy custom names only after ordering; saved identities and tie breaks stay intact.
            rows[index] = rows[index] with { Rank = rank, DisplayName = PublicDisplayName(rows[index].DisplayName) };
        }

        return rows;
    }

    private static LongevitymaxxingScoringWindow GetLeaderboardScoringWindow(ChallengeSettings settings, DateTimeOffset now)
    {
        // A habit date closes at noon UTC two dates later: even UTC-12 has had
        // the entire following local day to report. Never derive scoring from
        // visible columns or submitted check-ins, which can be ahead of this date.
        var closedDate = DateOnly.FromDateTime(now.UtcDateTime.AddHours(-12)).AddDays(-2);
        var endDay = Math.Max(0, closedDate.DayNumber - settings.StartDate.DayNumber + 1);
        var nextClose = new DateTimeOffset(settings.StartDate.AddDays(endDay + 2)
            .ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero);
        return new LongevitymaxxingScoringWindow(GetLeaderboardWindowStartDay(endDay), endDay, nextClose.ToString("o"));
    }

    private static int GetLeaderboardWindowStartDay(int latestChallengeDay)
        => Math.Max(1, latestChallengeDay - LeaderboardScoringWindowDays + 1);

    private readonly record struct CategoryTotals(int Sleep, int Exercise, int Nutrition, int Vices);

    // Only closed days in the window contribute to standings. Keep the history for
    // practice, slip forgiveness and returns that cross the start of the window.
    private sealed class ParticipantScores
    {
        private readonly int _durationDays;
        private readonly IReadOnlyDictionary<int, CheckInRecord> _history;
        private readonly int _practiceDay;

        public int CheckedInDays { get; }
        public int Sleep { get; }
        public int Exercise { get; }
        public int Nutrition { get; }
        public int Vices { get; }
        public bool ChallengeInactive { get; }
        public int TotalPoints { get; }
        public int CurrentStreak { get; }
        private bool HasComeback { get; }
        public DateTimeOffset? LatestCheckIn { get; }

        public ParticipantScores(ChallengeSettings settings, ParticipantProfile participant,
            IReadOnlyDictionary<int, CheckInRecord> history, int startDay, int endDay)
        {
            _durationDays = settings.DurationDays;
            _history = history;
            var start = GetParticipationStart(settings, participant, history);
            _practiceDay = start.PracticeDay;
            int? lastCheckInDay = null;
            for (var day = startDay; day <= endDay; day++)
            {
                if (!history.TryGetValue(day, out var checkIn))
                {
                    CurrentStreak = 0;
                    continue;
                }

                lastCheckInDay = day;
                CheckedInDays++;
                CurrentStreak++;
                if (day != _practiceDay)
                {
                    TotalPoints += PointsFor(checkIn);
                    Sleep += checkIn.Sleep;
                    Exercise += checkIn.Exercise;
                    Nutrition += checkIn.Nutrition;
                    Vices += checkIn.Vices;
                }

                if (checkIn.CheckedInAtUtc is { } time && (LatestCheckIn is null || time > LatestCheckIn))
                    LatestCheckIn = time;
                if (start.FirstCheckInDay < day && !history.ContainsKey(day - 1))
                    HasComeback = true;
            }
            ChallengeInactive = HasMissedScoredDayInactiveThreshold(start.FirstScoredDay, endDay, lastCheckInDay);
        }

        private int PointsFor(CheckInRecord checkIn) =>
            GetScoredPoints(checkIn.ChallengeDay, GetEffectiveRawScore(checkIn, _history), _durationDays, _practiceDay);

        public LongevitymaxxingDayCell DayCell(int day)
        {
            var counts = day != _practiceDay;
            _history.TryGetValue(day, out var checkIn);
            return new(day, checkIn is not null, counts && checkIn is not null ? PointsFor(checkIn) : null,
                counts, checkIn?.Sleep, checkIn?.Exercise, checkIn?.Nutrition, checkIn?.Vices);
        }

        public IReadOnlyList<string> BuildBadges(CategoryTotals best)
        {
            var badges = new List<string>();
            if (CurrentStreak > 0) badges.Add($"Streak {CurrentStreak}");
            if (HasComeback) badges.Add("Comeback");
            if (Sleep > 0 && Sleep == best.Sleep) badges.Add("Sleep");
            if (Exercise > 0 && Exercise == best.Exercise) badges.Add("Exercise");
            if (Nutrition > 0 && Nutrition == best.Nutrition) badges.Add("Nutrition");
            if (Vices > 0 && Vices == best.Vices) badges.Add("Vices");
            return badges;
        }
    }

    private readonly Lock _athleteTieBreakLock = new();
    private string? _athleteTieBreakETag;
    private IReadOnlyDictionary<string, AthleteTieBreak> _athleteTieBreaks =
        new Dictionary<string, AthleteTieBreak>(StringComparer.OrdinalIgnoreCase);

    private IReadOnlyDictionary<string, AthleteTieBreak> GetAthleteTieBreaks()
    {
        if (_athletes is null) return _athleteTieBreaks;
        lock (_athleteTieBreakLock)
        {
            var (tag, snapshot) = _athletes.GetAthletesIfChanged(_athleteTieBreakETag);
            if (snapshot is not null)
            {
                _athleteTieBreaks = BuildAthleteTieBreaks(snapshot);
                _athleteTieBreakETag = tag;
            }
            return _athleteTieBreaks;
        }
    }

    private static Dictionary<string, AthleteTieBreak> BuildAthleteTieBreaks(JsonArray snapshot)
    {
        var result = new Dictionary<string, AthleteTieBreak>(StringComparer.OrdinalIgnoreCase);
        var placements = snapshot.OfType<JsonObject>()
            .Where(athlete => !string.IsNullOrWhiteSpace(athlete["AthleteSlug"]?.GetValue<string>()))
            .Select(TryReadCurrentPlacement)
            .OfType<int>()
            .OrderDescending();
        // The first occurrence of a rank excludes everyone tied at that rank.
        var athletesBehind = new Dictionary<int, int>();
        var count = 0;
        foreach (var placement in placements)
        {
            athletesBehind.TryAdd(placement, count);
            count++;
        }

        foreach (var athlete in snapshot.OfType<JsonObject>())
        {
            var slug = athlete["AthleteSlug"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(slug))
                continue;

            var placement = TryReadCurrentPlacement(athlete);
            var tieBreak = new AthleteTieBreak(
                placement is not null,
                placement,
                AthleteBirthDate.ReadUtc(athlete))
            {
                AthletesBehind = placement is { } rank ? athletesBehind[rank] : 0
            };
            foreach (var key in BuildAthleteTieBreakKeys(slug))
                result[key] = tieBreak;
        }

        return result;
    }

    private static IEnumerable<string> BuildAthleteTieBreakKeys(string athleteSlug)
    {
        var normalized = athleteSlug.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(normalized))
            yield break;

        yield return normalized;

        var hyphenSlug = normalized.Replace('_', '-');
        if (!string.Equals(hyphenSlug, normalized, StringComparison.Ordinal))
            yield return hyphenSlug;

        var underscoreSlug = normalized.Replace('-', '_');
        if (!string.Equals(underscoreSlug, normalized, StringComparison.Ordinal) &&
            !string.Equals(underscoreSlug, hyphenSlug, StringComparison.Ordinal))
            yield return underscoreSlug;
    }

    private static AthleteTieBreak GetAthleteTieBreak(
        IReadOnlyDictionary<string, AthleteTieBreak> athleteTieBreaks,
        string? athleteSlug)
    {
        return !string.IsNullOrWhiteSpace(athleteSlug) &&
            athleteTieBreaks.TryGetValue(athleteSlug, out var tieBreak)
                ? tieBreak
                : AthleteTieBreak.None;
    }

    private static int? TryReadCurrentPlacement(JsonObject athlete)
    {
        return athlete["CurrentPlacement"] is JsonValue currentPlacement &&
            currentPlacement.TryGetValue<int>(out var placement) &&
            placement > 0
                ? placement
                : null;
    }

    private static bool CountsForScore(
        ChallengeSettings settings,
        ParticipantProfile participant,
        IReadOnlyDictionary<int, CheckInRecord> byDay,
        int challengeDay)
        => challengeDay != GetParticipantPracticeDay(settings, participant, byDay);

    private static int GetParticipantPracticeDay(
        ChallengeSettings settings,
        ParticipantProfile participant,
        IReadOnlyDictionary<int, CheckInRecord> byDay)
        => GetParticipationStart(settings, participant, byDay).PracticeDay;

    private static (int PracticeDay, int? FirstCheckInDay, int FirstScoredDay) GetParticipationStart(
        ChallengeSettings settings,
        ParticipantProfile participant,
        IReadOnlyDictionary<int, CheckInRecord> byDay)
    {
        var signupDay = DayFromDate(settings, GetJoinedLocalDate(participant)) ?? PracticeCheckInDay;
        var firstCheckIn = byDay.Keys.Where(day => day > 0).Min(day => (int?)day);
        return GetParticipationStart(signupDay, firstCheckIn);
    }

    private static (int PracticeDay, int? FirstCheckInDay, int FirstScoredDay) GetParticipationStart(
        int signupDay, int? firstCheckIn)
    {
        // Editing the time zone can move signup past an existing practice check-in.
        var practiceDay = Math.Min(signupDay, firstCheckIn ?? signupDay);
        return (practiceDay, firstCheckIn, Math.Max(signupDay, practiceDay + 1));
    }

    private static DateOnly GetJoinedLocalDate(ParticipantProfile participant)
    {
        var tz = ResolveTimeZone(participant.TimeZoneId);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(participant.CreatedAtUtc, tz).DateTime);
    }

    private static int GetScoredPoints(int challengeDay, int rawScore, int durationDays, int practiceDay)
    {
        if (challengeDay == practiceDay || rawScore <= 0)
            return 0;

        return (int)Math.Round(rawScore * GetScoreMultiplier(challengeDay, durationDays), MidpointRounding.AwayFromZero);
    }

    private static int GetEffectiveRawScore(CheckInRecord checkIn, IReadOnlyDictionary<int, CheckInRecord> byDay)
    {
        if (checkIn.Score >= RawDailyMaxScore || !IsForgivableSlip(checkIn))
            return checkIn.Score;

        return byDay.TryGetValue(checkIn.ChallengeDay - 1, out var previous) && IsPerfect(previous)
            ? RawDailyMaxScore
            : checkIn.Score;
    }

    private static bool IsForgivableSlip(CheckInRecord checkIn)
    {
        ReadOnlySpan<int> values = [checkIn.Sleep, checkIn.Exercise, checkIn.Nutrition, checkIn.Vices];
        var noCount = values.Count(0);
        var somewhatCount = values.Count(1);

        return noCount == 1 && somewhatCount == 0
            || noCount == 0 && somewhatCount is 1 or 2;
    }

    private static bool IsPerfect(CheckInRecord checkIn)
        => checkIn.Sleep == 2
            && checkIn.Exercise == 2
            && checkIn.Nutrition == 2
            && checkIn.Vices == 2;

    private static double GetScoreMultiplier(int challengeDay, int durationDays)
    {
        var scoredDays = Math.Max(1, durationDays - PracticeCheckInDay);
        var scoredDayIndex = Math.Clamp(challengeDay - PracticeCheckInDay, 1, scoredDays);
        if (scoredDays == 1)
            return 1d;

        var progress = (double)(scoredDayIndex - 1) / (scoredDays - 1);
        return 1d + ((FinalDayScoreMultiplier - 1d) * progress);
    }

    private static int GetVisibleDayCount(
        ChallengeSettings settings,
        IReadOnlyDictionary<string, Dictionary<int, CheckInRecord>> checkIns,
        DateTimeOffset now)
    {
        var utcDate = DateOnly.FromDateTime(now.UtcDateTime);
        var currentDay = utcDate < settings.StartDate
            ? settings.DurationDays
            : DayFromDate(settings, utcDate) ?? settings.DurationDays;
        var maxCheckInDay = checkIns.Values
            .SelectMany(byDay => byDay.Keys)
            .DefaultIfEmpty(0)
            .Max();

        return Math.Max(settings.DurationDays, Math.Max(currentDay, maxCheckInDay));
    }

    private static IReadOnlyList<LongevitymaxxingDaySummary> BuildDays(ChallengeSettings settings, int dayCount)
    {
        return Enumerable.Range(1, Math.Max(1, dayCount))
            .Select(day => new LongevitymaxxingDaySummary(day, settings.StartDate.AddDays(day - 1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)))
            .ToList();
    }

    private static IReadOnlyList<LongevitymaxxingPodiumRow> BuildPodium(ChallengeSettings settings, IReadOnlyList<LongevitymaxxingLeaderboardRow> leaderboard, DateTimeOffset now)
    {
        return [];
    }

    private static DateTimeOffset GetFinalResultsAvailableAtUtc(ChallengeSettings settings)
    {
        var finalDate = settings.EndDate.AddDays(3).ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(DateTime.SpecifyKind(finalDate, DateTimeKind.Utc));
    }

    // Only the garden and the daily grid need the full scoring history. Notes and
    // photos belong to editable drafts and visible discussion posts.
    private IReadOnlyDictionary<string, Dictionary<int, CheckInRecord>> GetCheckInsFor(
        IReadOnlyCollection<string> participantIds, int lastScoredDay = 0, bool standingsOnly = false)
    {
        var result = new Dictionary<string, Dictionary<int, CheckInRecord>>(StringComparer.Ordinal);
        if (participantIds.Count == 0)
            return result;

        var firstScoredDay = GetLeaderboardWindowStartDay(lastScoredDay);
        _db.Run(sqlite =>
        {
            // Reuse the primary-key lookup without materializing a participant ID for every day.
            using var cmd = sqlite.CreateCommand();
            const string scores = """
                SELECT ChallengeDay, Sleep, Exercise, Nutrition, Vices, CheckedInAtUtc
                FROM LongevitymaxxingCheckIns WHERE ParticipantId = @id
                """;
            if (standingsOnly)
            {
                // The first check-in determines practice and comebacks. The day before
                // the window can forgive a slip. Both reads use the participant/day key.
                cmd.CommandText = $"""
                    {scores} AND ChallengeDay BETWEEN @previousDay AND @endDay
                    UNION ALL
                    {scores} AND ChallengeDay = (
                        SELECT MIN(ChallengeDay) FROM LongevitymaxxingCheckIns
                        WHERE ParticipantId = @id AND ChallengeDay > 0 AND ChallengeDay < @previousDay
                    );
                    """;
                Add(cmd, "@previousDay", firstScoredDay - 1);
                Add(cmd, "@endDay", lastScoredDay);
            }
            else
                cmd.CommandText = scores;
            var id = cmd.Parameters.Add("@id", SqliteType.Text);
            foreach (var participantId in participantIds)
            {
                id.Value = participantId;
                using var reader = cmd.ExecuteReader();
                Dictionary<int, CheckInRecord>? byDay = null;
                while (reader.Read())
                {
                    var day = reader.GetInt32(0);
                    byDay ??= [];
                    // Only the scored window uses timestamps to order tied rows.
                    byDay[day] = new CheckInRecord(day,
                        reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3), reader.GetInt32(4),
                        day >= firstScoredDay && day <= lastScoredDay ? ParseNullableDateTimeOffset(reader.GetString(5)) : null);
                }
                if (byDay is not null)
                    result.Add(participantId, byDay);
            }
        });
        return result;
    }

    private sealed record AthleteTieBreak(bool IsOnLeaderboard, int? CurrentPlacement, DateTime? DateOfBirthUtc)
    {
        public int AthletesBehind { get; init; }
        public static readonly AthleteTieBreak None = new(false, null, null);
    }
}
