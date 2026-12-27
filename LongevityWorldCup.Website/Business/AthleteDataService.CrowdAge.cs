using System.Text.Json;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Tools;
using Microsoft.Data.Sqlite;

namespace LongevityWorldCup.Website.Business;

public partial class AthleteDataService
{
    /// <summary>
    /// Adds a timestamped age guess for the profile image the visitor saw, then
    /// updates that athlete's current CrowdAge (median) and CrowdCount.
    /// </summary>
    public bool TryAddAgeGuess(string athleteSlug, string profileImageId, int ageGuess)
        => TryAddAgeGuess(athleteSlug, profileImageId, ageGuess, out _);

    public bool TryAddAgeGuess(string athleteSlug, string profileImageId, int ageGuess, out double? previousCrowdAge)
        => SubmitAgeGuess(athleteSlug, profileImageId, ageGuess, null, null, out previousCrowdAge) == GuessOutcome.Recorded;

    internal enum GuessOutcome { ProfileChanged, RateLimited, Recorded, Replayed }

    private readonly record struct GuessResult(GuessOutcome Outcome, double? PreviousMedian = null,
        double Median = 0, int Count = 0, bool Queued = false, long Revision = 0);

    internal GuessOutcome SubmitAgeGuess(string athleteSlug, string profileImageId, int ageGuess,
        Guid? submissionId, Func<CrowdAgeGuessRateLimiter.Reservation?>? reserve, out double? previousCrowdAge)
    {
        using var operation = _reloadOperations.Enter();
        previousCrowdAge = null;
        _reloadLock.Wait();
        try
        {
            if (!TryGetProfileImageIdentity(athleteSlug, out var canonicalAthleteSlug, out var currentProfileImageId) ||
                !string.Equals(currentProfileImageId, profileImageId, StringComparison.Ordinal))
            {
                return GuessOutcome.ProfileChanged;
            }

            var now = _clock.GetUtcNow().UtcDateTime;
            // Snapshot the field before entering SQLite. The 100th vote can qualify the subject.
            var field = GetCrowdAgeRankCandidates(now, includeSlug: canonicalAthleteSlug);
            var submission = FormSubmission.Create("age-guess", submissionId, new { canonicalAthleteSlug, profileImageId, ageGuess });
            var result = _db.Run(sqlite =>
            {
                using var transaction = sqlite.BeginTransaction(deferred: false);
                // A replay keeps the original comparison and consumes no rate limit.
                if (submission?.Read(sqlite, transaction) is string previous)
                    return new GuessResult(GuessOutcome.Replayed, JsonSerializer.Deserialize<double?>(previous));

                using var reservation = reserve?.Invoke();
                if (reserve is not null && reservation is null) return new GuessResult(GuessOutcome.RateLimited);

                var vote = AppendAgeGuess(sqlite, transaction, canonicalAthleteSlug, currentProfileImageId, ageGuess, now);
                if (vote is null) return new GuessResult(GuessOutcome.ProfileChanged);
                var (priorMedian, median, count) = vote.Value;
                var subject = field.FindIndex(candidate => candidate.Slug == canonicalAthleteSlug);
                if (subject >= 0)
                {
                    var candidate = field[subject];
                    field[subject] = candidate with
                    {
                        CrowdAge = median,
                        CrowdCount = count,
                        CrowdAgeReduction = median - AthleteBirthDate.AgeAt(candidate.DobUtc, now)
                    };
                }

                var queued = SaveCrowdAgeTop10Placements(sqlite, transaction, field, now, canonicalAthleteSlug);
                submission?.Complete(sqlite, transaction, JsonSerializer.Serialize(priorMedian));
                var revision = ReadRosterRevision(sqlite, transaction);
                transaction.Commit();
                reservation?.Commit();
                return new GuessResult(GuessOutcome.Recorded, priorMedian, median, count, queued, revision);
            });

            previousCrowdAge = result.PreviousMedian;
            if (result.Outcome != GuessOutcome.Recorded) return result.Outcome;

            ChangeRoster(() =>
            {
                var athlete = FindAthleteBySlugLocked(canonicalAthleteSlug)!;
                athlete["CrowdCount"] = result.Count;
                athlete["CrowdAge"] = result.Median;

                // The vote changed one row and we just applied it. Any gap means
                // another write still needs the watcher's full roster refresh.
                if (_lastRosterRead is { } prior && result.Revision == prior.Revision + 1)
                    _lastRosterRead = prior with { Revision = result.Revision };
            });

            if (result.Queued)
            {
                try
                {
                    _eventDataService.PublishPendingCrowdAgeAnnouncements(now);
                }
                catch (SqliteException ex)
                {
                    // The vote and draft are durable. The scheduled publisher retries the draft.
                    _logger?.LogWarning(ex, "Deferred Crowd Age announcement for {AthleteSlug}", canonicalAthleteSlug);
                }
            }
        }
        finally
        {
            _reloadLock.Release();
        }

        NotifyAthletesChanged();
        return GuessOutcome.Recorded;
    }

