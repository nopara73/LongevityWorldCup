using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using MimeKit;

namespace LongevityWorldCup.Website.Business;

// Private, backed-up application database only. No historical submissions are imported.
// The response and its receipt are one FULL-synchronous write, before the response is cached.
public sealed class SubmissionConfirmationStore
{
    internal static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(2);
    internal const int MaximumAttempts = 8;
    private readonly DatabaseManager _database;

    public SubmissionConfirmationStore(DatabaseManager database)
    {
        _database = database;
        _database.RunDurable(db =>
        {
            using var command = db.CreateCommand();
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS SubmissionConfirmations (
                    SubmissionKey TEXT PRIMARY KEY,
                    State TEXT NOT NULL,
                    NextAttemptUtc INTEGER NOT NULL,
                    LeaseToken TEXT,
                    LeaseUntilUtc INTEGER,
                    Data TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS IX_SubmissionConfirmations_Due
                    ON SubmissionConfirmations (State, NextAttemptUtc);
                """;
            command.ExecuteNonQuery();
        });
    }

    internal void Complete(string submissionId, string fingerprint, ApplicationSubmissionResponse response,
        MimeMessage? message, DateTimeOffset now)
    {
        var key = Key(submissionId);
        var receipt = new SubmissionConfirmation(key, fingerprint, response,
            now.Add(ApplicationSubmissionRetryStore.CompletedSubmissionLifetime), message is null ? null : Serialize(message, key),
            message is null ? "Skipped" : "Pending", now);
        _database.RunDurable(db => Insert(db, null, receipt));
    }

    // Lab notices commit with the corresponding review, even if the browser disconnects.
    internal void QueueLabMessage(SqliteTransaction transaction, string id, MimeMessage message, DateTimeOffset now,
        bool discardAfterSend = false)
    {
        var key = Key("labs:" + id);
        Insert(transaction.Connection!, transaction, new SubmissionConfirmation(key, key,
            new ApplicationSubmissionResponse(true, false, null, null), now.AddDays(2),
            Serialize(message, key), "Pending", now, DiscardAfterSend: discardAfterSend));
    }

    private static string Serialize(MimeMessage message, string key)
    {
        message.MessageId = MessageId(key);
        // ToString maps raw MIME bytes to Latin-1. Transfer-encode non-ASCII
        // parts before the worker reads the queued string back as UTF-8.
        message.Prepare(EncodingConstraint.SevenBit);
        return message.ToString();
    }

    internal static void ForgetLabMessages(SqliteTransaction tx, string id)
    {
        using var command = tx.Connection!.CreateCommand();
        command.Transaction = tx;
        command.CommandText = """
            UPDATE SubmissionConfirmations SET Data=json_set(Data, '$.Message', NULL)
            WHERE SubmissionKey IN ($received, $result, $pending, $application);
            """;
        command.Parameters.AddWithValue("$received", Key($"labs:{id}:received"));
        command.Parameters.AddWithValue("$result", Key($"labs:{id}:result"));
        command.Parameters.AddWithValue("$pending", Key($"labs:{id}:pending"));
        command.Parameters.AddWithValue("$application", Key($"labs:{id}:application"));
        command.ExecuteNonQuery();
        // Extra ZIP parts are contiguous. Clear even failed/uncertain copies.
        command.CommandText = """
            UPDATE SubmissionConfirmations SET Data=json_set(Data, '$.Message', NULL)
            WHERE SubmissionKey IN ($received, $pending);
            """;
        for (var part = 2; part <= 37; part++)
        {
            command.Parameters["$received"].Value = Key($"labs:{id}:received:{part}");
            command.Parameters["$pending"].Value = Key($"labs:{id}:pending:{part}");
            if (command.ExecuteNonQuery() == 0) break;
        }
    }

    private static void Insert(SqliteConnection db, SqliteTransaction? transaction, SubmissionConfirmation receipt)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        // Repeated completion cannot change the recipient, response, content or delivery state.
        // Retain the delivery tombstone even after response-cache expiry. Reusing an old
        // submission ID must never reset Sent/Uncertain/Exhausted and resend its receipt.
        command.CommandText = """
            INSERT INTO SubmissionConfirmations (SubmissionKey, State, NextAttemptUtc, Data)
            VALUES ($key, $state, $next, $data)
            ON CONFLICT(SubmissionKey) DO NOTHING;
            """;
        Bind(command, receipt);
        command.ExecuteNonQuery();
    }

    internal SubmissionConfirmation? Get(string submissionId) => GetByKey(Key(submissionId));

    // A status check should never load a private link or a multi-megabyte archive.
    internal string? DeliveryState(string id) => _database.Run(db =>
    {
        using var command = db.CreateCommand();
        command.CommandText = "SELECT State FROM SubmissionConfirmations WHERE SubmissionKey=$key";
        command.Parameters.AddWithValue("$key", Key(id));
        return command.ExecuteScalar() as string;
    });

    internal SubmissionConfirmation? GetByKey(string key) => _database.Run(db =>
    {
        using var command = db.CreateCommand();
        command.CommandText = "SELECT State, Data FROM SubmissionConfirmations WHERE SubmissionKey=$key;";
        command.Parameters.AddWithValue("$key", key);
        return ReadReceipt(command, key);
    });

    internal IReadOnlyList<string> GetDue(DateTimeOffset now) => _database.Run(db =>
    {
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT SubmissionKey FROM SubmissionConfirmations
            WHERE State IN ('Pending', 'Sending') AND NextAttemptUtc <= $now
                AND (LeaseUntilUtc IS NULL OR LeaseUntilUtc <= $now)
            ORDER BY NextAttemptUtc, SubmissionKey LIMIT 25;
            """;
        command.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds());
        using var reader = command.ExecuteReader();
        var keys = new List<string>();
        while (reader.Read()) keys.Add(reader.GetString(0));
        return (IReadOnlyList<string>)keys;
    });

    internal SubmissionConfirmationLease? TryClaim(string key, DateTimeOffset now) => _database.RunDurable(db =>
    {
        using var command = db.CreateCommand();
        var token = Guid.NewGuid().ToString("N");
        command.CommandText = """
            UPDATE SubmissionConfirmations SET LeaseToken=$token, LeaseUntilUtc=$until
            WHERE SubmissionKey=$key AND State IN ('Pending', 'Sending') AND NextAttemptUtc <= $now
                AND (LeaseUntilUtc IS NULL OR LeaseUntilUtc <= $now)
            RETURNING State, Data;
            """;
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$token", token);
        command.Parameters.AddWithValue("$until", now.Add(LeaseDuration).ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds());
        var receipt = ReadReceipt(command, key);
        return receipt is null ? null : new SubmissionConfirmationLease(token, receipt);
    });

    internal void Save(SubmissionConfirmationLease lease, SubmissionConfirmation receipt, DateTimeOffset now, bool release = true)
        => _database.RunDurable(db =>
        {
            using var command = db.CreateCommand();
            command.CommandText = """
                UPDATE SubmissionConfirmations SET State=$state, NextAttemptUtc=$next, Data=$data,
                    LeaseToken=CASE WHEN $release THEN NULL ELSE LeaseToken END,
                    LeaseUntilUtc=CASE WHEN $release THEN NULL ELSE LeaseUntilUtc END
                WHERE SubmissionKey=$key AND LeaseToken=$token AND LeaseUntilUtc > $now;
                """;
            Bind(command, receipt);
            command.Parameters.AddWithValue("$release", release);
            command.Parameters.AddWithValue("$token", lease.Token);
            command.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds());
            if (command.ExecuteNonQuery() != 1)
                throw new InvalidOperationException("Submission confirmation lease expired or changed.");
        });

