using System.Text.Json;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

/// <summary>The public Ultimate League preview, derived once per dataset and UTC day.</summary>
public sealed class PublicStandingsService(IAthleteSnapshotProvider athletes, TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;
    private readonly object _gate = new();
    private DateTime _sourceDay;
    private string? _sourceETag;
    private PublicStandings? _cached;

    public PublicStandings Get()
    {
        lock (_gate)
        {
            var day = _clock.GetUtcNow().UtcDateTime.Date;
            var (tag, source) = athletes.GetAthletesIfChanged(_sourceDay == day ? _sourceETag : null);
            if (source is null) return _cached!;

            var board = new PublicLeaderboardSnapshot(source, day);
            var bySlug = board.Athletes.ToDictionary(a => a.Row.Slug);
            // Select precision across the entire league before taking the preview:
            // eighth and ninth can round to the same displayed score.
            var rows = board.Select("/leaderboard", QueryCollection.Empty).Snapshot.Rows.Take(8)
                .Select(row => new PublicStanding(row.Rank, row.DisplayName, row.AthletePath,
                    row.LeaderboardThumbnailUrl, row.EffectiveAgeReductionYears, row.MetricDecimals,
                    PreviousPlacement(bySlug[row.Slug].Source, PlacementPeriod.Monthly))).ToArray();
            _cached = new PublicStandings(Array.AsReadOnly(rows),
                PublicGetCacheHeaders.BuildWeakJsonETag(rows));
            _sourceDay = day;
            _sourceETag = tag;
            return _cached;
        }
    }

    // The same saved periods drive the home board and queries about movement.
    internal static int? PreviousPlacement(JsonObject athlete, PlacementPeriod period)
    {
        var node = athlete["Placements"];
        if (node is JsonValue text && text.TryGetValue<string>(out var raw))
        {
            try { node = JsonNode.Parse(raw); }
            catch (JsonException) { return null; }
        }
        return node is JsonArray placements && (uint)period < placements.Count
            && placements[(int)period] is JsonValue value && value.TryGetValue<int>(out var rank) && rank > 0
                ? rank : null;
    }
}

public sealed record PublicStanding(int Rank, string Name, string Path, string? Thumb,
    double? AgeReduction, int Decimals, int? LastMonthRank);
public sealed record PublicStandings(IReadOnlyList<PublicStanding> Rows, string ETag);
