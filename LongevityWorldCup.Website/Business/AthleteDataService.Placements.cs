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

    private sealed class PlacementChanges
    {
        private readonly ScoredRoster _current;
        private readonly IReadOnlySet<string> _newcomers;
        private readonly Dictionary<int, string> _previousHolders = new();
        public IReadOnlyDictionary<string, int?> Previous { get; }

        public PlacementChanges(ScoredRoster current, IReadOnlyDictionary<string, int?> previous, IReadOnlySet<string> newcomers)
        {
            _current = current;
            Previous = previous;
            _newcomers = newcomers;
            foreach (var (slug, place) in previous)
                if (place is >= 1) _previousHolders[place.Value] = slug;
        }

        public IEnumerable<(string Slug, DateTime JoinedAtUtc, int? Rank, string? ReplacedSlug)> Joins(
            IReadOnlyDictionary<string, DateTime> joinDates)
        {
            foreach (var slug in _newcomers)
            {
                var joinedAtUtc = joinDates[slug];
                if (_current.Ranks.TryGetValue(slug, out var rank))
                    yield return (slug, joinedAtUtc, rank, ReplacedAthlete(slug, rank));
                else
                    yield return (slug, joinedAtUtc, null, null);
            }
        }

        public List<(string Slug, DateTime OccurredAtUtc, int Rank, string? ReplacedSlug)> Climbs(
            IReadOnlySet<string> changed, DateTime nowUtc)
        {
            var climbs = new List<(string, DateTime, int, string?)>();
            foreach (var slug in changed)
            {
                // A first result or a passive shift cannot be a climb.
                if (_newcomers.Contains(slug) || !_current.Ranks.TryGetValue(slug, out var rank) ||
                    Previous.GetValueOrDefault(slug) is not int previous || rank >= previous) continue;
                climbs.Add((slug, nowUtc, rank, ReplacedAthlete(slug, rank)));
            }
            return climbs;
        }

        private string? ReplacedAthlete(string slug, int rank)
        {
            if (_previousHolders.TryGetValue(rank, out var holder) && !string.Equals(holder, slug, StringComparison.OrdinalIgnoreCase))
                return holder;

            // A gap in the saved placements can still have a displaced athlete below it.
            string? displaced = null;
            var closest = int.MaxValue;
            foreach (var (other, place) in Previous)
            {
                if (place is not int oldRank || oldRank < rank || oldRank >= closest ||
                    string.Equals(other, slug, StringComparison.OrdinalIgnoreCase)) continue;
                if (_current.Ranks.TryGetValue(other, out var now) && now <= oldRank) continue;

                closest = oldRank;
                displaced = other;
            }
            if (displaced is not null || rank >= _current.Order.Length) return displaced;

            // Otherwise use the next row. Two newcomers cannot displace one another.
            var next = _current.Order[rank].Slug;
            return _newcomers.Contains(slug) && _newcomers.Contains(next) ? null : next;
        }
    }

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
            var standings = new ScoredRoster(GetAthletesSnapshot(), DateTime.UtcNow);
            var ranks = standings.Ranks;
            if (ranks.Count == 0) return 0;

            var stored = _db.Run(sqlite => SavePlacements(sqlite, ranks, period, cancellationToken));
            PublishPlacements(stored);
            PushAthleteDirectoryToEvents(standings);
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
