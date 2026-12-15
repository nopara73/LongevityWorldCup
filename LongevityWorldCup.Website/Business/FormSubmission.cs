using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace LongevityWorldCup.Website.Business;

internal sealed class FormSubmissionConflictException()
    : InvalidOperationException("This submission ID has already been used for different input.");

// Store only the fingerprint and the small result needed to acknowledge a browser retry.
// Votes and queue entries commit their receipt in the same transaction as the write.
internal sealed record FormSubmission(string Key, string RequestHash)
{
    public static FormSubmission? Create(string action, Guid? id, object input)
        => id is null ? null : new($"{action}:{id:N}",
            Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(input))));

    public static void Initialize(SqliteConnection sqlite)
    {
        using var command = sqlite.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS FormSubmissions (
                Id TEXT PRIMARY KEY,
                RequestHash TEXT NOT NULL,
                Result TEXT NOT NULL,
                CompletedAt INTEGER NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_FormSubmissions_CompletedAt ON FormSubmissions(CompletedAt);
            """;
        command.ExecuteNonQuery();
    }

    public string? Read(SqliteConnection sqlite, SqliteTransaction? transaction = null)
    {
        using var command = sqlite.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT RequestHash, Result FROM FormSubmissions WHERE Id = @id";
        command.Parameters.AddWithValue("@id", Key);
        using var row = command.ExecuteReader();
        if (!row.Read()) return null;
        if (row.GetString(0) != RequestHash) throw new FormSubmissionConflictException();
        return row.GetString(1);
    }

    public void Complete(SqliteConnection sqlite, SqliteTransaction? transaction, string result)
    {
        using var command = sqlite.CreateCommand();
        command.Transaction = transaction;
        // Keep receipts beyond the browser's 24-hour retry window.
        command.CommandText = """
            DELETE FROM FormSubmissions WHERE CompletedAt < unixepoch('now', '-2 days');
            INSERT INTO FormSubmissions (Id, RequestHash, Result, CompletedAt) VALUES (@id, @hash, @result, unixepoch());
            """;
        command.Parameters.AddWithValue("@id", Key);
        command.Parameters.AddWithValue("@hash", RequestHash);
        command.Parameters.AddWithValue("@result", result);
        command.ExecuteNonQuery();
    }
}
