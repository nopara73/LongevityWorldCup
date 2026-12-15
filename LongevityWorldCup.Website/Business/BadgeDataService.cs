using System.Text;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using System.Globalization;
using Microsoft.Data.Sqlite;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

/// <summary>
/// Computes current badge holders and persists a snapshot into SQLite.
/// Human-friendly form: one row per athlete-badge in table BadgeAwards,
/// with BadgeLabel + LeagueCategory/LeagueValue text fields.
/// No event emission, no frontend changes. Run at service startup.
/// </summary>
public sealed class BadgeDataService : IDisposable
{
    private readonly AthleteDataService _athletes;
    private readonly DatabaseManager _db;
    private readonly TimeProvider _clock;
    private readonly EventDataService _events; // NEW: event sink for BadgeAward events via DI
    private readonly ILogger<BadgeDataService> _log;
    private readonly AthleteDataCorrections _corrections;

    private const string AwardsTable = "BadgeAwards";
    private const double SuspiciousSnapshotDropRatio = 0.75d;
    private const int MaxBadgeEventsPerRecompute = 12;
    private readonly CoalescingAction _refreshAwards;

    public BadgeDataService(AthleteDataService athletes, EventDataService events, DatabaseManager db, ILogger<BadgeDataService> log, AthleteDataCorrections? corrections = null, TimeProvider? timeProvider = null)
    {
        _athletes = athletes ?? throw new ArgumentNullException(nameof(athletes));
        _events = events ?? throw new ArgumentNullException(nameof(events));
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _log = log;
        _corrections = corrections ?? new AthleteDataCorrections();
        _clock = timeProvider ?? TimeProvider.System;

        EnsureTables();
        _refreshAwards = new CoalescingAction(() =>
        {
            ComputeAndPersistAwards();
            _athletes.RefreshBadgesFromDatabase();
        });
        _refreshAwards.Invoke();
        _athletes.AthletesChanged += _refreshAwards.Invoke;
    }

