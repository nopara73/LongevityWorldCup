using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using LongevityWorldCup.Website.Tools;
using System.Text.Json;
using System.Security.Cryptography;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.Processing;

namespace LongevityWorldCup.Website.Business;

public interface IAthleteSnapshotProvider
{
    JsonArray GetAthletesSnapshot();

    JsonObject? GetAthleteSnapshot(string slug) => AthleteDataService.FindAthleteBySlug(GetAthletesSnapshot(), slug);

    JsonArray GetArchivedProfiles() => [];

    JsonObject? GetArchivedProfile(string slug) => AthleteDataService.FindAthleteBySlug(GetArchivedProfiles(), slug);
}

public sealed record CrowdAgeLeaderboardEntry(
    string Slug,
    string Name,
    int Rank,
    double CrowdAge,
    double CrowdAgeDifference,
    int CrowdCount);

public sealed record BiologicalAgeLeaderboardEntry(
    string Slug,
    string Name,
    string Clock,
    int Rank,
    double BiologicalAge,
    double AgeReduction);

public partial class AthleteDataService : IAthleteSnapshotProvider, IDisposable
{
    private static readonly Regex IsoDateLike = new(@"^\d{4}-\d{1,2}-\d{1,2}$", RegexOptions.Compiled);
    private static readonly HashSet<string> ProfileImageExtensions =
        new([".webp", ".png", ".jpg", ".jpeg"], StringComparer.OrdinalIgnoreCase);
    internal static readonly IReadOnlyList<int> AthleteCountMilestoneThresholds =
    [
        10,
        42, 69, 100, 123,
        200, 222, 250, 256, 300, 404, 500, 666, 777, 888, 999,
        1000, 1024, 1234, 1337, 1500, 1618,
        2000, 2048, 2222, 2500, 3000, 3141, 3333, 4000, 4444,
        5000, 5555, 6969, 7500, 8008, 8888, 9001, 9999, 10000,
        11111, 12345, 22222, 54321
    ];
    private readonly DateTime _serviceStartUtc = DateTime.UtcNow;
    private static readonly TimeSpan NewAthleteWindow = TimeSpan.FromDays(30);
    private static readonly ProfileThumbnail[] ProfileThumbnails =
    [
        new("ProfilePicThumb", "_thumb_sm", Size: 96, Quality: 70),
        new("ProfilePicLeaderboardThumb", "_thumb_md", Size: 320, Quality: 84)
    ];
    private const int CrowdAgeLeaderboardMinimumGuessCount = 100;
    private static readonly TimeSpan GeneratedProfileAssetRetention = TimeSpan.FromDays(7);
    private const string ProfileImageIdProperty = "ProfileImageId";
    private const string LegacyWithoutProfileImageId = "legacy-without-profile-image";

    private JsonArray _athletes = []; // Initialize to avoid nullability issue
    private JsonArray _archivedProfiles = [];
    private readonly CompetitionRuling[] _rulings;
    internal IReadOnlyList<CompetitionRuling> Rulings => _rulings;

    public JsonArray Athletes => GetAthletesSnapshot();

    public IReadOnlySet<string> GetActiveAthleteSlugs()
    {
        lock (_athletesJsonLock)
        {
            return _athletes
                .OfType<JsonObject>()
                .Select(a => a["AthleteSlug"]?.GetValue<string>())
                .Where(slug => !string.IsNullOrWhiteSpace(slug))
                .ToHashSet(StringComparer.OrdinalIgnoreCase)!;
        }
    }

    private readonly IWebHostEnvironment _env;
    private readonly EventDataService _eventDataService;
    private readonly FileSystemWatcher _athleteWatcher;
    private readonly SemaphoreSlim _reloadLock = new(1, 1);
    private readonly DrainableOperationLifetime _reloadOperations = new(nameof(AthleteDataService));
    private readonly CancellationTokenSource _reloadWorkerCts = new();
    private readonly SemaphoreSlim _reloadSignal = new(0, 1);
    private readonly Task _reloadWorkerTask;
    private readonly ILogger<AthleteDataService>? _logger;
    private int _disposed;
    private int _startingWatcher;
    private static readonly TimeSpan _debounceInterval = TimeSpan.FromMilliseconds(100);

    private const string DatabaseFileName = "LongevityWorldCup.db";

    private readonly DatabaseManager _db;
    private readonly AthleteDataCorrections _corrections;

    private readonly string _profileThumbDir;
    private readonly string _publishedProfileDir;
    // single-column biomarker/test signature to detect new/changed test submissions
    private const string TestSigColumn = "TestSig";
    private const string HadBortzColumn = "HadBortz";
    private const string LastLowestPhenoAgeColumn = "LastLowestPhenoAge";
    private const string LastLowestBortzAgeColumn = "LastLowestBortzAge";
    private const string LastLowestPhenoAgeDateColumn = "LastLowestPhenoAgeDate";
    private const string LastLowestBortzAgeDateColumn = "LastLowestBortzAgeDate";
    private const string CrowdAgeProfileImageIdColumn = "CrowdAgeProfileImageId";
    private const string CrowdAgeTop10PlacementColumn = "CrowdAgeTop10Placement";
    private const string PhenoImprovementTop10PlacementColumn = "PhenoImprovementTop10Placement";
    private const string BortzImprovementTop10PlacementColumn = "BortzImprovementTop10Placement";

    // NEW: notify listeners (e.g., BadgeDataService) after reloads
    public event Action? AthletesChanged;

    private readonly object _athletesJsonLock = new();

    public AthleteDataService(
        IWebHostEnvironment env,
        EventDataService eventDataService,
        DatabaseManager db,
        ILogger<AthleteDataService>? logger = null,
        AthleteDataCorrections? corrections = null,
        IEnumerable<CompetitionRuling>? rulings = null)
    {
        _env = env;
        _eventDataService = eventDataService;
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _corrections = corrections ?? new AthleteDataCorrections();
        _rulings = rulings?.ToArray() ?? [];
        _logger = logger;

        var dataDir = EnvironmentHelpers.GetDataDir();
        Directory.CreateDirectory(dataDir);
        _profileThumbDir = Path.Combine(env.WebRootPath, "generated", "thumbs", "athletes");
        Directory.CreateDirectory(_profileThumbDir);
        _publishedProfileDir = Path.Combine(env.WebRootPath, "generated", "profiles", "athletes");
        Directory.CreateDirectory(_publishedProfileDir);

        _db.Run(sqlite =>
        {
            FormSubmission.Initialize(sqlite);
            using (var cmd = sqlite.CreateCommand())
            {
                cmd.CommandText = @"
        CREATE TABLE IF NOT EXISTS Athletes (
            Key        TEXT PRIMARY KEY,
            AgeGuesses TEXT NOT NULL
        )";
                cmd.ExecuteNonQuery();

                TryAddAthletesColumn(sqlite, "JoinedAt TEXT");

                // Ensure Placements, CurrentPlacement, LastAgeDiff columns exist
                cmd.CommandText = "PRAGMA table_info(Athletes);";
                var hasPlacements = false;
                var hasCurrentPlacement = false;
                var hasLastAgeDiff = false;
                var hasTestSig = false; // track if our signature column exists
                var hasHadBortz = false;
                var hasLastLowestPhenoAge = false;
                var hasLastLowestBortzAge = false;
                var hasLastLowestPhenoAgeDate = false;
                var hasLastLowestBortzAgeDate = false;
                var hasCrowdAgeProfileImageId = false;
                var hasCrowdAgeTop10Placement = false;
                var hasPhenoImprovementTop10Placement = false;
                var hasBortzImprovementTop10Placement = false;
                using (var r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        var colName = r.GetString(1);
                        if (string.Equals(colName, "Placements", StringComparison.OrdinalIgnoreCase))
                            hasPlacements = true;
                        if (string.Equals(colName, "CurrentPlacement", StringComparison.OrdinalIgnoreCase))
                            hasCurrentPlacement = true;
                        if (string.Equals(colName, "LastAgeDiff", StringComparison.OrdinalIgnoreCase))
                            hasLastAgeDiff = true;
                        if (string.Equals(colName, TestSigColumn, StringComparison.OrdinalIgnoreCase))
                            hasTestSig = true;
                        if (string.Equals(colName, HadBortzColumn, StringComparison.OrdinalIgnoreCase))
                            hasHadBortz = true;
                        if (string.Equals(colName, LastLowestPhenoAgeColumn, StringComparison.OrdinalIgnoreCase))
                            hasLastLowestPhenoAge = true;
                        if (string.Equals(colName, LastLowestBortzAgeColumn, StringComparison.OrdinalIgnoreCase))
                            hasLastLowestBortzAge = true;
                        if (string.Equals(colName, LastLowestPhenoAgeDateColumn, StringComparison.OrdinalIgnoreCase))
                            hasLastLowestPhenoAgeDate = true;
                        if (string.Equals(colName, LastLowestBortzAgeDateColumn, StringComparison.OrdinalIgnoreCase))
                            hasLastLowestBortzAgeDate = true;
                        if (string.Equals(colName, CrowdAgeProfileImageIdColumn, StringComparison.OrdinalIgnoreCase))
                            hasCrowdAgeProfileImageId = true;
                        if (string.Equals(colName, CrowdAgeTop10PlacementColumn, StringComparison.OrdinalIgnoreCase))
                            hasCrowdAgeTop10Placement = true;
                        if (string.Equals(colName, PhenoImprovementTop10PlacementColumn, StringComparison.OrdinalIgnoreCase))
                            hasPhenoImprovementTop10Placement = true;
                        if (string.Equals(colName, BortzImprovementTop10PlacementColumn, StringComparison.OrdinalIgnoreCase))
                            hasBortzImprovementTop10Placement = true;
                    }
                }

                if (!hasPlacements)
                {
                    TryAddAthletesColumn(sqlite, "Placements TEXT NOT NULL DEFAULT '[]'");

                    using var backfill = sqlite.CreateCommand();
                    backfill.CommandText = "UPDATE Athletes SET Placements='[]' WHERE Placements IS NULL OR Placements='';";
                    backfill.ExecuteNonQuery();
                }

                if (!hasCurrentPlacement)
                {
                    TryAddAthletesColumn(sqlite, "CurrentPlacement INTEGER NULL");
                }

                if (!hasLastAgeDiff)
                {
                    TryAddAthletesColumn(sqlite, "LastAgeDiff REAL NULL");
                }

                // add single signature column (one-time)
                if (!hasTestSig)
                {
                    TryAddAthletesColumn(sqlite, $"{TestSigColumn} TEXT NULL");
                }

                if (!hasHadBortz)
                {
                    TryAddAthletesColumn(sqlite, $"{HadBortzColumn} INTEGER NULL");
                }

                if (!hasLastLowestPhenoAge)
                {
                    TryAddAthletesColumn(sqlite, $"{LastLowestPhenoAgeColumn} REAL NULL");
                }

                if (!hasLastLowestBortzAge)
                {
                    TryAddAthletesColumn(sqlite, $"{LastLowestBortzAgeColumn} REAL NULL");
                }

                if (!hasLastLowestPhenoAgeDate)
                {
                    TryAddAthletesColumn(sqlite, $"{LastLowestPhenoAgeDateColumn} TEXT NULL");
                }

                if (!hasLastLowestBortzAgeDate)
                {
                    TryAddAthletesColumn(sqlite, $"{LastLowestBortzAgeDateColumn} TEXT NULL");
                }

                if (!hasCrowdAgeProfileImageId)
                {
                    TryAddAthletesColumn(sqlite, $"{CrowdAgeProfileImageIdColumn} TEXT NULL");
                }

                if (!hasCrowdAgeTop10Placement)
                {
                    TryAddAthletesColumn(sqlite, $"{CrowdAgeTop10PlacementColumn} INTEGER NULL");
                }

                if (!hasPhenoImprovementTop10Placement)
                {
                    TryAddAthletesColumn(sqlite, $"{PhenoImprovementTop10PlacementColumn} INTEGER NULL");
                }

                if (!hasBortzImprovementTop10Placement)
                {
                    TryAddAthletesColumn(sqlite, $"{BortzImprovementTop10PlacementColumn} INTEGER NULL");
                }
            }
        });

