using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

public partial class AthleteDataService
{
    // A date boundary changes ages. A newcomer can also leave the 30-day
    // window during the day, even when the database revision stays the same.
    private sealed record RosterRead(long Revision, DateTime AsOfUtc, DateTime OldestNewcomerUtc)
    {
        internal bool IsCurrent(long revision, DateTime nowUtc) =>
            revision == Revision && nowUtc >= AsOfUtc && nowUtc.Date == AsOfUtc.Date &&
            nowUtc - NewAthleteWindow <= OldestNewcomerUtc;
    }

    private volatile RosterRead? _lastRosterRead;

    private long ReadRosterRevision() => _db.Run(sqlite =>
    {
        using var command = sqlite.CreateCommand();
        command.CommandText = "SELECT Revision FROM RosterRevision WHERE Id = 1";
        return (long)command.ExecuteScalar()!;
    });

    private void NotifyAthletesChanged()
    {
        try
        {
            AthletesChanged?.Invoke();
        }
        catch
        {
            // A failed Badge recalculation must be retried on the next notification.
            _lastRosterRead = null;
            throw;
        }
    }

    // The API body and its validator always come from the same publication.
    // Keep this encoding confined to application/json, matching the MVC formatter.
    internal sealed class AthleteJson
    {
        private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        internal AthleteJson(JsonArray athletes)
        {
            Content = JsonSerializer.SerializeToUtf8Bytes(athletes, Options);
            ETag = PublicGetCacheHeaders.BuildWeakContentETag(Content);
        }

        internal byte[] Content { get; }
        internal string ETag { get; }
    }

    private AthleteJson? _activeJson;
    private AthleteJson? _archivedJson;
    private (DateTime Day, Lazy<PublicLeaderboardSnapshot> Board)? _leaderboard;

    PublicLeaderboardSnapshot IAthleteSnapshotProvider.GetPublicLeaderboard(DateTime day) =>
        GetPublicLeaderboard(day);

    internal PublicLeaderboardSnapshot GetPublicLeaderboard(DateTime day)
    {
        day = day.Date;
        Lazy<PublicLeaderboardSnapshot> board;
        lock (_athletesJsonLock)
        {
            if (_leaderboard is { } current && current.Day == day)
            {
                board = current.Board;
            }
            else
            {
                // Capture both lists together. Score once outside the lock, even
                // when several requests arrive just after a reload or midnight.
                board = CaptureLeaderboard(day);
                _leaderboard = (day, board);
            }
        }
        return board.Value;
    }

    private Lazy<PublicLeaderboardSnapshot> CaptureLeaderboard(DateTime day)
    {
        var (active, archived) = GetRosterSnapshot();
        return new(() => new PublicLeaderboardSnapshot(active, day, archived));
    }

    internal (JsonArray Active, JsonArray Archived) GetRosterSnapshot()
    {
        lock (_athletesJsonLock)
            return (GetAthletesSnapshot(), GetArchivedProfiles());
    }

    (string ETag, JsonArray? Rows) IAthleteSnapshotProvider.GetAthletesIfChanged(string? knownETag)
    {
        // Read the validator and its source together. A concurrent update must
        // never publish fresh standings under the previous validator.
        lock (_athletesJsonLock)
        {
            var tag = GetAthletesJson().ETag;
            return (tag, tag == knownETag ? null : GetAthletesSnapshot());
        }
    }

    internal AthleteJson GetAthletesJson(bool archived = false)
    {
        lock (_athletesJsonLock)
        {
            if (archived) return _archivedJson ??= new(_archivedProfiles);
            return _activeJson ??= new(_athletes);
        }
    }

    // All mutations, including thumbnail repairs and placement updates that do
    // not raise AthletesChanged, must retire cached bodies before releasing the lock.
    private void ChangeRoster(Action change)
    {
        lock (_athletesJsonLock)
        {
            try
            {
                change();
            }
            finally
            {
                _activeJson = null;
                _archivedJson = null;
                _leaderboard = null;
            }
        }
    }

    private void ReplaceRoster((JsonArray Active, JsonArray Archived) roster)
    {
        _lastRosterRead = null;
        ChangeRoster(() => (_athletes, _archivedProfiles) = roster);
    }
}
