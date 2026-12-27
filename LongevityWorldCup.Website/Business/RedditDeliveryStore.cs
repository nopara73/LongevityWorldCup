using System.Globalization;
using System.Text.Json;
using LongevityWorldCup.Website.Tools;
using Microsoft.Data.Sqlite;

namespace LongevityWorldCup.Website.Business;

internal sealed record RedditDeliveryRecord(string EventId, string Status, string Json, string? PostId);

internal enum RedditBeginResult { Started, AlreadyStarted, DailyLimit, NotPending, IdenticalPostInReceiptWindow }

public sealed class RedditDeliveryStore(DatabaseManager db, ILogger<RedditDeliveryStore>? log = null)
{
    internal string[] GetBlockedLinks(string[]? configured) => db.Run(sqlite =>
    {
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText = "SELECT EXISTS(SELECT 1 FROM sqlite_schema WHERE type = 'table' AND name = 'RedditBlockedLinks');";
        if (Convert.ToInt32(cmd.ExecuteScalar()) == 0) return configured ?? [];
        cmd.CommandText = "SELECT Link FROM RedditBlockedLinks ORDER BY Link;";
        using var reader = cmd.ExecuteReader();
        var links = new List<string>(configured ?? []);
        while (reader.Read()) links.Add(reader.GetString(0));
        return links.Distinct(StringComparer.Ordinal).ToArray();
    });

    internal bool IsActive => db.Run(sqlite =>
    {
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText = "SELECT EXISTS(SELECT 1 FROM SocialDeliveryChannels WHERE Platform = 'reddit');";
        return Convert.ToInt32(cmd.ExecuteScalar()) != 0;
    });

