using Microsoft.Data.Sqlite;

namespace LongevityWorldCup.Website.Business;

public sealed partial class SocialDeliveryStore
{
    // Earlier versions also posted some top-ten ranks, with different artwork
    // and rules. Only deliveries prepared as individual results consume this slot.
    internal const string InstagramResultKeyPrefix = "instagram-result:";

    private static void InitializeInstagramSpotlights(SqliteCommand cmd)
    {
        // This runs in the channel's initialization transaction, before the
        // athlete reload. Don't pick up old results left in the daily backlog.
        cmd.CommandText = """
            INSERT OR IGNORE INTO SocialDeliveryChannels (Platform, IntroducedAtUtc)
            VALUES ('instagram-results', @now);
            """;
        if (cmd.ExecuteNonQuery() == 0) return;

        cmd.CommandText = """
            SELECT e.Id, e.Type, e.Text FROM Events e
            LEFT JOIN SocialDeliveries d ON d.EventId = e.Id AND d.Platform = @platform
            WHERE e.Type IN (@rank, @accepted) AND d.Status IS NULL;
            """;
        cmd.Parameters.AddWithValue("@rank", (int)EventType.NewRank);
        cmd.Parameters.AddWithValue("@accepted", (int)EventType.TestResultAccepted);
        var ids = new List<string>();
        using (var reader = cmd.ExecuteReader())
            while (reader.Read())
                if (InstagramSpotlight.IsCandidate((EventType)reader.GetInt32(1), reader.GetString(2)))
                    ids.Add(reader.GetString(0));

        cmd.CommandText = """
            INSERT INTO SocialDeliveries (EventId, Platform, Status, LastErrorCode, UpdatedAtUtc)
            SELECT value, @platform, 'skipped', 'InstagramResultsIntroduced', @now FROM json_each(@ids);
            """;
        cmd.Parameters.AddWithValue("@ids", System.Text.Json.JsonSerializer.Serialize(ids));
        cmd.ExecuteNonQuery();
    }

    internal bool HasInstagramSnapshot(string key, DateTimeOffset? since = null) => db.Run(sqlite =>
    {
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText = """
            SELECT EXISTS(SELECT 1 FROM SocialDeliveries
                WHERE Platform = 'instagram' AND RecordKey = @key AND Status IN ('sent', 'pending', 'review')
                  AND (@since IS NULL OR UpdatedAtUtc > @since));
            """;
        cmd.Parameters.AddWithValue("@key", key);
        cmd.Parameters.AddWithValue("@since", since is null ? DBNull.Value : Timestamp(since.Value));
        return Convert.ToInt32(cmd.ExecuteScalar()) != 0;
    });

    internal bool InstagramSpotlightOnCooldown(string eventId, string slug, DateTimeOffset now) => db.Run(sqlite =>
    {
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText = """
            SELECT EXISTS(
                SELECT 1 FROM SocialDeliveries
                WHERE Platform = 'instagram' AND RecordKey GLOB @result AND EventId <> @id
                  AND (Status = 'sent' OR (FirstAttemptAtUtc IS NOT NULL AND Status IN ('pending', 'review')))
                  AND (UpdatedAtUtc > @week OR (SubjectSlug = @slug AND UpdatedAtUtc > @athleteCutoff)));
            """;
        cmd.Parameters.AddWithValue("@result", InstagramResultKeyPrefix + "*");
        cmd.Parameters.AddWithValue("@id", eventId);
        cmd.Parameters.AddWithValue("@slug", slug);
        cmd.Parameters.AddWithValue("@week", Timestamp(now.AddDays(-7)));
        cmd.Parameters.AddWithValue("@athleteCutoff", Timestamp(now.AddDays(-90)));
        return Convert.ToInt32(cmd.ExecuteScalar()) != 0;
    });
}
