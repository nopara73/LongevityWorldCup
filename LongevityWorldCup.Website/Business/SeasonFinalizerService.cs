using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Tools;
using Microsoft.Data.Sqlite;

namespace LongevityWorldCup.Website.Business;

public sealed record SeasonFinalizationResult(
    bool IsDue,
    bool AlreadyFinalized,
    int SeasonId,
    DateTime SeasonClosesAtUtc,
    string ClockId,
    int ComputedResultsCount);

public sealed record SeasonFinalResultRow(
    string AthleteSlug,
    int SeasonId,
    int Place,
    string ClockId,
    double AgeDiff);

public sealed class SeasonFinalizerService
{
    private readonly AthleteDataService _athletes;
    private readonly EventDataService _events;
    private readonly DatabaseManager _db;

    private const int SeasonIdConst = 2026;
    // Keep the same UTC cutoff after January 15 as the previous season.
    private static readonly DateTime SeasonClosesAtUtcConst = new(SeasonIdConst + 1, 1, 16, 7, 41, 50, DateTimeKind.Utc);
    internal static int SeasonYear => SeasonIdConst;
    internal static DateTime ClosesAtUtc => SeasonClosesAtUtcConst;
    private const string ClockIdConst = "BortzAge";

    public SeasonFinalizerService(AthleteDataService athletes, EventDataService events, DatabaseManager db)
    {
        _athletes = athletes ?? throw new ArgumentNullException(nameof(athletes));
        _events = events ?? throw new ArgumentNullException(nameof(events));
        _db = db ?? throw new ArgumentNullException(nameof(db));

        EnsureSeasonFinalResultsTable();
    }

    public SeasonFinalizationResult TryFinalizeActiveSeason(DateTime nowUtc)
    {
        nowUtc = EnsureUtc(nowUtc);

        if (nowUtc < SeasonClosesAtUtcConst)
            return new SeasonFinalizationResult(false, false, SeasonIdConst, SeasonClosesAtUtcConst, ClockIdConst, 0);

        var hasResults = _events.HasAnySeasonFinalResults(SeasonIdConst);
        var hasConclusion = _events.HasCustomEventWithTitle(BuildSeasonConcludedTitle());
        if (hasResults && hasConclusion)
            return new(true, true, SeasonIdConst, SeasonClosesAtUtcConst, ClockIdConst, 0);

        // Freeze the whole Ultimate League before publishing any part of it.
        // A restart between these writes must never rank a later roster.
        var rows = ReadFinalResults(SeasonIdConst);
        var computed = 0;
        if (rows.Count == 0)
        {
            if (hasResults || hasConclusion)
                throw new InvalidOperationException("Published season results are missing their saved standings.");

            rows = ReadProvisionalStandings() ?? ReconstructStandings();
            if (rows.Count == 0)
                return new(true, false, SeasonIdConst, SeasonClosesAtUtcConst, ClockIdConst, 0);

            PersistSeasonFinalResults(nowUtc, rows);
            computed = rows.Count;
        }

        if (!hasResults)
            _events.UpsertSeasonFinalResults(SeasonIdConst, SeasonClosesAtUtcConst, rows);
        if (!hasConclusion)
            CreateSeasonConcludedCustomEvent(nowUtc, rows);

        return new(true, false, SeasonIdConst, SeasonClosesAtUtcConst, ClockIdConst, computed);
    }

