using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace LongevityWorldCup.Website.Business;

// All checks and any corrections run inside the same writer transaction as the vote.
internal static class CrowdAgeVoteFilter
{
    private static readonly TimeSpan RapidWindow = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ClusterWindow = TimeSpan.FromMinutes(10);
    private const int Spread = 2;
    internal const string RemovedReceipt = "removed";

    internal static bool Claim(SqliteConnection sqlite, SqliteTransaction transaction,
        CrowdAgeTickets.Voter voter, string slug, string image, DateTime now)
    {
        // All tickets issued to this browser for this portrait share a single ballot.
        // Retain no identifier linking the browser's ballots across portraits.
        var ballot = SHA256.HashData(Encoding.UTF8.GetBytes($"{voter.Browser:N}:{slug}:{image}"));
        using var command = sqlite.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT OR IGNORE INTO CrowdAgeBallots (Ballot)
            SELECT @ballot WHERE NOT EXISTS (SELECT 1 FROM CrowdAgeIgnoredSources WHERE Source=@source);
            """;
        command.Parameters.AddWithValue("@ballot", Convert.ToHexString(ballot));
        command.Parameters.AddWithValue("@source", voter.Source);
        if (command.ExecuteNonQuery() == 0) return false;

        command.CommandText = """
            DELETE FROM CrowdAgeRecentVotes WHERE AtUtc < @oldest;
            INSERT OR IGNORE INTO CrowdAgeIgnoredSources (Source, Reason, SinceUtc)
            SELECT @source, 'rapid', @now WHERE EXISTS (
                SELECT 1 FROM CrowdAgeRecentVotes WHERE Source=@source AND AtUtc >= @rapid
            );
            SELECT 1 FROM CrowdAgeIgnoredSources WHERE Source=@source;
            """;
        command.Parameters.AddWithValue("@now", now.Ticks);
        command.Parameters.AddWithValue("@oldest", (now - ClusterWindow).Ticks);
        command.Parameters.AddWithValue("@rapid", (now - RapidWindow).Ticks);
        return command.ExecuteScalar() is null;
    }

    internal static (string VoteId, HashSet<string> Remove) CheckCluster(
        SqliteConnection sqlite, SqliteTransaction transaction, string source, string slug, string image,
        int? guess, DateTime now, string? receipt)
    {
        var id = Guid.NewGuid().ToString("N");
        using var command = sqlite.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO CrowdAgeRecentVotes (VoteId, Source, AtUtc, Slug, ImageId, Guess, Receipt)
            VALUES (@id, @source, @now, @slug, @image, @guess, @receipt);
            """;
        command.Parameters.AddWithValue("@id", id);
        command.Parameters.AddWithValue("@source", source);
        command.Parameters.AddWithValue("@now", now.Ticks);
        command.Parameters.AddWithValue("@slug", slug);
        command.Parameters.AddWithValue("@image", image);
        command.Parameters.AddWithValue("@guess", (object?)guess ?? DBNull.Value);
        command.Parameters.AddWithValue("@receipt", (object?)receipt ?? DBNull.Value);
        command.ExecuteNonQuery();
        // Implausible guesses count towards speed, never towards a cluster.
        if (guess is not int age) return (id, []);

        command.CommandText = """
            SELECT VoteId, Source, Guess FROM CrowdAgeRecentVotes
            WHERE Slug=@slug AND ImageId=@image AND Guess BETWEEN @guess-@spread AND @guess+@spread;
            """;
        command.Parameters.AddWithValue("@spread", Spread);
        var nearby = new List<(string Id, string Source, int Age)>();
        using (var reader = command.ExecuteReader())
            while (reader.Read()) nearby.Add((reader.GetString(0), reader.GetString(1), reader.GetInt32(2)));

        // Every matching band must contain this guess and span at most two years.
        var remove = new HashSet<string>();
        for (var low = age - Spread; low <= age; low++)
        {
            var band = nearby.Where(v => v.Age >= low && v.Age <= low + Spread).ToArray();
            if (band.Select(v => v.Source).Distinct().Count() >= 3)
                remove.UnionWith(band.Select(v => v.Id));
        }
        if (remove.Count == 0) return (id, remove);

        command.CommandText = """
            INSERT OR IGNORE INTO CrowdAgeIgnoredSources (Source, Reason, SinceUtc)
            SELECT Source, 'cluster', @now FROM CrowdAgeRecentVotes WHERE VoteId=@id;
            UPDATE FormSubmissions SET Result=@removed
            WHERE Id=(SELECT Receipt FROM CrowdAgeRecentVotes WHERE VoteId=@id);
            """;
        command.Parameters.AddWithValue("@removed", RemovedReceipt);
        foreach (var voteId in remove)
        {
            command.Parameters["@id"].Value = voteId;
            command.ExecuteNonQuery();
        }
        return (id, remove);
    }
}