    internal void Activate()
    {
        // The first IFTTT dispatch baselines historical Events, including explicitly selected ones.
        SocialDeliveryStore.InitializeChannel(db, SocialDeliveryStore.Reddit, baselineSelectedTargets: true);
        db.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS RedditDailyDeliveries (UtcDate TEXT PRIMARY KEY, EventId TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS RedditIftttAttempts (RecordKey TEXT PRIMARY KEY, Fingerprint TEXT NOT NULL);
                CREATE INDEX IF NOT EXISTS IX_RedditIftttAttempts_Fingerprint ON RedditIftttAttempts(Fingerprint);
                """;
            cmd.ExecuteNonQuery();
        });
    }

    internal bool ReserveDailyDelivery(string eventId, DateTimeOffset now) => db.Run(sqlite =>
    {
        using var tx = sqlite.BeginTransaction();
        using var cmd = sqlite.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT OR IGNORE INTO RedditDailyDeliveries (UtcDate, EventId) VALUES (@date, @id);";
        cmd.Parameters.AddWithValue("@date", now.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("@id", eventId);
        cmd.ExecuteNonQuery();
        cmd.CommandText = "SELECT EventId FROM RedditDailyDeliveries WHERE UtcDate = @date;";
        var reserved = (string?)cmd.ExecuteScalar() == eventId;
        tx.Commit();
        return reserved;
    });

    internal bool HasNewerLeaderEvent(DateTime occurredAtUtc) =>
        db.Run(sqlite => HasNewerLeaderEvent(sqlite, null, occurredAtUtc));

    private static bool HasNewerLeaderEvent(SqliteConnection sqlite, SqliteTransaction? tx, DateTime occurredAtUtc)
    {
        using var cmd = sqlite.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT Text FROM Events WHERE Type = @type AND OccurredAt > @occurred;";
        cmd.Parameters.AddWithValue("@type", (int)EventType.NewRank);
        cmd.Parameters.AddWithValue("@occurred", occurredAtUtc.ToString("o", CultureInfo.InvariantCulture));
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var text = reader.GetString(0);
            if (EventHelpers.TryExtractRank(text, out var rank) && rank == 1 &&
                EventHelpers.TryExtractSlug(text, out var slug) && !string.IsNullOrWhiteSpace(slug)) return true;
        }
        return false;
    }

    internal RedditDeliveryRecord? Find(string key) => db.Run(sqlite =>
    {
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText = """
            SELECT EventId, Status, RecordJson, RemoteCid FROM SocialDeliveries
            WHERE Platform = 'reddit' AND RecordKey = @key AND RecordJson IS NOT NULL;
            """;
        cmd.Parameters.AddWithValue("@key", key);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? new RedditDeliveryRecord(reader.GetString(0), reader.GetString(1), reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetString(3)) : null;
    });

    internal void SkipBlockedLink(string eventId, string link, DateTimeOffset now)
    {
        if (SkipUnstarted(eventId, "BlockedLink", now))
            LogBlockedLink(eventId, link);
    }

    internal bool SkipUnstarted(string eventId, string reason, DateTimeOffset now) => db.Run(sqlite =>
    {
        using var tx = sqlite.BeginTransaction();
        var skipped = MarkUnstartedSkipped(sqlite, tx, eventId, reason, now);
        tx.Commit();
        return skipped;
    });

    internal RedditBeginResult Begin(string key, DateTimeOffset now, string[]? confirmedBans = null) => db.RunDurable(sqlite =>
    {
        using var tx = sqlite.BeginTransaction();
        using var cmd = sqlite.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT d.EventId, e.Type, d.FirstAttemptAtUtc, d.RecordJson, e.Text, e.OccurredAt
            FROM SocialDeliveries d JOIN Events e ON e.Id = d.EventId
            WHERE d.Platform = 'reddit' AND d.RecordKey = @key AND d.Status = 'pending' AND d.RecordJson IS NOT NULL;
            """;
        cmd.Parameters.AddWithValue("@key", key);
        string id;
        bool custom;
        DateTime occurredAt;
        string? blockedLink;
        string? skipReason;
        RedditPostRequest prepared;
        using (var reader = cmd.ExecuteReader())
        {
            if (!reader.Read()) return RedditBeginResult.NotPending;
            if (!reader.IsDBNull(2)) return RedditBeginResult.AlreadyStarted;
            id = reader.GetString(0);
            custom = reader.GetInt32(1) == (int)EventType.CustomEvent;
            occurredAt = DateTime.Parse(reader.GetString(5), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
            skipReason = RedditEventPolicy.SkipReason((EventType)reader.GetInt32(1), reader.GetString(4),
                occurredAt, now);
            prepared = JsonSerializer.Deserialize<RedditPostRequest>(reader.GetString(3))
                ?? throw new InvalidOperationException("The saved Reddit request is invalid.");
            blockedLink = RedditLinkPolicy.FindBlockedPostLink(prepared, confirmedBans);
            if (blockedLink is null && custom)
                blockedLink = RedditLinkPolicy.FindBlockedLink(reader.GetString(4), confirmedBans);
        }
        if (skipReason is null && !custom && HasNewerLeaderEvent(sqlite, tx, occurredAt))
            skipReason = "SupersededLeader";
        if (skipReason is not null)
        {
            MarkUnstartedSkipped(sqlite, tx, id, skipReason, now);
            tx.Commit();
            return RedditBeginResult.NotPending;
        }
        if (blockedLink is not null)
        {
            MarkUnstartedSkipped(sqlite, tx, id, "BlockedLink", now);
            tx.Commit();
            LogBlockedLink(id, blockedLink);
            return RedditBeginResult.NotPending;
        }
        // Two different posts can look identical in a receipt, even after the first was confirmed.
        var fingerprint = RedditIftttPost.Fingerprint(prepared.Title, prepared.Text);
        var since = now - RedditIftttPost.ConfirmationWindow - TimeSpan.FromSeconds(1);
        if (MatchingAttempts(cmd, fingerprint, RedditIftttPost.JoinedLineFingerprint(prepared), since).Any())
            return RedditBeginResult.IdenticalPostInReceiptWindow;
        if (!custom)
        {
            cmd.CommandText = "INSERT OR IGNORE INTO RedditDailyDeliveries (UtcDate, EventId) VALUES (@date, @id);";
            cmd.Parameters.AddWithValue("@date", now.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("@id", id);
            cmd.ExecuteNonQuery();
            cmd.CommandText = "SELECT EventId FROM RedditDailyDeliveries WHERE UtcDate = @date;";
            if ((string?)cmd.ExecuteScalar() != id) return RedditBeginResult.DailyLimit;
        }
        cmd.CommandText = "UPDATE SocialDeliveries SET FirstAttemptAtUtc = @now WHERE Platform = 'reddit' AND RecordKey = @key AND FirstAttemptAtUtc IS NULL AND Status = 'pending';";
        cmd.Parameters.AddWithValue("@now", now.UtcDateTime.ToString("o"));
        var updated = cmd.ExecuteNonQuery();
        if (updated == 1)
        {
            cmd.CommandText = "INSERT INTO RedditIftttAttempts (RecordKey, Fingerprint) VALUES (@key, @fingerprint);";
            cmd.Parameters.AddWithValue("@fingerprint", fingerprint);
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        return updated == 1 ? RedditBeginResult.Started : RedditBeginResult.AlreadyStarted;
    });

    private static bool MarkUnstartedSkipped(SqliteConnection sqlite, SqliteTransaction tx, string eventId,
        string reason, DateTimeOffset now)
    {
        using var cmd = sqlite.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO SocialDeliveries (EventId, Platform, Status, LastErrorCode, UpdatedAtUtc)
            VALUES (@id, 'reddit', 'skipped', @reason, @now)
            ON CONFLICT(EventId, Platform) DO UPDATE SET
                Status = 'skipped', LastErrorCode = @reason, UpdatedAtUtc = @now
            WHERE SocialDeliveries.Status = 'pending' AND SocialDeliveries.FirstAttemptAtUtc IS NULL;
            """;
        cmd.Parameters.AddWithValue("@id", eventId);
        cmd.Parameters.AddWithValue("@reason", reason);
        cmd.Parameters.AddWithValue("@now", now.UtcDateTime.ToString("o"));
        if (cmd.ExecuteNonQuery() == 0) return false;
        // An abandoned reservation isn't a post. Never release one for an attempt.
        cmd.CommandText = "DELETE FROM RedditDailyDeliveries WHERE EventId = @id;";
        cmd.ExecuteNonQuery();
        return true;
    }

    private void LogBlockedLink(string eventId, string link) =>
        log?.LogInformation("Skipped Reddit delivery for Event {EventId} with blocked link {Link}.", eventId, link);

    internal bool RequireReview(string key, DateTimeOffset now) => db.Run(sqlite =>
    {
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText = """
            UPDATE SocialDeliveries SET Status = 'review', LastErrorCode = 'UnconfirmedPost', UpdatedAtUtc = @now
            WHERE Platform = 'reddit' AND RecordKey = @key AND RecordJson IS NOT NULL
                AND FirstAttemptAtUtc IS NOT NULL AND Status IN ('pending', 'review');
            """;
        cmd.Parameters.AddWithValue("@key", key);
        cmd.Parameters.AddWithValue("@now", now.UtcDateTime.ToString("o"));
        return cmd.ExecuteNonQuery() == 1;
    });

    internal void ExpireIftttAttempts(DateTimeOffset now) => db.Run(sqlite =>
    {
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText = """
            UPDATE SocialDeliveries SET Status = 'review', LastErrorCode = 'UnconfirmedPost', UpdatedAtUtc = @now
            WHERE Platform = 'reddit' AND Status = 'pending' AND FirstAttemptAtUtc < @since
                AND RecordKey IN (SELECT RecordKey FROM RedditIftttAttempts);
            """;
        cmd.Parameters.AddWithValue("@now", now.UtcDateTime.ToString("o"));
        cmd.Parameters.AddWithValue("@since", (now - RedditIftttPost.ConfirmationWindow).UtcDateTime.ToString("o"));
        cmd.ExecuteNonQuery();
    });

    internal bool ConfirmIfttt(string plainFingerprint, string htmlFingerprint, string postId,
        DateTimeOffset postedAt, DateTimeOffset now) => db.RunDurable(sqlite =>
    {
        using var tx = sqlite.BeginTransaction();
        using var cmd = sqlite.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT EXISTS(SELECT 1 FROM sqlite_schema WHERE type = 'table' AND name = 'RedditIftttAttempts');";
        if (Convert.ToInt32(cmd.ExecuteScalar()) == 0) return false;

        // The applet sends whole Unix seconds. Count exact and joined matches together,
        // including confirmed attempts, so a duplicate cannot complete a different Event.
        var keys = MatchingAttempts(cmd, plainFingerprint, htmlFingerprint,
            postedAt - RedditIftttPost.ConfirmationWindow, postedAt.AddSeconds(1)).Take(2).ToArray();
        if (keys.Length != 1) return false;

        var matched = Complete(cmd, keys[0], postId, now);
        tx.Commit();
        return matched;
    });

    private static IEnumerable<string> MatchingAttempts(SqliteCommand cmd, string fingerprint, string? alternate,
        DateTimeOffset since, DateTimeOffset? before = null)
    {
        bool Matches(string? hash) => hash is not null && (hash == fingerprint || hash == alternate);

        cmd.CommandText = """
            SELECT d.RecordKey, a.Fingerprint, d.RecordJson
            FROM RedditIftttAttempts a JOIN SocialDeliveries d ON d.Platform = 'reddit' AND d.RecordKey = a.RecordKey
            WHERE d.FirstAttemptAtUtc >= @since AND (@before IS NULL OR d.FirstAttemptAtUtc < @before)
            """;
        cmd.Parameters.AddWithValue("@since", since.UtcDateTime.ToString("o"));
        cmd.Parameters.AddWithValue("@before", (object?)before?.UtcDateTime.ToString("o") ?? DBNull.Value);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var stored = reader.GetString(1);
            if (Matches(stored) || (!reader.IsDBNull(2) && Matches(JoinedAttemptFingerprint(reader.GetString(2), stored))))
                yield return reader.GetString(0);
        }
    }

    // Only derive an alternate rendering from a saved post that still matches its original attempt.
    private static string? JoinedAttemptFingerprint(string json, string stored)
    {
        RedditPostRequest? post;
        try { post = JsonSerializer.Deserialize<RedditPostRequest>(json); }
        catch (JsonException) { return null; }
        if (post is not { Title: not null, Text: not null }) return null;
        var joined = RedditIftttPost.JoinedLineFingerprint(post);
        return joined is not null && RedditIftttPost.Fingerprint(post.Title, post.Text) == stored ? joined : null;
    }

    private static bool Complete(SqliteCommand cmd, string key, string postId, DateTimeOffset now)
    {
        cmd.Parameters.Clear();
        cmd.CommandText = """
            UPDATE SocialDeliveries SET Status = 'sent', RemoteCid = @postId, RemoteUri = @url,
                LastErrorCode = NULL, NextAttemptAtUtc = NULL, UpdatedAtUtc = @now
            WHERE Platform = 'reddit' AND RecordKey = @key AND RecordJson IS NOT NULL
                AND FirstAttemptAtUtc IS NOT NULL AND Status IN ('pending', 'review')
                AND NOT EXISTS (SELECT 1 FROM SocialDeliveries WHERE Platform = 'reddit' AND RemoteCid = @postId);
            """;
        cmd.Parameters.AddWithValue("@key", key);
        cmd.Parameters.AddWithValue("@postId", postId);
        cmd.Parameters.AddWithValue("@url", $"https://www.reddit.com/r/LongevityWorldCup/comments/{postId[3..]}/");
        cmd.Parameters.AddWithValue("@now", now.UtcDateTime.ToString("o"));
        if (cmd.ExecuteNonQuery() == 1) return true;
        cmd.CommandText = "SELECT EXISTS(SELECT 1 FROM SocialDeliveries WHERE Platform = 'reddit' AND RecordKey = @key AND Status = 'sent' AND RemoteCid = @postId);";
        return Convert.ToInt32(cmd.ExecuteScalar()) != 0;
    }
}