    // A result Event records the first acceptance of a test date. A later
    // same-date update can change its score without producing another Event.
    // Keep only the last published standings before close, never raw panels.
    internal static void SaveProvisionalStandings(SqliteConnection sqlite, SqliteTransaction tx,
        List<SeasonFinalResultRow> rows)
    {
        using var cmd = sqlite.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO ProvisionalSeasonStandings (SeasonId, ClosesAtUtc, Standings)
            VALUES ($season, $close, $rows)
            ON CONFLICT (SeasonId) DO UPDATE SET ClosesAtUtc = excluded.ClosesAtUtc, Standings = excluded.Standings
            WHERE ClosesAtUtc <> excluded.ClosesAtUtc OR Standings <> excluded.Standings;
            """;
        cmd.Parameters.AddWithValue("$season", SeasonIdConst);
        cmd.Parameters.AddWithValue("$close", SeasonClosesAtUtcConst.ToString("O", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$rows", JsonSerializer.Serialize(rows));
        cmd.ExecuteNonQuery();
    }

    private List<SeasonFinalResultRow>? ReadProvisionalStandings() =>
        _db.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = "SELECT Standings FROM ProvisionalSeasonStandings WHERE SeasonId=$season AND ClosesAtUtc=$close;";
            cmd.Parameters.AddWithValue("$season", SeasonIdConst);
            cmd.Parameters.AddWithValue("$close", SeasonClosesAtUtcConst.ToString("O", CultureInfo.InvariantCulture));
            if (cmd.ExecuteScalar() is not string json) return null;
            return JsonSerializer.Deserialize<List<SeasonFinalResultRow>>(json)
                ?? throw new InvalidDataException("Invalid provisional season standings.");
        });

    private List<SeasonFinalResultRow> ReconstructStandings()
    {
        // A database first upgraded after close may have no pre-close snapshot.
        // Read acceptance Events after the roster so a concurrent reload cannot
        // introduce results newer than the list of excluded dates.
        var roster = _athletes.GetAthletesJoinedData();
        var lateResults = _events.GetEvents(EventType.TestResultAccepted, fromUtc: SeasonClosesAtUtcConst);
        return BuildRows(roster, lateResults);
    }

    private void EnsureSeasonFinalResultsTable()
    {
        _db.Run(sqlite =>
        {
            using (var cmd = sqlite.CreateCommand())
            {
                cmd.CommandText = @"
CREATE TABLE IF NOT EXISTS SeasonFinalResults(
    SeasonId INTEGER NOT NULL,
    ClockId TEXT NOT NULL,
    AthleteSlug TEXT NOT NULL,
    Place INTEGER NOT NULL,
    AgeDiff REAL NOT NULL,
    SeasonClosesAtUtc TEXT NOT NULL,
    FinalizedAtUtc TEXT NOT NULL,
    PRIMARY KEY (SeasonId, ClockId, AthleteSlug)
);";
                cmd.ExecuteNonQuery();
            }

            using (var cmd = sqlite.CreateCommand())
            {
                cmd.CommandText = "CREATE INDEX IF NOT EXISTS IX_SeasonFinalResults_Season_Clock_Place ON SeasonFinalResults(SeasonId, ClockId, Place);";
                cmd.ExecuteNonQuery();
            }
        });
    }

    internal List<SeasonFinalResultRow> ReadFinalResults(int seasonId) =>
        _db.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = """
                SELECT AthleteSlug, Place, ClockId, AgeDiff FROM SeasonFinalResults
                WHERE SeasonId = $seasonId ORDER BY Place;
                """;
            cmd.Parameters.AddWithValue("$seasonId", seasonId);
            using var reader = cmd.ExecuteReader();
            var rows = new List<SeasonFinalResultRow>();
            while (reader.Read())
                rows.Add(new(reader.GetString(0), seasonId, reader.GetInt32(1), reader.GetString(2), reader.GetDouble(3)));
            return rows;
        });

    private void PersistSeasonFinalResults(DateTime nowUtc, List<SeasonFinalResultRow> rows)
    {
        var closesAtUtc = SeasonClosesAtUtcConst.ToString("O", CultureInfo.InvariantCulture);
        var finalizedAtUtc = nowUtc.ToString("O", CultureInfo.InvariantCulture);

        _db.Run(sqlite =>
        {
            using var tx = sqlite.BeginTransaction();

            using var cmd = sqlite.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO SeasonFinalResults (SeasonId, ClockId, AthleteSlug, Place, AgeDiff, SeasonClosesAtUtc, FinalizedAtUtc) VALUES ($seasonId, $clockId, $athleteSlug, $place, $ageDiff, $seasonClosesAtUtc, $finalizedAtUtc);";

            var pSeasonId = cmd.Parameters.AddWithValue("$seasonId", 0);
            var pClockId = cmd.Parameters.AddWithValue("$clockId", "");
            var pAthleteSlug = cmd.Parameters.AddWithValue("$athleteSlug", "");
            var pPlace = cmd.Parameters.AddWithValue("$place", 0);
            var pAgeDiff = cmd.Parameters.AddWithValue("$ageDiff", 0d);
            var pSeasonClosesAtUtc = cmd.Parameters.AddWithValue("$seasonClosesAtUtc", closesAtUtc);
            var pFinalizedAtUtc = cmd.Parameters.AddWithValue("$finalizedAtUtc", finalizedAtUtc);

            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];

                pSeasonId.Value = r.SeasonId;
                pClockId.Value = r.ClockId;
                pAthleteSlug.Value = r.AthleteSlug;
                pPlace.Value = r.Place;
                pAgeDiff.Value = r.AgeDiff;

                cmd.ExecuteNonQuery();
            }

            cmd.Parameters.Clear();
            cmd.CommandText = "DELETE FROM ProvisionalSeasonStandings WHERE SeasonId=$season;";
            cmd.Parameters.AddWithValue("$season", SeasonIdConst);
            cmd.ExecuteNonQuery();
            tx.Commit();
        });
    }

    private void CreateSeasonConcludedCustomEvent(DateTime nowUtc, List<SeasonFinalResultRow> rows)
    {
        var seasonTwoDigits = (SeasonIdConst % 100).ToString("00", CultureInfo.InvariantCulture);

        var titleRaw = BuildSeasonConcludedTitle();

        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"LWC{seasonTwoDigits} has officially concluded. Thank you to all participants and contributors who engaged with the competition throughout the year.");
        sb.AppendLine();
        sb.AppendLine("[strong](Top 3 Final Rankings:)");
        sb.AppendLine();

        foreach (var r in rows.Take(3))
        {
            var profile = _athletes.GetAthleteSnapshot(r.AthleteSlug);
            var name = profile?["DisplayName"]?.GetValue<string>() ?? profile?["Name"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(name)) name = r.AthleteSlug;

            var years = r.AgeDiff;
            if (double.IsNaN(years) || double.IsInfinity(years)) years = 0;
            var change = years > 0 ? "older" : "reduced";
            years = Math.Abs(years);

            var yearsReduced = Math.Round(years, 1, MidpointRounding.AwayFromZero).ToString("0.0", CultureInfo.InvariantCulture);

            sb.AppendLine($"{r.Place}. [bold]({name}) — {yearsReduced} years {change}");
        }

        sb.AppendLine();
        sb.AppendLine($"Final rankings and achievements are now locked for the {SeasonIdConst} season. The leaderboard reflects the complete results from this year's competition. Ceremony, prizes, and related activities for the {SeasonIdConst} competition are still to be completed.");
        sb.AppendLine();
        sb.AppendLine($"We're now also preparing for the {SeasonIdConst + 1} season. Details about registration and any rule updates will be announced when ready.");

        var contentRaw = sb.ToString().TrimEnd();

        _events.CreateCustomEvent(titleRaw: titleRaw, contentRaw: contentRaw, occurredAtUtc: nowUtc, relevance: 15d,
            deliveryTargets: new CustomEventDeliveryTargets(SendToWebpage: true, SendToSlack: false,
                SendToX: false, SendToThreads: false, SendToFacebook: false));
    }

    private static string BuildSeasonConcludedTitle() => $"{SeasonIdConst} Season Concluded";

    internal static List<SeasonFinalResultRow> BuildRows(
        IEnumerable<(JsonObject Athlete, DateTime JoinedAt)> roster, IReadOnlyList<EventItem> lateResults,
        IReadOnlyDictionary<string, PhenoStatsCalculator.Result>? liveScores = null)
    {
        var late = new HashSet<(string Slug, DateTime Date)>();
        foreach (var item in lateResults)
            if (EventHelpers.TryExtractSlug(item.Text, out var slug) && EventHelpers.TryExtractResultDate(item.Text, out var date))
                late.Add((slug, date));

        var candidates = new List<CompetitionRankCandidate>();
        foreach (var (athlete, joinedAt) in roster)
        {
            if (joinedAt >= SeasonClosesAtUtcConst || athlete["Biomarkers"] is not JsonArray panels) continue;
            var slug = athlete["AthleteSlug"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(slug)) continue;

            // December draws accepted in January count. Leave the live roster
            // untouched when a panel has to be excluded from the season.
            JsonObject? filtered = null;
            for (var i = panels.Count - 1; i >= 0; i--)
                if (panels[i] is not JsonObject panel || PhenoStatsCalculator.ReadTestDateUtc(panel) is not { } date ||
                    date >= SeasonClosesAtUtcConst || late.Contains((slug, date)))
                {
                    filtered ??= (JsonObject)athlete.DeepClone();
                    filtered["Biomarkers"]!.AsArray().RemoveAt(i);
                }

            // If the best live bortz draw is eligible, it is also the best
            // seasonal draw. Only rescore when the eligible set can differ.
            var stats = liveScores?.GetValueOrDefault(slug);
            if (filtered is not null || stats is null || stats.BortzRankResult is { DateUtc.Year: not SeasonIdConst })
                stats = PhenoStatsCalculator.Compute(filtered ?? athlete, SeasonClosesAtUtcConst, bortzSeasonYear: SeasonIdConst);
            var ranked = stats.BortzRankResult ?? stats.PhenoRankResult;
            if (stats.DobUtc is not { } dob || ranked is null || !double.IsFinite(ranked.AgeReduction)) continue;
            candidates.Add(new(slug, stats.Name, stats.BortzRankResult is not null, ranked.AgeReduction, dob));
        }

        return CompetitionRanking.SortByCompetitionRules(candidates)
            .Select((candidate, i) => new SeasonFinalResultRow(candidate.Slug, SeasonIdConst, i + 1,
                candidate.HasBortz ? ClockIdConst : "PhenoAge", Math.Round(candidate.EffectiveReduction, 2)))
            .ToList();
    }

    private static DateTime EnsureUtc(DateTime dt) =>
        dt.Kind == DateTimeKind.Utc ? dt : DateTime.SpecifyKind(dt, DateTimeKind.Utc);
}
