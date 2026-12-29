using System.Text.Json;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Tools;
using Microsoft.Data.Sqlite;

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

    private long ReadRosterRevision() => _db.Run(sqlite => ReadRosterRevision(sqlite, null));

    private static long ReadRosterRevision(SqliteConnection sqlite, SqliteTransaction? transaction)
    {
        using var command = sqlite.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT Revision FROM RosterRevision WHERE Id = 1";
        return (long)command.ExecuteScalar()!;
    }

    private void NotifyAthletesChanged()
    {
        try
        {
            AthletesChanged?.Invoke();
        }
        catch
        {
            // A failed Badge recalculation must be retried on the next notification.
            lock (_athletesJsonLock)
                _lastRosterRead = null;
            throw;
        }
    }

    private PublicJsonSnapshot? _activeJson;
    private PublicJsonSnapshot? _archivedJson;
    private Func<string, string>? _eventFeedNames;
    private (DateTime Day, Lazy<PublicLeaderboardSnapshot> Board)? _leaderboard;

    PublicLeaderboardSnapshot IAthleteSnapshotProvider.GetPublicLeaderboard(DateTime? asOfUtc) =>
        GetPublicLeaderboard(asOfUtc);

    internal PublicLeaderboardSnapshot GetPublicLeaderboard(DateTime? asOfUtc = null)
    {
        var day = (asOfUtc ?? _clock.GetUtcNow().UtcDateTime).Date;
        Lazy<PublicLeaderboardSnapshot> board;
        lock (_athletesJsonLock)
            board = PublishedLeaderboardLocked(day);
        return board.Value;
    }

    (string ETag, PublicLeaderboardSnapshot? Board) IAthleteSnapshotProvider.GetLeaderboardIfChanged(
        DateTime day, string? knownETag)
    {
        string tag;
        Lazy<PublicLeaderboardSnapshot> board;
        lock (_athletesJsonLock)
        {
            tag = GetAthletesJson().ETag;
            if (tag == knownETag) return (tag, null);
            board = PublishedLeaderboardLocked(day.Date);
        }
        return (tag, board.Value);
    }

    private Lazy<PublicLeaderboardSnapshot> PublishedLeaderboardLocked(DateTime day)
    {
        if (_leaderboard is { } current && current.Day == day) return current.Board;

        // Capture both lists together. Score once outside the lock, even
        // when several requests arrive just after a reload or midnight.
        var (active, archived) = GetRosterSnapshot();
        var board = new Lazy<PublicLeaderboardSnapshot>(() => new(active, day, archived));
        _leaderboard = (day, board);
        return board;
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

    // Match a confirmed canonical name, or check a pending portrait without
    // transmitting the applicant's name. Never publish a partial directory as the roster.
    internal PublicJsonSnapshot GetSelectedAthlete(string? name, string? portrait)
    {
        JsonArray result = [];
        lock (_athletesJsonLock)
        {
            var profiles = _athletes.OfType<JsonObject>();
            var matches = profiles.Where(a => portrait is not null
                ? a["ProfileImageId"]?.GetValue<string>() == portrait
                : a["Name"]?.GetValue<string>() == name).Take(2).ToArray();
            if (matches is [var match] && match["Disqualification"] is null &&
                (portrait is null || profiles.Count(a => a["Name"]?.GetValue<string>() == match["Name"]?.GetValue<string>()) == 1))
                result.Add(match.DeepClone());
        }
        return BrowserSnapshot(result);
    }

    internal (AthleteMediaStory[] Stories, IReadOnlySet<string> Active) GetMediaForAnnouncements()
    {
        Dictionary<string, AthleteStories> stories;
        IReadOnlySet<string> active;
        lock (_athletesJsonLock)
        {
            stories = _stories;
            active = ReadSlugs(_athletes);
        }

        return (MediaStories(stories).ToArray(), active);
    }

    // Use the same catalog as the profile rings. Panels appear in several collections.
    private static IEnumerable<AthleteMediaStory> MediaStories(Dictionary<string, AthleteStories> stories) =>
        stories.Values.SelectMany(collection => collection.Items)
            .DistinctBy(item => item.GetProperty("id").GetString())
            .Select(item => item.Deserialize<AthleteMediaStory>(JsonSerializerOptions.Web)!);

    internal object? GetPlayComparison(string name)
    {
        Lazy<PublicLeaderboardSnapshot> snapshot;
        Dictionary<string, AthleteStories> stories;
        lock (_athletesJsonLock)
        {
            snapshot = PublishedLeaderboardLocked(_clock.GetUtcNow().UtcDateTime.Date);
            stories = _stories;
        }
        var board = snapshot.Value;
        var matches = board.Athletes.Where(a => a.Stats.Name == name).Take(2).ToArray();
        return matches is [var athlete] ? PlayProfile.Comparison(board, athlete, stories) : null;
    }

    internal PublicJsonSnapshot GetAthletesJson(bool archived = false)
    {
        lock (_athletesJsonLock)
        {
            if (archived) return _archivedJson ??= BrowserSnapshot(_archivedProfiles);
            return _activeJson ??= BrowserSnapshot(_athletes);
        }
    }

    private static PublicJsonSnapshot BrowserSnapshot(JsonArray profiles) =>
        PublicJsonSnapshot.FromList(profiles.Select(WithReportDays).ToArray());

    // The browser cannot infer the culture of an older report. Send the day
    // used for ranking without changing the records used for result history.
    private static JsonNode? WithReportDays(JsonNode? profile)
    {
        if (profile?["Biomarkers"] is not JsonArray draws) return profile;
        JsonNode? copy = null;
        for (var i = 0; i < draws.Count; i++)
        {
            if (draws[i] is not JsonObject draw || BiomarkerDraws.DateKey(draw["Date"]) is not { } day ||
                draw["Date"]!.GetValue<string>() == day) continue;

            copy ??= profile.DeepClone();
            copy["Biomarkers"]![i]!["Date"] = day;
        }
        return copy ?? profile;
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
                _eventFeedNames = null;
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
