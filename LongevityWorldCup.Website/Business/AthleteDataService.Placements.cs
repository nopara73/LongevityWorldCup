using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace LongevityWorldCup.Website.Business;

// These indices are part of the stored Athletes.Placements format.
public enum PlacementPeriod
{
    Daily = 0,
    Weekly = 1,
    Monthly = 2,
    Yearly = 3
}

public partial class AthleteDataService
{
    private const int PlacementPeriodCount = (int)PlacementPeriod.Yearly + 1;

    public int?[] GetPlacements(string athleteSlug)
    {
        return _db.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = "SELECT Placements FROM Athletes WHERE Key=@k";
            cmd.Parameters.AddWithValue("@k", athleteSlug);
            return ParsePlacements(cmd.ExecuteScalar() as string);
        });
    }

    private static int?[] ParsePlacements(string? json)
    {
        try
        {
            var placements = json is null ? null : JsonSerializer.Deserialize<int?[]>(json);
            Array.Resize(ref placements, PlacementPeriodCount);
            return placements;
        }
        catch (JsonException)
        {
            return new int?[PlacementPeriodCount];
        }
    }

    internal async ValueTask<int> RecordPlacementsAsync(PlacementPeriod period, CancellationToken cancellationToken)
    {
        using var operation = _reloadOperations.Enter();
        await _reloadLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var ranks = BuildRankMap(GetRankingsOrder());
            if (ranks.Count == 0) return 0;

            var stored = _db.Run(sqlite => SavePlacements(sqlite, ranks, period, cancellationToken));
            PublishPlacements(stored);
            PushAthleteDirectoryToEvents();
            return ranks.Count;
        }
        finally
        {
            _reloadLock.Release();
        }
    }

    private static Dictionary<string, int?[]> SavePlacements(SqliteConnection sqlite,
        IReadOnlyDictionary<string, int> ranks, PlacementPeriod period, CancellationToken cancellationToken)
    {
        // Periods can coincide at midnight. Read the other slots inside the same transaction as the write.
        using var transaction = sqlite.BeginTransaction();
        var placements = ReadStoredPlacements(sqlite, transaction);
        using var update = sqlite.CreateCommand();
        update.Transaction = transaction;
        update.CommandText = "UPDATE Athletes SET Placements=@placements WHERE Key=@slug";
        var historyParameter = update.Parameters.Add("@placements", SqliteType.Text);
        var slugParameter = update.Parameters.Add("@slug", SqliteType.Text);

        foreach (var (slug, rank) in ranks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var history = placements[slug];
            if (history[(int)period] == rank) continue;

            history[(int)period] = rank;
            historyParameter.Value = JsonSerializer.Serialize(history);
            slugParameter.Value = slug;
            update.ExecuteNonQuery();
        }

        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
        return placements;
    }

    private static Dictionary<string, int?[]> ReadStoredPlacements(SqliteConnection sqlite, SqliteTransaction? transaction)
    {
        using var command = sqlite.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT Key, Placements FROM Athletes";
        using var reader = command.ExecuteReader();
        var stored = new Dictionary<string, int?[]>(StringComparer.Ordinal);
        while (reader.Read())
        {
            if (reader.GetValue(0) is string slug)
                stored.Add(slug, ParsePlacements(reader.GetValue(1) as string));
        }
        return stored;
    }

    private void HydratePlacementsIntoAthletesJson() =>
        PublishPlacements(_db.Run(sqlite => ReadStoredPlacements(sqlite, transaction: null)));

    private void PublishPlacements(IReadOnlyDictionary<string, int?[]> stored)
    {
        lock (_athletesJsonLock)
        {
            foreach (var athlete in _athletes.OfType<JsonObject>())
            {
                var slug = athlete["AthleteSlug"]!.GetValue<string>();
                var history = stored.GetValueOrDefault(slug) ?? new int?[PlacementPeriodCount];
                athlete["Placements"] = JsonSerializer.SerializeToNode(history);
            }
        }
    }
}
