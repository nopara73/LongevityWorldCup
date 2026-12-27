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

    internal IReadOnlyList<(string ParticipantId, int ChallengeDay)> GetDailyReminderQueue(DateTimeOffset nowUtc)
        => _db.Run(sqlite => DueDailyReminders(sqlite, nowUtc, participantId: null)
            .Select(item => (item.Participant.Id, item.Status.Day)).ToList());

    public IReadOnlyList<LongevitymaxxingReminderCandidate> GetDailyReminderCandidates(DateTimeOffset? nowUtc = null)
        => GetDailyReminderCandidates(nowUtc ?? DateTimeOffset.UtcNow, participantId: null);

    internal IReadOnlyList<LongevitymaxxingReminderCandidate> GetDailyReminderCandidates(DateTimeOffset nowUtc, string? participantId)
        => _db.Run(sqlite => DueDailyReminders(sqlite, nowUtc, participantId)
            .Select(item => new LongevitymaxxingReminderCandidate(
                item.Participant.Id,
                item.Participant.Email,
                item.Participant.DisplayName,
                item.Participant.TimeZoneId,
                item.Participant.AccessToken,
                item.Participant.StopToken,
                item.Status.Day,
                item.Status.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                item.Status.CountsForScore,
                GetPendingDiscussionDigest(sqlite, item.Participant.Id)))
            .ToList());

    private IEnumerable<(ParticipantRecord Participant, DailyReminderStatus Status)> DueDailyReminders(
        SqliteConnection sqlite, DateTimeOffset nowUtc, string? participantId)
    {
        var now = EnsureUtc(nowUtc);
        var settings = BuildSettings();
        using var query = CreateDailyReminderQuery(sqlite);
        foreach (var participant in GetConfirmedParticipants(sqlite, transaction: null, participantId))
        {
            if (participant.StoppedEmailsAtUtc is not null || participant.ChallengeInactiveAtUtc is not null)
                continue;

            var status = ReadDailyReminderStatus(query, settings, participant, now);
            if (status.IsDue)
                yield return (participant, status);
        }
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
        SqliteCommand query, ChallengeSettings settings, ParticipantRecord participant, DateTimeOffset now)
    {
        var localNow = TimeZoneInfo.ConvertTime(now, ResolveTimeZone(participant.TimeZoneId));
        var reachedReminderHour = localNow.Hour >= settings.DailyReminderHourLocal;
        // A catch-up can reactivate a participant even before the next reminder.
        if (!reachedReminderHour && participant.ChallengeInactiveAtUtc is null)
            return default;

        var target = DateOnly.FromDateTime(localNow.DateTime).AddDays(-1);
        var joined = GetJoinedLocalDate(participant);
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

    public void ApplyDailyReminderStopRules(DateTimeOffset? nowUtc = null)
    {
        var now = EnsureUtc(nowUtc ?? DateTimeOffset.UtcNow);
        var settings = BuildSettings();
        _db.Run(sqlite =>
        {
            using var query = CreateDailyReminderQuery(sqlite);
            foreach (var participant in GetConfirmedParticipants(sqlite, transaction: null))
            {
                var status = ReadDailyReminderStatus(query, settings, participant, now);
                if (status.Inactive && participant.ChallengeInactiveAtUtc is null)
                    MarkParticipantInactive(sqlite, participant.Id, now, ChallengeInactiveReasonMissedScoredDays);
                else if (!status.Inactive && participant.ChallengeInactiveAtUtc is not null)
                    ReactivateParticipantChallenge(sqlite, participant.Id, now);
            }
        });
    }

    private void ReactivateMissedDayInactiveParticipantIfCaughtUp(ParticipantRecord participant, DateTimeOffset now)
    {
        if (participant.ChallengeInactiveAtUtc is null)
            return;

        _db.Run(sqlite =>
        {
            using var query = CreateDailyReminderQuery(sqlite);
            if (!ReadDailyReminderStatus(query, BuildSettings(), participant, now).Inactive)
                ReactivateParticipantChallenge(sqlite, participant.Id, now);
        });
    }

    public void MarkDailyReminderSent(LongevitymaxxingReminderCandidate reminder, DateTimeOffset? nowUtc = null)
    {
        var now = EnsureUtc(nowUtc ?? DateTimeOffset.UtcNow);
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
                Add(insert, "@sent", now.ToString("o"));
                insert.ExecuteNonQuery();
            }

            foreach (var notificationId in reminder.DiscussionDigest.NotificationIds.Distinct(StringComparer.Ordinal))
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
                Add(update, "@notified", now.ToString("o"));
                Add(update, "@notificationId", notificationId);
                Add(update, "@participantId", reminder.ParticipantId);
                update.ExecuteNonQuery();
            }

            transaction.Commit();
        });
    }

    public IReadOnlyList<LongevitymaxxingChallengeStartCandidate> GetChallengeStartCandidates(DateTimeOffset? nowUtc = null)
        => GetChallengeStartCandidates(nowUtc, participantId: null);

    internal IReadOnlyList<LongevitymaxxingChallengeStartCandidate> GetChallengeStartCandidates(DateTimeOffset? nowUtc, string? participantId)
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
                SELECT Id, Email, DisplayName, TimeZoneId, AccessToken, StopToken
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
            var candidates = new List<LongevitymaxxingChallengeStartCandidate>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                candidates.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2),
                    reader.GetString(3), reader.GetString(4), reader.GetString(5)));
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
