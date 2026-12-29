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
    private sealed record Publication(PublicStandings Standings, PublicJsonSnapshot Json);
    private Publication? _cached;

    public PublicStandings Get() => Current().Standings;
    internal PublicJsonSnapshot GetJson() => Current().Json;

    private Publication Current()
    {
        lock (_gate)
        {
            var day = _clock.GetUtcNow().UtcDateTime.Date;
            var (tag, board) = athletes.GetLeaderboardIfChanged(day, _sourceDay == day ? _sourceETag : null);
            if (board is null) return _cached!;

            var rows = board.UltimateRows.Take(8)
                .Select(row => new PublicStanding(row.Rank, row.DisplayName, row.AthletePath,
                    row.LeaderboardThumbnailUrl, row.EffectiveAgeReductionYears, row.MetricDecimals,
                    PreviousPlacement(board.Athletes[row.Rank - 1].Source, PlacementPeriod.Monthly))).ToArray();
            var json = PublicJsonSnapshot.FromList(rows);
            _cached = new(new PublicStandings(Array.AsReadOnly(rows), json.ETag), json);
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
