using System.Globalization;
using Microsoft.Data.Sqlite;

namespace LongevityWorldCup.Website.Business;

public sealed partial class LongevitymaxxingChallengeService
{
    private const int MaxConsecutiveMissedScoredDaysForDailyReminders = 3;
    private const string ChallengeInactiveReasonMissedScoredDays = "missed-scored-days";

    private static bool HasMissedScoredDayInactiveThreshold(int firstScoredDay, int lastDay, int? lastCheckInDay)
        => lastDay - Math.Max(firstScoredDay - 1, lastCheckInDay ?? 0) >= MaxConsecutiveMissedScoredDaysForDailyReminders;

    private static void MarkParticipantInactive(SqliteConnection sqlite, string participantId, DateTimeOffset now, string reason)
    {
        using var update = sqlite.CreateCommand();
        update.CommandText =
            """
            UPDATE LongevitymaxxingParticipants
            SET ChallengeInactiveAtUtc = COALESCE(ChallengeInactiveAtUtc, @inactive),
                ChallengeInactiveReason = COALESCE(ChallengeInactiveReason, @reason),
                UpdatedAtUtc = @updated
            WHERE Id = @participantId;
            """;
        Add(update, "@inactive", now.ToString("o"));
        Add(update, "@reason", reason);
        Add(update, "@updated", now.ToString("o"));
        Add(update, "@participantId", participantId);
        update.ExecuteNonQuery();
    }

    private static void ReactivateParticipantChallenge(SqliteConnection sqlite, string participantId, DateTimeOffset now)
    {
        using var update = sqlite.CreateCommand();
        update.CommandText =
            """
            UPDATE LongevitymaxxingParticipants
            SET ChallengeInactiveAtUtc = NULL,
                ChallengeInactiveReason = NULL,
                UpdatedAtUtc = @updated
            WHERE Id = @participantId;
            """;
        Add(update, "@updated", now.ToString("o"));
        Add(update, "@participantId", participantId);
        update.ExecuteNonQuery();
    }

    private readonly record struct ReminderSchedule(
        string Id, string TimeZoneId, DateTimeOffset CreatedAtUtc, bool Stopped, bool Inactive);

    private const string ScheduleColumns = "Id, TimeZoneId, CreatedAtUtc, StoppedEmailsAtUtc, ChallengeInactiveAtUtc";

    private static ReminderSchedule ReadSchedule(SqliteDataReader reader)
        => new(reader.GetString(0), reader.GetString(1), ParseNullableDateTimeOffset(reader.GetString(2))!.Value,
            !reader.IsDBNull(3) && ParseNullableDateTimeOffset(reader.GetString(3)) is not null,
            !reader.IsDBNull(4) && ParseNullableDateTimeOffset(reader.GetString(4)) is not null);

    public void ApplyDailyReminderStopRules(DateTimeOffset? nowUtc = null)
        => PrepareDailyReminderQueue(nowUtc ?? DateTimeOffset.UtcNow);

