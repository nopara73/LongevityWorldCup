using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using System.Text.Json;
using LongevityWorldCup.Website.Jobs;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

internal sealed record PendingSocialDelivery(EventItem Event, SocialHeadline Headline, int Attempts, string? RecordKey,
    string? RecordJson, DateTimeOffset? FirstAttemptAtUtc, bool HiddenForMissingAthlete);

internal sealed record SocialPostReceipt(string Id, string Url);

public sealed partial class SocialDeliveryStore(DatabaseManager db)
{
    internal const string Bluesky = "bluesky";
    internal const string WebPush = "webpush";
    internal const string Mastodon = "mastodon";
    internal const string Instagram = "instagram";
    internal const string Nostr = "nostr";
    internal const string Reddit = "reddit";
    internal const string Telegram = "telegram";
    private static string Timestamp(DateTimeOffset value) => value.UtcDateTime.ToString("o");

    internal static void InitializeChannel(DatabaseManager db, string platform, bool baselineSelectedTargets = false) => db.Run(sqlite =>
    {
        using var tx = sqlite.BeginTransaction();
        using var cmd = sqlite.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS SocialDeliveryChannels (Platform TEXT PRIMARY KEY, IntroducedAtUtc TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS SocialDeliveries (
                EventId TEXT NOT NULL, Platform TEXT NOT NULL, Status TEXT NOT NULL,
                RecordKey TEXT, RecordJson TEXT, DailyJson TEXT, ContentHash TEXT, RemoteUri TEXT, RemoteCid TEXT,
                SubjectSlug TEXT, AttemptCount INTEGER NOT NULL DEFAULT 0,
                FirstAttemptAtUtc TEXT, NextAttemptAtUtc TEXT, LastErrorCode TEXT, UpdatedAtUtc TEXT NOT NULL,
                PRIMARY KEY (EventId, Platform)
            );
            CREATE INDEX IF NOT EXISTS IX_SocialDeliveries_Subject ON SocialDeliveries(Platform, Status, SubjectSlug, UpdatedAtUtc);
            """;
        cmd.ExecuteNonQuery();
        // Preserve delivery tables left by an earlier integration while adding our retry marker.
        cmd.CommandText = "PRAGMA table_info(SocialDeliveries);";
        var hasFirstAttempt = false;
        var hasDaily = false;
        using (var reader = cmd.ExecuteReader())
            while (reader.Read())
            {
                hasFirstAttempt |= reader.GetString(1) == "FirstAttemptAtUtc";
                hasDaily |= reader.GetString(1) == "DailyJson";
            }
        if (!hasDaily)
        {
            cmd.CommandText = "ALTER TABLE SocialDeliveries ADD COLUMN DailyJson TEXT;";
            cmd.ExecuteNonQuery();
        }
        if (!hasFirstAttempt)
        {
            cmd.CommandText = "ALTER TABLE SocialDeliveries ADD COLUMN FirstAttemptAtUtc TEXT;";
            cmd.ExecuteNonQuery();
        }
        cmd.CommandText = """
            INSERT OR IGNORE INTO SocialDeliveries (EventId, Platform, Status, LastErrorCode, UpdatedAtUtc)
            SELECT Id, @platform, 'skipped', 'ChannelIntroduced', @now FROM Events
            WHERE NOT EXISTS (SELECT 1 FROM SocialDeliveryChannels WHERE Platform = @platform)
            ON CONFLICT(EventId, Platform) DO UPDATE SET
                Status = 'skipped', LastErrorCode = 'ChannelIntroduced', UpdatedAtUtc = @now
            WHERE @baselineSelected = 1 AND SocialDeliveries.Status = 'pending';
            INSERT OR IGNORE INTO SocialDeliveryChannels (Platform, IntroducedAtUtc) VALUES (@platform, @now);
            """;
        cmd.Parameters.AddWithValue("@platform", platform);
        cmd.Parameters.AddWithValue("@baselineSelected", baselineSelectedTargets ? 1 : 0);
        cmd.Parameters.AddWithValue("@now", Timestamp(DateTimeOffset.UtcNow));
        cmd.ExecuteNonQuery();
        if (platform == Instagram) InitializeInstagramSpotlights(cmd);
        tx.Commit();
    });

    internal static void SelectCustomEventTarget(SqliteConnection sqlite, SqliteTransaction tx, string id, bool selected, string platform)
    {
        using var cmd = sqlite.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO SocialDeliveries (EventId, Platform, Status, LastErrorCode, UpdatedAtUtc)
            VALUES (@id, @platform, @status, @reason, @now);
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@platform", platform);
        cmd.Parameters.AddWithValue("@status", selected ? "pending" : "skipped");
        cmd.Parameters.AddWithValue("@reason", selected ? DBNull.Value : "TargetNotSelected");
        cmd.Parameters.AddWithValue("@now", Timestamp(DateTimeOffset.UtcNow));
        cmd.ExecuteNonQuery();
    }

    internal IReadOnlyList<PendingSocialDelivery> GetPending(string platform, bool customOnly, DateTimeOffset now) => db.Run(sqlite =>
    {
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText = $"""
            SELECT e.Id, e.Type, e.Text, e.OccurredAt, e.Relevance, e.VisibleOnWebsite,
                   COALESCE(d.AttemptCount, 0), d.RecordKey, d.RecordJson, d.FirstAttemptAtUtc,
                   {EventDataService.HiddenForMissingAthleteSql}, e.MediaStoryId
            FROM Events e LEFT JOIN SocialDeliveries d ON d.EventId = e.Id AND d.Platform = @platform
            WHERE (d.Status IS NULL OR d.Status = 'pending')
              AND {EventDataService.DeliverableEvent}
              AND (d.NextAttemptAtUtc IS NULL OR d.NextAttemptAtUtc <= @now)
            """;
        // A custom announcement needs an explicit Telegram target, even for imported events.
        if (platform == Telegram)
            cmd.CommandText += " AND (e.Type <> @custom OR d.Status = 'pending')";
        if (customOnly)
        {
            // Minute polls also pick up prepared retries from the daily queue.
            cmd.CommandText += """

                  AND e.Id IN (
                      SELECT Id FROM Events WHERE Type = @custom
                      UNION ALL
                      SELECT EventId FROM SocialDeliveries
                      WHERE Platform = @platform AND Status = 'pending' AND RecordJson IS NOT NULL
                  )
                """;
        }
        // A chart, reminder or division update has no public event. Still retry the
        // exact prepared payload through the same minute poll as event deliveries.
        if (platform is Bluesky or Mastodon or Nostr)
            cmd.CommandText += """

                UNION ALL
                SELECT EventId, 0, '', UpdatedAtUtc, 0, 0, AttemptCount, RecordKey, RecordJson, FirstAttemptAtUtc, 0, NULL
                FROM SocialDeliveries WHERE Platform = @platform AND EventId GLOB 'daily:*'
                  AND Status = 'pending' AND RecordJson IS NOT NULL
                  AND (NextAttemptAtUtc IS NULL OR NextAttemptAtUtc <= @now)
                """;
        cmd.Parameters.AddWithValue("@custom", (int)EventType.CustomEvent);
        cmd.Parameters.AddWithValue("@platform", platform);
        cmd.Parameters.AddWithValue("@now", Timestamp(now));
        using var reader = cmd.ExecuteReader();
        var pending = new List<PendingSocialDelivery>();
        while (reader.Read())
        {
            var item = new EventItem(reader.GetString(0), (EventType)reader.GetInt32(1), reader.GetString(2),
                DateTime.Parse(reader.GetString(3), null, DateTimeStyles.RoundtripKind), reader.GetDouble(4), reader.GetInt32(5) != 0)
            {
                IsAthleteMedia = !reader.IsDBNull(11)
            };
            pending.Add(new(item, SocialHeadline.For(item.Type, item.Text), reader.GetInt32(6),
                reader.IsDBNull(7) ? null : reader.GetString(7), reader.IsDBNull(8) ? null : reader.GetString(8),
                reader.IsDBNull(9) ? null : DateTimeOffset.Parse(reader.GetString(9), CultureInfo.InvariantCulture), reader.GetInt32(10) != 0));
        }
        return pending.OrderBy(x => x.RecordJson is null).ThenBy(x => x.Headline.Priority).ThenByDescending(x => x.Event.OccurredAtUtc)
            .ThenBy(x => x.Event.Id, StringComparer.Ordinal).ToArray();
    });

    internal (string Key, string Json) Prepare(string platform, string id, string json, string? subject, DateTimeOffset now, string? recordKey = null, DailyCoverage? coverage = null) => db.Run(sqlite =>
    {
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText = """
            INSERT INTO SocialDeliveries (EventId, Platform, Status, RecordKey, RecordJson, ContentHash, SubjectSlug, UpdatedAtUtc, DailyJson)
            VALUES (@id, @platform, 'pending', @key, @json, @hash, @subject, @now, @daily)
            ON CONFLICT(EventId, Platform) DO UPDATE SET
                RecordKey = @key, RecordJson = @json, DailyJson = @daily, ContentHash = @hash, SubjectSlug = @subject, UpdatedAtUtc = @now
            WHERE SocialDeliveries.Status = 'pending' AND SocialDeliveries.RecordJson IS NULL;
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@platform", platform);
        cmd.Parameters.AddWithValue("@key", recordKey ?? "lwc-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(platform + ":" + id))));
        cmd.Parameters.AddWithValue("@json", json);
        cmd.Parameters.AddWithValue("@daily", coverage is null ? DBNull.Value : JsonSerializer.Serialize(coverage));
        cmd.Parameters.AddWithValue("@hash", Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json))));
        cmd.Parameters.AddWithValue("@subject", (object?)subject ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@now", Timestamp(now));
        cmd.ExecuteNonQuery();
        cmd.CommandText = "SELECT RecordKey, RecordJson FROM SocialDeliveries WHERE EventId = @id AND Platform = @platform;";
        using var reader = cmd.ExecuteReader();
        if (!reader.Read() || reader.IsDBNull(0) || reader.IsDBNull(1))
            throw new InvalidOperationException("The social delivery was not prepared.");
        return (reader.GetString(0), reader.GetString(1));
    });