    /// <summary>
    /// Ensure human-friendly awards table exists.
    /// </summary>
    private void EnsureTables()
    {
        _db.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = $@"
CREATE TABLE IF NOT EXISTS {AwardsTable} (
    BadgeLabel     TEXT NOT NULL,
    LeagueCategory TEXT NOT NULL,
    LeagueValue    TEXT NULL,
    Place          INTEGER NULL,
    AthleteSlug    TEXT NOT NULL,
    DefinitionHash TEXT NULL,
    UpdatedAt      TEXT NOT NULL,
    PRIMARY KEY (BadgeLabel, LeagueCategory, LeagueValue, Place, AthleteSlug)
);";
            cmd.ExecuteNonQuery();
        });
    }

    /// <summary>
    /// Compute current awards and persist changes in a single transaction.
    /// </summary>
    public void ComputeAndPersistAwards()
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var snapshot = _athletes.GetAthletesSnapshot();
        var silentCorrections = AthleteDataCorrections.PendingForSnapshot(_db, snapshot);
        var stats = BuildAthleteStats(now.Date, snapshot);
        HydrateComputedStatsIntoAthletes(stats);
        var awards = BuildAwards(stats);

        var previous = ReadCurrentAwardsSnapshot();
        if (IsSuspiciousSnapshotDrop(previous, awards, stats.Count))
            return;

        var currentProSlugs = BuildCurrentProSlugSet(stats.Values);
        _events.CleanupAmateurAgeReductionGraduationLinks(currentProSlugs);
        var changedRules = ChangedScoringRules(previous, awards);
        var correctedSlots = new HashSet<string>(StringComparer.Ordinal);
        var badgeEvents = BuildBadgeAwardEventsForCurrentSnapshotChange(previous, awards, now, currentProSlugs);
        if (silentCorrections.Count > 0)
        {
            // Keep genuine changes in this same reload. Reverting only the approved
            // fields identifies which award slots were affected by the correction,
            // including collateral changes to another athlete's placement or tie.
            var uncorrected = _corrections.RevertPendingCorrections(snapshot, silentCorrections);
            var uncorrectedAwards = BuildAwards(BuildAthleteStats(now.Date, uncorrected));
            correctedSlots = ChangedAwardSlots(uncorrectedAwards, awards);
        }
        // Compare against the same field with the outgoing holders still present. This includes
        // cascades through second and third place without swallowing unrelated new awards.
        var quietSlots = new HashSet<string>(correctedSlots, StringComparer.Ordinal);
        var restorations = new Dictionary<Guid, CompetitionRuling.Restoration[]>();
        var archived = _athletes.GetArchivedProfiles().OfType<JsonObject>()
            .ToDictionary(profile => profile["AthleteSlug"]!.GetValue<string>(), StringComparer.OrdinalIgnoreCase);
        foreach (var ruling in _athletes.Rulings)
        {
            if (!ruling.Disqualified.All(person => archived.ContainsKey(person.Slug))) continue;
            if (previous.Count > 0 && !ruling.Disqualified.Any(person =>
                previous.Any(row => row.AthleteSlug.Equals(person.Slug, StringComparison.OrdinalIgnoreCase)))) continue;

            var beforeRuling = (JsonArray)snapshot.DeepClone();
            foreach (var person in ruling.Disqualified) beforeRuling.Add(archived[person.Slug].DeepClone());
            var priorAwards = BuildAwards(BuildAthleteStats(now.Date, beforeRuling));
            var affected = ChangedAwardSlots(priorAwards, awards);
            quietSlots.UnionWith(affected);
            // Record only awards actually passed on. A fresh database has no earlier award
            // snapshot, so reconstruct it from the same field with the entrants reinstated.
            var changes = previous.Count == 0
                ? BuildBadgeAwardEventsForCurrentSnapshotChange(priorAwards, awards, now, currentProSlugs)
                : badgeEvents;
            affected.ExceptWith(correctedSlots);
            var restored = changes.Where(e => !e.BecameSoloOwner &&
                affected.Contains(AwardSlotKey(e.BadgeLabel, e.LeagueCategory, e.LeagueValue, e.Place)));
            restorations[ruling.Id] = BuildRestorations(restored, beforeRuling, snapshot, now.Date);
        }
        if (quietSlots.Count > 0)
        {
            var suppressed = badgeEvents.RemoveAll(e => quietSlots.Contains(AwardSlotKey(e.BadgeLabel, e.LeagueCategory, e.LeagueValue, e.Place)));
            _log.LogInformation("Rebaselining {CorrectionCount} approved correction(s) and {RulingCount} ruling(s). Suppressed {BadgeEventCount} standalone badge event(s).", silentCorrections.Count, restorations.Count, suppressed);
        }
        var suppressBadgeEvents = badgeEvents.Count > MaxBadgeEventsPerRecompute;
        if (suppressBadgeEvents)
        {
            _log.LogError(
                "Suppressing {BadgeEventCount} badge event(s) from a single recompute. PreviousAwards={PreviousAwardCount}; NewAwards={NewAwardCount}; AthleteStats={AthleteStatsCount}.",
                badgeEvents.Count,
                previous.Count,
                awards.Count,
                stats.Count);
        }

        _db.Run(sqlite =>
        {
            using var tx = sqlite.BeginTransaction();

            SuppressCorrectionAnnouncements(sqlite, tx, changedRules, correctedSlots);

            StoreAwardsIfChanged(sqlite, tx, awards);
            foreach (var (id, entries) in restorations)
                EventDataService.StoreRestorations(sqlite, tx, id, entries);

            AthleteDataCorrections.CompleteBadgeBaselines(sqlite, tx, silentCorrections);
            tx.Commit();
        });

        if (restorations.Count > 0) _events.RefreshPublicEvents();
        if (!suppressBadgeEvents)
            CreateBadgeAwardEvents(badgeEvents);
    }

    private static CompetitionRuling.Restoration[] BuildRestorations(
        IEnumerable<BadgeEventItem> changes, JsonArray before, JsonArray after, DateTime asOf)
    {
        // The overall podium also carries the global Age reduction medals. Pheno Age
        // has separate placement Highlights, so its leader may not have a medal to recover.
        var badges = changes.ToLookup(item => item.AthleteSlug, StringComparer.OrdinalIgnoreCase);
        var athletes = badges.Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var previousLeader = AthleteDataService.BuildBiologicalAgeLeaderboard("pheno", before, asOf).FirstOrDefault()?.Slug;
        var leader = AthleteDataService.BuildBiologicalAgeLeaderboard("pheno", after, asOf).FirstOrDefault()?.Slug;
        var restoredPheno = previousLeader != leader ? leader : null;
        if (restoredPheno is not null) athletes.Add(restoredPheno);

        return athletes.Order(StringComparer.Ordinal).Select(slug =>
        {
            var gained = badges[slug].Select(item => new CompetitionRuling.RestoredBadge(
                item.BadgeLabel, item.LeagueCategory, item.LeagueValue, item.Place)).ToArray();
            var rank = gained.FirstOrDefault(item => item is { BadgeLabel: "Age reduction", LeagueCategory: "Global" })?.Place;
            return new CompetitionRuling.Restoration(slug, rank, slug == restoredPheno ? 1 : null, gained);
        }).ToArray();
    }

    private static void StoreAwardsIfChanged(SqliteConnection sqlite, SqliteTransaction tx, IReadOnlyList<AwardRow> awards)
    {
        // Compare the physical award rows inside the write transaction. Nullable keys
        // allow duplicate rows in legacy databases, so compare their multiplicities.
        using var compare = sqlite.CreateCommand();
        compare.Transaction = tx;
        compare.CommandText = $"""
            WITH desired AS (
                SELECT value ->> '$.BadgeLabel', value ->> '$.LeagueCategory', value ->> '$.LeagueValue',
                       value ->> '$.Place', value ->> '$.AthleteSlug', value ->> '$.DefinitionHash', COUNT(*)
                FROM json_each(@awards) GROUP BY 1,2,3,4,5,6
            ), stored AS (
                SELECT BadgeLabel, LeagueCategory, LeagueValue, Place, AthleteSlug, DefinitionHash, COUNT(*)
                FROM {AwardsTable} GROUP BY 1,2,3,4,5,6
            )
            SELECT NOT EXISTS(SELECT * FROM desired EXCEPT SELECT * FROM stored)
               AND NOT EXISTS(SELECT * FROM stored EXCEPT SELECT * FROM desired);
            """;
        compare.Parameters.AddWithValue("@awards", System.Text.Json.JsonSerializer.Serialize(awards));
        if ((long)compare.ExecuteScalar()! == 1) return;

        var now = DateTime.UtcNow.ToString("o");
        using (var del = sqlite.CreateCommand())
        {
            del.Transaction = tx;
            del.CommandText = $"DELETE FROM {AwardsTable};";
            del.ExecuteNonQuery();
        }

        using (var ins = sqlite.CreateCommand())
        {
            ins.Transaction = tx;
            ins.CommandText = $@"
INSERT INTO {AwardsTable} (BadgeLabel, LeagueCategory, LeagueValue, Place, AthleteSlug, DefinitionHash, UpdatedAt)
VALUES (@bl, @lc, @lv, @p, @a, @dh, @u);";
            var pBL = ins.Parameters.Add("@bl", SqliteType.Text);
            var pLC = ins.Parameters.Add("@lc", SqliteType.Text);
            var pLV = ins.Parameters.Add("@lv", SqliteType.Text);
            var pP = ins.Parameters.Add("@p", SqliteType.Integer);
            var pA = ins.Parameters.Add("@a", SqliteType.Text);
            var pD = ins.Parameters.Add("@dh", SqliteType.Text);
            var pU = ins.Parameters.Add("@u", SqliteType.Text);

            foreach (var r in awards)
            {
                pBL.Value = r.BadgeLabel;
                pLC.Value = r.LeagueCategory;
                pLV.Value = r.LeagueValue is null ? (object)DBNull.Value : r.LeagueValue;
                pP.Value = r.Place.HasValue ? r.Place.Value : (object)DBNull.Value;
                pA.Value = r.AthleteSlug;
                pD.Value = r.DefinitionHash ?? (object)DBNull.Value;
                pU.Value = now;
                ins.ExecuteNonQuery();
            }
        }
    }

    private static string AwardSlotKey(string label, string category, string? value, int? place) =>
        $"{label}|{category}|{value ?? ""}|{place?.ToString(CultureInfo.InvariantCulture) ?? ""}";

    private static HashSet<string> ChangedScoringRules(IReadOnlyList<AwardRow> before, IReadOnlyList<AwardRow> after)
    {
        var previousRules = before.GroupBy(r => AwardSlotKey(r.BadgeLabel, r.LeagueCategory, r.LeagueValue, null))
            .ToDictionary(g => g.Key, g => g.Select(r => r.DefinitionHash).ToHashSet());
        return after.GroupBy(r => AwardSlotKey(r.BadgeLabel, r.LeagueCategory, r.LeagueValue, null))
            .Where(g => previousRules.TryGetValue(g.Key, out var rules) && !rules.SetEquals(g.Select(r => r.DefinitionHash)))
            .Select(g => g.Key).ToHashSet();
    }

    private static void SuppressCorrectionAnnouncements(SqliteConnection sqlite, SqliteTransaction tx,
        HashSet<string> changedRules, HashSet<string> correctedSlots)
    {
        if (changedRules.Count == 0 && correctedSlots.Count == 0) return;
        var ids = new List<string>();
        using (var cmd = sqlite.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT Id, Text FROM Events WHERE Type=@type;";
            cmd.Parameters.AddWithValue("@type", (int)EventType.BadgeAward);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var text = reader.GetString(1);
                if (!EventHelpers.TryExtractBadgeLabel(text, out var label) ||
                    !EventHelpers.TryExtractCategory(text, out var category)) continue;
                label = EventHelpers.NormalizeBadgeLabel(label);
                EventHelpers.TryExtractValue(text, out var value);
                int? place = EventHelpers.TryExtractPlace(text, out var parsedPlace) ? parsedPlace : null;
                if (changedRules.Contains(AwardSlotKey(label, category, value, null)) ||
                    correctedSlots.Contains(AwardSlotKey(label, category, value, place))) ids.Add(reader.GetString(0));
            }
        }
        foreach (var id in ids)
            SocialDeliveryStore.SuppressUnsentEvent(sqlite, tx, id, "ScoringCorrection", DateTimeOffset.UtcNow);
    }

    private static HashSet<string> ChangedAwardSlots(IReadOnlyList<AwardRow> before, IReadOnlyList<AwardRow> after)
    {
        static Dictionary<string, HashSet<string>> Holders(IReadOnlyList<AwardRow> rows) => rows
            .GroupBy(r => AwardSlotKey(r.BadgeLabel, r.LeagueCategory, r.LeagueValue, r.Place))
            .ToDictionary(g => g.Key, g => g.Select(r => r.AthleteSlug).ToHashSet(StringComparer.OrdinalIgnoreCase));
        var previous = Holders(before);
        var current = Holders(after);
        return previous.Keys.Concat(current.Keys).Distinct().Where(key =>
            !previous.TryGetValue(key, out var oldHolders) || !current.TryGetValue(key, out var newHolders) ||
            !oldHolders.SetEquals(newHolders)).ToHashSet(StringComparer.Ordinal);
    }

    private List<AwardRow> BuildAwards(Dictionary<string, AthleteStats> stats)
    {
        var defs = BuildBadgeDefinitions();

        List<AwardRow> awards = new(capacity: 4096);

        foreach (var def in defs)
        {
            if (def.Scope == BadgeScope.Global)
            {
                var ranked = SelectTop(stats.Values, def);
                var (cat, val) = ("Global", (string?)null);
                var ruleHash = BuildRankedRuleHash(def.Label, cat, def.MetricKey, def.TopN, def.SortDirection, tieBreakKey: "dob_then_name", generationBandsVersion: null);

                for (int i = 0; i < ranked.Count; i++)
                {
                    awards.Add(new AwardRow
                    {
                        BadgeLabel = def.Label,
                        LeagueCategory = cat,
                        LeagueValue = val,
                        Place = i + 1,
                        AthleteSlug = ranked[i].Slug,
                        DefinitionHash = ruleHash
                    });
                }
            }
            else
            {
                foreach (var (cat, val, group) in GroupByLeague(stats.Values, def.Scope))
                {
                    var ranked = SelectTop(group, def);
                    if (ranked.Count == 0) continue;

                    var genVersion = cat == "Generation" ? "gen-v1" : null;
                    var ruleHash = BuildRankedRuleHash(def.Label, cat, def.MetricKey, def.TopN, def.SortDirection, tieBreakKey: "dob_then_name", generationBandsVersion: genVersion);

                    for (int i = 0; i < ranked.Count; i++)
                    {
                        awards.Add(new AwardRow
                        {
                            BadgeLabel = def.Label,
                            LeagueCategory = cat,
                            LeagueValue = val,
                            Place = i + 1,
                            AthleteSlug = ranked[i].Slug,
                            DefinitionHash = ruleHash
                        });
                    }
                }
            }
        }

        AddLeagueRankingAwards(stats, awards);
        AddDomainAwards(stats, awards);
        AddSubmissionAwards(stats, awards);
        AddImprovementAwards(stats, awards);
        AddCrowdAwards(stats, awards);
        AddEditorialAwards(stats, awards);

        AddSeasonFinalResultsAwards(awards);

        return CanonicalizeAwardRows(awards);
    }

    private bool IsSuspiciousSnapshotDrop(IReadOnlyList<AwardRow> previous, IReadOnlyList<AwardRow> next, int athleteStatsCount)
    {
        if (previous.Count == 0)
            return false;

        var previousAthletes = previous.Select(x => x.AthleteSlug).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var minAwards = (int)Math.Floor(previous.Count * SuspiciousSnapshotDropRatio);
        var minAthletes = (int)Math.Floor(previousAthletes * SuspiciousSnapshotDropRatio);

        if (next.Count >= minAwards && athleteStatsCount >= minAthletes)
            return false;

        _log.LogError(
            "Refusing to persist suspicious badge snapshot drop. PreviousAwards={PreviousAwardCount}; NewAwards={NewAwardCount}; PreviousAthletes={PreviousAthleteCount}; AthleteStats={AthleteStatsCount}.",
            previous.Count,
            next.Count,
            previousAthletes,
            athleteStatsCount);

        return true;
    }

    private static HashSet<string> BuildCurrentProSlugSet(IEnumerable<AthleteStats> stats)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var s in stats)
        {
            if (s.BortzAgeReduction.HasValue && double.IsFinite(s.BortzAgeReduction.Value))
                result.Add(s.Slug);
        }

        return result;
    }

    private void HydrateComputedStatsIntoAthletes(Dictionary<string, AthleteStats> stats)
    {
        _athletes.UpdateAthletesJsonInPlace(o =>
        {
            var slug = o["AthleteSlug"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(slug)) return;
            if (!stats.TryGetValue(slug, out var s)) return;

            if (s.ChronoAge.HasValue) o["ChronoAge"] = s.ChronoAge.Value;
            else o.Remove("ChronoAge");
            if (s.LowestPhenoAge.HasValue) o["LowestPhenoAge"] = s.LowestPhenoAge.Value;
            else o.Remove("LowestPhenoAge");
            if (s.LowestBortzAge.HasValue) o["LowestBortzAge"] = s.LowestBortzAge.Value;
            else o.Remove("LowestBortzAge");
            o["SubmissionCount"] = s.SubmissionCount;

            if (s.BestMarkerValues is not null)
            {
                o["BestMarkerValues"] = new JsonArray(s.BestMarkerValues.Select(v => (JsonNode)v).ToArray());
            }
            else
            {
                o.Remove("BestMarkerValues");
            }

            if (s.PhenoAgeDiffFromBaseline.HasValue) o["PhenoAgeDiffFromBaseline"] = s.PhenoAgeDiffFromBaseline.Value;
            else o.Remove("PhenoAgeDiffFromBaseline");
            if (s.BortzAgeDiffFromBaseline.HasValue) o["BortzAgeDiffFromBaseline"] = s.BortzAgeDiffFromBaseline.Value;
            else o.Remove("BortzAgeDiffFromBaseline");
        });
    }

    private List<AwardRow> ReadCurrentAwardsSnapshot()
    {
        var list = new List<AwardRow>(1024);
        try
        {
            _db.Run(sqlite =>
            {
                using var cmd = sqlite.CreateCommand();
                cmd.CommandText = $"SELECT BadgeLabel, LeagueCategory, LeagueValue, Place, AthleteSlug, DefinitionHash FROM {AwardsTable};";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    list.Add(new AwardRow
                    {
                        BadgeLabel = CanonicalBadgeLabelForAwardRow(r.GetString(0)),
                        LeagueCategory = r.GetString(1),
                        LeagueValue = r.IsDBNull(2) ? null : r.GetString(2),
                        Place = r.IsDBNull(3) ? (int?)null : r.GetInt32(3),
                        AthleteSlug = r.GetString(4),
                        DefinitionHash = r.IsDBNull(5) ? null : r.GetString(5),
                        OccurredAtUtc = null
                    });
                }
            });
        }
        catch
        {
        }

        return list;
    }

    private static string CanonicalBadgeLabelForAwardRow(string label)
    {
        return EventHelpers.NormalizeBadgeLabel(label);
    }

    private static List<AwardRow> CanonicalizeAwardRows(IReadOnlyList<AwardRow> rows)
    {
        var list = new List<AwardRow>(rows.Count);
        foreach (var r in rows)
        {
            list.Add(new AwardRow
            {
                BadgeLabel = CanonicalBadgeLabelForAwardRow(r.BadgeLabel),
                LeagueCategory = r.LeagueCategory,
                LeagueValue = r.LeagueValue,
                Place = r.Place,
                AthleteSlug = r.AthleteSlug,
                DefinitionHash = r.DefinitionHash,
                OccurredAtUtc = r.OccurredAtUtc
            });
        }

        return list;
    }

    private static List<BadgeEventItem> BuildBadgeAwardEventsForSnapshotChange(
        IReadOnlyList<AwardRow> before,
        IReadOnlyList<AwardRow> after,
        DateTime occurredAtUtc)
    {
        if (before.Count == 0)
            return new List<BadgeEventItem>();

        return BuildBadgeAwardEventsCore(before, after, occurredAtUtc, currentProSlugs: null);
    }

    private static List<BadgeEventItem> BuildBadgeAwardEventsForCurrentSnapshotChange(
        IReadOnlyList<AwardRow> before,
        IReadOnlyList<AwardRow> after,
        DateTime occurredAtUtc,
        IReadOnlySet<string> currentProSlugs)
    {
        if (before.Count == 0)
            return new List<BadgeEventItem>();

        // A changed scoring definition establishes a new baseline. Its ownership
        // changes describe a recalculation, not a new competitive achievement.
        var changedRules = ChangedScoringRules(before, after);
        var events = BuildBadgeAwardEventsCore(before, after, occurredAtUtc, currentProSlugs);
        events.RemoveAll(e => changedRules.Contains(AwardSlotKey(e.BadgeLabel, e.LeagueCategory, e.LeagueValue, null)));
        return events;
    }

    private static List<BadgeEventItem> BuildBadgeAwardEvents(
        IReadOnlyList<AwardRow> before,
        IReadOnlyList<AwardRow> after,
        DateTime occurredAtUtc)
        => BuildBadgeAwardEventsCore(before, after, occurredAtUtc, currentProSlugs: null);

    private static List<BadgeEventItem> BuildBadgeAwardEventsCore(
        IReadOnlyList<AwardRow> before,
        IReadOnlyList<AwardRow> after,
        DateTime occurredAtUtc,
        IReadOnlySet<string>? currentProSlugs)
    {
        static string SlotKey(string label, string cat, string? val, int? place)
            => $"{label}|{cat}|{val ?? ""}|{(place.HasValue ? place.Value.ToString(CultureInfo.InvariantCulture) : "")}";

        static string AbKey(string athleteSlug, string label, string cat, string? val)
            => $"{athleteSlug}|{label}|{cat}|{val ?? ""}";

        static bool IsCurrentProAmateurAgeReductionRemoval(
            string athleteSlug,
            string label,
            string cat,
            string? val,
            IReadOnlySet<string>? currentProSlugs)
        {
            if (currentProSlugs is null || !currentProSlugs.Contains(athleteSlug))
                return false;

            if (!string.Equals(EventHelpers.NormalizeBadgeLabel(label), "Age reduction", StringComparison.OrdinalIgnoreCase))
                return false;

            if (!string.Equals(cat, "Amateur", StringComparison.OrdinalIgnoreCase))
                return false;

            return string.IsNullOrWhiteSpace(val) ||
                   string.Equals(val, "Amateur", StringComparison.OrdinalIgnoreCase);
        }

        var beforeMap = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var x in before)
        {
            var k = SlotKey(x.BadgeLabel, x.LeagueCategory, x.LeagueValue, x.Place);
            if (!beforeMap.TryGetValue(k, out var set))
            {
                set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                beforeMap[k] = set;
            }

            set.Add(x.AthleteSlug);
        }

        var afterMap = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var x in after)
        {
            var k = SlotKey(x.BadgeLabel, x.LeagueCategory, x.LeagueValue, x.Place);
            if (!afterMap.TryGetValue(k, out var set))
            {
                set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                afterMap[k] = set;
            }

            set.Add(x.AthleteSlug);
        }

        var beforeByAb = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var x in before)
        {
            if (!x.Place.HasValue) continue;
            var ab = AbKey(x.AthleteSlug, x.BadgeLabel, x.LeagueCategory, x.LeagueValue);
            if (beforeByAb.TryGetValue(ab, out var cur))
                beforeByAb[ab] = Math.Min(cur, x.Place.Value);
            else
                beforeByAb[ab] = x.Place.Value;
        }

        var afterByAb = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var x in after)
        {
            if (!x.Place.HasValue) continue;
            var ab = AbKey(x.AthleteSlug, x.BadgeLabel, x.LeagueCategory, x.LeagueValue);
            if (afterByAb.TryGetValue(ab, out var cur))
                afterByAb[ab] = Math.Min(cur, x.Place.Value);
            else
                afterByAb[ab] = x.Place.Value;
        }

        static string AwardKey(string athleteSlug, string label, string cat, string? val, int? place)
            => $"{athleteSlug}|{label}|{cat}|{val ?? ""}|{(place.HasValue ? place.Value.ToString(CultureInfo.InvariantCulture) : "")}";

        var afterOccurredAt = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        foreach (var x in after)
        {
            if (!x.OccurredAtUtc.HasValue) continue;
            var k = AwardKey(x.AthleteSlug, x.BadgeLabel, x.LeagueCategory, x.LeagueValue, x.Place);
            afterOccurredAt[k] = x.OccurredAtUtc.Value;
        }

        DateTime ResolveOccurredAt(string athleteSlug, string label, string cat, string? val, int? place)
        {
            var k = AwardKey(athleteSlug, label, cat, val, place);
            return afterOccurredAt.TryGetValue(k, out var ts) ? ts : occurredAtUtc;
        }

        var changedKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var k in beforeMap.Keys) changedKeys.Add(k);
        foreach (var k in afterMap.Keys) changedKeys.Add(k);

        var items = new List<BadgeEventItem>();

        foreach (var key in changedKeys)
        {
            beforeMap.TryGetValue(key, out var prevSet);
            afterMap.TryGetValue(key, out var nextSet);

            prevSet ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            nextSet ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (prevSet.SetEquals(nextSet)) continue;

            var parts = key.Split('|');
            var label = parts.Length > 0 ? parts[0] : "";
            var cat = parts.Length > 1 ? parts[1] : "Global";
            var valStr = parts.Length > 2 ? parts[2] : null;

            int? place = null;
            if (parts.Length > 3 && int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var placeParsed))
                place = placeParsed;

            var adds = nextSet.Except(prevSet, StringComparer.OrdinalIgnoreCase).OrderBy(s => s, StringComparer.Ordinal).ToList();
            var removes = prevSet.Except(nextSet, StringComparer.OrdinalIgnoreCase).OrderBy(s => s, StringComparer.Ordinal).ToList();

            List<string>? trueRemoves = null;
            if (removes.Count > 0)
            {
                trueRemoves = new List<string>(removes.Count);
                for (int i = 0; i < removes.Count; i++)
                {
                    var slug = removes[i];
                    var ab = AbKey(slug, label, cat, valStr);

                    if (IsCurrentProAmateurAgeReductionRemoval(slug, label, cat, valStr, currentProSlugs))
                        continue;

                    if (!beforeByAb.TryGetValue(ab, out var beforeBest))
                    {
                        trueRemoves.Add(slug);
                        continue;
                    }

                    if (!afterByAb.TryGetValue(ab, out var afterBest) || afterBest > beforeBest)
                        trueRemoves.Add(slug);
                }

                if (trueRemoves.Count == 0) trueRemoves = null;
            }

            if (adds.Count == 0)
            {
                if (removes.Count == 0) continue;

                string? winner = null;
                if (nextSet.Count == 1) winner = nextSet.First();

                if (winner is not null && prevSet.Count > 1 && nextSet.Count == 1)
                {
                    items.Add(new BadgeEventItem
                    {
                        AthleteSlug = winner,
                        OccurredAtUtc = ResolveOccurredAt(winner, label, cat, string.IsNullOrEmpty(valStr) ? null : valStr, place),
                        BadgeLabel = label,
                        LeagueCategory = cat,
                        LeagueValue = string.IsNullOrEmpty(valStr) ? null : valStr,
                        Place = place,
                        BecameSoloOwner = true,
                        ReplacedSlug = null,
                        ReplacedSlugs = trueRemoves
                    });
                }

                continue;
            }

            if (place.HasValue)
            {
                var addsForward = adds.Where(slug =>
                {
                    var ab = AbKey(slug, label, cat, valStr);
                    var afterPlace = afterByAb.TryGetValue(ab, out var ap) ? (int?)ap : null;
                    var beforePlace = beforeByAb.TryGetValue(ab, out var bp) ? (int?)bp : null;
                    return afterPlace.HasValue && (!beforePlace.HasValue || afterPlace.Value < beforePlace.Value);
                }).OrderBy(s => s, StringComparer.Ordinal).ToList();

                if (addsForward.Count > 0)
                {
                    string? replaced = trueRemoves is not null && trueRemoves.Count == 1 ? trueRemoves[0] : null;
                    IReadOnlyList<string>? replacedSlugs = trueRemoves is not null && trueRemoves.Count > 1 ? trueRemoves : null;

                    for (int i = 0; i < addsForward.Count; i++)
                    {
                        var ab = AbKey(addsForward[i], label, cat, valStr);
                        var afterPlace = afterByAb.TryGetValue(ab, out var ap) ? (int?)ap : null;

                        items.Add(new BadgeEventItem
                        {
                            AthleteSlug = addsForward[i],
                            OccurredAtUtc = ResolveOccurredAt(addsForward[i], label, cat, string.IsNullOrEmpty(valStr) ? null : valStr, afterPlace),
                            BadgeLabel = label,
                            LeagueCategory = cat,
                            LeagueValue = string.IsNullOrEmpty(valStr) ? null : valStr,
                            Place = afterPlace,
                            BecameSoloOwner = false,
                            ReplacedSlug = replaced,
                            ReplacedSlugs = replacedSlugs
                        });
                    }
                }

                continue;
            }

            {
                var singleSwap =
                    prevSet.Count == 1 &&
                    nextSet.Count == 1 &&
                    adds.Count == 1 &&
                    removes.Count == 1 &&
                    !string.Equals(adds.First(), removes.First(), StringComparison.OrdinalIgnoreCase);

                IReadOnlyList<string>? replacedSlugs = null;
                if (!singleSwap && nextSet.Count == 1 && adds.Count == 1 && removes.Count > 1)
                    replacedSlugs = removes;

                for (int i = 0; i < adds.Count; i++)
                {
                    var replaced = singleSwap ? removes[0] : null;
                    items.Add(new BadgeEventItem
                    {
                        AthleteSlug = adds[i],
                        OccurredAtUtc = ResolveOccurredAt(adds[i], label, cat, string.IsNullOrEmpty(valStr) ? null : valStr, place),
                        BadgeLabel = label,
                        LeagueCategory = cat,
                        LeagueValue = string.IsNullOrEmpty(valStr) ? null : valStr,
                        Place = null,
                        BecameSoloOwner = false,
                        ReplacedSlug = replaced,
                        ReplacedSlugs = replacedSlugs
                    });
                }
            }
        }

        return items;
    }

    private void CreateBadgeAwardEvents(IReadOnlyList<BadgeEventItem> items)
    {
        if (items.Count == 0)
            return;

        _events.CreateBadgeAwardEvents(
            items.Select(i => (i.AthleteSlug, i.OccurredAtUtc, i.BadgeLabel, i.LeagueCategory, i.LeagueValue, i.Place, i.BecameSoloOwner, i.ReplacedSlug, i.ReplacedSlugs)),
            skipIfExists: true);
    }

    private static string? TryGetStringNode(JsonObject o, string key)
    {
        try
        {
            if (o.TryGetPropertyValue(key, out JsonNode? node) && node is not null)
                return node.GetValue<string?>();
        }
        catch
        {
        }

        return null;
    }

    private static string BuildEditorialRuleHash(string label, string? note = null)
    {
        string sig = $"label={label}|category=Global|type=editorial|note={note ?? "n/a"}";
        return ComputeRuleHash(sig);
    }

    private void AddEditorialAwards(
        Dictionary<string, AthleteStats> stats,
        List<AwardRow> awards)
    {
        var nameToSlug = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var slugToObj = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);

        foreach (var node in _athletes.Athletes)
        {
            if (node is not JsonObject o) continue;

            var slug =
                TryGetStringNode(o, "AthleteSlug") ??
                TryGetStringNode(o, "athleteSlug") ??
                TryGetStringNode(o, "Slug") ??
                TryGetStringNode(o, "slug");

            if (string.IsNullOrWhiteSpace(slug)) continue;

            var name =
                TryGetStringNode(o, "Name") ??
                TryGetStringNode(o, "name") ??
                slug;

            nameToSlug[name] = slug;
            slugToObj[slug] = o;
        }

        foreach (var (name, slug) in nameToSlug)
        {
            if (!slugToObj.TryGetValue(slug, out var obj)) continue;
            var link = TryGetStringNode(obj, "PodcastLink") ?? TryGetStringNode(obj, "podcastLink");
            if (!string.IsNullOrWhiteSpace(link))
            {
                awards.Add(new AwardRow
                {
                    BadgeLabel = "Podcast",
                    LeagueCategory = "Global",
                    LeagueValue = null,
                    Place = null,
                    AthleteSlug = slug,
                    DefinitionHash = BuildEditorialRuleHash("Podcast", "has_podcast_link")
                });
            }
        }

        var firstApplicants = new (string Name, int Place)[]
        {
            ("Alan V", 1), ("Cody Hergenroeder", 2), ("Spiderius", 3), ("Jesse", 4), ("Tone Vays", 5),
            ("Stellar Madic", 6), ("RichLee", 7), ("ScottBrylow", 8), ("Mind4u2cn", 9), ("Dave Pascoe", 10),
        };
        foreach (var (name, place) in firstApplicants)
        {
            if (!nameToSlug.TryGetValue(name, out var slug)) continue;
            awards.Add(new AwardRow
            {
                BadgeLabel = "First applicants",
                LeagueCategory = "Global",
                LeagueValue = null,
                Place = place,
                AthleteSlug = slug,
                DefinitionHash = BuildEditorialRuleHash("First applicants", $"rank={place}")
            });
        }

        var pregnancyNames = new[] { "Olga Vresca" };
        foreach (var name in pregnancyNames)
        {
            if (!nameToSlug.TryGetValue(name, out var slug)) continue;
            awards.Add(new AwardRow
            {
                BadgeLabel = "Pregnancy",
                LeagueCategory = "Global",
                LeagueValue = null,
                Place = null,
                AthleteSlug = slug,
                DefinitionHash = BuildEditorialRuleHash("Pregnancy", "legacy_flag")
            });
        }

        if (nameToSlug.TryGetValue("nopara73", out var hostSlug))
        {
            awards.Add(new AwardRow
            {
                BadgeLabel = "Host",
                LeagueCategory = "Global",
                LeagueValue = null,
                Place = null,
                AthleteSlug = hostSlug,
                DefinitionHash = BuildEditorialRuleHash("Host", "organizer")
            });
        }

        if (nameToSlug.TryGetValue("Cornee", out var paSlug))
        {
            awards.Add(new AwardRow
            {
                BadgeLabel = "Perfect application",
                LeagueCategory = "Global",
                LeagueValue = null,
                Place = null,
                AthleteSlug = paSlug,
                DefinitionHash = BuildEditorialRuleHash("Perfect application", "legacy_flag")
            });
        }
    }

    private void AddSeasonFinalResultsAwards(List<AwardRow> awards)
    {
        _db.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            // Startup can refresh badges before the finalizer first creates its table.
            cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name='SeasonFinalResults';";
            if (cmd.ExecuteScalar() is null) return;

            // Places are shared across the Ultimate League, even when the
            // clock used for an individual finish differs between tracks.
            cmd.CommandText = """
                WITH finishes AS (
                    SELECT SeasonId, AthleteSlug, Place, SeasonClosesAtUtc,
                           CASE WHEN SeasonId = 2025 THEN 20 ELSE 10 END AS TopN
                    FROM SeasonFinalResults
                )
                SELECT SeasonId, AthleteSlug, Place, SeasonClosesAtUtc, TopN FROM finishes
                WHERE Place BETWEEN 1 AND TopN ORDER BY SeasonId, Place;
                """;
            using var reader = cmd.ExecuteReader();
            var ruleHashes = new Dictionary<int, string>();
            while (reader.Read())
            {
                var seasonId = reader.GetInt32(0);
                var label = BuildSeasonLabel(seasonId);
                if (!ruleHashes.TryGetValue(seasonId, out var hash))
                    ruleHashes[seasonId] = hash = BuildSeasonFinalRuleHash(label, seasonId, topN: reader.GetInt32(4));
                awards.Add(new AwardRow
                {
                    BadgeLabel = label,
                    LeagueCategory = "Global",
                    Place = reader.GetInt32(2),
                    AthleteSlug = reader.GetString(1),
                    DefinitionHash = hash,
                    OccurredAtUtc = ParseUtc(reader.GetString(3))
                });
            }
        });
    }

    private sealed class AwardRow
    {
        public required string BadgeLabel { get; init; }
        public required string LeagueCategory { get; init; }
        public string? LeagueValue { get; init; }
        public int? Place { get; init; }
        public required string AthleteSlug { get; init; }
        public string? DefinitionHash { get; init; }
        public DateTime? OccurredAtUtc { get; init; }
    }

    class BadgeEventItem
    {
        public required string AthleteSlug { get; init; }
        public required DateTime OccurredAtUtc { get; init; }
        public required string BadgeLabel { get; init; }
        public required string LeagueCategory { get; init; }
        public string? LeagueValue { get; init; }
        public int? Place { get; init; }
        public bool BecameSoloOwner { get; init; }
        public string? ReplacedSlug { get; init; }
        public IReadOnlyList<string>? ReplacedSlugs { get; init; }
    }

    private static void AddRange(List<AwardRow> sink, IEnumerable<AwardRow> rows)
    {
        foreach (var r in rows) sink.Add(r);
    }

    private sealed class AthleteStats
    {
        public required PhenoStatsCalculator.Result Core { get; init; }
        public required string Slug { get; init; }
        public required string Name { get; init; }
        public DateTime? DobUtc { get; init; }
        public double? ChronoAge { get; init; }
        public double? LowestPhenoAge { get; init; }
        public double? LowestBortzAge { get; init; }
        public double? AgeReduction { get; init; }
        public double? BortzAgeReduction { get; init; }
        public double? PhenoPaceOfAging { get; init; }
        public double? BortzPaceOfAging { get; init; }
        public int SubmissionCount { get; init; }
        public string? Division { get; init; }
        public string? Generation { get; init; }
        public string? Exclusive { get; init; }
        public double[]? BestMarkerValues { get; init; }
        public double[]? BestBortzValues { get; init; }
        public double? PhenoAgeDiffFromBaseline { get; init; }
        public double? BortzAgeDiffFromBaseline { get; init; }
        public double? CrowdAge { get; init; }
        public int CrowdCount { get; init; }
    }

    private enum BadgeScope
    {
        Global,
        Division,
        Generation,
        Exclusive,
        Amateur
    }

    private enum SortDir
    {
        Asc,
        Desc
    }

    private sealed record BadgeDefinition(
        string Label,
        BadgeScope Scope,
        int TopN,
        Func<AthleteStats, bool> Eligibility,
        Func<AthleteStats, double?> Metric,
        SortDir SortDirection,
        IComparer<AthleteStats>? TieBreaker,
        string MetricKey
    );

    private static string ComputeRuleHash(string signature)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(signature));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static string BuildRankedRuleHash(
        string label,
        string leagueCategory,
        string metricKey,
        int topN,
        SortDir sort,
        string tieBreakKey,
        string? generationBandsVersion)
    {
        var sb = new StringBuilder();
        sb.Append("label=").Append(label)
            .Append("|category=").Append(leagueCategory)
            .Append("|metric=").Append(metricKey)
            .Append("|topN=").Append(topN)
            .Append("|sort=").Append(sort == SortDir.Asc ? "asc" : "desc")
            .Append("|tie=").Append(tieBreakKey);

        if (leagueCategory == "Generation")
        {
            sb.Append("|genBands=").Append(generationBandsVersion ?? "gen-v1");
        }

        return ComputeRuleHash(sb.ToString());
    }

    private static string BuildDomainRuleHash(string label, string domainKey)
    {
        var sig = $"label={label}|category=Global|metric=domain:{domainKey}|agg=min|ties=allowed|place=1";
        return ComputeRuleHash(sig);
    }

    private static string BuildSubmissionsRuleHash(string label, bool isThreshold, int threshold = 0)
    {
        string sig = isThreshold
            ? $"label={label}|category=Global|rule=threshold_submissions>={threshold}"
            : $"label={label}|category=Global|metric=submission_count|agg=max|ties=allowed|place=1";
        return ComputeRuleHash(sig);
    }

    private static string BuildImprovementRuleHash(string label, string metricKey)
    {
        var sig = $"label={label}|category=Global|metric={metricKey}|agg=min|requires_subs>=2|requires_improvement<0|ties=allowed|place=1";
        return ComputeRuleHash(sig);
    }

    private static string BuildCrowdRuleHash(string label, string metricKey, string order, bool distinctValues, int decimals, string tieBreakKey = "none")
    {
        var sig = $"label={label}|category=Global|metric={metricKey}|order={order}|distinct_values={(distinctValues ? "yes" : "no")}|round={decimals}dp|tiers=top3|tie={tieBreakKey}";
        return ComputeRuleHash(sig);
    }

    private static string BuildSeasonLabel(int seasonId)
    {
        return "S" + (seasonId % 100).ToString("00", CultureInfo.InvariantCulture);
    }

    private static DateTime ParseUtc(string raw)
    {
        var dt = DateTime.Parse(raw, null, DateTimeStyles.RoundtripKind);
        return dt.Kind == DateTimeKind.Utc ? dt : DateTime.SpecifyKind(dt, DateTimeKind.Utc);
    }


    private static string BuildSeasonFinalRuleHash(string label, int seasonId, int topN)
    {
        var sig = $"label={label}|category=Global|type=season_final|seasonId={seasonId}|source=SeasonFinalResults|topN={topN}";
        return ComputeRuleHash(sig);
    }

    private static IReadOnlyList<BadgeDefinition> BuildBadgeDefinitions()
    {
        var compTie = Comparer<AthleteStats>.Create((a, b) =>
        {
            int dobCmp = CompareNullable(a.DobUtc, b.DobUtc, (x, y) => DateTime.Compare(x, y));
            if (dobCmp != 0) return dobCmp;
            return string.Compare(a.Name, b.Name, StringComparison.Ordinal);
        });

        return new[]
        {
            new BadgeDefinition(
                Label: "Chronological age – oldest",
                Scope: BadgeScope.Global,
                TopN: 3,
                Eligibility: a => a.ChronoAge.HasValue,
                Metric: a => a.ChronoAge,
                SortDirection: SortDir.Desc,
                TieBreaker: compTie,
                MetricKey: "ChronoAge"),

            new BadgeDefinition(
                Label: "Chronological age – youngest",
                Scope: BadgeScope.Global,
                TopN: 3,
                Eligibility: a => a.ChronoAge.HasValue,
                Metric: a => a.ChronoAge,
                SortDirection: SortDir.Asc,
                TieBreaker: compTie,
                MetricKey: "ChronoAge"),

            new BadgeDefinition(
                Label: "Pheno Age – lowest",
                Scope: BadgeScope.Global,
                TopN: 3,
                Eligibility: a => a.LowestPhenoAge.HasValue,
                Metric: a => a.LowestPhenoAge,
                SortDirection: SortDir.Asc,
                TieBreaker: compTie,
                MetricKey: "PhenoAge"),

            new BadgeDefinition(
                Label: "Bortz Age – lowest",
                Scope: BadgeScope.Global,
                TopN: 3,
                Eligibility: a => a.LowestBortzAge.HasValue,
                Metric: a => a.LowestBortzAge,
                SortDirection: SortDir.Asc,
                TieBreaker: compTie,
                MetricKey: "BortzAge"),

            new BadgeDefinition(
                Label: "Pheno pace of aging",
                Scope: BadgeScope.Global,
                TopN: 3,
                Eligibility: a => a.PhenoPaceOfAging.HasValue,
                Metric: a => a.PhenoPaceOfAging,
                SortDirection: SortDir.Asc,
                TieBreaker: compTie,
                MetricKey: "PhenoPaceOfAging"),

            new BadgeDefinition(
                Label: "Bortz pace of aging",
                Scope: BadgeScope.Global,
                TopN: 3,
                Eligibility: a => a.BortzPaceOfAging.HasValue,
                Metric: a => a.BortzPaceOfAging,
                SortDirection: SortDir.Asc,
                TieBreaker: compTie,
                MetricKey: "BortzPaceOfAging"),
        };
    }

    private static Dictionary<string, AthleteStats> BuildAthleteStats(DateTime asOf, JsonArray snapshot)
    {
        var core = PhenoStatsCalculator.BuildAll(snapshot, asOf);
        var result = new Dictionary<string, AthleteStats>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in core)
        {
            var r = kv.Value;
            result[kv.Key] = new AthleteStats
            {
                Core = r,
                Slug = kv.Key,
                Name = r.Name,
                DobUtc = r.DobUtc,
                ChronoAge = r.ChronoAge,
                LowestPhenoAge = r.LowestPhenoAge,
                LowestBortzAge = r.LowestBortzAge,
                AgeReduction = r.AgeReduction,
                BortzAgeReduction = r.BortzAgeReduction,
                PhenoPaceOfAging = r.PhenoPaceOfAging,
                BortzPaceOfAging = r.BortzPaceOfAging,
                SubmissionCount = r.SubmissionCount,
                Division = r.Division,
                Generation = r.Generation,
                Exclusive = r.Exclusive,
                BestMarkerValues = r.BestMarkerValues,
                BestBortzValues = r.BestBortzValues,
                PhenoAgeDiffFromBaseline = r.PhenoAgeDiffFromBaseline,
                BortzAgeDiffFromBaseline = r.BortzAgeDiffFromBaseline,
                CrowdAge = r.CrowdAge,
                CrowdCount = r.CrowdCount
            };
        }

        return result;
    }

    private static IEnumerable<(string Category, string? Value, List<AthleteStats> Group)> GroupByLeague(
        IEnumerable<AthleteStats> items, BadgeScope scope)
    {
        var dict = new Dictionary<(string Cat, string? Val), List<AthleteStats>>();

        foreach (var s in items)
        {
            (string Cat, string? Val)? key = scope switch
            {
                BadgeScope.Division => !string.IsNullOrWhiteSpace(s.Division) ? ("Division", s.Division) : null,
                BadgeScope.Generation => !string.IsNullOrWhiteSpace(s.Generation) ? ("Generation", s.Generation) : null,
                BadgeScope.Exclusive => !string.IsNullOrWhiteSpace(s.Exclusive) ? ("Exclusive", s.Exclusive) : null,
                _ => ("Global", null)
            };
            if (key is null) continue;

            if (!dict.TryGetValue(key.Value, out var list))
            {
                list = new List<AthleteStats>();
                dict[key.Value] = list;
            }

            list.Add(s);
        }

        foreach (var kv in dict)
            yield return (kv.Key.Cat, kv.Key.Val, kv.Value);
    }

    private static List<AthleteStats> SelectTop(IEnumerable<AthleteStats> pool, BadgeDefinition def)
    {
        var filtered = pool.Where(def.Eligibility).ToList();

        filtered.Sort((a, b) =>
        {
            var ma = def.Metric(a);
            var mb = def.Metric(b);

            int cmp = CompareNullable(ma, mb, (x, y) => x.CompareTo(y));
            if (def.SortDirection == SortDir.Desc) cmp = -cmp;
            if (cmp != 0) return cmp;

            if (def.TieBreaker is not null)
                return def.TieBreaker.Compare(a, b);

            return string.Compare(a.Slug, b.Slug, StringComparison.Ordinal);
        });

        return filtered.Take(Math.Max(def.TopN, 0)).ToList();
    }

    private static int CompareNullable<T>(T? a, T? b, Func<T, T, int> cmp) where T : struct
    {
        bool ha = a.HasValue, hb = b.HasValue;
        if (ha && hb)
        {
            T aVal = a!.Value, bVal = b!.Value;
            return cmp(aVal, bVal);
        }
        if (ha && !hb) return -1;
        if (!ha && hb) return 1;
        return 0;
    }

    private static void AddLeagueRankingAwards(
        Dictionary<string, AthleteStats> stats,
        List<AwardRow> awards)
    {
        AddLeagueTop3("Global", null, stats.Values, awards, includeAmateursOnly: false);

        foreach (var g in stats.Values.Where(s => !string.IsNullOrWhiteSpace(s.Division)).GroupBy(s => s.Division!))
            AddLeagueTop3("Division", g.Key, g, awards, includeAmateursOnly: false);

        foreach (var g in stats.Values.Where(s => !string.IsNullOrWhiteSpace(s.Generation)).GroupBy(s => s.Generation!))
            AddLeagueTop3("Generation", g.Key, g, awards, includeAmateursOnly: false);

        foreach (var g in stats.Values.Where(s => !string.IsNullOrWhiteSpace(s.Exclusive)).GroupBy(s => s.Exclusive!))
            AddLeagueTop3("Exclusive", g.Key, g, awards, includeAmateursOnly: false);

        AddLeagueTop3("Amateur", "Amateur", stats.Values, awards, includeAmateursOnly: true);
    }

    private static void AddLeagueTop3(
        string category,
        string? value,
        IEnumerable<AthleteStats> source,
        List<AwardRow> awards,
        bool includeAmateursOnly)
    {
        var ranked = source
            .Where(s => includeAmateursOnly
                ? !s.BortzAgeReduction.HasValue && s.AgeReduction.HasValue
                : s.BortzAgeReduction.HasValue || s.AgeReduction.HasValue)
            .OrderBy(s => !s.BortzAgeReduction.HasValue) // pro (Bortz) first
            .ThenBy(s => s.BortzAgeReduction ?? s.AgeReduction ?? double.PositiveInfinity)
            .ThenBy(s => s.DobUtc ?? DateTime.MaxValue)
            .ThenBy(s => s.Name, StringComparer.Ordinal)
            .ThenBy(s => s.Slug, StringComparer.Ordinal)
            .Take(3)
            .ToList();

        if (ranked.Count == 0) return;

        var hash = BuildRankedRuleHash(
            label: "Age reduction",
            leagueCategory: category,
            metricKey: includeAmateursOnly ? "LeaderboardRank_PhenoOnly" : "LeaderboardRank",
            topN: 3,
            sort: SortDir.Asc,
            tieBreakKey: "bortz_first_then_reduction_then_dob_then_name",
            generationBandsVersion: category == "Generation" ? "gen-v1" : null);

        for (int i = 0; i < ranked.Count; i++)
        {
            awards.Add(new AwardRow
            {
                BadgeLabel = "Age reduction",
                LeagueCategory = category,
                LeagueValue = value,
                Place = i + 1,
                AthleteSlug = ranked[i].Slug,
                DefinitionHash = hash
            });
        }
    }

    private static void AddDomainAwards(
        Dictionary<string, AthleteStats> stats,
        List<AwardRow> awards)
    {
        var bortzDomains = new[]
        {
            (Label: "Best domain – liver", Key: "liver", Indices: new[] { 1, 16, 2, 9 }),
            (Label: "Best domain – kidney", Key: "kidney", Indices: new[] { 3, 5, 6 }),
            (Label: "Best domain – metabolic", Key: "metabolic", Indices: new[] { 19, 7, 4, 21 }),
            (Label: "Best domain – immune", Key: "immune", Indices: new[] { 15, 14, 13, 10, 11, 20, 12 }),
            (Label: "Best domain – inflammation", Key: "inflammation", Indices: new[] { 8 }),
            (Label: "Best domain – vitamin D", Key: "vitamin_d", Indices: new[] { 17, 18 }),
        };

        foreach (var (label, key, indices) in bortzDomains)
        {
            List<(string Slug, double Score)> candidates;

            // Inflammation Whisperer: lowest CRP overall (include PhenoAge-only athletes who have CRP but no full Bortz panel).
            if (label == "Best domain – inflammation" && key == "inflammation")
            {
                candidates = stats.Values
                    .Select(s =>
                    {
                        double? crpMgL = null;
                        if (s.BestBortzValues is not null && s.BestBortzValues.Length > 8 &&
                            double.IsFinite(s.BestBortzValues[8]) && s.BestBortzValues[8] > 0)
                            crpMgL = s.BestBortzValues[8];
                        if (!crpMgL.HasValue && s.BestMarkerValues is not null && s.BestMarkerValues.Length > 4)
                        {
                            // PhenoAge stores ln(CRP/10) at index 4; CRP = 10 * exp(lnCrpOver10)
                            var lnCrpOver10 = s.BestMarkerValues[4];
                            if (double.IsFinite(lnCrpOver10))
                            {
                                var crp = 10.0 * Math.Exp(lnCrpOver10);
                                if (crp > 0 && double.IsFinite(crp)) crpMgL = crp;
                            }
                        }
                        return (s.Slug, CrpMgL: crpMgL);
                    })
                    .Where(x => x.CrpMgL.HasValue)
                    .Select(x => (x.Slug, Score: x.CrpMgL!.Value))
                    .ToList();
                // Lower CRP is better, so we pass CRP as score and AddBestDomainHolders picks Min(Score).
            }
            else
            {
                candidates = stats.Values
                    .Where(s => s.BestBortzValues is not null && s.BestBortzValues.Length == BortzAgeHelper.Features.Length)
                    .Select(s => (s.Slug, Score: ComputeBortzDomainContribution(s.BestBortzValues!, indices)))
                    .Where(x => x.Score.HasValue)
                    .Select(x => (x.Slug, Score: x.Score!.Value))
                    .ToList();
            }

            AddBestDomainHolders(candidates, label, key, awards);
        }
    }

    private static void AddBestDomainHolders(
        List<(string Slug, double Score)> candidates,
        string label,
        string key,
        List<AwardRow> awards)
    {
        if (candidates.Count == 0) return;
        var best = candidates.Min(x => x.Score);
        var ruleHash = BuildDomainRuleHash(label, key);
        foreach (var x in candidates.Where(x => Math.Abs(x.Score - best) < 1e-9))
        {
            awards.Add(new AwardRow
            {
                BadgeLabel = label,
                LeagueCategory = "Global",
                LeagueValue = null,
                Place = 1,
                AthleteSlug = x.Slug,
                DefinitionHash = ruleHash
            });
        }
    }

    private static double? ComputeBortzDomainContribution(double[] values, int[] indices)
    {
        if (values.Length != BortzAgeHelper.Features.Length) return null;

        // Keep aligned with profile/radar domain contribution logic.
        var excluded = new HashSet<int> { 3, 4, 5, 16, 17, 20 };
        double sum = 0;
        for (int i = 0; i < indices.Length; i++)
        {
            var idx = indices[i];
            if (idx < 0 || idx >= BortzAgeHelper.Features.Length) return null;
            if (excluded.Contains(idx)) continue;

            var f = BortzAgeHelper.Features[idx];
            var x = values[idx];
            if (!double.IsFinite(x)) return null;

            var contribution = BortzAgeHelper.CalculateFeatureContribution(x, f);
            if (!double.IsFinite(contribution)) return null;
            sum += contribution;
        }

        return sum * 10d;
    }

    private static void AddSubmissionAwards(
        Dictionary<string, AthleteStats> stats,
        List<AwardRow> awards)
    {
        var threshold = 2;
        var thresholdHash = BuildSubmissionsRuleHash("≥2 submissions", isThreshold: true, threshold: threshold);

        foreach (var s in stats.Values.Where(s => s.SubmissionCount >= threshold))
        {
            awards.Add(new AwardRow
            {
                BadgeLabel = "≥2 submissions",
                LeagueCategory = "Global",
                LeagueValue = null,
                Place = null,
                AthleteSlug = s.Slug,
                DefinitionHash = thresholdHash
            });
        }

        var maxCount = stats.Values.Max(s => s.SubmissionCount);
        if (maxCount > 0)
        {
            var mostHash = BuildSubmissionsRuleHash("Most submissions", isThreshold: false);
            foreach (var s in stats.Values.Where(s => s.SubmissionCount == maxCount))
            {
                awards.Add(new AwardRow
                {
                    BadgeLabel = "Most submissions",
                    LeagueCategory = "Global",
                    LeagueValue = null,
                    Place = 1,
                    AthleteSlug = s.Slug,
                    DefinitionHash = mostHash
                });
            }
        }
    }

    private static void AddImprovementAwards(
        Dictionary<string, AthleteStats> stats,
        List<AwardRow> awards)
    {
        foreach (var (clock, label) in new[]
        {
            ("pheno", "Pheno Age best improvement"),
            ("bortz", "Bortz Age best improvement")
        })
        {
            var ruleHash = BuildImprovementRuleHash(label, $"{clock}_latest_by_test_date_minus_worst");
            foreach (var winner in AgeImprovementRanking.RedemptionArcHolders(stats.Values.Select(s => s.Core), clock))
            {
                awards.Add(new AwardRow
                {
                    BadgeLabel = label,
                    LeagueCategory = "Global",
                    LeagueValue = null,
                    Place = 1,
                    AthleteSlug = winner.Slug,
                    DefinitionHash = ruleHash
                });
            }
        }
    }

    private static void AddCrowdAwards(
        Dictionary<string, AthleteStats> stats,
        List<AwardRow> awards)
    {
        var withGuesses = stats.Values
            .Where(s => s.CrowdCount > 0 && s.CrowdAge.HasValue)
            .ToList();

        if (withGuesses.Count == 0) return;

        var topCounts = withGuesses.Select(s => s.CrowdCount)
            .Where(c => c > 0)
            .Distinct()
            .OrderByDescending(c => c)
            .Take(3)
            .ToList();
        var mostGuessedHash = BuildCrowdRuleHash("Crowd – most guessed", "CrowdCount", "desc", true, 0);
        AddTier(withGuesses, topCounts, s => s.CrowdCount, "Crowd – most guessed", mostGuessedHash, awards);

        var withKnownAge = withGuesses.Where(s => s.ChronoAge.HasValue).ToList();
        var positiveGaps = withKnownAge
            .Select(s => Math.Round(s.ChronoAge!.Value - s.CrowdAge!.Value, 2, MidpointRounding.AwayFromZero))
            .Where(g => g > 0)
            .Distinct()
            .OrderByDescending(g => g)
            .Take(3)
            .ToList();
        var ageGapHash = BuildCrowdRuleHash("Crowd – age gap (chrono−crowd)", "ChronoMinusCrowdAge", "desc", true, 2);
        AddTier(withKnownAge, positiveGaps, s => Math.Round(s.ChronoAge!.Value - s.CrowdAge!.Value, 2, MidpointRounding.AwayFromZero), "Crowd – age gap (chrono−crowd)", ageGapHash, awards);

        var lowestAgeSlots = withGuesses
            .Select(s => (
                CrowdAge: Math.Round(s.CrowdAge!.Value, 2, MidpointRounding.AwayFromZero),
                s.CrowdCount))
            .Distinct()
            .OrderBy(x => x.CrowdAge)
            .ThenByDescending(x => x.CrowdCount)
            .Take(3)
            .ToList();
        var lowestAgeHash = BuildCrowdRuleHash("Crowd Age – lowest", "CrowdAge", "asc", false, 2, tieBreakKey: "crowd_count_desc_then_ties_allowed");
        for (int i = 0; i < lowestAgeSlots.Count; i++)
        {
            var place = i + 1;
            var slot = lowestAgeSlots[i];
            foreach (var s in withGuesses.Where(s =>
                         Math.Round(s.CrowdAge!.Value, 2, MidpointRounding.AwayFromZero) == slot.CrowdAge &&
                         s.CrowdCount == slot.CrowdCount))
            {
                awards.Add(new AwardRow
                {
                    BadgeLabel = "Crowd Age – lowest",
                    LeagueCategory = "Global",
                    LeagueValue = null,
                    Place = place,
                    AthleteSlug = s.Slug,
                    DefinitionHash = lowestAgeHash
                });
            }
        }

        static void AddTier<T>(
            List<AthleteStats> pool,
            List<T> top3Values,
            Func<AthleteStats, T> selector,
            string label,
            string ruleHash,
            List<AwardRow> sink)
            where T : notnull, IEquatable<T>
        {
            for (int i = 0; i < top3Values.Count; i++)
            {
                int place = i + 1;
                var v = top3Values[i];
                foreach (var s in pool.Where(s => selector(s).Equals(v)))
                {
                    sink.Add(new AwardRow
                    {
                        BadgeLabel = label,
                        LeagueCategory = "Global",
                        LeagueValue = null,
                        Place = place,
                        AthleteSlug = s.Slug,
                        DefinitionHash = ruleHash
                    });
                }
            }
        }

    }

    public void Dispose()
    {
        _athletes.AthletesChanged -= _refreshAwards.Invoke;
        GC.SuppressFinalize(this);
    }
}