    // Apply the missed-day rule and build the queue from the same local day.
    // Only the final eligibility check before sending needs contact details.
    internal IReadOnlyList<(string ParticipantId, int ChallengeDay)> PrepareDailyReminderQueue(DateTimeOffset nowUtc)
    {
        var now = EnsureUtc(nowUtc);
        var settings = BuildSettings();
        return _db.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = $"SELECT {ScheduleColumns} FROM LongevitymaxxingParticipants WHERE ConfirmedAtUtc IS NOT NULL;";
            var schedules = new List<ReminderSchedule>();
            using (var reader = cmd.ExecuteReader())
                while (reader.Read())
                    schedules.Add(ReadSchedule(reader));

            using var query = CreateDailyReminderQuery(sqlite);
            var queue = new List<(string, int)>();
            foreach (var participant in schedules)
            {
                var status = ReadDailyReminderStatus(query, settings, participant, now);
                if (status.Inactive && !participant.Inactive)
                    MarkParticipantInactive(sqlite, participant.Id, now, ChallengeInactiveReasonMissedScoredDays);
                else if (!status.Inactive && participant.Inactive)
                    ReactivateParticipantChallenge(sqlite, participant.Id, now);

                if (status.IsDue && !participant.Stopped)
                    queue.Add((participant.Id, status.Day));
            }
            return queue;
        });
    }

    public IReadOnlyList<LongevitymaxxingReminderCandidate> GetDailyReminderCandidates(DateTimeOffset? nowUtc = null)
        => GetDailyReminderCandidates(nowUtc ?? DateTimeOffset.UtcNow, participantId: null);

    internal IReadOnlyList<LongevitymaxxingReminderCandidate> GetDailyReminderCandidates(DateTimeOffset nowUtc, string? participantId)
    {
        var now = EnsureUtc(nowUtc);
        var settings = BuildSettings();
        return _db.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = $"""
                SELECT {ScheduleColumns}, Email, DisplayName, AccessToken, StopToken
                FROM LongevitymaxxingParticipants
                WHERE ConfirmedAtUtc IS NOT NULL {(participantId is null ? "" : "AND Id = @id")};
                """;
            if (participantId is not null)
                Add(cmd, "@id", participantId);

            using var query = CreateDailyReminderQuery(sqlite);
            var candidates = new List<LongevitymaxxingReminderCandidate>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var participant = ReadSchedule(reader);
                if (participant.Stopped || participant.Inactive) continue;
                var status = ReadDailyReminderStatus(query, settings, participant, now);
                if (!status.IsDue) continue;

                candidates.Add(new(participant.Id, reader.GetString(5), reader.GetString(6), participant.TimeZoneId,
                    reader.GetString(7), reader.GetString(8), status.Day, status.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    status.CountsForScore, GetPendingDiscussionDigest(sqlite, participant.Id)));
            }
            return candidates;
        });
    }

    private readonly record struct DailyReminderStatus(
        int Day, DateOnly Date, bool CountsForScore, bool IsDue, bool Inactive);

    private static SqliteCommand CreateDailyReminderQuery(SqliteConnection sqlite)
    {
        // The first check-in anchors practice after a time-zone change. For a missed
        // streak, only the last check-in on or before the local target matters.
        var query = sqlite.CreateCommand();
        query.CommandText = """
            SELECT
                (SELECT MIN(ChallengeDay) FROM LongevitymaxxingCheckIns
                 WHERE ParticipantId = @id AND ChallengeDay > 0),
                (SELECT MAX(ChallengeDay) FROM LongevitymaxxingCheckIns
                 WHERE ParticipantId = @id AND ChallengeDay <= @day),
                EXISTS (SELECT 1 FROM LongevitymaxxingReminderLog
                        WHERE ParticipantId = @id AND ChallengeDay = @day AND Kind = 'daily');
            """;
        query.Parameters.Add("@id", SqliteType.Text);
        query.Parameters.Add("@day", SqliteType.Integer);
        return query;
    }

    private static DailyReminderStatus ReadDailyReminderStatus(
        SqliteCommand query, ChallengeSettings settings, ReminderSchedule participant, DateTimeOffset now)
    {
        var zone = ResolveTimeZone(participant.TimeZoneId);
        var localNow = TimeZoneInfo.ConvertTime(now, zone);
        var reachedReminderHour = localNow.Hour >= settings.DailyReminderHourLocal;
        // A catch-up can reactivate a participant even before the next reminder.
        if (!reachedReminderHour && !participant.Inactive)
            return default;

        var target = DateOnly.FromDateTime(localNow.DateTime).AddDays(-1);
        var joined = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(participant.CreatedAtUtc, zone).DateTime);
        if (target < joined || DayFromDate(settings, target) is not { } day)
            return default;

        query.Parameters["@id"].Value = participant.Id;
        query.Parameters["@day"].Value = day;
        using var reader = query.ExecuteReader();
        reader.Read();
        int? first = reader.IsDBNull(0) ? null : reader.GetInt32(0);
        int? last = reader.IsDBNull(1) ? null : reader.GetInt32(1);
        var alreadySent = reader.GetBoolean(2);
        var start = GetParticipationStart(DayFromDate(settings, joined) ?? PracticeCheckInDay, first);
        var inactive = HasMissedScoredDayInactiveThreshold(start.FirstScoredDay, day, last);
        var due = reachedReminderHour && !inactive && last != day && !alreadySent;
        return new(day, target, day != start.PracticeDay, due, inactive);
    }

    private static LongevitymaxxingDiscussionDigest GetPendingDiscussionDigest(SqliteConnection sqlite, string participantId)
    {
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText =
            """
            SELECT activity.Id, activity.PostParticipantId, activity.ChallengeDay, activity.DiscussionDate,
                   activity.PostDisplayName, activity.ActorDisplayName, activity.Kind,
                   activity.CreatedAtUtc, activity.SystemPostKind
            FROM (
                SELECT notification.Id, notification.PostParticipantId, checkIn.ChallengeDay,
                       checkIn.ChallengeDate AS DiscussionDate, postAuthor.DisplayName AS PostDisplayName,
                       actor.DisplayName AS ActorDisplayName, notification.Kind,
                       notification.CreatedAtUtc, NULL AS SystemPostKind
                FROM LongevitymaxxingDiscussionNotifications notification
                JOIN LongevitymaxxingCheckIns checkIn
                  ON checkIn.ParticipantId = notification.PostParticipantId
                 AND checkIn.ChallengeDay = notification.PostChallengeDay
                JOIN LongevitymaxxingParticipants postAuthor ON postAuthor.Id = notification.PostParticipantId
                JOIN LongevitymaxxingParticipants actor ON actor.Id = notification.ActorParticipantId
                WHERE notification.RecipientParticipantId = @participantId
                  AND notification.NotifiedAtUtc IS NULL
                  AND notification.InAppOnly = 0

                UNION ALL

                SELECT notification.Id, post.ParticipantId, 0,
                       post.OccurredDate, postAuthor.DisplayName,
                       actor.DisplayName, notification.Kind,
                       notification.CreatedAtUtc, post.Kind
                FROM LongevitymaxxingDiscussionSystemPostNotifications notification
                JOIN LongevitymaxxingDiscussionSystemPosts post ON post.Id = notification.PostId
                JOIN LongevitymaxxingParticipants postAuthor ON postAuthor.Id = post.ParticipantId
                JOIN LongevitymaxxingParticipants actor ON actor.Id = notification.ActorParticipantId
                WHERE notification.RecipientParticipantId = @participantId
                  AND notification.NotifiedAtUtc IS NULL
                  AND notification.InAppOnly = 0
            ) activity
            ORDER BY activity.CreatedAtUtc, activity.Id;
            """;
        Add(cmd, "@participantId", participantId);

        var rows = new List<DiscussionNotificationRow>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new DiscussionNotificationRow(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetInt32(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                ParseDiscussionActivityKind(reader.GetString(6)),
                reader.GetString(7),
                reader.IsDBNull(8) ? null : reader.GetString(8)));
        }

        if (rows.Count == 0)
            return LongevitymaxxingDiscussionDigest.Empty;

        var items = rows
            .GroupBy(row => (
                row.PostParticipantId,
                row.ChallengeDay,
                row.Date,
                row.Kind,
                row.SystemPostKind,
                row.PostDisplayName))
            .OrderByDescending(group => group.Max(row => ParseDateTimeOffset(row.CreatedAtUtc, DateTimeOffset.UnixEpoch)))
            .Select(group => new LongevitymaxxingDiscussionDigestItem(
                group.Key.Kind,
                group.Key.ChallengeDay,
                group.Key.Date,
                group.Count(),
                group.Select(row => row.ActorDisplayName)
                    .Distinct(StringComparer.Ordinal)
                    .ToList(),
                group.Key.SystemPostKind,
                group.Key.PostDisplayName))
            .ToList();

        return new LongevitymaxxingDiscussionDigest(
            rows.Count(row => row.Kind == LongevitymaxxingDiscussionActivityKind.Mention),
            rows.Count(row => row.Kind == LongevitymaxxingDiscussionActivityKind.Reply),
            items,
            rows.Select(row => row.NotificationId).ToList());
    }

    private static LongevitymaxxingDiscussionActivityKind ParseDiscussionActivityKind(string value)
        => value switch
        {
            "mention" => LongevitymaxxingDiscussionActivityKind.Mention,
            "reply" => LongevitymaxxingDiscussionActivityKind.Reply,
            _ => throw new InvalidOperationException($"Unknown discussion activity kind '{value}'.")
        };

    private void ReactivateMissedDayInactiveParticipantIfCaughtUp(ParticipantRecord participant, DateTimeOffset now)
    {
        if (participant.ChallengeInactiveAtUtc is null)
            return;

        _db.Run(sqlite =>
        {
            using var query = CreateDailyReminderQuery(sqlite);
            var schedule = new ReminderSchedule(participant.Id, participant.TimeZoneId, participant.CreatedAtUtc,
                participant.StoppedEmailsAtUtc is not null, Inactive: true);
            if (!ReadDailyReminderStatus(query, BuildSettings(), schedule, now).Inactive)
                ReactivateParticipantChallenge(sqlite, participant.Id, now);
        });
    }

    public void MarkDailyReminderSent(LongevitymaxxingReminderCandidate reminder, DateTimeOffset? nowUtc = null)
    {
        var timestamp = EnsureUtc(nowUtc ?? DateTimeOffset.UtcNow).ToString("o");
        _db.Run(sqlite =>
        {
            using var transaction = sqlite.BeginTransaction();
            using (var insert = sqlite.CreateCommand())
            {
                insert.Transaction = transaction;
                insert.CommandText =
                    """
                    INSERT OR IGNORE INTO LongevitymaxxingReminderLog
                    (ParticipantId, ChallengeDay, Kind, SentAtUtc)
                    VALUES (@participantId, @day, 'daily', @sent);
                    """;
                Add(insert, "@participantId", reminder.ParticipantId);
                Add(insert, "@day", reminder.ChallengeDay);
                Add(insert, "@sent", timestamp);
                insert.ExecuteNonQuery();
            }

            var ids = reminder.DiscussionDigest.NotificationIds;
            if (ids.Count > 0)
            {
                using var update = sqlite.CreateCommand();
                update.Transaction = transaction;
                update.CommandText =
                    """
                    UPDATE LongevitymaxxingDiscussionNotifications
                    SET NotifiedAtUtc = @notified
                    WHERE Id = @notificationId
                      AND RecipientParticipantId = @participantId
                      AND NotifiedAtUtc IS NULL;

                    UPDATE LongevitymaxxingDiscussionSystemPostNotifications
                    SET NotifiedAtUtc = @notified
                    WHERE Id = @notificationId
                      AND RecipientParticipantId = @participantId
                      AND NotifiedAtUtc IS NULL;
                    """;
                Add(update, "@notified", timestamp);
                Add(update, "@participantId", reminder.ParticipantId);
                var id = update.Parameters.Add("@notificationId", SqliteType.Text);
                foreach (var notificationId in ids.Distinct(StringComparer.Ordinal))
                {
                    id.Value = notificationId;
                    update.ExecuteNonQuery();
                }
            }

            transaction.Commit();
        });
    }

    public IReadOnlyList<LongevitymaxxingChallengeStartCandidate> GetChallengeStartCandidates(DateTimeOffset? nowUtc = null)
        => GetChallengeStartCandidates(nowUtc, participantId: null);

    internal IReadOnlyList<string> GetChallengeStartQueue(DateTimeOffset nowUtc)
        => ReadChallengeStarts(nowUtc, null, "Id", reader => reader.GetString(0));

    internal IReadOnlyList<LongevitymaxxingChallengeStartCandidate> GetChallengeStartCandidates(DateTimeOffset? nowUtc, string? participantId)
        => ReadChallengeStarts(nowUtc, participantId, "Id, Email, DisplayName, TimeZoneId, AccessToken, StopToken",
            reader => new LongevitymaxxingChallengeStartCandidate(reader.GetString(0), reader.GetString(1),
                reader.GetString(2), reader.GetString(3), reader.GetString(4), reader.GetString(5)));

    private IReadOnlyList<T> ReadChallengeStarts<T>(
        DateTimeOffset? nowUtc, string? participantId, string columns, Func<SqliteDataReader, T> read)
    {
        var now = EnsureUtc(nowUtc ?? DateTimeOffset.UtcNow);
        var settings = BuildSettings();
        var challengeStartsAtUtc = new DateTimeOffset(settings.StartDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        if (now < challengeStartsAtUtc)
            return [];

        return _db.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = $"""
                SELECT {columns}
                FROM LongevitymaxxingParticipants p
                WHERE ConfirmedAtUtc IS NOT NULL
                  {(participantId is null ? "" : "AND p.Id = @id")}
                  AND StoppedEmailsAtUtc IS NULL
                  AND ChallengeInactiveAtUtc IS NULL
                  AND NOT EXISTS (
                      SELECT 1 FROM LongevitymaxxingChallengeStartEmailLog sent
                      WHERE sent.ParticipantId = p.Id);
                """;
            if (participantId is not null)
                Add(cmd, "@id", participantId);
            var candidates = new List<T>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                candidates.Add(read(reader));
            return candidates;
        });
    }

    public void MarkChallengeStartSent(string participantId, DateTimeOffset? nowUtc = null)
    {
        var now = EnsureUtc(nowUtc ?? DateTimeOffset.UtcNow);
        _db.Run(sqlite =>
        {
            using var insert = sqlite.CreateCommand();
            insert.CommandText =
                """
                INSERT OR IGNORE INTO LongevitymaxxingChallengeStartEmailLog
                (ParticipantId, SentAtUtc)
                VALUES (@participantId, @sent);
                """;
            Add(insert, "@participantId", participantId);
            Add(insert, "@sent", now.ToString("o"));
            insert.ExecuteNonQuery();
        });
    }

    private sealed record DiscussionNotificationRow(
        string NotificationId,
        string PostParticipantId,
        int ChallengeDay,
        string Date,
        string PostDisplayName,
        string ActorDisplayName,
        LongevitymaxxingDiscussionActivityKind Kind,
        string CreatedAtUtc,
        string? SystemPostKind);
}