    internal bool BeginAttempt(string platform, string id, DateTimeOffset now, bool onlyIfUnattempted = false) => db.RunDurable(sqlite =>
    {
        using var cmd = sqlite.CreateCommand();
        // Another worker can schedule a retry while this one is preparing the post.
        cmd.CommandText = """
            UPDATE SocialDeliveries SET FirstAttemptAtUtc = COALESCE(FirstAttemptAtUtc, @now)
            WHERE EventId = @id AND Platform = @platform AND Status = 'pending'
              AND (NextAttemptAtUtc IS NULL OR NextAttemptAtUtc <= @now)
              AND (@firstOnly = 0 OR FirstAttemptAtUtc IS NULL);
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@platform", platform);
        cmd.Parameters.AddWithValue("@now", Timestamp(now));
        cmd.Parameters.AddWithValue("@firstOnly", onlyIfUnattempted ? 1 : 0);
        return cmd.ExecuteNonQuery() == 1;
    });

    internal void Complete(string platform, string id, SocialPostReceipt receipt, DateTimeOffset now, FillerPostLogStore? history = null) =>
        Update(platform, id, "sent", null, receipt, null, false, now, history: history);
    internal void Skip(string platform, string id, string reason, DateTimeOffset now) => Update(platform, id, "skipped", reason, null, null, false, now);
    internal void SkipUnattempted(string platform, string id, string reason, DateTimeOffset now) =>
        Update(platform, id, "skipped", reason, null, null, false, now, onlyIfUnattempted: true);
    internal void Reject(string platform, string id, string reason, DateTimeOffset now) => Update(platform, id, "failed", reason, null, null, false, now);
    internal void RequireReview(string platform, string id, DateTimeOffset now, bool onlyIfUnattempted = false) =>
        Update(platform, id, "review", "UnconfirmedPost", null, null, false, now, onlyIfUnattempted);
    internal void Fail(string platform, string id, string code, TimeSpan retryDelay, bool clearFirstAttempt, DateTimeOffset now,
        bool onlyIfUnattempted = false) =>
        Update(platform, id, "pending", code, null, now.Add(retryDelay), clearFirstAttempt, now, onlyIfUnattempted);

    internal bool SuppressIfSuperseded(string platform, string id, SocialEventSkipReason? reason, DateTimeOffset now)
    {
        if (reason is null) return false;
        db.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = """
                INSERT INTO SocialDeliveries (EventId, Platform, Status, LastErrorCode, UpdatedAtUtc)
                VALUES (@id, @platform, 'skipped', @reason, @now)
                ON CONFLICT(EventId, Platform) DO UPDATE SET
                    Status = CASE WHEN SocialDeliveries.FirstAttemptAtUtc IS NULL THEN 'skipped' ELSE 'review' END,
                    LastErrorCode = @reason, NextAttemptAtUtc = NULL, UpdatedAtUtc = @now
                WHERE SocialDeliveries.Status = 'pending';
                """;
            cmd.Parameters.AddWithValue("@id", id);
            cmd.Parameters.AddWithValue("@platform", platform);
            cmd.Parameters.AddWithValue("@reason", reason.ToString());
            cmd.Parameters.AddWithValue("@now", Timestamp(now));
            cmd.ExecuteNonQuery();
        });
        return true;
    }

    internal static void SuppressUnsentEvent(SqliteConnection sqlite, SqliteTransaction tx, string id, string reason, DateTimeOffset now)
    {
        using var cmd = sqlite.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE Events SET
                XSkipReason = CASE WHEN XProcessed = 0 THEN @reason ELSE XSkipReason END,
                ThreadsSkipReason = CASE WHEN ThreadsProcessed = 0 THEN @reason ELSE ThreadsSkipReason END,
                FacebookSkipReason = CASE WHEN FacebookProcessed = 0 THEN @reason ELSE FacebookSkipReason END,
                SlackProcessed = CASE WHEN SlackProcessed = 0 THEN 1 ELSE SlackProcessed END,
                XProcessed = CASE WHEN XProcessed = 0 THEN 1 ELSE XProcessed END,
                ThreadsProcessed = CASE WHEN ThreadsProcessed = 0 THEN 1 ELSE ThreadsProcessed END,
                FacebookProcessed = CASE WHEN FacebookProcessed = 0 THEN 1 ELSE FacebookProcessed END
            WHERE Id = @id AND (SlackProcessed = 0 OR XProcessed = 0 OR ThreadsProcessed = 0 OR FacebookProcessed = 0);
            WITH targets(Platform) AS (VALUES ('bluesky'), ('webpush'), ('mastodon'), ('instagram'), ('nostr'), ('reddit'), ('telegram'))
            INSERT INTO SocialDeliveries (EventId, Platform, Status, LastErrorCode, UpdatedAtUtc)
            SELECT @id, Platform, 'skipped', @reason, @now FROM targets WHERE true
            ON CONFLICT(EventId, Platform) DO UPDATE SET
                Status = CASE WHEN SocialDeliveries.FirstAttemptAtUtc IS NULL THEN 'skipped' ELSE 'review' END,
                LastErrorCode = @reason, NextAttemptAtUtc = NULL, UpdatedAtUtc = @now
            WHERE SocialDeliveries.Status = 'pending';
            """;
        cmd.Parameters.AddWithValue("@id", id);
        cmd.Parameters.AddWithValue("@reason", reason);
        cmd.Parameters.AddWithValue("@now", Timestamp(now));
        cmd.ExecuteNonQuery();
    }

    private void Update(string platform, string id, string status, string? reason, SocialPostReceipt? receipt, DateTimeOffset? retryAt,
        bool clearFirstAttempt, DateTimeOffset now, bool onlyIfUnattempted = false, FillerPostLogStore? history = null)
    {
        // Persist a provider receipt before acknowledging the send. Routine
        // filtering and retry scheduling keep the shared WAL policy.
        if (receipt is null) db.Run(Write);
        else db.RunDurable(Write);

        void Write(SqliteConnection sqlite)
        {
            using var tx = history is null ? null : sqlite.BeginTransaction();
            using var cmd = sqlite.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO SocialDeliveries (EventId, Platform, Status, LastErrorCode, RemoteUri, RemoteCid, NextAttemptAtUtc, AttemptCount, UpdatedAtUtc)
                VALUES (@id, @platform, @status, @reason, @uri, @remoteId, @retry, @failed, @now)
                ON CONFLICT(EventId, Platform) DO UPDATE SET
                    Status = @status, LastErrorCode = @reason, RemoteUri = @uri, RemoteCid = @remoteId,
                    NextAttemptAtUtc = @retry, AttemptCount = SocialDeliveries.AttemptCount + @failed,
                    FirstAttemptAtUtc = CASE WHEN @clear = 1 THEN NULL ELSE SocialDeliveries.FirstAttemptAtUtc END,
                    UpdatedAtUtc = @now
                WHERE (@dailyReceipt = 0 OR SocialDeliveries.Status = 'pending')
                  AND (@status NOT IN ('review', 'pending') OR SocialDeliveries.Status = 'pending')
                  AND (@retry IS NULL OR SocialDeliveries.NextAttemptAtUtc IS NULL OR @retry >= SocialDeliveries.NextAttemptAtUtc)
                  AND (@platform <> 'webpush' OR SocialDeliveries.Status = 'pending')
                  AND (@unattempted = 0 OR (SocialDeliveries.Status = 'pending' AND SocialDeliveries.FirstAttemptAtUtc IS NULL
                      AND (@status = 'skipped' OR SocialDeliveries.NextAttemptAtUtc IS NULL OR SocialDeliveries.NextAttemptAtUtc <= @now)));
                """;
            cmd.Parameters.AddWithValue("@id", id);
            cmd.Parameters.AddWithValue("@platform", platform);
            cmd.Parameters.AddWithValue("@status", status);
            cmd.Parameters.AddWithValue("@reason", (object?)reason ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@uri", (object?)receipt?.Url ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@remoteId", (object?)receipt?.Id ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@retry", (object?)retryAt?.UtcDateTime.ToString("o") ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@dailyReceipt", history is null ? 0 : 1);
            cmd.Parameters.AddWithValue("@failed", retryAt.HasValue ? 1 : 0);
            cmd.Parameters.AddWithValue("@unattempted", onlyIfUnattempted ? 1 : 0);
            cmd.Parameters.AddWithValue("@clear", clearFirstAttempt ? 1 : 0);
            cmd.Parameters.AddWithValue("@now", Timestamp(now));
            if (cmd.ExecuteNonQuery() == 0 || tx is null || history is null) return;

            cmd.CommandText = "SELECT DailyJson FROM SocialDeliveries WHERE EventId = @id AND Platform = @platform";
            if (cmd.ExecuteScalar() is string json && JsonSerializer.Deserialize<DailyCoverage>(json) is { } coverage)
            {
                foreach (var entry in coverage.Entries)
                    if (entry.Type.HasValue || !string.IsNullOrWhiteSpace(entry.Subject))
                        history.Insert(sqlite, tx, now.UtcDateTime, (int?)entry.Type ?? -1, entry.Token, entry.Subject);

                // Only acknowledge secondary headlines if the grouped post actually landed.
                cmd.CommandText = """
                    INSERT INTO SocialDeliveries (EventId, Platform, Status, RemoteUri, RemoteCid, UpdatedAtUtc)
                    VALUES (@other, @platform, 'sent', @uri, @remoteId, @now)
                    ON CONFLICT(EventId, Platform) DO UPDATE SET Status = 'sent', RemoteUri = @uri,
                        RemoteCid = @remoteId, LastErrorCode = NULL, NextAttemptAtUtc = NULL, UpdatedAtUtc = @now
                    WHERE SocialDeliveries.Status = 'pending' AND SocialDeliveries.RecordJson IS NULL
                    """;
                var other = cmd.Parameters.Add("@other", SqliteType.Text);
                foreach (var eventId in coverage.EventIds.Where(e => e != id))
                {
                    other.Value = eventId;
                    cmd.ExecuteNonQuery();
                }
            }
            tx.Commit();
        }
    }

    internal bool TelegramOnCooldown(DateTimeOffset since) => db.Run(sqlite =>
    {
        using var cmd = sqlite.CreateCommand();
        // An interrupted request may have reached Telegram even without a receipt.
        cmd.CommandText = """
            SELECT EXISTS(
                SELECT 1 FROM SocialDeliveries WHERE Platform = 'telegram'
                  AND ((Status = 'sent' AND UpdatedAtUtc > @since)
                    OR (Status IN ('pending', 'review') AND FirstAttemptAtUtc > @since)));
            """;
        cmd.Parameters.AddWithValue("@since", Timestamp(since));
        return Convert.ToInt32(cmd.ExecuteScalar()) != 0;
    });

    internal FillerPostLogStore DailyHistory(SocialPlatform platform) => new NetworkHistory(db, platform, this);

    private sealed class NetworkHistory(DatabaseManager database, SocialPlatform platform, SocialDeliveryStore deliveries)
        : FillerPostLogStore(database, platform switch
        {
            SocialPlatform.Mastodon => "MastodonFillerPostLog",
            SocialPlatform.Bluesky => "BlueskyFillerPostLog",
            SocialPlatform.Nostr => "NostrFillerPostLog",
            _ => throw new ArgumentOutOfRangeException(nameof(platform))
        }, platform)
    {
        // Honour successful event deliveries from before the daily history table existed.
        public override bool IsSubjectOnCooldown(string subjectSlug, TimeSpan cooldown, DateTime? nowUtc = null) =>
            base.IsSubjectOnCooldown(subjectSlug, cooldown, nowUtc) ||
            (cooldown == DailyFiller.SubjectCooldown &&
             deliveries.IsSubjectOnCooldown(Platform.ToString().ToLowerInvariant(), subjectSlug, nowUtc ?? DateTime.UtcNow));
    }

    internal bool DailySlotTaken(string platform, DateTimeOffset now) => db.Run(sqlite =>
    {
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText = """
            SELECT EXISTS(SELECT 1 FROM SocialDeliveries WHERE Platform = @platform AND DailyJson IS NOT NULL
                AND (Status = 'pending' OR (Status IN ('sent', 'review') AND UpdatedAtUtc >= @today)))
            """;
        cmd.Parameters.AddWithValue("@platform", platform);
        cmd.Parameters.AddWithValue("@today", now.UtcDateTime.Date.ToString("o"));
        return Convert.ToInt32(cmd.ExecuteScalar()) != 0;
    });

    internal bool IsSubjectOnCooldown(string platform, string subject, DateTimeOffset now) => db.Run(sqlite =>
    {
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText = "SELECT EXISTS(SELECT 1 FROM SocialDeliveries WHERE Platform = @platform AND Status = 'sent' AND SubjectSlug = @subject AND DailyJson IS NULL AND UpdatedAtUtc >= @since);";
        cmd.Parameters.AddWithValue("@platform", platform);
        cmd.Parameters.AddWithValue("@subject", subject);
        cmd.Parameters.AddWithValue("@since", Timestamp(now.AddDays(-2)));
        return Convert.ToInt32(cmd.ExecuteScalar()) != 0;
    });
}
