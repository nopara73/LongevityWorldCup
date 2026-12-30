using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace LongevityWorldCup.Website.Business;

public sealed partial class LongevitymaxxingChallengeService
{
    private const int DiscussionReceiptLimit = 100;
    private static readonly string[] DiscussionNotificationTables =
        ["LongevitymaxxingDiscussionNotifications", "LongevitymaxxingDiscussionSystemPostNotifications"];

    private static void EnsureDiscussionReadSchema(SqliteConnection sqlite)
    {
        using var transaction = sqlite.BeginTransaction();
        using var command = sqlite.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS LongevitymaxxingDiscussionVersions (
                Id INTEGER PRIMARY KEY CHECK (Id = 1), ActivityRevision INTEGER NOT NULL, RankingRevision INTEGER NOT NULL);
            """;
        command.ExecuteNonQuery();
        command.CommandText = "SELECT COUNT(*) FROM LongevitymaxxingDiscussionVersions;";
        var firstMigration = Convert.ToInt64(command.ExecuteScalar()) == 0;
        foreach (var table in DiscussionNotificationTables)
        {
            command.CommandText = $"PRAGMA table_info({table});";
            var columns = new HashSet<string>(StringComparer.Ordinal);
            using (var reader = command.ExecuteReader()) while (reader.Read()) columns.Add(reader.GetString(1));
            foreach (var definition in new[] { "CreatedRevision INTEGER NOT NULL DEFAULT 0", "ReadRevision INTEGER NULL", "InAppOnly INTEGER NOT NULL DEFAULT 0" })
            {
                if (columns.Contains(definition.Split(' ')[0])) continue;
                command.CommandText = $"ALTER TABLE {table} ADD COLUMN {definition};";
                command.ExecuteNonQuery();
            }
            // There was no in-app read state before this migration. Do not invent an unread backlog,
            // or confuse an email delivery timestamp with a conversation being read.
            if (firstMigration)
            {
                command.CommandText = $"UPDATE {table} SET ReadRevision = 0;";
                command.ExecuteNonQuery();
            }
            command.CommandText = $"""
                CREATE INDEX IF NOT EXISTS IX_{table}_Unread ON {table}(RecipientParticipantId, ReadRevision, CreatedRevision);
                CREATE TRIGGER IF NOT EXISTS TR_{table}_Created AFTER INSERT ON {table} BEGIN
                    UPDATE LongevitymaxxingDiscussionVersions SET ActivityRevision = ActivityRevision + 1 WHERE Id = 1;
                    UPDATE {table} SET CreatedRevision = (SELECT ActivityRevision FROM LongevitymaxxingDiscussionVersions WHERE Id = 1) WHERE Id = NEW.Id;
                END;
                CREATE TRIGGER IF NOT EXISTS TR_{table}_Deleted AFTER DELETE ON {table} BEGIN
                    UPDATE LongevitymaxxingDiscussionVersions SET ActivityRevision = ActivityRevision + 1, RankingRevision = RankingRevision + 1 WHERE Id = 1;
                END;
                CREATE TRIGGER IF NOT EXISTS TR_{table}_Identity AFTER UPDATE OF RecipientParticipantId, ActorParticipantId, SourceReplyId, {(table == DiscussionNotificationTables[0] ? "PostParticipantId, PostChallengeDay" : "PostId")} ON {table} BEGIN
                    UPDATE LongevitymaxxingDiscussionVersions SET ActivityRevision = ActivityRevision + 1, RankingRevision = RankingRevision + 1 WHERE Id = 1;
                    UPDATE {table} SET CreatedRevision = (SELECT ActivityRevision FROM LongevitymaxxingDiscussionVersions WHERE Id = 1), ReadRevision = NULL WHERE Id = NEW.Id;
                END;
                """;
            command.ExecuteNonQuery();
        }
        command.CommandText = "INSERT OR IGNORE INTO LongevitymaxxingDiscussionVersions VALUES (1, 0, 0);";
        command.ExecuteNonQuery();
        foreach (var (table, updateClause) in new[] {
            ("LongevitymaxxingDiscussionReplies", ""), ("LongevitymaxxingDiscussionSystemPostReplies", ""),
            ("LongevitymaxxingDiscussionSystemPosts", ""),
            ("LongevitymaxxingCheckInImages", ""),
            ("LongevitymaxxingCheckIns", "WHEN OLD.Note IS NOT NEW.Note OR OLD.DiscussionUpdatedAtUtc IS NOT NEW.DiscussionUpdatedAtUtc OR OLD.CheckedInAtUtc IS NOT NEW.CheckedInAtUtc"),
            ("LongevitymaxxingAdviceRequests", "WHEN OLD.Status IS NOT NEW.Status OR OLD.ActiveAdviceReplyId IS NOT NEW.ActiveAdviceReplyId OR OLD.Story IS NOT NEW.Story"),
            ("LongevitymaxxingParticipants", "WHEN OLD.ConfirmedAtUtc IS NOT NEW.ConfirmedAtUtc") })
        {
            foreach (var operation in new[] { "INSERT", "UPDATE", "DELETE" })
            {
                var predicate = operation == "UPDATE" ? updateClause : "";
                if (table == "LongevitymaxxingAdviceRequests" && operation != "UPDATE")
                    predicate = $"WHEN {(operation == "DELETE" ? "OLD" : "NEW")}.Status IN ('published', 'withdrawn')";
                command.CommandText = $"""
                    CREATE TRIGGER IF NOT EXISTS TR_{table}_Rank_{operation} AFTER {operation} ON {table} {predicate} BEGIN
                        UPDATE LongevitymaxxingDiscussionVersions SET ActivityRevision = ActivityRevision + 1, RankingRevision = RankingRevision + 1 WHERE Id = 1;
                    END;
                    """;
                command.ExecuteNonQuery();
            }
        }
        transaction.Commit();
    }

    private static (long Activity, long Ranking) DiscussionVersions(SqliteConnection sqlite, SqliteTransaction? transaction = null)
    {
        using var command = sqlite.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT ActivityRevision, RankingRevision FROM LongevitymaxxingDiscussionVersions WHERE Id = 1;";
        using var reader = command.ExecuteReader();
        reader.Read();
        return (reader.GetInt64(0), reader.GetInt64(1));
    }

    private sealed class ThreadUnreadActivity
    {
        public List<LongevitymaxxingDiscussionNotification> Notifications { get; } = [];
        public long LatestUnreadAt { get; set; }
        public long? UnreadAtSnapshot { get; set; }
    }

    // The current view seeks directly to unread rows in the recipient index.
    private static readonly string CurrentNotificationsSql = NotificationQuery("n.ReadRevision IS NULL");
    private static readonly string SnapshotNotificationsSql = NotificationQuery(
        "(n.ReadRevision IS NULL OR (n.CreatedRevision <= @snapshot AND n.ReadRevision > @snapshot))");

    private static string NotificationQuery(string unread)
        => $"""
            SELECT n.Id AS NotificationId, n.PostParticipantId, n.PostChallengeDay, NULL, n.SourceReplyId,
                   n.CreatedRevision AS Revision, n.CreatedAtUtc, n.ReadRevision
            FROM LongevitymaxxingDiscussionNotifications n
            JOIN LongevitymaxxingParticipants p ON p.Id = n.PostParticipantId AND p.ConfirmedAtUtc IS NOT NULL
            LEFT JOIN LongevitymaxxingDiscussionReplies r ON r.Id = n.SourceReplyId
            WHERE n.RecipientParticipantId = @participant
              AND {unread}
              AND (@allThreads OR (n.PostParticipantId = @post AND n.PostChallengeDay = @day))
              AND (n.SourceReplyId IS NULL OR (r.AdviceDeleted = 0 AND EXISTS
                  (SELECT 1 FROM LongevitymaxxingParticipants sourceAuthor WHERE sourceAuthor.Id = r.AuthorParticipantId AND sourceAuthor.ConfirmedAtUtc IS NOT NULL)))
            UNION ALL
            SELECT n.Id, p.ParticipantId, 0, n.PostId, n.SourceReplyId, n.CreatedRevision, n.CreatedAtUtc, n.ReadRevision
            FROM LongevitymaxxingDiscussionSystemPostNotifications n
            JOIN LongevitymaxxingDiscussionSystemPosts p ON p.Id = n.PostId
            JOIN LongevitymaxxingParticipants author ON author.Id = p.ParticipantId AND author.ConfirmedAtUtc IS NOT NULL
            JOIN LongevitymaxxingDiscussionSystemPostReplies r ON r.Id = n.SourceReplyId
            JOIN LongevitymaxxingParticipants sourceAuthor ON sourceAuthor.Id = r.AuthorParticipantId AND sourceAuthor.ConfirmedAtUtc IS NOT NULL
            WHERE n.RecipientParticipantId = @participant
              AND {unread}
              AND (@allThreads OR n.PostId = @systemPost)
            ORDER BY Revision, NotificationId;
            """;

    private static SqliteCommand CreateDiscussionNotificationQuery(SqliteConnection sqlite, string participantId,
        long? snapshot = null, SqliteTransaction? transaction = null, LongevitymaxxingDiscussionThreadKey? thread = null)
    {
        var command = sqlite.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = snapshot is null ? CurrentNotificationsSql : SnapshotNotificationsSql;
        Add(command, "@participant", participantId);
        if (snapshot is not null) Add(command, "@snapshot", snapshot);
        Add(command, "@allThreads", thread is null);
        Add(command, "@post", thread?.ParticipantId);
        Add(command, "@day", thread?.ChallengeDay);
        Add(command, "@systemPost", thread?.SystemPostId);
        return command;
    }

    private static LongevitymaxxingDiscussionThreadKey NotificationThread(SqliteDataReader reader)
        => new(reader.GetString(1), reader.GetInt32(2), reader.IsDBNull(3) ? null : reader.GetString(3));

    private static Dictionary<LongevitymaxxingDiscussionThreadKey, ThreadUnreadActivity> ReadDiscussionNotifications(
        SqliteConnection sqlite, string participantId, long? snapshot = null,
        SqliteTransaction? transaction = null, LongevitymaxxingDiscussionThreadKey? thread = null)
    {
        using var command = CreateDiscussionNotificationQuery(sqlite, participantId, snapshot, transaction, thread);
        var byThread = new Dictionary<LongevitymaxxingDiscussionThreadKey, ThreadUnreadActivity>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var key = NotificationThread(reader);
            if (!byThread.TryGetValue(key, out var activity))
            {
                activity = new ThreadUnreadActivity();
                byThread.Add(key, activity);
            }

            // Older pages keep their original ranking. Only currently unread rows
            // contribute to the markers and receipts shown on the page.
            var revision = reader.GetInt64(5);
            var createdAt = ParseDateTimeOffset(reader.GetString(6), DateTimeOffset.UnixEpoch).ToUnixTimeMilliseconds();
            if ((snapshot is null || revision <= snapshot) &&
                (activity.UnreadAtSnapshot is null || createdAt > activity.UnreadAtSnapshot))
                activity.UnreadAtSnapshot = createdAt;
            if (!reader.IsDBNull(7)) continue;

            if (activity.Notifications.Count == 0 || createdAt > activity.LatestUnreadAt)
                activity.LatestUnreadAt = createdAt;
            activity.Notifications.Add(new(reader.GetString(0), reader.IsDBNull(4) ? null : reader.GetString(4), revision));
        }
        return byThread;
    }

    private static LongevitymaxxingDiscussionThreadKey ThreadKey(LongevitymaxxingDiscussionThread thread)
        => thread.Note is { } note ? new(note.ParticipantId, note.ChallengeDay) : new(thread.SystemPost!.ParticipantId, 0, thread.SystemPost.Id);

    private static LongevitymaxxingDiscussionReadContext BuildDiscussionReadContext(SqliteConnection sqlite, string participantId,
        IReadOnlyList<LongevitymaxxingDiscussionThread> threads, SqliteTransaction? transaction = null,
        IReadOnlyList<LongevitymaxxingDiscussionReply>? revealedReplies = null)
    {
        var target = threads.Count == 1 ? ThreadKey(threads[0]) : null;
        var unread = ReadDiscussionNotifications(sqlite, participantId, transaction: transaction, thread: target);
        return DescribeUnread(threads, unread, DiscussionVersions(sqlite, transaction).Activity, revealedReplies);
    }

    private static LongevitymaxxingDiscussionReadContext DescribeUnread(
        IReadOnlyList<LongevitymaxxingDiscussionThread> threads,
        IReadOnlyDictionary<LongevitymaxxingDiscussionThreadKey, ThreadUnreadActivity> byThread, long revision,
        IReadOnlyList<LongevitymaxxingDiscussionReply>? revealedReplies = null)
    {
        var summaries = threads.Select(thread => {
            var key = ThreadKey(thread);
            if (!byThread.TryGetValue(key, out var activity) || activity.Notifications.Count == 0)
                return new LongevitymaxxingDiscussionUnreadThread(key.ParticipantId, key.ChallengeDay, key.SystemPostId,
                    0, null, false, 0, []);

            var rows = activity.Notifications;
            var firstUnreadReplyId = rows.FirstOrDefault(row => row.SourceReplyId is not null)?.SourceReplyId;
            // Keep the oldest batch plus the opening and all visible or paged replies.
            var included = rows;
            if (rows.Count > DiscussionReceiptLimit)
            {
                var displayedReplyIds = (thread.Note?.Replies ?? thread.SystemPost!.Replies)
                    .Concat(thread.Note?.Advice?.Replies ?? [])
                    .Concat(revealedReplies ?? [])
                    .Select(reply => reply.Id).ToHashSet(StringComparer.Ordinal);
                included = rows.Where((row, index) => index < DiscussionReceiptLimit ||
                    row.SourceReplyId is null || displayedReplyIds.Contains(row.SourceReplyId)).ToList();
            }
            return new LongevitymaxxingDiscussionUnreadThread(key.ParticipantId, key.ChallengeDay, key.SystemPostId,
                rows.Select(row => row.SourceReplyId).Distinct(StringComparer.Ordinal).Count(),
                firstUnreadReplyId, rows.Any(row => row.SourceReplyId is null), activity.LatestUnreadAt, included);
        }).ToList();
        return new(revision, summaries);
    }

    public LongevitymaxxingDiscussionReadResult MarkDiscussionRead(LongevitymaxxingDiscussionReadRequest request)
        => _db.Run(sqlite => {
            var participantId = RequireParticipantId(sqlite, request.AccessToken);
            if (request.ObservedRevision < 0 || request.NotificationIds is null || request.NotificationIds.Count > DiscussionReceiptLimit ||
                request.NotificationIds.Any(id => !Guid.TryParseExact(id, "N", out _)))
                throw new InvalidOperationException("That read receipt is invalid.");
            var thread = GetDiscussionThreadCore(request.PostParticipantId, request.ChallengeDay, request.SystemPostId, false);
            using var transaction = sqlite.BeginTransaction();
            var key = ThreadKey(thread);
            var table = key.SystemPostId is null ? DiscussionNotificationTables[0] : DiscussionNotificationTables[1];
            var target = key.SystemPostId is null ? "n.PostParticipantId = @post AND n.PostChallengeDay = @day" : "n.PostId = @post";
            var acknowledged = new List<string>();
            var unread = new List<string>();
            using var command = sqlite.CreateCommand();
            command.Transaction = transaction;

            // Replays still acknowledge the original IDs, in request order. Only
            // previously unread notifications consume new activity revisions.
            // CROSS JOIN keeps SQLite looking up each requested ID by primary key.
            command.CommandText = $"""
                SELECT n.Id, n.ReadRevision FROM json_each(@ids) AS item
                CROSS JOIN {table} AS n ON n.Id = item.value
                WHERE n.RecipientParticipantId = @participant AND n.CreatedRevision <= @observed AND {target}
                ORDER BY item.key;
                """;
            Add(command, "@ids", JsonSerializer.Serialize(request.NotificationIds.Distinct(StringComparer.Ordinal)));
            Add(command, "@participant", participantId);
            Add(command, "@observed", request.ObservedRevision);
            Add(command, "@post", key.SystemPostId ?? key.ParticipantId);
            Add(command, "@day", key.ChallengeDay);
            using (var reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    var id = reader.GetString(0);
                    acknowledged.Add(id);
                    if (reader.IsDBNull(1)) unread.Add(id);
                }
            }
            if (unread.Count > 0)
            {
                command.Parameters.Clear();
                command.CommandText = """
                    UPDATE LongevitymaxxingDiscussionVersions SET ActivityRevision = ActivityRevision + @count
                    WHERE Id = 1 RETURNING ActivityRevision;
                    """;
                Add(command, "@count", unread.Count);
                var last = Convert.ToInt64(command.ExecuteScalar());

                command.Parameters.Clear();
                command.CommandText = $"""
                    UPDATE {table} AS n SET ReadRevision = @first + item.key
                    FROM json_each(@unread) AS item
                    WHERE n.Id = item.value AND n.ReadRevision IS NULL;
                    """;
                Add(command, "@first", last - unread.Count + 1);
                Add(command, "@unread", JsonSerializer.Serialize(unread));
                command.ExecuteNonQuery();
            }

            var context = BuildDiscussionReadContext(sqlite, participantId, [thread], transaction);
            transaction.Commit();
            return new LongevitymaxxingDiscussionReadResult(acknowledged, context);
        });

    private static void NotifyDiscussionParticipants(SqliteConnection sqlite, SqliteTransaction transaction,
        string replyId, string postParticipantId, int day, string? systemPostId, string sender,
        string? replyToId, string? adviceRootId, DateTimeOffset now)
    {
        using var command = sqlite.CreateCommand();
        command.Transaction = transaction;
        var replyTable = systemPostId is null ? "LongevitymaxxingDiscussionReplies" : "LongevitymaxxingDiscussionSystemPostReplies";
        command.CommandText = $"""
            SELECT DISTINCT AuthorParticipantId FROM {replyTable}
            WHERE Id <> @reply AND AuthorParticipantId <> @sender
              AND {(systemPostId is null ? "PostParticipantId = @post AND PostChallengeDay = @day AND AdviceRootId IS @root" : "PostId = @post")}
            UNION SELECT AuthorParticipantId FROM {replyTable} WHERE Id = @replyTo AND AuthorParticipantId <> @sender;
            """;
        Add(command, "@reply", replyId); Add(command, "@sender", sender); Add(command, "@post", systemPostId ?? postParticipantId);
        Add(command, "@day", day); Add(command, "@root", adviceRootId); Add(command, "@replyTo", replyToId);
        var recipients = new List<string>();
        using (var reader = command.ExecuteReader()) while (reader.Read()) recipients.Add(reader.GetString(0));
        var table = systemPostId is null ? DiscussionNotificationTables[0] : DiscussionNotificationTables[1];
        foreach (var recipient in recipients)
        {
            command.Parameters.Clear();
            command.CommandText = $"""
                INSERT OR IGNORE INTO {table}
                (Id, RecipientParticipantId, ActorParticipantId, {(systemPostId is null ? "PostParticipantId, PostChallengeDay" : "PostId")}, Kind, SourceReplyId, CreatedAtUtc, InAppOnly)
                SELECT @id, @recipient, @sender, {(systemPostId is null ? "@post, @day" : "@post")}, 'reply', @reply, @now, 1
                WHERE NOT EXISTS (SELECT 1 FROM {table} WHERE SourceReplyId = @reply AND RecipientParticipantId = @recipient AND Kind = 'reply');
                """;
            Add(command, "@id", Guid.NewGuid().ToString("N")); Add(command, "@recipient", recipient); Add(command, "@sender", sender);
            Add(command, "@post", systemPostId ?? postParticipantId); Add(command, "@day", day);
            Add(command, "@reply", replyId); Add(command, "@now", now.ToString("o"));
            command.ExecuteNonQuery();
        }
    }
}