    private static (double? PreviousMedian, double Median, int Count)? AppendAgeGuess(
        SqliteConnection sqlite, SqliteTransaction transaction, string slug, string imageId, int guess, DateTime now)
    {
        // Append on the reserved connection. The marker predicate rejects a
        // portrait that another process replaced before our file watcher ran.
        using var command = sqlite.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            UPDATE Athletes
            SET AgeGuesses = json_insert(
                CASE WHEN json_type(AgeGuesses) = 'null' THEN '[]' ELSE AgeGuesses END,
                '$[#]', json_object('TimestampUtc', @now, 'AgeGuess', @guess, '{ProfileImageIdProperty}', @imageId))
            WHERE Key=@slug AND {CrowdAgeProfileImageIdColumn}=@imageId
            RETURNING AgeGuesses;
            """;
        command.Parameters.AddWithValue("@slug", slug);
        command.Parameters.AddWithValue("@imageId", imageId);
        command.Parameters.AddWithValue("@now", now.ToString("o"));
        command.Parameters.AddWithValue("@guess", guess);
        if (command.ExecuteScalar() is not string history) return null;

        var ages = GetSortedGuesses(history, imageId);
        var median = GetMedian(ages);
        // Removing any one copy of this vote restores the exact previous
        // distribution, including duplicate guesses and even-sized samples.
        ages.RemoveAt(ages.BinarySearch(guess));
        return (ages.Count == 0 ? null : GetMedian(ages), median, ages.Count + 1);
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

        ChangeRoster(() =>
        {
            foreach (var athleteJson in _athletes.Concat(_archivedProfiles).OfType<JsonObject>())
            {
                var slug = athleteJson["AthleteSlug"]!.GetValue<string>();
                var (median, count) = stats.GetValueOrDefault(slug);
                athleteJson["CrowdAge"] = median;
                athleteJson["CrowdCount"] = count;
            }
        });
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

        return ReadCrowdStats(canonicalAthleteSlug, currentProfileImageId) ?? default;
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

            if (ReadCrowdStats(canonicalAthleteSlug, currentProfileImageId) is not { } current) return false;
            stats = current;
            return true;
        }
        finally
        {
            _reloadLock.Release();
        }
    }

    private (double Median, int Count)? ReadCrowdStats(string slug, string imageId)
    {
        // Recheck the same marker on every response, including replays.
        var history = _db.Run(sqlite =>
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = $"SELECT AgeGuesses FROM Athletes WHERE Key=@slug AND {CrowdAgeProfileImageIdColumn}=@imageId";
            command.Parameters.AddWithValue("@slug", slug);
            command.Parameters.AddWithValue("@imageId", imageId);
            return command.ExecuteScalar() as string;
        });
        return history is null ? null : CalculateCrowdStats(history, imageId);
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
        var ages = GetSortedGuesses(agesJson, profileImageId);
        return (GetMedian(ages), ages.Count);
    }

    private static List<int> GetSortedGuesses(string history, string imageId)
    {
        using var document = JsonDocument.Parse(history);
        if (document.RootElement.ValueKind == JsonValueKind.Null) return [];
        var ages = new List<int>(document.RootElement.GetArrayLength());
        foreach (var entry in document.RootElement.EnumerateArray())
        {
            if (entry.TryGetProperty(ProfileImageIdProperty, out var id) &&
                id.ValueKind == JsonValueKind.String && id.ValueEquals(imageId))
                ages.Add(entry.GetProperty("AgeGuess"u8).GetInt32());
        }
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
        var today = _clock.GetUtcNow().UtcDateTime.Date;
        int age = today.Year - dob.Year;
        if (today < dob.AddYears(age))
            age--;

        return age;
    }

    public bool TryGetCrowdAgeLeaderboardEntry(string athleteSlug, out CrowdAgeLeaderboardEntry entry)
    {
        entry = GetPublicLeaderboard().CrowdEntry(athleteSlug)!;
        return entry is not null;
    }

    private List<CrowdAgeRankCandidate> GetCrowdAgeRankCandidates(DateTime asOfUtc, string? includeSlug = null)
    {
        lock (_athletesJsonLock)
            return BuildCrowdAgeRankCandidates(_athletes, asOfUtc.Date, includeSlug);
    }

    private static List<CrowdAgeRankCandidate> BuildCrowdAgeRankCandidates(JsonArray athletes, DateTime asOf, string? includeSlug)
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
            if (crowdCount < CompetitionRanking.CrowdMinimumGuesses && slug != includeSlug) continue;

            if (AthleteBirthDate.ReadUtc(o) is not { } dobUtc)
                continue;

            var name = o["Name"]?.GetValue<string>() ?? slug;
            var reduction = crowdAge - AthleteBirthDate.AgeAt(dobUtc, asOf);
            list.Add(new CrowdAgeRankCandidate(slug, name, crowdAge, reduction, crowdCount, dobUtc)
            {
                DisplayName = o["DisplayName"]?.GetValue<string>()
            });
        }

        return list;
    }

    private void RefreshCrowdAgeTop10Placements(DateTime asOfUtc)
    {
        var field = GetCrowdAgeRankCandidates(asOfUtc);
        _db.Run(sqlite =>
        {
            using var transaction = sqlite.BeginTransaction();
            SaveCrowdAgeTop10Placements(sqlite, transaction, field, asOfUtc, votedSlug: null);
            transaction.Commit();
        });
    }

    private static bool SaveCrowdAgeTop10Placements(SqliteConnection sqlite, SqliteTransaction transaction,
        IEnumerable<CrowdAgeRankCandidate> field, DateTime now, string? votedSlug)
    {
        var current = CompetitionRanking.SortByCrowdAgeRules(
                field.Where(candidate => candidate.CrowdCount >= CompetitionRanking.CrowdMinimumGuesses))
            .Take(10)
            .Select((candidate, index) => (Candidate: candidate, Place: index + 1))
            .ToDictionary(row => row.Candidate.Slug, StringComparer.Ordinal);

        // Only the previous and current top ten can need a placement update.
        using var command = sqlite.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"""
            SELECT Key, {CrowdAgeTop10PlacementColumn} FROM Athletes
            WHERE {CrowdAgeTop10PlacementColumn} IS NOT NULL;
            """;
        var previous = new Dictionary<string, int>(StringComparer.Ordinal);
        var previousHolders = new Dictionary<int, string>();
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                var slug = reader.GetString(0);
                var place = reader.GetInt32(1);
                previous[slug] = place;
                previousHolders.TryAdd(place, slug);
            }
        }

        command.CommandText = $"UPDATE Athletes SET {CrowdAgeTop10PlacementColumn}=@place WHERE Key=@slug";
        var placeParameter = command.Parameters.Add("@place", SqliteType.Integer);
        var slugParameter = command.Parameters.Add("@slug", SqliteType.Text);
        foreach (var slug in previous.Keys.Union(current.Keys, StringComparer.Ordinal))
        {
            var ranked = current.TryGetValue(slug, out var row);
            if (ranked && previous.TryGetValue(slug, out var oldPlace) && oldPlace == row.Place) continue;
            placeParameter.Value = ranked ? row.Place : DBNull.Value;
            slugParameter.Value = slug;
            command.ExecuteNonQuery();
        }

        // A refresh or a passive shift never creates an announcement.
        if (votedSlug is null || !current.TryGetValue(votedSlug, out var subject) ||
            !previousHolders.TryGetValue(subject.Place, out var displaced)) return false;
        int? from = previous.TryGetValue(votedSlug, out var prior) ? prior : null;
        if (!CrowdAgeAnnouncementPolicy.IsEligibleChange(subject.Place, from)) return false;

        return EventDataService.QueueCrowdAgeTop10Changes(sqlite, transaction,
            [(votedSlug, now, subject.Place, from, displaced, subject.Candidate.CrowdAge, subject.Candidate.CrowdCount)], now);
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
}
