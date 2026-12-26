using System.Text.Json.Serialization;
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
[JsonDerivedType(typeof(Placement))]
[JsonDerivedType(typeof(FlagPlacement))]
internal interface IStanding;
[JsonDerivedType(typeof(Placement))]
[JsonDerivedType(typeof(ArchiveEntry))]
internal interface ISearchHit;
[JsonDerivedType(typeof(AthleteDetail))]
[JsonDerivedType(typeof(ArchiveEntry))]
internal interface IComparisonEntry;
internal sealed record Placement(int Rank, string? Name, string Slug, string Flag, string Track, double? Score, int Decimals, string Url)
    : IStanding, ISearchHit;
internal sealed record FlagPlacement(int? Rank, string Name, int TotalAthletes, string View, double Score, string Url,
    IEnumerable<Placement> Members, int Eligible, int ScorersNeeded) : IStanding;
internal sealed record ArchiveEntry(string? Name, string Slug, string? Ruling, string Url) : ISearchHit, IComparisonEntry
{
    public bool Archived => true;
}
internal sealed record RankPreview(string Kind, string Title, string Source, string Clock, double Difference,
    int First, int Last, int Total, string Track, int TrackFirst, int TrackLast, int TrackTotal, Placement? NextAhead,
    double? YearsToTie, string TieRule, string Calculator, IEnumerable<Placement> Rows, string NearbyRanks,
    HypotheticalRankResult? Projection, ClockLeaguePreview ClockLeague)
{
    public string Import => Calculator + PluginEntry.Import;
    public string Next => PluginEntry.Next;
}
internal sealed record ClockLeaguePreview(string Title, string Source, int First, int Last, int Total,
    Placement? NextAhead, double? YearsToTie);
internal sealed record StandingsResult(string Kind, string Title, string Source, string? Around, string AsOf, int? Year,
    string? Region, string Basis, string Rules, int Offset, int Total, IEnumerable<IStanding> Rows,
    string View, string Metric, bool ByFlag, string? TeamStatus, TeamQualification? Qualification);
internal sealed record RankTarget(string Title, string Source, string View, string Metric, string Rules, string AsOf,
    int? Year, string? Region, int Place, int Total, Placement? Cutoff, Placement? Current,
    string Status, int? PlacesToGain, double? YearsToTie);
internal sealed record SearchResult(string Source, int Offset, int Total, IEnumerable<ISearchHit> Rows);
internal sealed record ClockPair<T>(T Pheno, T Bortz);
internal sealed record TestResult(string Date, DateTime? Announced, double? Pheno, double? Bortz);
internal sealed record LeagueRank(string League, string Title, int Rank, int Total, string Url);
internal sealed record AthleteDetail(Placement Current, string Division, string Generation, string ExclusiveLeague, bool IsNew,
    IEnumerable<TestResult> History, ClockPair<double?> BestDifference, ClockPair<string?> RankedTestDate,
    ClockPair<double?> ImprovementFromWorst, ClockPair<double?> Pace, double? CrowdAge, int CrowdCount,
    IReadOnlyList<LeagueRank> Ranks, IEnumerable<BadgeInfo> Badges) : IComparisonEntry;
internal sealed record LeagueGap(string League, string AheadSlug, int PlacesApart, bool DecidedByTrack, double? YearsToTie);
internal sealed record ComparisonResult(string Kind, string Source, IComparisonEntry[] Athletes, IReadOnlyList<LeagueGap> HeadToHead);
internal sealed record Finish(int Rank, string? Name, string Slug, double Score, string Clock)
{
    public string Url => PluginHost.Site + "/athlete/" + Slug;
}
internal sealed record SeasonResult(string Kind, string Title, string Source, int Year, bool Published, int Offset,
    int Total, IEnumerable<Finish> Rows);
internal sealed record HighlightsResult(string Kind, string Title, string Source, int Offset, int Total, IEnumerable<CompetitionStory> Rows);
internal sealed record CompetitionStory(DateTime Date, string Type, string? Name, string? Description, string Url);
internal sealed record GuideResult(string Source, int Total, IEnumerable<string?> Sections);
internal sealed record ChallengeEntry(int Rank, string? Name, int Score, int CurrentStreak, int CheckedInDays,
    IReadOnlyList<string> Badges, bool Resting);
internal sealed record ChallengeResult(string Kind, string Title, string Source, LongevitymaxxingScoringWindow ScoringWindow,
    int Offset, int Total, IEnumerable<ChallengeEntry> Rows);