        _athleteWatcher = new FileSystemWatcher(Path.Combine(env.WebRootPath, "athletes"))
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite
        };
        _athleteWatcher.Changed += OnAthleteFileChanged;
        _athleteWatcher.Created += OnAthleteFileChanged;
        _athleteWatcher.Deleted += OnAthleteFileChanged;
        _athleteWatcher.Renamed += OnAthleteFileChanged;
        _athleteWatcher.Error += OnWatcherError;

        var failedThumbnails = new List<FailedThumbnail>();
        _reloadLock.Wait();
        try
        {
            // Capture source changes before enumeration. Only consume them once the
            // initial roster and its database-backed competition state are ready.
            StartAthleteWatcher();
            var roster = LoadInitialAthletesAsync(failedThumbnails).GetAwaiter().GetResult();
            _db.DatabaseChanged += OnDatabaseChanged;
            PublishRoster(roster, _serviceStartUtc, migrateLegacyGuesses: true);
        }
        catch
        {
            Volatile.Write(ref _disposed, 1);
            _db.DatabaseChanged -= OnDatabaseChanged;
            _athleteWatcher.Dispose();
            throw;
        }
        finally
        {
            _reloadLock.Release();
        }

        _reloadWorkerTask = ProcessReloadRequestsAsync(failedThumbnails, _reloadWorkerCts.Token);
    }

    // The caller holds _reloadLock. Readers must see the previous roster or the
    // fully hydrated replacement, including its placements and competition Events.
    private void PublishRoster((JsonArray Active, JsonArray Archived) roster, DateTime publishedAtUtc, bool migrateLegacyGuesses)
    {
        ScoredRoster standings;
        lock (_athletesJsonLock)
        {
            var newcomers = EnsureDbRowsForNewAthletes(roster.Active, publishedAtUtc);
            _eventDataService.SyncAcceptedResultEvents(roster.Active, publishedAtUtc);

            var previous = (_athletes, _archivedProfiles);
            (_athletes, _archivedProfiles) = roster;
            try
            {
                // Only startup can assign legacy guesses to a matching portrait.
                SyncAgeGuessProfileImageIds(migrateLegacyGuesses);
                var joinDates = ReadAthleteJoinDates();
                standings = RefreshStandings(joinDates, publishedAtUtc);
                SyncCompetitionEvents(standings, newcomers, publishedAtUtc);
                DetectAndEmitAthleteCountMilestones(joinDates);
            }
            catch
            {
                // SQLite operations have their own transactions. Never serve a
                // partially hydrated in-memory roster when any of them fails.
                (_athletes, _archivedProfiles) = previous;
                throw;
            }
        }

        PushAthleteDirectoryToEvents(standings);
    }

    private ScoredRoster RefreshStandings(IReadOnlyDictionary<string, DateTime> joinDates, DateTime asOfUtc)
    {
        ReloadCrowdStatsCore();
        // A portrait change can remove a competitor without creating a Crowd Age Event.
        SyncCrowdAgeTop10Placements(asOfUtc, emitEvents: false);
        var standings = new ScoredRoster(GetAthletesSnapshot(), asOfUtc);
        HydrateStandingsIntoAthletesJson(standings, joinDates);
        HydratePlacementsIntoAthletesJson();
        HydrateBadgesIntoAthletesJson();
        return standings;
    }

    private void SyncCompetitionEvents(ScoredRoster standings, IReadOnlySet<string> newcomers, DateTime publishedAtUtc)
    {
        var signatures = standings.Athletes.OfType<JsonObject>().ToDictionary(
            athlete => athlete["AthleteSlug"]!.GetValue<string>(), ComputeBiomarkerSignature, StringComparer.OrdinalIgnoreCase);
        var (changed, corrected) = SyncBiomarkerSignatures(signatures);
        SyncAgeImprovementTop10Placements(standings.Scores.Values, changed);
        SyncPhenoAgeTop10Placements(standings.Scores.Values, signatures, corrected);
        var becamePro = SyncProTrackStates(standings, newcomers);
        becamePro.RemoveAll(item => corrected.Contains(item.AthleteSlug));
        var improvements = SyncBestBioAgeStates(standings.Scores, changed, newcomers);

        // Join and rank Events must refer to the same previous standings.
        var placements = newcomers.Count > 0 || changed.Count > 0
            ? new PlacementChanges(standings, LoadStoredCurrentPlacements(), newcomers)
            : null;
        if (placements is not null && newcomers.Count > 0)
            _eventDataService.CreateJoinedEventsForAthletes(placements.Joins(publishedAtUtc), skipIfExists: true);
        if (becamePro.Count > 0)
            _eventDataService.CreateBecameProEvents(becamePro, skipIfExists: true);
        if (improvements.Count > 0)
            _eventDataService.CreateBiologicalAgeImprovementEvents(improvements, skipIfExists: true);
        if (placements is not null)
        {
            var climbs = placements.Climbs(changed, DateTime.UtcNow);
            if (climbs.Count > 0)
                _eventDataService.CreateNewRankEvents(climbs, skipIfExists: true, previousRanks: placements.Previous);
        }

        // Even passive shifts replace the baseline, after all changes have been compared.
        var ageDifferences = standings.AgeDifferences();
        _db.Run(sqlite => SaveCurrentPlacements(sqlite, standings.Ranks, ageDifferences));
    }

    private static void TryAddAthletesColumn(SqliteConnection sqlite, string columnDefinition)
    {
        using var alter = sqlite.CreateCommand();
        alter.CommandText = $"ALTER TABLE Athletes ADD COLUMN {columnDefinition};";
        try
        {
            alter.ExecuteNonQuery();
        }
        catch (SqliteException ex) when (IsDuplicateColumnException(ex))
        {
            // Parallel test hosts can race between PRAGMA table_info and ALTER TABLE.
        }
    }

    private static bool IsDuplicateColumnException(SqliteException ex)
    {
        return ex.SqliteErrorCode == 1 &&
               ex.Message.Contains("duplicate column name", StringComparison.OrdinalIgnoreCase);
    }

    private void OnDatabaseChanged()
    {
        using var operation = _reloadOperations.TryEnter();
        if (operation is null)
            return;

        _reloadLock.Wait();
        try
        {
            if (Volatile.Read(ref _disposed) != 0)
                return;

            // A database refresh must not publish result Events or replace the rank baseline.
            var standings = RefreshStandings(ReadAthleteJoinDates(), DateTime.UtcNow);
            PushAthleteDirectoryToEvents(standings);
        }
        finally
        {
            _reloadLock.Release();
        }

        AthletesChanged?.Invoke();
    }

    public IEnumerable<(JsonObject Athlete, DateTime JoinedAt)> GetAthletesJoinedData()
    {
        var athletesSnapshot = GetAthletesSnapshot();
        var bySlug = athletesSnapshot
            .OfType<JsonObject>()
            .Select(a => (Slug: a["AthleteSlug"]?.GetValue<string>() ?? "", Obj: a))
            .Where(t => !string.IsNullOrWhiteSpace(t.Slug))
            .ToDictionary(t => t.Slug, t => t.Obj, StringComparer.OrdinalIgnoreCase);

        return ReadAthleteJoinDates()
            .Where(joined => bySlug.ContainsKey(joined.Key))
            .Select(joined => (bySlug[joined.Key], joined.Value))
            .ToList();
    }

    private Dictionary<string, DateTime> ReadAthleteJoinDates()
    {
        return _db.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = "SELECT Key, JoinedAt FROM Athletes WHERE JoinedAt IS NOT NULL";

            var dates = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var value = reader.GetString(1);
                var culture = value.Length > 4 && value[4] == '-' ? CultureInfo.InvariantCulture : CultureInfo.CurrentCulture;
                if (DateTime.TryParse(value, culture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var joined))
                    dates[reader.GetString(0)] = joined;
            }
            return dates;
        });
    }

    private async Task<(JsonArray Active, JsonArray Archived)> LoadInitialAthletesAsync(List<FailedThumbnail> failedThumbnails)
    {
        try
        {
            return await LoadAthletesAsync(failedThumbnails).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or JsonException)
        {
            // A rename can invalidate an enumerated path, or an in-place edit can
            // expose partial JSON. Retry once if a source notification corroborates it.
            if (!await _reloadSignal.WaitAsync(_debounceInterval).ConfigureAwait(false))
                throw;
            _logger?.LogInformation("Athlete files changed during the initial read. Retrying the roster once.");
            await Task.Delay(_debounceInterval).ConfigureAwait(false);
            failedThumbnails.Clear();
            return await LoadAthletesAsync(failedThumbnails).ConfigureAwait(false);
        }
    }

    private static Dictionary<string, (int Count, string? Upgrade)> ReadStoryIndex(string webRoot)
    {
        var result = new Dictionary<string, (int Count, string? Upgrade)>(StringComparer.OrdinalIgnoreCase);
        var path = Path.Combine(webRoot, "assets", "athlete-media.json");
        if (!File.Exists(path)) return result;

        using var catalog = JsonDocument.Parse(File.ReadAllBytes(path));
        foreach (var story in catalog.RootElement.EnumerateArray())
        {
            var credits = story.GetProperty("credits");
            foreach (var credit in credits.EnumerateObject())
            {
                var (count, upgrade) = result.GetValueOrDefault(credit.Name);
                result[credit.Name] = (count + 1, upgrade);
            }

            if (!story.TryGetProperty("proUpgradeFor", out var guests)) continue;
            var id = story.GetProperty("id").GetString();
            foreach (var guest in guests.EnumerateArray())
            {
                var slug = guest.GetString();
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(slug)
                    || story.GetProperty("source").GetString() != "Immortal Combat"
                    || story.GetProperty("format").GetString() != "interview"
                    || !credits.TryGetProperty(slug, out var role) || role.GetString() != "with")
                    throw new InvalidDataException($"Invalid Pro upgrade credit on story {id}.");
                var current = result[slug];
                result[slug] = (current.Count, current.Upgrade ?? id);
            }
        }

        return result;
    }

    private async Task<(JsonArray Active, JsonArray Archived)> LoadAthletesAsync(
        List<FailedThumbnail> failedThumbnails, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Build up a JsonArray by reading every athlete.json under wwwroot/athletes
        var athletesRoot = new JsonArray();
        var archived = new JsonArray();
        var portraitTime = new Stopwatch();
        // Each image is published before the next athlete reuses this scan's buffer.
        using var portraitBuffer = new MemoryStream();
        var activeGeneratedProfileAssets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var stories = ReadStoryIndex(_env.WebRootPath);
        var athletesDir = Path.Combine(_env.WebRootPath, "athletes");
        var files = Directory.EnumerateFiles(athletesDir, "athlete.json", SearchOption.AllDirectories);

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // retry read in case the file is mid-write
            string text = "";
            for (int i = 0; ; i++)
            {
                try
                {
                    text = await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false);
                    break;
                }
                catch (IOException) when (i < 5)
                {
                    await Task.Delay(50, cancellationToken).ConfigureAwait(false);
                }
            }

            var athlete = JsonNode.Parse(text)!.AsObject();
            if (athlete["Biomarkers"] is JsonArray reports)
            {
                var draws = BiomarkerDraws.ForScoring(reports);
                if (!ReferenceEquals(reports, draws)) athlete["Biomarkers"] = draws;
            }

            athlete["CrowdAge"] = 0;
            athlete["CrowdCount"] = 0;
            athlete["IsNew"] = false;

            var folder = Path.GetDirectoryName(file)!; // e.g. "/.../wwwroot/athletes/michelle_franz-montan"
            var folderName = Path.GetFileName(folder); // e.g. "michelle_franz-montan"

            // so we can look up this JsonObject later by slug
            athlete["AthleteSlug"] = folderName.Replace('-', '_'); // e.g. "michelle_franz_montan"

            // Both values come only from the editorial catalog. A story count
            // alone never entitles an athlete to a discount.
            athlete.Remove("ProUpgradeStoryId");
            athlete.Remove("StoryCount");
            if (stories.TryGetValue(folderName, out var media))
            {
                athlete["StoryCount"] = media.Count;
                if (media.Upgrade is not null) athlete["ProUpgradeStoryId"] = media.Upgrade;
            }

            portraitTime.Start();
            // PROFILE PIC: look for "{key}.*" in that same folder
            var pic = Directory
                .EnumerateFiles(folder, $"{folderName}.*", SearchOption.TopDirectoryOnly)
                .Where(path => ProfileImageExtensions.Contains(Path.GetExtension(path)))
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .ThenBy(path => GetProfileImageExtensionPriority(Path.GetExtension(path)))
                .FirstOrDefault();
            var publishedProfile = pic is null
                ? null
                : await PublishProfileImageSnapshotAsync(pic, folderName, portraitBuffer, cancellationToken).ConfigureAwait(false);
            athlete[ProfileImageIdProperty] = publishedProfile?.ImageId;
            athlete["ProfilePic"] = publishedProfile?.Url;
            if (publishedProfile is not null)
                activeGeneratedProfileAssets.Add(Path.GetFullPath(publishedProfile.Path));

            foreach (var thumbnail in ProfileThumbnails)
            {
                if (publishedProfile is null)
                {
                    athlete[thumbnail.Property] = null;
                    continue;
                }

                var path = Path.Combine(_profileThumbDir, $"{folderName}{thumbnail.Suffix}_{publishedProfile.ImageId}.webp");
                activeGeneratedProfileAssets.Add(Path.GetFullPath(path));
                var url = BuildOrGetProfileThumbUrl(publishedProfile, thumbnail, path, cancellationToken);
                athlete[thumbnail.Property] = url ?? publishedProfile.Url;
                if (url is null)
                    failedThumbnails.Add(new(athlete, publishedProfile, thumbnail, path));
            }
            portraitTime.Stop();

            // PROOFS: look for proof_*.ext
            var proofs = new JsonArray();
            var proofFiles = Directory
                .EnumerateFiles(folder, "proof_*.*", SearchOption.TopDirectoryOnly)
                .Where(path => ProofPreviewService.IsProofFile(Path.GetFileName(path)))
                .OrderBy(f => ExtractNumber(Path.GetFileNameWithoutExtension(f)));
            foreach (var p in proofFiles)
                proofs.Add(BuildVersionedAthleteAssetUrl(
                    folderName,
                    Path.GetFileName(p),
                    File.GetLastWriteTimeUtc(p).Ticks.ToString(CultureInfo.InvariantCulture)));
            athlete["Proofs"] = proofs;

            CanonicalizeIsoDatesInPlace(athlete);
            // Resolve eligibility once, before rankings, awards, guesses, season results and events.
            athlete.Remove("Disqualification");
            if (_rulings.Any(ruling => ruling.Archive(athlete))) archived.Add(athlete);
            else athletesRoot.Add(athlete);
        }

        cancellationToken.ThrowIfCancellationRequested();
        portraitTime.Start();
        PruneStaleGeneratedProfileAssets(activeGeneratedProfileAssets, cancellationToken);
        portraitTime.Stop();
        _logger?.LogInformation("Checked portraits for {AthleteCount} athletes in {PortraitElapsedMs} ms.",
            athletesRoot.Count, portraitTime.ElapsedMilliseconds);
        return (athletesRoot, archived);
    }

    private static string BuildVersionedAthleteAssetUrl(string folderName, string fileName, string version)
        => $"/athletes/{folderName}/{fileName}?v={version}";

    private static int GetProfileImageExtensionPriority(string extension)
        => extension.ToLowerInvariant() switch
        {
            ".webp" => 0,
            ".png" => 1,
            ".jpg" => 2,
            ".jpeg" => 3,
            _ => int.MaxValue
        };

    private async Task<PublishedProfileImage> PublishProfileImageSnapshotAsync(
        string sourcePath,
        string folderName,
        MemoryStream portraitBuffer,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await using var stream = new FileStream(
                    sourcePath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read | FileShare.Delete,
                    bufferSize: 64 * 1024,
                    options: FileOptions.Asynchronous | FileOptions.SequentialScan);
                portraitBuffer.SetLength(0);
                await stream.CopyToAsync(portraitBuffer, cancellationToken).ConfigureAwait(false);
                break;
            }
            catch (IOException) when (attempt < 5)
            {
                await Task.Delay(50, cancellationToken).ConfigureAwait(false);
            }
        }

        var sourceBytes = portraitBuffer.GetBuffer().AsMemory(0, checked((int)portraitBuffer.Length));
        var imageId = Convert.ToHexStringLower(SHA256.HashData(sourceBytes.Span));
        var extension = Path.GetExtension(sourcePath).ToLowerInvariant();
        var publishedFileName = $"{folderName}_{imageId}{extension}";
        var publishedPath = Path.Combine(_publishedProfileDir, publishedFileName);
        if (!HasExpectedLength(publishedPath, sourceBytes.Length))
        {
            var pendingPath = Path.Combine(
                _publishedProfileDir,
                $".{publishedFileName}.{Guid.NewGuid():N}.tmp");
            try
            {
                await File.WriteAllBytesAsync(pendingPath, sourceBytes, cancellationToken).ConfigureAwait(false);
                try
                {
                    File.Move(pendingPath, publishedPath, overwrite: false);
                }
                catch (IOException) when (HasExpectedLength(publishedPath, sourceBytes.Length))
                {
                    // Another app instance atomically published these same hash-bound bytes.
                }
                catch (UnauthorizedAccessException) when (HasExpectedLength(publishedPath, sourceBytes.Length))
                {
                    // Windows can report access denied while another instance has just
                    // opened the winning immutable file. Its hash-bound length is enough
                    // to treat this publisher as the idempotent loser.
                }
            }
            finally
            {
                if (File.Exists(pendingPath))
                    File.Delete(pendingPath);
            }
        }

        return new PublishedProfileImage(
            imageId,
            publishedPath,
            $"/generated/profiles/athletes/{publishedFileName}?v={imageId}");
    }

    private static bool HasExpectedLength(string path, long expectedLength)
    {
        try
        {
            var file = new FileInfo(path);
            return file.Exists && file.Length == expectedLength;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private sealed record PublishedProfileImage(string ImageId, string Path, string Url);

    private sealed record ProfileThumbnail(string Property, string Suffix, int Size, int Quality);

    private sealed record FailedThumbnail(
        JsonObject Athlete, PublishedProfileImage Source, ProfileThumbnail Thumbnail, string Path);

    private string? BuildOrGetProfileThumbUrl(
        PublishedProfileImage source, ProfileThumbnail thumbnail, string thumbPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!File.Exists(source.Path))
            return null;

        var thumbFileName = Path.GetFileName(thumbPath);
        string? pendingThumbPath = null;
        try
        {
            var needsGenerate = !File.Exists(thumbPath) ||
                                new FileInfo(thumbPath).Length <= 0;

            if (needsGenerate)
            {
                pendingThumbPath = Path.Combine(
                    _profileThumbDir,
                    $".{thumbFileName}.{Guid.NewGuid():N}.tmp");
                using var image = ImageInput.Load(source.Path);
                cancellationToken.ThrowIfCancellationRequested();
                image.Mutate(ctx => ctx
                    .AutoOrient()
                    .Resize(new ResizeOptions
                    {
                        Size = new Size(thumbnail.Size, thumbnail.Size),
                        Mode = ResizeMode.Crop,
                        Position = AnchorPositionMode.Center
                    }));

                image.Metadata.ExifProfile = null;
                image.Save(pendingThumbPath, new WebpEncoder
                {
                    FileFormat = WebpFileFormatType.Lossy,
                    Quality = thumbnail.Quality
                });
                cancellationToken.ThrowIfCancellationRequested();
                var expectedThumbLength = new FileInfo(pendingThumbPath).Length;
                if (File.Exists(thumbPath) && !HasExpectedLength(thumbPath, expectedThumbLength))
                    File.Delete(thumbPath);

                try
                {
                    File.Move(pendingThumbPath, thumbPath, overwrite: false);
                    pendingThumbPath = null;
                }
                catch (IOException) when (HasExpectedLength(thumbPath, expectedThumbLength))
                {
                    // Another instance published the same content-addressed thumbnail.
                }
                catch (UnauthorizedAccessException) when (HasExpectedLength(thumbPath, expectedThumbLength))
                {
                    // Treat the already-published immutable file as the winner.
                }
            }

            var publishedThumbInfo = new FileInfo(thumbPath);
            if (!publishedThumbInfo.Exists || publishedThumbInfo.Length <= 0)
                return null;

            return $"/generated/thumbs/athletes/{thumbFileName}?v={source.ImageId}";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (!string.IsNullOrWhiteSpace(pendingThumbPath) && File.Exists(pendingThumbPath))
            {
                try
                {
                    File.Delete(pendingThumbPath);
                }
                catch
                {
                    // A failed cleanup must not hide the usable original portrait fallback.
                }
            }

        }
    }

    private void PruneStaleGeneratedProfileAssets(
        IReadOnlySet<string> activePaths,
        CancellationToken cancellationToken)
    {
        var cutoffUtc = DateTime.UtcNow - GeneratedProfileAssetRetention;
        PruneDirectory(_publishedProfileDir, activePaths, cutoffUtc, cancellationToken);
        PruneDirectory(_profileThumbDir, activePaths, cutoffUtc, cancellationToken);
    }

    private static void PruneDirectory(
        string directory,
        IReadOnlySet<string> activePaths,
        DateTime cutoffUtc,
        CancellationToken cancellationToken)
    {
        foreach (var path in Directory
                     .EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly)
                     .Where(path => !path.EndsWith(".inactive", StringComparison.OrdinalIgnoreCase)))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var inactiveMarkerPath = path + ".inactive";
            try
            {
                if (activePaths.Contains(Path.GetFullPath(path)))
                {
                    if (File.Exists(inactiveMarkerPath))
                        File.Delete(inactiveMarkerPath);
                    continue;
                }

                if (!File.Exists(inactiveMarkerPath))
                {
                    try
                    {
                        using var marker = new FileStream(
                            inactiveMarkerPath,
                            FileMode.CreateNew,
                            FileAccess.Write,
                            FileShare.Read);
                    }
                    catch (IOException) when (File.Exists(inactiveMarkerPath))
                    {
                        // Another instance recorded the same deactivation boundary.
                    }

                    continue;
                }

                if (File.GetLastWriteTimeUtc(inactiveMarkerPath) > cutoffUtc)
                    continue;

                File.Delete(path);
                File.Delete(inactiveMarkerPath);
            }
            catch (IOException)
            {
                // A concurrent render or static response can retain the file until
                // the next full athlete reload.
            }
            catch (UnauthorizedAccessException)
            {
                // Best-effort retention cleanup must never block athlete hydration.
            }
        }

        foreach (var markerPath in Directory.EnumerateFiles(
                     directory,
                     "*.inactive",
                     SearchOption.TopDirectoryOnly))
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var assetPath = markerPath[..^".inactive".Length];
                if (!File.Exists(assetPath))
                    File.Delete(markerPath);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private void DebounceReload()
    {
        if (Volatile.Read(ref _disposed) != 0)
            return;

        try
        {
            _reloadSignal.Release();
        }
        catch (SemaphoreFullException)
        {
            // One queued signal is enough; the worker restarts the debounce
            // window whenever it observes additional changes.
        }
        catch (ObjectDisposedException) when (Volatile.Read(ref _disposed) != 0)
        {
        }
    }

    private async Task ProcessReloadRequestsAsync(List<FailedThumbnail> failedThumbnails, CancellationToken cancellationToken)
    {
        while (true)
        {
            try
            {
                var wait = failedThumbnails.Count == 0 ? Timeout.InfiniteTimeSpan : _debounceInterval;
                if (!await _reloadSignal.WaitAsync(wait, cancellationToken).ConfigureAwait(false))
                {
                    // One repair attempt per failed size per snapshot, even for an undecodable original.
                    var failures = failedThumbnails;
                    failedThumbnails = [];
                    RetryFailedThumbnails(failures, cancellationToken);
                    continue;
                }

                do
                {
                    await Task.Delay(_debounceInterval, cancellationToken).ConfigureAwait(false);
                }
                while (_reloadSignal.Wait(0));

                failedThumbnails = await ReloadFromSourceAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Athlete source reload failed; the watcher remains active for the next change.");
            }
        }
    }

    private void RetryFailedThumbnails(List<FailedThumbnail> failures, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var recovered = 0;
        foreach (var failure in failures)
        {
            var url = BuildOrGetProfileThumbUrl(failure.Source, failure.Thumbnail, failure.Path, cancellationToken);
            if (url is null)
                continue;

            lock (_athletesJsonLock)
            {
                if (ReferenceEquals(failure.Athlete.Parent, _athletes))
                {
                    failure.Athlete[failure.Thumbnail.Property] = url;
                    recovered++;
                }
            }
        }
        _logger?.LogInformation("Recovered {RecoveredCount} of {FailedCount} portrait thumbnails in {ElapsedMs} ms.",
            recovered, failures.Count, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
    }

    private static void CanonicalizeIsoDatesInPlace(JsonNode node)
    {
        if (node is JsonObject obj)
        {
            var keys = obj.Select(kv => kv.Key).ToList();
            foreach (var key in keys)
            {
                var val = obj[key];
                if (CanonicalDate(val) is { } date)
                {
                    obj[key] = date;
                }
                else if (val is not null)
                {
                    CanonicalizeIsoDatesInPlace(val);
                }
            }
        }
        else if (node is JsonArray arr)
        {
            for (int i = 0; i < arr.Count; i++)
            {
                var val = arr[i];
                if (CanonicalDate(val) is { } date)
                {
                    arr[i] = date;
                }
                else if (val is not null)
                {
                    CanonicalizeIsoDatesInPlace(val);
                }
            }
        }
        static string? CanonicalDate(JsonNode? value) =>
            value is JsonValue scalar && scalar.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text)
            && IsoDateLike.IsMatch(text) && DateOnly.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
    }

    // Detect and emit athlete-count milestones (retroactive + ongoing).
    // Uses the N-th athlete's JoinedAt timestamp as the event time.
    private void DetectAndEmitAthleteCountMilestones(IReadOnlyDictionary<string, DateTime> joinDates)
    {
        var active = GetActiveAthleteSlugs();
        var joined = joinDates.Where(row => active.Contains(row.Key)).Select(row => row.Value).Order().ToArray();

        var payload = new List<(int Count, DateTime OccurredAtUtc)>();
        foreach (var threshold in AthleteCountMilestoneThresholds)
        {
            if (threshold > joined.Length)
                break;
            payload.Add((threshold, joined[threshold - 1]));
        }

        if (payload.Count > 0)
        {
            _eventDataService.CreateAthleteCountMilestoneEvents(payload, skipIfExists: true);
        }
    }

    private async Task<List<FailedThumbnail>> ReloadFromSourceAsync(CancellationToken cancellationToken)
    {
        using var operation = _reloadOperations.TryEnter();
        if (operation is null)
            return [];

        var failedThumbnails = new List<FailedThumbnail>();

        await _reloadLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var reloadedAthletes = await LoadAthletesAsync(failedThumbnails, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            PublishRoster(reloadedAthletes, DateTime.UtcNow, migrateLegacyGuesses: false);
        }
        finally
        {
            _reloadLock.Release();
        }

        AthletesChanged?.Invoke();
        return failedThumbnails;
    }

    private void OnAthleteFileChanged(object sender, FileSystemEventArgs e) => DebounceReload();

    private void StartAthleteWatcher()
    {
        // Registering a recursive watch can itself raise Error synchronously.
        if (Interlocked.Exchange(ref _startingWatcher, 1) != 0)
            return;

        try
        {
            _athleteWatcher.EnableRaisingEvents = false;
            _athleteWatcher.EnableRaisingEvents = true;
        }
        finally
        {
            Volatile.Write(ref _startingWatcher, 0);
        }
    }

    private void OnWatcherError(object sender, ErrorEventArgs e)
    {
        if (Volatile.Read(ref _disposed) != 0)
            return;
        try
        {
            StartAthleteWatcher();
        }
        catch (ObjectDisposedException) when (Volatile.Read(ref _disposed) != 0)
        {
        }
        finally
        {
            // The watcher may have lost events. Reconcile from source after rearming.
            DebounceReload();
        }
    }

    private static int ExtractNumber(string fileNameWithoutExtension)
    {
        var parts = fileNameWithoutExtension.Split('_');
        if (int.TryParse(parts.Last(), out var number))
            return number;
        return int.MaxValue;
    }

    /// <summary>
    /// Adds a timestamped age guess for the profile image the visitor saw, then
    /// updates that athlete's current CrowdAge (median) and CrowdCount.
    /// </summary>
    public bool TryAddAgeGuess(string athleteSlug, string profileImageId, int ageGuess)
        => TryAddAgeGuess(athleteSlug, profileImageId, ageGuess, out _);

    public bool TryAddAgeGuess(string athleteSlug, string profileImageId, int ageGuess, out double? previousCrowdAge)
        => SubmitAgeGuess(athleteSlug, profileImageId, ageGuess, null, static () => true, out previousCrowdAge) == GuessOutcome.Recorded;

    internal enum GuessOutcome { ProfileChanged, RateLimited, Recorded, Replayed }

    internal GuessOutcome SubmitAgeGuess(string athleteSlug, string profileImageId, int ageGuess,
        Guid? submissionId, Func<bool> tryAccept, out double? previousCrowdAge)
    {
        using var operation = _reloadOperations.Enter();
        previousCrowdAge = null;
        double? priorMedian = null;
        int cnt;
        double median;

        _reloadLock.Wait();
        try
        {
            if (!TryGetProfileImageIdentity(athleteSlug, out var canonicalAthleteSlug, out var currentProfileImageId) ||
                !string.Equals(currentProfileImageId, profileImageId, StringComparison.Ordinal))
            {
                return GuessOutcome.ProfileChanged;
            }

            cnt = 0;
            median = 0;
            var submission = FormSubmission.Create("age-guess", submissionId, new { canonicalAthleteSlug, profileImageId, ageGuess });

            var outcome = _db.Run(sqlite =>
            {
                using var transaction = sqlite.BeginTransaction(deferred: false);
                // A replay must keep the original comparison, even after other people vote.
                if (submission?.Read(sqlite, transaction) is string previous)
                {
                    priorMedian = JsonSerializer.Deserialize<double?>(previous);
                    return GuessOutcome.Replayed;
                }
                if (!tryAccept()) return GuessOutcome.RateLimited;
                using var selectJsonCmd = sqlite.CreateCommand();
                selectJsonCmd.Transaction = transaction;
                selectJsonCmd.CommandText =
                    "SELECT AgeGuesses FROM Athletes WHERE Key = @key";
                selectJsonCmd.Parameters.AddWithValue("@key", canonicalAthleteSlug);
                if (selectJsonCmd.ExecuteScalar() is not string existingJson)
                    return GuessOutcome.ProfileChanged;

                var ageArray = JsonSerializer.Deserialize<List<JsonObject>>(existingJson) ?? [];
                var ages = GetSortedGuesses(ageArray, currentProfileImageId);
                if (ages.Count > 0)
                    priorMedian = GetMedian(ages);

                ageArray.Add(new JsonObject
                {
                    ["TimestampUtc"] = DateTime.UtcNow.ToString("o"),
                    ["AgeGuess"] = ageGuess,
                    [ProfileImageIdProperty] = currentProfileImageId
                });

                // store back
                var updatedJson = JsonSerializer.Serialize(ageArray);
                using var updateCmd = sqlite.CreateCommand();
                updateCmd.Transaction = transaction;
                updateCmd.CommandText =
                    "UPDATE Athletes SET AgeGuesses = @ages WHERE Key = @key";
                updateCmd.Parameters.AddWithValue("@ages", updatedJson);
                updateCmd.Parameters.AddWithValue("@key", canonicalAthleteSlug);
                if (updateCmd.ExecuteNonQuery() != 1)
                    return GuessOutcome.ProfileChanged;

                submission?.Complete(sqlite, transaction, JsonSerializer.Serialize(priorMedian));
                transaction.Commit();
                var index = ages.BinarySearch(ageGuess);
                ages.Insert(index < 0 ? ~index : index, ageGuess);
                median = GetMedian(ages);
                cnt = ages.Count;
                return GuessOutcome.Recorded;
            });

            previousCrowdAge = priorMedian;
            if (outcome != GuessOutcome.Recorded) return outcome;
            lock (_athletesJsonLock)
            {
                var athleteJson = _athletes
                    .OfType<JsonObject>()
                    .FirstOrDefault(o => string.Equals(
                        o["AthleteSlug"]?.GetValue<string>(),
                        canonicalAthleteSlug,
                        StringComparison.OrdinalIgnoreCase));

                if (athleteJson != null)
                {
                    athleteJson["CrowdCount"] = cnt;
                    athleteJson["CrowdAge"] = median;
                }
            }

            // A guess changes Crowd Age only. The Event directory uses Ultimate standings.
            SyncCrowdAgeTop10Placements(DateTime.UtcNow, emitEvents: true, eventSubjectSlugs: [canonicalAthleteSlug]);
        }
        finally
        {
            _reloadLock.Release();
        }

        AthletesChanged?.Invoke();
        return GuessOutcome.Recorded;
    }

    /// <summary>
    /// Re-reads all medians and counts from SQLite and updates the in-memory JSON.
    /// </summary>
    public void ReloadCrowdStats()
    {
        using var operation = _reloadOperations.Enter();
        _reloadLock.Wait();
        try
        {
            ReloadCrowdStatsCore();
        }
        finally
        {
            _reloadLock.Release();
        }
    }

    private void ReloadCrowdStatsCore()
    {
        // Include the archived portraits for the counterfactual award calculation. Their
        // existing guesses are read-only and never enter the competitive field.
        var currentImageIds = GetCurrentProfileImageIds(StringComparer.Ordinal, includeArchived: true);
        var histories = _db.Run(sqlite =>
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = "SELECT Key, AgeGuesses FROM Athletes WHERE AgeGuesses <> '[]'";
            using var reader = command.ExecuteReader();
            var rows = new List<(string Slug, string ImageId, string Guesses)>();
            while (reader.Read())
            {
                var slug = reader.GetString(0);
                if (currentImageIds.TryGetValue(slug, out var imageId) && !string.IsNullOrWhiteSpace(imageId))
                    rows.Add((slug, imageId, reader.GetString(1)));
            }
            return rows;
        });
        var stats = histories.ToDictionary(row => row.Slug, row => CalculateCrowdStats(row.Guesses, row.ImageId));

        lock (_athletesJsonLock)
        {
            foreach (var athleteJson in _athletes.Concat(_archivedProfiles).OfType<JsonObject>())
            {
                var slug = athleteJson["AthleteSlug"]!.GetValue<string>();
                var (median, count) = stats.GetValueOrDefault(slug);
                athleteJson["CrowdAge"] = median;
                athleteJson["CrowdCount"] = count;
            }
        }
    }

    /// <summary>
    /// Returns (Median, Count) for guesses tied to the athlete's current profile image.
    /// </summary>
    public (double Median, int Count) GetCrowdStats(string athleteSlug)
    {
        if (!TryGetProfileImageIdentity(
                athleteSlug,
                out var canonicalAthleteSlug,
                out var currentProfileImageId))
            return (0, 0);

        return ReadCrowdStats(canonicalAthleteSlug, currentProfileImageId);
    }

    public bool TryGetCrowdStatsForProfileImage(
        string athleteSlug,
        string expectedProfileImageId,
        out (double Median, int Count) stats)
    {
        using var operation = _reloadOperations.Enter();
        stats = (0, 0);
        _reloadLock.Wait();
        try
        {
            if (!TryGetProfileImageIdentity(
                    athleteSlug,
                    out var canonicalAthleteSlug,
                    out var currentProfileImageId) ||
                !string.Equals(currentProfileImageId, expectedProfileImageId, StringComparison.Ordinal))
            {
                return false;
            }

            stats = ReadCrowdStats(canonicalAthleteSlug, currentProfileImageId);
            return true;
        }
        finally
        {
            _reloadLock.Release();
        }
    }

    private (double Median, int Count) ReadCrowdStats(
        string canonicalAthleteSlug,
        string profileImageId)
    {
        var agesJson = _db.Run(sqlite =>
        {
            using var selectAgesJson = sqlite.CreateCommand();
            selectAgesJson.CommandText =
                "SELECT AgeGuesses FROM Athletes WHERE Key = @key";
            selectAgesJson.Parameters.AddWithValue("@key", canonicalAthleteSlug);
            return selectAgesJson.ExecuteScalar() as string;
        });
        return agesJson is null ? default : CalculateCrowdStats(agesJson, profileImageId);
    }

    public bool TryGetProfileImageId(string athleteSlug, out string profileImageId)
        => TryGetProfileImageIdentity(athleteSlug, out _, out profileImageId);

    private bool TryGetProfileImageIdentity(
        string athleteSlug,
        out string canonicalAthleteSlug,
        out string profileImageId)
    {
        canonicalAthleteSlug = "";
        profileImageId = "";
        lock (_athletesJsonLock)
        {
            var athlete = FindAthleteBySlugLocked(athleteSlug);
            if (athlete?[ProfileImageIdProperty] is not JsonValue imageIdValue ||
                !imageIdValue.TryGetValue<string>(out var imageId) ||
                string.IsNullOrWhiteSpace(imageId))
            {
                return false;
            }

            canonicalAthleteSlug = athlete["AthleteSlug"]?.GetValue<string>() ?? "";
            if (string.IsNullOrWhiteSpace(canonicalAthleteSlug))
                return false;

            profileImageId = imageId;
            return true;
        }
    }

    private static (double Median, int Count) CalculateCrowdStats(string agesJson, string profileImageId)
    {
        var guesses = JsonSerializer.Deserialize<List<JsonObject>>(agesJson) ?? [];
        var ages = GetSortedGuesses(guesses, profileImageId);
        return (GetMedian(ages), ages.Count);
    }

    private static List<int> GetSortedGuesses(
        IEnumerable<JsonObject> guesses,
        string profileImageId)
    {
        var ages = guesses
            .Where(node =>
                node[ProfileImageIdProperty] is JsonValue imageIdValue &&
                imageIdValue.TryGetValue<string>(out var guessProfileImageId) &&
                string.Equals(guessProfileImageId, profileImageId, StringComparison.Ordinal))
            .Select(node => node["AgeGuess"]!.GetValue<int>())
            .ToList();
        ages.Sort();
        return ages;
    }

    private static double GetMedian(List<int> sortedAges) => sortedAges.Count == 0 ? 0 :
        ((double)sortedAges[(sortedAges.Count - 1) / 2] + sortedAges[sortedAges.Count / 2]) / 2;

    public int GetActualAge(string athleteSlug)
    {
        DateTime? birthDate;
        lock (_athletesJsonLock)
            birthDate = AthleteBirthDate.ReadUtc(FindAthleteBySlugLocked(athleteSlug));

        if (birthDate is not { } dob)
            return 0;
        var today = DateTime.UtcNow.Date;
        int age = today.Year - dob.Year;
        if (today < dob.AddYears(age))
            age--;

        return age;
    }

    public bool TryGetCrowdAgeLeaderboardEntry(string athleteSlug, out CrowdAgeLeaderboardEntry entry)
    {
        entry = null!;
        var normalized = NormalizeAthleteSlug(athleteSlug);
        if (string.IsNullOrWhiteSpace(normalized))
            return false;

        var sorted = CompetitionRanking.SortByCrowdAgeRules(GetCrowdAgeRankCandidates()).ToList();
        var index = sorted.FindIndex(t => string.Equals(NormalizeAthleteSlug(t.Slug), normalized, StringComparison.Ordinal));
        if (index < 0)
            return false;

        var candidate = sorted[index];
        entry = new CrowdAgeLeaderboardEntry(
            NormalizeAthleteSlug(candidate.Slug),
            candidate.Name,
            index + 1,
            candidate.CrowdAge,
            candidate.CrowdAgeReduction,
            candidate.CrowdCount);
        return true;
    }

    public bool TryGetAgeImprovementLeaderboardEntry(string athleteSlug, string clock, out AgeImprovementLeaderboardEntry entry)
    {
        entry = null!;
        var normalized = NormalizeAthleteSlug(athleteSlug);
        if (string.IsNullOrWhiteSpace(normalized) ||
            (!string.Equals(clock, "pheno", StringComparison.OrdinalIgnoreCase) &&
             !string.Equals(clock, "bortz", StringComparison.OrdinalIgnoreCase)))
            return false;

        var ranked = GetAgeImprovementStandings(clock);
        var candidate = ranked.FirstOrDefault(row =>
            string.Equals(NormalizeAthleteSlug(row.Slug), normalized, StringComparison.Ordinal));
        if (candidate is null)
            return false;

        entry = candidate with { Slug = normalized };
        return true;
    }

    public bool TryGetRedemptionArcEntry(string athleteSlug, string clock, out AgeImprovementLeaderboardEntry entry)
    {
        if (TryGetAgeImprovementLeaderboardEntry(athleteSlug, clock, out entry) && entry.Improvement < 0)
            return true;

        entry = null!;
        return false;
    }

    private void SyncPhenoAgeTop10Placements(IEnumerable<PhenoStatsCalculator.Result> scores,
        IReadOnlyDictionary<string, string> signatures, IReadOnlySet<string> correctedSlugs)
    {
        var byEventSlug = signatures.ToDictionary(row => NormalizeAthleteSlug(row.Key), row => row.Value, StringComparer.OrdinalIgnoreCase);
        _eventDataService.SyncPhenoAgeTop10Events(
            BuildBiologicalAgeLeaderboard("pheno", scores), byEventSlug, correctedSlugs, DateTime.UtcNow);
    }

    public bool TryGetBiologicalAgeLeaderboardEntry(string athleteSlug, string clock, out BiologicalAgeLeaderboardEntry entry)
    {
        var normalized = NormalizeAthleteSlug(athleteSlug);
        entry = GetBiologicalAgeLeaderboard(clock).FirstOrDefault(row => row.Slug == normalized)!;
        return entry is not null;
    }

    internal IReadOnlyList<BiologicalAgeLeaderboardEntry> GetBiologicalAgeLeaderboard(string clock) =>
        BuildBiologicalAgeLeaderboard(clock, GetAthletesSnapshot(), DateTime.UtcNow.Date);

    internal static IReadOnlyList<BiologicalAgeLeaderboardEntry> BuildBiologicalAgeLeaderboard(
        string clock, JsonArray athletes, DateTime asOf) =>
        BuildBiologicalAgeLeaderboard(clock, PhenoStatsCalculator.BuildAll(athletes, asOf).Values);

    private static IReadOnlyList<BiologicalAgeLeaderboardEntry> BuildBiologicalAgeLeaderboard(
        string clock, IEnumerable<PhenoStatsCalculator.Result> scores)
    {
        if (!string.Equals(clock, "pheno", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(clock, "bortz", StringComparison.OrdinalIgnoreCase))
            return [];
        var useBortz = string.Equals(clock, "bortz", StringComparison.OrdinalIgnoreCase);
        var ranked = scores
            .Where(result => result.DobUtc.HasValue)
            .Select(result => new
            {
                Result = result,
                BiologicalAge = (useBortz ? result.BortzRankResult : result.PhenoRankResult)?.BiologicalAge,
                AgeReduction = useBortz ? result.BortzAgeReduction : result.AgeReduction,
                SubmissionCount = useBortz ? result.BortzSubmissionCount : result.SubmissionCount
            })
            .Where(row =>
                row.SubmissionCount > 0 &&
                row.BiologicalAge.HasValue &&
                double.IsFinite(row.BiologicalAge.Value) &&
                row.AgeReduction.HasValue &&
                double.IsFinite(row.AgeReduction.Value))
            .OrderBy(row => row.AgeReduction!.Value)
            .ThenBy(row => row.Result.DobUtc!.Value)
            .ThenBy(row => row.Result.Name, StringComparer.Ordinal)
            .ToList();

        return ranked.Select((row, index) => new BiologicalAgeLeaderboardEntry(
            NormalizeAthleteSlug(row.Result.Slug), row.Result.Name,
            useBortz ? "bortz" : "pheno", index + 1,
            row.BiologicalAge!.Value, row.AgeReduction!.Value)).ToList();
    }

    private IReadOnlyList<CrowdAgeRankCandidate> GetCrowdAgeRankCandidates(DateTime? asOfUtc = null)
    {
        lock (_athletesJsonLock)
            return BuildCrowdAgeRankCandidates(_athletes, (asOfUtc ?? DateTime.UtcNow).Date);
    }

    private static List<CrowdAgeRankCandidate> BuildCrowdAgeRankCandidates(JsonArray athletes, DateTime asOf)
    {
        var list = new List<CrowdAgeRankCandidate>();
        foreach (var o in athletes.OfType<JsonObject>())
        {
            var slug = o["AthleteSlug"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(slug)) continue;

            if (o["CrowdAge"] is not JsonValue cv || !cv.TryGetValue<double>(out var crowdAge) || !double.IsFinite(crowdAge))
                continue;

            int crowdCount = 0;
            if (o["CrowdCount"] is JsonValue cc && cc.TryGetValue<int>(out var cnt))
                crowdCount = cnt;
            if (crowdCount < CrowdAgeLeaderboardMinimumGuessCount) continue;

            var name = o["DisplayName"]?.GetValue<string>() ?? o["Name"]?.GetValue<string>() ?? slug;
            if (AthleteBirthDate.ReadUtc(o) is not { } dobUtc)
                continue;

            var chronologicalAge = CalculateAgeAtDate(dobUtc, asOf);
            var crowdAgeReduction = crowdAge - chronologicalAge;

            list.Add(new CrowdAgeRankCandidate(slug, name, crowdAge, crowdAgeReduction, crowdCount, dobUtc));
        }

        return list;
    }

    private IReadOnlyList<(string Slug, int Place, double CrowdAge, int CrowdCount)> GetCrowdAgeTop10Snapshot(DateTime asOfUtc)
    {
        return CompetitionRanking.SortByCrowdAgeRules(GetCrowdAgeRankCandidates(asOfUtc))
            .Take(10)
            .Select((candidate, index) => (
                candidate.Slug,
                Place: index + 1,
                candidate.CrowdAge,
                candidate.CrowdCount))
            .ToList();
    }

    private void SyncCrowdAgeTop10Placements(DateTime asOfUtc, bool emitEvents, IEnumerable<string>? eventSubjectSlugs = null)
    {
        var currentTop10 = GetCrowdAgeTop10Snapshot(asOfUtc);
        var currentBySlug = currentTop10.ToDictionary(x => x.Slug, x => x, StringComparer.OrdinalIgnoreCase);
        var eventSubjects = BuildTop10EventSubjectSet(emitEvents, eventSubjectSlugs);
        var changed = new List<(string AthleteSlug, DateTime OccurredAtUtc, int Place, int? PreviousPlace, string? PreviousSlug, double CrowdAge, int CrowdCount)>();
        var nowUtc = DateTime.UtcNow;

        _db.Run(sqlite =>
        {
            using var tx = sqlite.BeginTransaction();

            using var select = sqlite.CreateCommand();
            select.Transaction = tx;
            select.CommandText = $"SELECT Key, {CrowdAgeTop10PlacementColumn} FROM Athletes";

            var stored = new List<(string Slug, int? Place)>();
            using (var r = select.ExecuteReader())
            {
                while (r.Read())
                {
                    var slug = r.GetString(0);
                    var place = r.IsDBNull(1) ? (int?)null : r.GetInt32(1);
                    stored.Add((slug, place));
                }
            }

            var previousSlugByPlace = stored
                .Where(x => x.Place is >= 1 and <= 10)
                .GroupBy(x => x.Place!.Value)
                .ToDictionary(g => g.Key, g => g.First().Slug);

            using var update = sqlite.CreateCommand();
            update.Transaction = tx;
            update.CommandText = $"UPDATE Athletes SET {CrowdAgeTop10PlacementColumn}=@place WHERE Key=@slug";
            var pPlace = update.Parameters.Add("@place", SqliteType.Integer);
            var pSlug = update.Parameters.Add("@slug", SqliteType.Text);

            foreach (var (slug, previousPlace) in stored)
            {
                currentBySlug.TryGetValue(slug, out var current);
                int? currentPlace = current.Place is >= 1 and <= 10 ? current.Place : null;

                if (emitEvents &&
                    currentPlace.HasValue &&
                    previousPlace != currentPlace)
                {
                    previousSlugByPlace.TryGetValue(currentPlace.Value, out var previousSlug);
                    if (string.Equals(previousSlug, slug, StringComparison.OrdinalIgnoreCase))
                        previousSlug = null;

                    if (ShouldEmitTop10PlacementChangeEvent(slug, previousPlace, currentPlace.Value, previousSlug, eventSubjects))
                    {
                        changed.Add((
                            slug,
                            nowUtc,
                            currentPlace.Value,
                            previousPlace,
                            previousSlug,
                            current.CrowdAge,
                            current.CrowdCount));
                    }
                }

                if (previousPlace == currentPlace) continue;

                pPlace.Value = currentPlace.HasValue ? currentPlace.Value : DBNull.Value;
                pSlug.Value = slug;
                update.ExecuteNonQuery();
            }

            tx.Commit();
        });

        if (changed.Count > 0)
            _eventDataService.CreateCrowdAgeTop10ChangeEvents(changed);
    }

    private IReadOnlyList<AgeImprovementLeaderboardEntry> GetAgeImprovementStandings(string clock) =>
        AgeImprovementRanking.Rank(PhenoStatsCalculator.BuildAll(GetAthletesSnapshot(), DateTime.UtcNow.Date).Values, clock);

    private void SyncAgeImprovementTop10Placements(IEnumerable<PhenoStatsCalculator.Result> scores, IReadOnlySet<string> changed)
    {
        var subjects = BuildTop10EventSubjectSet(emitEvents: true, changed);
        SyncAgeImprovementTop10Placements("pheno", PhenoImprovementTop10PlacementColumn, scores, subjects);
        SyncAgeImprovementTop10Placements("bortz", BortzImprovementTop10PlacementColumn, scores, subjects);
    }

    private void SyncAgeImprovementTop10Placements(
        string clock,
        string placementColumn,
        IEnumerable<PhenoStatsCalculator.Result> scores,
        IReadOnlySet<string> eventSubjects)
    {
        var currentBySlug = AgeImprovementRanking.Rank(scores, clock)
            .Take(10)
            .ToDictionary(row => row.Slug, StringComparer.OrdinalIgnoreCase);
        var changed = new List<(string AthleteSlug, DateTime OccurredAtUtc, string Clock, int Place, int? PreviousPlace, string? PreviousSlug, double Improvement, double AgeReduction)>();
        var nowUtc = DateTime.UtcNow;

        _db.Run(sqlite =>
        {
            using var tx = sqlite.BeginTransaction();

            using var select = sqlite.CreateCommand();
            select.Transaction = tx;
            select.CommandText = $"SELECT Key, {placementColumn} FROM Athletes";

            var stored = new List<(string Slug, int? Place)>();
            using (var r = select.ExecuteReader())
            {
                while (r.Read())
                {
                    var slug = r.GetString(0);
                    var place = r.IsDBNull(1) ? (int?)null : r.GetInt32(1);
                    stored.Add((slug, place));
                }
            }

            var previousSlugByPlace = stored
                .Where(x => x.Place is >= 1 and <= 10)
                .GroupBy(x => x.Place!.Value)
                .ToDictionary(g => g.Key, g => g.First().Slug);

            using var update = sqlite.CreateCommand();
            update.Transaction = tx;
            update.CommandText = $"UPDATE Athletes SET {placementColumn}=@place WHERE Key=@slug";
            var pPlace = update.Parameters.Add("@place", SqliteType.Integer);
            var pSlug = update.Parameters.Add("@slug", SqliteType.Text);

            foreach (var (slug, previousPlace) in stored)
            {
                currentBySlug.TryGetValue(slug, out var current);
                int? currentPlace = current?.Rank;

                if (current is not null && previousPlace != current.Rank)
                {
                    previousSlugByPlace.TryGetValue(current.Rank, out var previousSlug);
                    if (string.Equals(previousSlug, slug, StringComparison.OrdinalIgnoreCase))
                        previousSlug = null;

                    if (ShouldEmitTop10PlacementChangeEvent(slug, previousPlace, current.Rank, previousSlug, eventSubjects))
                    {
                        changed.Add((
                            slug,
                            nowUtc,
                            clock,
                            current.Rank,
                            previousPlace,
                            previousSlug,
                            current.Improvement,
                            current.AgeReduction));
                    }
                }

                if (previousPlace == currentPlace) continue;

                pPlace.Value = currentPlace.HasValue ? currentPlace.Value : DBNull.Value;
                pSlug.Value = slug;
                update.ExecuteNonQuery();
            }

            tx.Commit();
        });

        if (changed.Count > 0)
            _eventDataService.CreateAgeImprovementTop10ChangeEvents(changed, skipIfExists: true);
    }

    private static HashSet<string> BuildTop10EventSubjectSet(bool emitEvents, IEnumerable<string>? eventSubjectSlugs)
    {
        if (!emitEvents)
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        return (eventSubjectSlugs ?? Enumerable.Empty<string>())
            .Where(slug => !string.IsNullOrWhiteSpace(slug))
            .Select(slug => slug.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    internal static bool ShouldEmitTop10PlacementChangeEvent(
        string slug,
        int? previousPlace,
        int currentPlace,
        string? previousSlug,
        IReadOnlySet<string> eventSubjectSlugs)
    {
        if (string.IsNullOrWhiteSpace(slug) || !eventSubjectSlugs.Contains(slug))
            return false;

        if (string.IsNullOrWhiteSpace(previousSlug))
            return false;

        return !previousPlace.HasValue || currentPlace < previousPlace.Value;
    }

    private static double CalculateAgeAtDate(DateTime birthDateUtc, DateTime atDateUtc)
    {
        return Math.Round((atDateUtc.Date - birthDateUtc.Date).TotalDays / 365.2425, 2);
    }

    public IReadOnlyList<string> GetRecentNewcomersForX()
    {
        var cutoff = DateTime.UtcNow.AddDays(-7);
        var active = GetActiveAthleteSlugs();
        return ReadAthleteJoinDates()
            .Where(row => row.Value >= cutoff && active.Contains(row.Key))
            .Select(row => row.Key)
            .ToList();
    }

    public string? GetBestDomainWinnerSlug(string domainKey)
    {
        var label = BestDomainBadgeLabelForDomainKey(domainKey);
        if (label is null) return null;
        var labels = BadgeLabelQueryVariants(label);
        return _db.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            var labelPlaceholders = AddBadgeLabelParameters(cmd, labels);
            cmd.CommandText =
                "SELECT DISTINCT AthleteSlug FROM BadgeAwards " +
                $"WHERE BadgeLabel IN ({labelPlaceholders}) AND LeagueCategory='Global' AND Place=1 " +
                "LIMIT 2";
            using var r = cmd.ExecuteReader();
            string? onlyHolder = null;
            while (r.Read())
            {
                var slug = r.GetString(0);
                if (string.IsNullOrWhiteSpace(slug))
                    continue;

                if (onlyHolder is null)
                {
                    onlyHolder = slug;
                    continue;
                }

                return null;
            }

            return onlyHolder;
        });
    }

    private static string? BestDomainBadgeLabelForDomainKey(string? domainKey)
    {
        var normalizedDomain = (domainKey ?? string.Empty)
            .Trim()
            .Replace('-', '_')
            .Replace(' ', '_')
            .ToLowerInvariant();

        return normalizedDomain switch
        {
            "liver" => "Best domain – liver",
            "kidney" => "Best domain – kidney",
            "metabolic" => "Best domain – metabolic",
            "inflammation" => "Best domain – inflammation",
            "immune" => "Best domain – immune",
            "vitamin_d" => "Best domain – vitamin D",
            _ => null
        };
    }

    internal SocialEventSkipReason? SupersededAnnouncementReason(EventType type, string text)
    {
        if (type == EventType.BadgeAward)
            return IsCurrentBadgeAward(text) ? null : SocialEventSkipReason.SupersededBadgeAward;

        if (type != EventType.NewRank || !EventHelpers.TryExtractSlug(text, out var slug)
            || !EventHelpers.TryExtractRank(text, out var claimedRank)) return null;

        lock (_athletesJsonLock)
        {
            var athlete = FindAthleteBySlugLocked(slug);
            return athlete is not null && athlete.TryGetPropertyValue("CurrentPlacement", out var published)
                && published?.GetValue<int>() != claimedRank
                ? SocialEventSkipReason.SupersededUltimateRank : null;
        }
    }

    public bool IsCurrentBadgeAward(string text)
    {
        if (!EventHelpers.TryExtractBadgeLabel(text, out var label) ||
            !EventHelpers.TryExtractSlug(text, out var slug) ||
            !EventHelpers.TryExtractCategory(text, out var category)) return false;
        EventHelpers.TryExtractValue(text, out var value);
        var hasPlace = EventHelpers.TryExtractPlace(text, out var place);
        var normalizedLabel = EventHelpers.NormalizeBadgeLabel(label);
        var requiresSingleHolder = normalizedLabel is "Pheno Age best improvement" or "Bortz Age best improvement" ||
            (EventHelpers.TryExtractSolo(text, out var solo) && solo);
        return _db.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            var labels = AddBadgeLabelParameters(cmd, BadgeLabelQueryVariants(label));
            cmd.CommandText = $"""
                SELECT COUNT(DISTINCT AthleteSlug), COALESCE(MAX(AthleteSlug = @slug COLLATE NOCASE), 0)
                    FROM BadgeAwards WHERE BadgeLabel IN ({labels})
                      AND LeagueCategory = @category COLLATE NOCASE
                      AND COALESCE(LeagueValue, '') = @value COLLATE NOCASE
                      AND Place IS @place;
                """;
            cmd.Parameters.AddWithValue("@slug", slug);
            cmd.Parameters.AddWithValue("@category", category);
            cmd.Parameters.AddWithValue("@value", value ?? "");
            cmd.Parameters.AddWithValue("@place", hasPlace ? place : DBNull.Value);
            using var reader = cmd.ExecuteReader();
            return reader.Read() && reader.GetInt32(1) != 0 && (!requiresSingleHolder || reader.GetInt32(0) == 1);
        });
    }

    public bool HasSingleGlobalPlaceOneBadgeHolder(string badgeLabel)
    {
        if (string.IsNullOrWhiteSpace(badgeLabel))
            return false;

        var labels = BadgeLabelQueryVariants(badgeLabel);
        return _db.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            var labelPlaceholders = AddBadgeLabelParameters(cmd, labels);
            cmd.CommandText =
                "SELECT DISTINCT AthleteSlug FROM BadgeAwards " +
                $"WHERE BadgeLabel IN ({labelPlaceholders}) AND LeagueCategory='Global' AND Place=1 " +
                "LIMIT 2";

            using var r = cmd.ExecuteReader();
            string? onlyHolder = null;
            while (r.Read())
            {
                if (r.IsDBNull(0))
                    continue;

                var slug = r.GetString(0);
                if (string.IsNullOrWhiteSpace(slug))
                    continue;

                if (onlyHolder is null)
                {
                    onlyHolder = slug;
                    continue;
                }

                return false;
            }

            return !string.IsNullOrWhiteSpace(onlyHolder);
        });
    }

    private static string AddBadgeLabelParameters(SqliteCommand cmd, IReadOnlyList<string> labels)
    {
        var names = new List<string>(labels.Count);
        for (var i = 0; i < labels.Count; i++)
        {
            var name = $"@badgeLabel{i}";
            cmd.Parameters.AddWithValue(name, labels[i]);
            names.Add(name);
        }

        return string.Join(",", names);
    }

    private static IReadOnlyList<string> BadgeLabelQueryVariants(string badgeLabel)
    {
        var canonical = EventHelpers.NormalizeBadgeLabel(badgeLabel);
        var variants = new HashSet<string>(StringComparer.Ordinal)
        {
            canonical,
            canonical.Replace(" – ", " - ", StringComparison.Ordinal)
        };

        switch (canonical)
        {
            case "Chronological age – oldest":
                variants.Add("Chronological Age – Oldest");
                variants.Add("Chronological Age - Oldest");
                break;
            case "Chronological age – youngest":
                variants.Add("Chronological Age – Youngest");
                variants.Add("Chronological Age - Youngest");
                break;
            case "Pheno Age – lowest":
                variants.Add("PhenoAge – Lowest");
                variants.Add("PhenoAge - Lowest");
                break;
            case "Bortz Age – lowest":
                variants.Add("Bortz Age – Lowest");
                variants.Add("Bortz Age - Lowest");
                break;
            case "Crowd – most guessed":
                variants.Add("Crowd – Most Guessed");
                variants.Add("Crowd - Most Guessed");
                break;
            case "Crowd – age gap (chrono−crowd)":
                variants.Add("Crowd – Age Gap (Chrono−Crowd)");
                variants.Add("Crowd - Age Gap (Chrono−Crowd)");
                break;
            case "Crowd Age – lowest":
                variants.Add("Crowd Age – lowest");
                variants.Add("Crowd Age - lowest");
                variants.Add("Crowd – Lowest Crowd Age");
                variants.Add("Crowd - Lowest Crowd Age");
                variants.Add("Crowd – lowest crowd age");
                variants.Add("Crowd - lowest crowd age");
                break;
            case "First applicants":
                variants.Add("First Applicants");
                break;
            case "Perfect application":
                variants.Add("Perfect Application");
                break;
        }

        if (canonical.StartsWith("Best domain – ", StringComparison.Ordinal))
        {
            var domain = canonical["Best domain – ".Length..].Trim();
            var legacyDomain = string.Equals(domain, "vitamin D", StringComparison.Ordinal)
                ? "Vitamin D"
                : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(domain);
            variants.Add("Best Domain – " + legacyDomain);
            variants.Add("Best Domain - " + legacyDomain);
        }

        return variants.Where(v => !string.IsNullOrWhiteSpace(v)).ToArray();
    }

    public IReadOnlyList<string> GetTop3SlugsForLeague(string leagueSlug)
    {
        return GetLeagueSlugsInRankOrder(leagueSlug)
            .Take(3)
            .ToList();
    }

    public int GetLeagueFieldSize(string leagueSlug)
    {
        return GetLeagueSlugsInRankOrder(leagueSlug).Count;
    }

    public int GetLeagueBortzFieldSize(string leagueSlug)
    {
        return GetLeagueSlugsInRankOrder(leagueSlug, requireBortz: true).Count;
    }

    public IReadOnlyList<string> GetLeagueSlugsInRankOrder(string leagueSlug, bool requireBortz = false)
    {
        if (string.Equals(leagueSlug, "bortz", StringComparison.OrdinalIgnoreCase))
            return GetLeagueSlugsInRankOrder("ultimate", requireBortz: true);

        if (string.Equals(leagueSlug, "pheno", StringComparison.OrdinalIgnoreCase))
        {
            // The Pheno view includes the same field as Ultimate, without the Pro-first rule.
            var stats = PhenoStatsCalculator.BuildAll(GetAthletesSnapshot(), DateTime.UtcNow.Date);
            return CompetitionRanking.SortByCompetitionRules(stats.Values
                    .Where(result => result.DobUtc.HasValue)
                    .Select(result => new CompetitionRankCandidate(
                        result.Slug, result.Name, false, result.AgeReduction ?? 0, result.DobUtc!.Value)))
                .Select(candidate => candidate.Slug)
                .ToList();
        }

        if (!requireBortz && string.Equals(leagueSlug, "crowd", StringComparison.OrdinalIgnoreCase))
        {
            return CompetitionRanking.SortByCrowdAgeRules(GetCrowdAgeRankCandidates())
                .Select(t => t.Slug)
                .ToList();
        }

        if (!requireBortz &&
            (string.Equals(leagueSlug, "improvement", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(leagueSlug, "pheno-improvement", StringComparison.OrdinalIgnoreCase)))
        {
            return GetAgeImprovementStandings("pheno")
                .Select(t => t.Slug)
                .ToList();
        }

        if (!requireBortz && string.Equals(leagueSlug, "bortz-improvement", StringComparison.OrdinalIgnoreCase))
        {
            return GetAgeImprovementStandings("bortz")
                .Select(t => t.Slug)
                .ToList();
        }

        var snapshot = GetAthletesSnapshot();
        var order = BuildRankingsOrder(snapshot, DateTime.UtcNow);
        if (order.Count == 0) return Array.Empty<string>();
        if (string.Equals(leagueSlug, "ultimate", StringComparison.OrdinalIgnoreCase))
        {
            return order.OfType<JsonObject>()
                .Where(o => !requireBortz || o["LowestBortzAge"] is JsonValue)
                .Select(o => o["AthleteSlug"]?.GetValue<string>())
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Cast<string>()
                .ToList();
        }

        var divisionBySlug = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var generationBySlug = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var exclusiveBySlug = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var o in snapshot.OfType<JsonObject>())
        {
            var slug = o["AthleteSlug"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(slug)) continue;
            var div = o["Division"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(div)) divisionBySlug[slug] = div;
            var gen = GenerationResolver.ResolveFromAthleteJson(o);
            if (!string.IsNullOrWhiteSpace(gen)) generationBySlug[slug] = gen;
            var ex = o["ExclusiveLeague"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(ex)) exclusiveBySlug[slug] = ex;
        }

        string? targetDivision = leagueSlug?.ToLowerInvariant() switch { "mens" => "Men's", "womens" => "Women's", "open" => "Open", _ => null };
        string? targetGeneration = leagueSlug?.ToLowerInvariant() switch
        {
            "16th-century" => "16th Century",
            "silent-generation" => "Silent Generation",
            "baby-boomers" => "Baby Boomers",
            "gen-x" => "Gen X",
            "millennials" => "Millennials",
            "gen-z" => "Gen Z",
            "gen-alpha" => "Gen Alpha",
            _ => null
        };
        string? targetExclusive = string.Equals(leagueSlug, "prosperan", StringComparison.OrdinalIgnoreCase) ? "Prosperan" : null;
        var isAmateur = string.Equals(leagueSlug, "amateur", StringComparison.OrdinalIgnoreCase);
        if (targetDivision == null && targetGeneration == null && targetExclusive == null && !isAmateur)
            return Array.Empty<string>();

        var list = new List<string>();
        foreach (var o in order.OfType<JsonObject>())
        {
            var slug = o["AthleteSlug"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(slug)) continue;
            if (requireBortz && o["LowestBortzAge"] is not JsonValue) continue;
            var match = targetDivision != null && divisionBySlug.TryGetValue(slug, out var d) && string.Equals(d, targetDivision, StringComparison.OrdinalIgnoreCase)
                || targetGeneration != null && generationBySlug.TryGetValue(slug, out var g) && string.Equals(g, targetGeneration, StringComparison.OrdinalIgnoreCase)
                || targetExclusive != null && exclusiveBySlug.TryGetValue(slug, out var e) && string.Equals(e, targetExclusive, StringComparison.OrdinalIgnoreCase)
                || isAmateur && o["LowestBortzAge"] is not JsonValue;
            if (match)
                list.Add(slug);
        }

        return list;
    }

    private void HydrateStandingsIntoAthletesJson(ScoredRoster standings, IReadOnlyDictionary<string, DateTime> joinDates)
    {
        var cutoffUtc = DateTime.UtcNow - NewAthleteWindow;
        lock (_athletesJsonLock)
        {
            foreach (var athlete in _athletes.OfType<JsonObject>())
            {
                var slug = athlete["AthleteSlug"]!.GetValue<string>();
                standings.Scores.TryGetValue(slug, out var stats);
                SetImprovement(athlete, "PhenoAgeImprovementFromWorst", stats?.PhenoAgeImprovementFromWorst);
                SetImprovement(athlete, "BortzAgeImprovementFromWorst", stats?.BortzAgeImprovementFromWorst);
                athlete["IsNew"] = joinDates.TryGetValue(slug, out var joinedAt) && joinedAt >= cutoffUtc;
                athlete["CurrentPlacement"] = standings.Ranks.TryGetValue(slug, out var rank) ? rank : null;
            }
        }

        static void SetImprovement(JsonObject athlete, string key, double? improvement)
        {
            if (improvement is double value && double.IsFinite(value)) athlete[key] = value;
            else athlete.Remove(key);
        }
    }

    // Public entry-point so other services (e.g., BadgeDataService) can trigger a badges refresh.
    public void RefreshBadgesFromDatabase()
    {
        using var operation = _reloadOperations.Enter();
        _reloadLock.Wait();
        try
        {
            HydrateBadgesIntoAthletesJson();
        }
        finally
        {
            _reloadLock.Release();
        }
    }

    // badges from BadgeAwards -> injected into athlete JSON objects
    private void HydrateBadgesIntoAthletesJson()
    {
        // Schema (BadgeAwards): BadgeLabel, LeagueCategory, LeagueValue, Place, AthleteSlug, DefinitionHash, UpdatedAt
        var byAthlete = new Dictionary<string, JsonArray>(StringComparer.OrdinalIgnoreCase);

        try
        {
            _db.Run(sqlite =>
            {
                using var cmd = sqlite.CreateCommand();
                cmd.CommandText = "SELECT BadgeLabel, LeagueCategory, LeagueValue, Place, AthleteSlug FROM BadgeAwards";
                using var r = cmd.ExecuteReader();

                while (r.Read())
                {
                    var label = r.GetString(0);
                    var cat = r.GetString(1);
                    var val = r.IsDBNull(2) ? null : r.GetString(2);
                    int? place = r.IsDBNull(3) ? (int?)null : r.GetInt32(3);
                    var slug = r.GetString(4);

                    if (!byAthlete.TryGetValue(slug, out var list))
                    {
                        list = new JsonArray();
                        byAthlete[slug] = list;
                    }

                    var badge = new JsonObject
                    {
                        ["Label"] = label,
                        ["LeagueCategory"] = cat,
                        ["LeagueValue"] = val is null ? null : JsonValue.Create(val),
                        ["Place"] = place is int p ? JsonValue.Create(p) : null
                    };
                    list.Add(badge);
                }
            });
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 1 /* no such table: BadgeAwards */)
        {
            // If BadgeAwards doesn't exist yet, we leave badges empty.
        }

        lock (_athletesJsonLock)
        {
            foreach (var athleteJson in _athletes.OfType<JsonObject>())
            {
                var slug = athleteJson["AthleteSlug"]?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(slug))
                {
                    athleteJson["Badges"] = new JsonArray();
                    continue;
                }

                if (byAthlete.TryGetValue(slug, out var arr))
                    athleteJson["Badges"] = arr;
                else
                    athleteJson["Badges"] = new JsonArray();
            }
        }
    }

    public void UpdateAthletesJsonInPlace(Action<JsonObject> mutator)
    {
        if (mutator is null) throw new ArgumentNullException(nameof(mutator));

        lock (_athletesJsonLock)
        {
            foreach (var o in _athletes.OfType<JsonObject>())
                mutator(o);
        }
    }

    // Rank and badge events are written in separate transactions during reload.
    // Read them under the publication lock so a dispatcher sees the whole update.
    internal T ReadPublishedEvents<T>(Func<T> read)
    {
        lock (_athletesJsonLock) return read();
    }

    public JsonArray GetAthletesSnapshot()
    {
        lock (_athletesJsonLock)
            return (JsonArray)_athletes.DeepClone();
    }

    public JsonObject? GetAthleteSnapshot(string slug)
    {
        lock (_athletesJsonLock)
            return (JsonObject?)FindAthleteBySlugLocked(slug)?.DeepClone();
    }

    public JsonObject? GetArchivedProfile(string slug)
    {
        lock (_athletesJsonLock)
            return (JsonObject?)FindAthleteBySlug(_archivedProfiles, slug)?.DeepClone();
    }

    public JsonArray GetArchivedProfiles()
    {
        lock (_athletesJsonLock)
            return (JsonArray)_archivedProfiles.DeepClone();
    }

    internal bool HasPublicProfile(string slug)
    {
        lock (_athletesJsonLock)
            return FindAthleteBySlugLocked(slug) is not null || FindAthleteBySlug(_archivedProfiles, slug) is not null;
    }

    internal string?[] GetPublicProfileFlags()
    {
        lock (_athletesJsonLock)
            return _athletes.Concat(_archivedProfiles).OfType<JsonObject>().Select(athlete => athlete["Flag"]?.GetValue<string>())
                .Distinct(StringComparer.Ordinal).ToArray();
    }

    internal int AthleteCount
    {
        get
        {
            lock (_athletesJsonLock)
                return _athletes.Count;
        }
    }

    internal Func<string, string> GetEventFeedAthleteNames()
    {
        lock (_athletesJsonLock)
            return EventFeedText.AthleteNames(_athletes.Concat(_archivedProfiles));
    }

    // The caller holds _athletesJsonLock while reading the returned object.
    private JsonObject? FindAthleteBySlugLocked(string slug) => FindAthleteBySlug(_athletes, slug);

    internal static JsonObject? FindAthleteBySlug(JsonArray athletes, string slug) =>
        athletes.OfType<JsonObject>().FirstOrDefault(athlete =>
            string.Equals(athlete["AthleteSlug"]?.GetValue<string>(), slug, StringComparison.OrdinalIgnoreCase));

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        var reloadOperationsDrained = _reloadOperations.StopAndDrainAsync();
        _db.DatabaseChanged -= OnDatabaseChanged;
        _athleteWatcher.Dispose();
        _reloadWorkerCts.Cancel();

        try
        {
            // Cancellation stops debounce and source I/O before publication. If
            // atomic snapshot publication has already begun, join it to completion
            // before the database and synchronization primitives can be disposed.
            _reloadWorkerTask.GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
        }

        reloadOperationsDrained.GetAwaiter().GetResult();
        _reloadWorkerCts.Dispose();
        _reloadSignal.Dispose();
        _reloadLock.Dispose();
        GC.SuppressFinalize(this);
    }

    private HashSet<string> EnsureDbRowsForNewAthletes(JsonArray athletes, DateTime joinedAtUtc)
    {
        if (athletes.Count == 0) return new(StringComparer.OrdinalIgnoreCase);
        return _db.Run(sqlite =>
        {
            using var transaction = sqlite.BeginTransaction();
            using var cmd = sqlite.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = "INSERT OR IGNORE INTO Athletes (Key, AgeGuesses, JoinedAt) VALUES (@k, '[]', @joined)";
            var key = cmd.Parameters.Add("@k", SqliteType.Text);
            cmd.Parameters.AddWithValue("@joined", joinedAtUtc.ToString("o"));
            var newcomers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var athlete in athletes.OfType<JsonObject>())
            {
                var slug = athlete["AthleteSlug"]!.GetValue<string>();
                key.Value = slug;
                if (cmd.ExecuteNonQuery() == 1) newcomers.Add(slug);
            }
            transaction.Commit();
            return newcomers;
        });
    }

    private Dictionary<string, string> GetCurrentProfileImageIds(StringComparer comparer, bool includeArchived = false)
    {
        lock (_athletesJsonLock)
        {
            return (includeArchived ? _athletes.Concat(_archivedProfiles) : _athletes)
                .OfType<JsonObject>()
                .Select(athlete => (
                    Slug: athlete["AthleteSlug"]?.GetValue<string>() ?? "",
                    ImageId: athlete[ProfileImageIdProperty] is JsonValue imageIdValue &&
                             imageIdValue.TryGetValue<string>(out var imageId)
                        ? imageId
                        : ""))
                .Where(item => !string.IsNullOrWhiteSpace(item.Slug))
                .ToDictionary(item => item.Slug, item => item.ImageId, comparer);
        }
    }

    private void SyncAgeGuessProfileImageIds(bool migrateLegacyGuesses)
    {
        var currentImageIds = GetCurrentProfileImageIds(StringComparer.OrdinalIgnoreCase);
        _db.Run(sqlite =>
        {
            // Acquire the write reservation before reading whole-row JSON so a
            // second app instance cannot append a guess that this migration then
            // overwrites with its stale pre-transaction copy.
            using var transaction = sqlite.BeginTransaction(deferred: false);
            var rows = new List<(string Slug, string AgeGuesses, string? StoredImageId)>();
            using (var select = sqlite.CreateCommand())
            {
                select.Transaction = transaction;
                select.CommandText = $"SELECT Key, AgeGuesses, {CrowdAgeProfileImageIdColumn} FROM Athletes";
                using var reader = select.ExecuteReader();
                while (reader.Read())
                {
                    rows.Add((
                        reader.GetString(0),
                        reader.IsDBNull(1) ? "[]" : reader.GetString(1),
                        reader.IsDBNull(2) ? null : reader.GetString(2)));
                }
            }

            using var update = sqlite.CreateCommand();
            update.Transaction = transaction;
            update.CommandText =
                $"UPDATE Athletes SET AgeGuesses=@ageGuesses, {CrowdAgeProfileImageIdColumn}=@imageId WHERE Key=@slug";
            var ageGuessesParameter = update.Parameters.Add("@ageGuesses", SqliteType.Text);
            var imageIdParameter = update.Parameters.Add("@imageId", SqliteType.Text);
            var slugParameter = update.Parameters.Add("@slug", SqliteType.Text);

            foreach (var row in rows)
            {
                var currentImageId = currentImageIds.GetValueOrDefault(row.Slug, "");
                var ageGuessesJson = row.AgeGuesses;
                var guessesChanged = false;

                // A NULL stored image ID means this row has never crossed the migration
                // boundary. Missing-ID guesses written during a compatible rollback are
                // safe to bind only while the stored and current image identities agree.
                // If they differ, stamp the guesses with the inert sentinel immediately;
                // otherwise updating the row marker could make a later restart mistake
                // those ambiguous guesses for guesses made against the new portrait.
                var storedMarkerMatchesCurrent =
                    row.StoredImageId is not null &&
                    string.Equals(row.StoredImageId, currentImageId, StringComparison.Ordinal);
                var storedImageMatchesCurrent =
                    storedMarkerMatchesCurrent &&
                    !string.IsNullOrWhiteSpace(currentImageId);
                var shouldProcessMissingGuessIds =
                    row.StoredImageId is null ||
                    (migrateLegacyGuesses && storedMarkerMatchesCurrent) ||
                    (row.StoredImageId is not null && !storedMarkerMatchesCurrent);
                if (shouldProcessMissingGuessIds)
                {
                    var guesses = JsonSerializer.Deserialize<List<JsonObject>>(ageGuessesJson) ?? [];
                    var migrationImageId = row.StoredImageId is null || storedImageMatchesCurrent
                        ? (string.IsNullOrWhiteSpace(currentImageId)
                            ? LegacyWithoutProfileImageId
                            : currentImageId)
                        : LegacyWithoutProfileImageId;
                    foreach (var guess in guesses)
                    {
                        if (guess[ProfileImageIdProperty] is JsonValue existingImageId &&
                            existingImageId.TryGetValue<string>(out var value) &&
                            !string.IsNullOrWhiteSpace(value))
                        {
                            continue;
                        }

                        guess[ProfileImageIdProperty] = migrationImageId;
                        guessesChanged = true;
                    }

                    if (guessesChanged)
                        ageGuessesJson = JsonSerializer.Serialize(guesses);
                }

                if (!guessesChanged &&
                    string.Equals(row.StoredImageId, currentImageId, StringComparison.Ordinal))
                {
                    continue;
                }

                ageGuessesParameter.Value = ageGuessesJson;
                imageIdParameter.Value = currentImageId;
                slugParameter.Value = row.Slug;
                update.ExecuteNonQuery();
            }

            transaction.Commit();
        });
    }

    private Dictionary<string, int?> LoadStoredCurrentPlacements()
    {
        var map = new Dictionary<string, int?>(StringComparer.OrdinalIgnoreCase);
        _db.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = "SELECT Key, CurrentPlacement FROM Athletes";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var key = r.GetString(0);
                int? cp = r.IsDBNull(1) ? (int?)null : r.GetInt32(1);
                map[key] = cp;
            }
        });

        return map;
    }

    private List<(string AthleteSlug, DateTime OccurredAtUtc)> SyncProTrackStates(
        ScoredRoster standings, IReadOnlySet<string> newcomers)
    {
        var current = standings.Order.Where(row => row.HasBortz).Select(row => row.Slug).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var nowUtc = DateTime.UtcNow;
        var becamePro = new List<(string AthleteSlug, DateTime OccurredAtUtc)>();

        _db.Run(sqlite =>
        {
            using var tx = sqlite.BeginTransaction();

            using var select = sqlite.CreateCommand();
            select.Transaction = tx;
            select.CommandText = $"SELECT Key, {HadBortzColumn} FROM Athletes";

            var stored = new List<(string Slug, int? HadBortz)>();
            using (var r = select.ExecuteReader())
            {
                while (r.Read())
                {
                    var slug = r.GetString(0);
                    int? hadBortz = r.IsDBNull(1) ? null : r.GetInt32(1);
                    stored.Add((slug, hadBortz));
                }
            }

            using var update = sqlite.CreateCommand();
            update.Transaction = tx;
            update.CommandText = $"UPDATE Athletes SET {HadBortzColumn}=@hadBortz WHERE Key=@slug";
            var pHadBortz = update.Parameters.Add("@hadBortz", SqliteType.Integer);
            var pSlug = update.Parameters.Add("@slug", SqliteType.Text);

            foreach (var (slug, hadBortz) in stored)
            {
                var hasBortzNow = current.Contains(slug);
                if (hadBortz == 0 && hasBortzNow && !newcomers.Contains(slug))
                {
                    becamePro.Add((slug, nowUtc));
                }

                var currentValue = hasBortzNow ? 1 : 0;
                if (hadBortz == currentValue) continue;

                pHadBortz.Value = currentValue;
                pSlug.Value = slug;
                update.ExecuteNonQuery();
            }

            tx.Commit();
        });

        return becamePro;
    }

    private List<(string AthleteSlug, DateTime OccurredAtUtc, string Clock, double PreviousAge, double NewAge)> SyncBestBioAgeStates(
        IReadOnlyDictionary<string, PhenoStatsCalculator.Result> scores,
        IReadOnlySet<string> changed,
        IReadOnlySet<string> newcomers)
    {
        var improvements = new List<(string AthleteSlug, DateTime OccurredAtUtc, string Clock, double PreviousAge, double NewAge)>();
        var eventDateCorrections = new List<(string AthleteSlug, string Clock, double NewAge, DateTime ResultDateUtc)>();

        _db.Run(sqlite =>
        {
            using var tx = sqlite.BeginTransaction();

            using var select = sqlite.CreateCommand();
            select.Transaction = tx;
            select.CommandText =
                $"SELECT Key, {LastLowestPhenoAgeColumn}, {LastLowestBortzAgeColumn}, " +
                $"{LastLowestPhenoAgeDateColumn}, {LastLowestBortzAgeDateColumn} FROM Athletes";

            var stored = new List<(string Slug, double? LastPheno, double? LastBortz, DateTime? LastPhenoDateUtc, DateTime? LastBortzDateUtc)>();
            using (var r = select.ExecuteReader())
            {
                while (r.Read())
                {
                    var slug = r.GetString(0);
                    var lastPheno = r.IsDBNull(1) ? (double?)null : r.GetDouble(1);
                    var lastBortz = r.IsDBNull(2) ? (double?)null : r.GetDouble(2);
                    var lastPhenoDateUtc = r.IsDBNull(3) ? null : ParseStoredResultDate(r.GetString(3));
                    var lastBortzDateUtc = r.IsDBNull(4) ? null : ParseStoredResultDate(r.GetString(4));
                    stored.Add((slug, lastPheno, lastBortz, lastPhenoDateUtc, lastBortzDateUtc));
                }
            }

            using var update = sqlite.CreateCommand();
            update.Transaction = tx;
            update.CommandText =
                $"UPDATE Athletes SET {LastLowestPhenoAgeColumn}=@pheno, {LastLowestBortzAgeColumn}=@bortz, " +
                $"{LastLowestPhenoAgeDateColumn}=@phenoDate, {LastLowestBortzAgeDateColumn}=@bortzDate WHERE Key=@slug";
            var pPheno = update.Parameters.Add("@pheno", SqliteType.Real);
            var pBortz = update.Parameters.Add("@bortz", SqliteType.Real);
            var pPhenoDate = update.Parameters.Add("@phenoDate", SqliteType.Text);
            var pBortzDate = update.Parameters.Add("@bortzDate", SqliteType.Text);
            var pSlug = update.Parameters.Add("@slug", SqliteType.Text);

            foreach (var (slug, lastPheno, lastBortz, lastPhenoDateUtc, lastBortzDateUtc) in stored)
            {
                scores.TryGetValue(slug, out var result);
                // The no-submission pheno fallback is a ranking score, never a personal best.
                var currentPheno = result is { SubmissionCount: > 0, LowestPhenoAge: double pheno } && double.IsFinite(pheno)
                    ? result.LowestPhenoAge : null;
                var currentBortz = result is { BortzSubmissionCount: > 0, LowestBortzAge: double bortz } && double.IsFinite(bortz)
                    ? result.LowestBortzAge : null;
                var currentPhenoDateUtc = currentPheno.HasValue ? result?.LowestPhenoAgeDateUtc : null;
                var currentBortzDateUtc = currentBortz.HasValue ? result?.LowestBortzAgeDateUtc : null;
                var canEmit = changed.Contains(slug) && !newcomers.Contains(slug);

                if (!lastPhenoDateUtc.HasValue && currentPheno.HasValue && currentPhenoDateUtc.HasValue)
                    eventDateCorrections.Add((slug, "pheno", currentPheno.Value, currentPhenoDateUtc.Value));

                if (!lastBortzDateUtc.HasValue && currentBortz.HasValue && currentBortzDateUtc.HasValue)
                    eventDateCorrections.Add((slug, "bortz", currentBortz.Value, currentBortzDateUtc.Value));

                if (ShouldEmitBiologicalAgeImprovement(canEmit, lastPheno, lastPhenoDateUtc, currentPheno, currentPhenoDateUtc))
                    improvements.Add((slug, currentPhenoDateUtc!.Value, "pheno", lastPheno!.Value, currentPheno!.Value));

                if (ShouldEmitBiologicalAgeImprovement(canEmit, lastBortz, lastBortzDateUtc, currentBortz, currentBortzDateUtc))
                    improvements.Add((slug, currentBortzDateUtc!.Value, "bortz", lastBortz!.Value, currentBortz!.Value));

                if (SameNullableDouble(lastPheno, currentPheno) &&
                    SameNullableDouble(lastBortz, currentBortz) &&
                    SameNullableDate(lastPhenoDateUtc, currentPhenoDateUtc) &&
                    SameNullableDate(lastBortzDateUtc, currentBortzDateUtc))
                    continue;

                pPheno.Value = currentPheno.HasValue ? currentPheno.Value : DBNull.Value;
                pBortz.Value = currentBortz.HasValue ? currentBortz.Value : DBNull.Value;
                pPhenoDate.Value = currentPhenoDateUtc.HasValue ? currentPhenoDateUtc.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : DBNull.Value;
                pBortzDate.Value = currentBortzDateUtc.HasValue ? currentBortzDateUtc.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : DBNull.Value;
                pSlug.Value = slug;
                update.ExecuteNonQuery();
            }

            tx.Commit();
        });

        if (eventDateCorrections.Count > 0)
            _eventDataService.ReconcileBiologicalAgeImprovementEventDates(eventDateCorrections);

        return improvements;
    }

    private static bool IsImproved(double? previous, double? current)
    {
        return previous.HasValue &&
               current.HasValue &&
               double.IsFinite(previous.Value) &&
               double.IsFinite(current.Value) &&
               current.Value < previous.Value;
    }

    internal static bool ShouldEmitBiologicalAgeImprovement(
        bool canEmit,
        double? previousAge,
        DateTime? previousBestDateUtc,
        double? currentAge,
        DateTime? currentBestDateUtc)
    {
        return canEmit &&
               IsImproved(previousAge, currentAge) &&
               previousBestDateUtc.HasValue &&
               currentBestDateUtc.HasValue &&
               currentBestDateUtc.Value.Date >= previousBestDateUtc.Value.Date;
    }

    private static DateTime? ParseStoredResultDate(string value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)
            ? DateTime.SpecifyKind(parsed.Date, DateTimeKind.Utc)
            : null;

    private static bool SameNullableDate(DateTime? left, DateTime? right) =>
        left?.Date == right?.Date;

    private static bool SameNullableDouble(double? left, double? right)
    {
        if (!left.HasValue || !right.HasValue)
            return !left.HasValue && !right.HasValue;

        return Math.Abs(left.Value - right.Value) < 0.0000001;
    }

    internal static void SaveCurrentPlacements(SqliteConnection sqlite, Dictionary<string, int> current, Dictionary<string, double> currentAgeDiffs)
    {
        using var transaction = sqlite.BeginTransaction();
        using var command = sqlite.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            UPDATE Athletes SET CurrentPlacement = NULL
            WHERE CurrentPlacement IS NOT NULL AND Key NOT IN (SELECT value FROM json_each(@ranked));
            """;
        command.Parameters.AddWithValue("@ranked", JsonSerializer.Serialize(current.Keys));
        command.ExecuteNonQuery();

        command.CommandText = """
            SELECT ranked.value, Athletes.CurrentPlacement, Athletes.LastAgeDiff
            FROM json_each(@ranked) AS ranked JOIN Athletes ON Athletes.Key = ranked.value;
            """;
        var changes = new List<(string Slug, int Rank, double? Difference)>();
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                var key = reader.GetString(0);
                var place = current[key];
                double? score = currentAgeDiffs.TryGetValue(key, out var value) ? value : null;
                var samePlace = reader.GetValue(1) is long previous && previous == place;
                var sameScore = score.HasValue
                    ? reader.GetValue(2) is double oldScore && oldScore == score.Value
                    : reader.IsDBNull(2);
                if (!samePlace || !sameScore) changes.Add((key, place, score));
            }
        }

        command.Parameters.Clear();
        command.CommandText = "UPDATE Athletes SET CurrentPlacement = @rank, LastAgeDiff = @difference WHERE Key = @slug;";
        var rank = command.Parameters.Add("@rank", SqliteType.Integer);
        var difference = command.Parameters.Add("@difference", SqliteType.Real);
        var slug = command.Parameters.Add("@slug", SqliteType.Text);
        foreach (var change in changes)
        {
            slug.Value = change.Slug;
            rank.Value = change.Rank;
            difference.Value = (object?)change.Difference ?? DBNull.Value;
            command.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    private (HashSet<string> Changed, HashSet<string> Corrected) SyncBiomarkerSignatures(IReadOnlyDictionary<string, string> signatures)
    {
        var signatureJson = JsonSerializer.Serialize(signatures);
        return _db.Run(sqlite =>
        {
            using var tx = sqlite.BeginTransaction();
            AthleteDataCorrections.EnsureTrackingTable(sqlite, tx);

            using var select = sqlite.CreateCommand();
            select.Transaction = tx;
            select.CommandText = $"""
                SELECT desired.key, stored.{TestSigColumn}
                FROM json_each(@signatures) AS desired
                LEFT JOIN Athletes AS stored ON stored.Key = desired.key
                WHERE stored.{TestSigColumn} IS NOT desired.value;
                """;
            select.Parameters.AddWithValue("@signatures", signatureJson);
            var transitions = new List<(string Slug, string? Previous)>();
            using (var reader = select.ExecuteReader())
            {
                while (reader.Read())
                    transitions.Add((reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1)));
            }

            using var update = sqlite.CreateCommand();
            update.Transaction = tx;
            update.CommandText = $"UPDATE Athletes SET {TestSigColumn}=@signature WHERE Key=@slug";
            var key = update.Parameters.Add("@slug", SqliteType.Text);
            var signature = update.Parameters.Add("@signature", SqliteType.Text);
            var changed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (slug, previous) in transitions)
            {
                var current = signatures[slug];
                key.Value = slug;
                signature.Value = current;
                update.ExecuteNonQuery();
                if (_corrections.IsSilentTransition(slug, previous, current))
                    AthleteDataCorrections.RememberPending(sqlite, tx, slug, current);
                else
                    changed.Add(slug);
            }

            // A restart can occur after signatures are committed but before awards are rebased.
            var corrected = AthleteDataCorrections.ReadPendingBaselines(sqlite, tx)
                .Where(row => signatures.TryGetValue(row.AthleteSlug, out var current) && current == row.CorrectedSignature)
                .Select(row => row.AthleteSlug)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            changed.ExceptWith(corrected);
            tx.Commit();
            return (changed, corrected);
        });
    }

    internal static string ComputeBiomarkerSignature(JsonObject athlete)
    {
        // Canonicalize each biomarker record from present values only:
        // Date + numeric biomarker key/value pairs sorted by key.
        // This keeps signatures stable when new optional biomarker fields are introduced.
        if (athlete["Biomarkers"] is not JsonArray arr || arr.Count == 0)
            return ContentHash.Sha256Hex(string.Empty);

        var lines = new List<string>(arr.Count);

        foreach (var node in arr.OfType<JsonObject>())
        {
            var dateStr = PhenoStatsCalculator.ReadTestDateUtc(node)?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
            var parts = new List<string> { dateStr };
            foreach (var kv in node.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                if (string.Equals(kv.Key, "Date", StringComparison.OrdinalIgnoreCase)) continue;
                if (kv.Value is not JsonValue jv) continue;
                if (!jv.TryGetValue<double>(out var num)) continue;
                if (double.IsNaN(num) || double.IsInfinity(num)) continue;

                var val = num.ToString("R", CultureInfo.InvariantCulture);
                parts.Add($"{kv.Key}={val}");
            }

            var line = string.Join("|", parts);
            lines.Add(line);
        }

        lines.Sort(StringComparer.Ordinal);
        var canonical = string.Join("\n", lines);
        return ContentHash.Sha256Hex(canonical);
    }

    private static string NormalizeAthleteSlug(string? slug)
    {
        return (slug ?? string.Empty).Trim().Replace('-', '_').ToLowerInvariant();
    }
}
