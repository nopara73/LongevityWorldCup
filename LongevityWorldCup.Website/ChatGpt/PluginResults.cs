using LongevityWorldCup.Website.Business;

namespace LongevityWorldCup.Website.ChatGpt;

// Public response contracts also generate each tool's output schema. Use projections
// here, never application or athlete entities (which contain private fields).
internal sealed record EntryResult(string Kind, string Source, int Season, bool SeasonOpen, DateTime SeasonClosesAtUtc,
    int? DrawYear, EntryTrack Amateur, EntryTrack Pro, string Rules, string Next);
internal sealed record EntryTrack(string Track, string Clock, int Required, int Matched, string[] Missing, string Status,
    string Calculator, string Import);
internal sealed record CalculatorResult(string Kind, string Source, string Pro, string Instructions);
internal sealed record ProofPrivacy(string[] Hide, string[] Identity, string[] Keep, string[] Review)
{
    internal static readonly ProofPrivacy Shared = Load();

    private static ProofPrivacy Load()
    {
        using var stream = typeof(ProofPrivacy).Assembly.GetManifestResourceStream("proof-privacy.json")!;
        return System.Text.Json.JsonSerializer.Deserialize<ProofPrivacy>(stream, PluginHost.Json)!;
    }
}
internal sealed record CensorResult(string Kind, string Source, string Instructions, ProofPrivacy Rules);
internal sealed record Placement(int Rank, string? Name, string Slug, string Flag, string Track, double? Score, int Decimals, string Url);
internal sealed record RankPreview(string Kind, string Title, string Source, string Clock, double Difference,
    int First, int Last, int Total, string Track, int TrackFirst, int TrackLast, int TrackTotal, Placement? NextAhead,
    double? YearsToTie, string TieRule, string Calculator, IEnumerable<Placement> Rows, string NearbyRanks,
    HypotheticalRankResult? Projection);
internal sealed record StandingsResult(string Kind, string Title, string Source, string? Around, string AsOf, int? Year,
    string? Region, string Basis, string Rules, int Offset, int Total, IEnumerable<object> Rows);
internal sealed record SearchResult(string Source, int Total, IEnumerable<object> Rows);
internal sealed record ComparisonResult(string Kind, string Source, object[] Athletes);
internal sealed record Finish(int Rank, string? Name, string Url, double Score, string Clock);
internal sealed record SeasonResult(string Kind, string Title, string Source, int Year, bool Published, int Offset,
    int Total, IEnumerable<Finish> Rows);
internal sealed record HighlightsResult(string Kind, string Title, string Source, int Offset, int Total, IEnumerable<CompetitionStory> Rows);
internal sealed record CompetitionStory(DateTime Date, string Type, string? Name, string? Description, string Url);
internal sealed record GuideResult(string Source, int Total, IEnumerable<string?> Sections);
internal sealed record ChallengeResult(string Kind, string Title, string Source, LongevitymaxxingScoringWindow ScoringWindow,
    int Offset, int Total, IEnumerable<object> Rows);