    private static void Bind(SqliteCommand command, SubmissionConfirmation receipt)
    {
        command.Parameters.AddWithValue("$key", receipt.SubmissionKey);
        command.Parameters.AddWithValue("$state", receipt.State);
        command.Parameters.AddWithValue("$next", receipt.NextAttemptUtc.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$data", JsonSerializer.Serialize(receipt));
    }

    internal static string Key(string id) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(id)));

    internal static string MessageId(string key) => $"lwc-submission-{key}@longevityworldcup.com";

    private static SubmissionConfirmation? ReadReceipt(SqliteCommand command, string key)
    {
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        var receipt = ApplicationRecordJson.Read<SubmissionConfirmation>(reader["Data"]);
        // Do not serve a different applicant's response, or replay an ambiguous send
        // if the saved envelope disagrees with the delivery queue.
        if (receipt.SubmissionKey != key || !receipt.State.Equals(reader["State"]))
            throw new InvalidDataException("Inconsistent submission confirmation record.");
        return receipt;
    }
}

internal sealed record SubmissionConfirmation(string SubmissionKey, string RequestFingerprint,
    ApplicationSubmissionResponse Response, DateTimeOffset ExpiresAtUtc, string? Message,
    string State, DateTimeOffset NextAttemptUtc, int Attempts = 0, string? LastError = null, DateTimeOffset? SentAtUtc = null,
    bool DiscardAfterSend = false);

internal sealed record SubmissionConfirmationLease(string Token, SubmissionConfirmation Receipt);
