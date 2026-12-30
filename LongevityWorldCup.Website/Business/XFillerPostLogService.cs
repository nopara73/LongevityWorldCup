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
    internal bool HasReported(string? subject, string token) => Database.Run(sqlite =>
    {
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText = """
            SELECT 1 FROM XFillerPostLog
            WHERE SubjectSlug IS $subject COLLATE NOCASE AND instr('|' || Text || '|', $token) > 0
            LIMIT 1
            """;
        cmd.Parameters.AddWithValue("$subject", (object?)subject ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$token", $"|{token}|");
        return cmd.ExecuteScalar() is not null;
    });

    internal int? Finish(string slug, int season) => Database.Run(sqlite =>
    {
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText = "SELECT Place FROM SeasonFinalResults WHERE SeasonId = $year AND AthleteSlug = $slug COLLATE NOCASE";
        cmd.Parameters.AddWithValue("$year", season);
        cmd.Parameters.AddWithValue("$slug", slug);
        return cmd.ExecuteScalar() is long place ? (int?)place : null;
    });

    public (FillerType Type, string PayloadText) GetSuggestedNextFiller()
    {
        var candidates = GetSuggestedFillersOrdered();
        return candidates.Count > 0 ? candidates[0] : (FillerType.Top3Leaderboard, "league[ultimate]");
    }

    public bool IsOnCooldownForOption(FillerType type, string payloadText, TimeSpan cooldown, DateTime? nowUtc = null)
    {
        if (cooldown <= TimeSpan.Zero)
            return false;

        var matches = FillerPostOptions.TokenMatcher(Platform, type, payloadText ?? "");
        var lastAt = Database.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = $"""
                SELECT Text, PostedAtUtc
                FROM {TableName}
                WHERE Type = @type
                ORDER BY PostedAtUtc DESC
                """;
            cmd.Parameters.AddWithValue("@type", (int)type);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var text = r.IsDBNull(0) ? "" : r.GetString(0);
                if (!matches(text))
                    continue;

                if (r.IsDBNull(1))
                    return (DateTime?)null;

                if (DateTime.TryParse(r.GetString(1), null, System.Globalization.DateTimeStyles.RoundtripKind, out var dt))
                    return (DateTime?)dt;
            }

            return (DateTime?)null;
        });

        if (!lastAt.HasValue)
            return false;

        var now = nowUtc ?? DateTime.UtcNow;
        return now - lastAt.Value < cooldown;
    }
}
