using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class InstagramSpotlightTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PersonalBest_UsesThePreviousBestReductionOnTheSameClock(bool pro)
    {
        var firstDate = pro ? "2026-01-01" : "2025-01-01";
        var board = Board(Panel(firstDate, 15, pro), Panel("2026-02-01", 18, pro), Panel("2026-12-10", 12, pro));
        var accepted = Event(EventType.TestResultAccepted, "date[2026-12-10]");
        var result = InstagramSpotlight.Select([accepted], [accepted], board, Now)[accepted.Id];
        var first = Board(Panel(firstDate, 15, pro)).Athletes.Single();
        Assert.Equal(first.Metric("ultimate")!.Value - board.Athletes.Single().Metric("ultimate")!.Value,
            result.Improvement!.Value, 8);
        Assert.Equal(pro ? "Bortz" : "Pheno", result.Card.Featured.Clock);
        Assert.Equal(new DateTime(2026, 12, 10), result.Card.Featured.Result!.DateUtc);
        Assert.Empty(result.Card.Podium);
        Assert.Contains("@alice beat their personal best", result.Caption("@alice"));
    }

    [Fact]
    public void PersonalBest_RejectsDebutsBackfillsBatchesClockSwitchesAndRecoveries()
    {
        var accepted = Event(EventType.TestResultAccepted, "date[2026-12-10]");
        void Reject(PublicLeaderboardSnapshot board, params EventItem[] history) =>
            Assert.Empty(InstagramSpotlight.Select([accepted], [accepted, .. history], board, Now));

        Reject(Board(Panel("2026-12-10", 12)));
        Reject(Board(Panel("2026-09-01", 18), Panel("2026-12-10", 12), Panel("2026-12-11", 17)));
        Reject(Board(Panel("2026-09-01", 18), Panel("2026-12-10", 12)),
            Event(EventType.TestResultAccepted, "date[2026-09-01]"));
        Reject(Board(Panel("2026-09-01", 18), Panel("2026-12-10", 12, true)));
        Reject(Board(Panel("2026-01-01", 12), Panel("2026-09-01", 18), Panel("2026-12-10", 12)));
        Reject(Board(Panel("2026-09-01", 18), Panel("2026-12-10", 12)), Event(EventType.NewRank, "rank[1]"));
        var older = Event(EventType.TestResultAccepted, "date[2026-10-20]");
        Assert.Empty(InstagramSpotlight.Select([older], [older],
            Board(Panel("2026-09-01", 18), Panel("2026-10-20", 12)), Now));
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(4, true)]
    [InlineData(10, true)]
    [InlineData(11, false)]
    public void TopTen_OnlyTheFirstOverallEntryAtFourThroughTenQualifies(int place, bool expected)
    {
        var data = new JsonArray(Enumerable.Range(1, 11).Select(i =>
            Athlete($"player_{i}", Panel("2026-12-10", 12 + i / 10d))).ToArray());
        var board = new PublicLeaderboardSnapshot(data, Now.UtcDateTime);
        var slug = board.Athletes[place - 1].Row.Slug;
        var rank = Event(EventType.NewRank, $"rank[{place}] prevPlace[12]", slug);
        var lower = Event(EventType.NewRank, "rank[12]", slug, 90);
        var secondary = Event(EventType.PhenoAgeTop10Change, "place[1]", slug, 8);
        var result = InstagramSpotlight.Select([rank], [rank, lower, secondary], board, Now);
        Assert.Equal(expected, result.ContainsKey(rank.Id));
        if (!expected) return;
        Assert.Equal(place, result[rank.Id].Card.Featured.Rank);
        Assert.Empty(result[rank.Id].Card.Podium);
        Assert.Contains("first time", result[rank.Id].Caption("Player"));
        foreach (var earlier in new[]
        {
            Event(EventType.NewRank, "rank[1]", slug, 300),
            Event(EventType.NewRank, "rank[10]", slug, 60) with { VisibleOnWebsite = false },
            Event(EventType.NewRank, $"rank[7] prev[{slug}]", "someone", 28),
            Event(EventType.SeasonFinalResult, "season[2025] place[6]", slug, 330)
        })
            Assert.Empty(InstagramSpotlight.Select([rank], [rank, earlier], board, Now));
        var within = Event(EventType.NewRank, $"rank[{place}] prevPlace[10]", slug);
        Assert.Empty(InstagramSpotlight.Select([within], [within], board, Now));
        Assert.Empty(InstagramSpotlight.Select([rank], [rank], board, Now.AddDays(8)));
    }

    [Fact]
    public void ReturningTopTen_NeedsTheSameAthletesCurrentImprovementPodium()
    {
        var data = new JsonArray(Enumerable.Range(1, 5).Select(i => Athlete($"player_{i}",
            Panel("2026-12-10", 12 + i / 10d))).ToArray());
        var last = data.Last()!.AsObject();
        last["Biomarkers"]!.AsArray().Insert(0, Panel("2026-02-01", 18));
        var board = new PublicLeaderboardSnapshot(data, Now.UtcDateTime);
        var slug = last["AthleteSlug"]!.GetValue<string>();
        var place = board.Standing(slug, "ultimate")!.Value.Rank;
        var rank = Event(EventType.NewRank, $"rank[{place}] prevPlace[6]", slug);
        var improvement = Event(EventType.AgeImprovementTop10Change,
            "clock[pheno] place[1] prev[other] improvement[-6.36] ageReduction[-18]", slug);
        var card = InstagramSpotlight.Select([rank], [rank, improvement], board, Now)[rank.Id];
        Assert.Contains("#1 in Pheno Improvement", card.Caption("@player"));
        Assert.DoesNotContain("first time", card.Caption("@player"));
        Assert.NotNull(card.Card.Improvement);
        Assert.Empty(InstagramSpotlight.Select([rank], [rank, improvement with { VisibleOnWebsite = false }], board, Now));
        Assert.Empty(InstagramSpotlight.Select([rank], [rank, improvement with { OccurredAtUtc = Now.AddDays(-1).UtcDateTime }], board, Now));

        var accepted = Event(EventType.TestResultAccepted, "date[2026-12-10]", slug);
        Assert.Empty(InstagramSpotlight.Select([accepted], [accepted, rank with { VisibleOnWebsite = false }], board, Now));
    }

    private static EventItem Event(EventType type, string fields, string slug = "alice", int daysAgo = 0) =>
        new(Guid.NewGuid().ToString("N"), type, $"slug[{slug}] {fields}", Now.AddDays(-daysAgo).UtcDateTime, 5, true);

    private static PublicLeaderboardSnapshot Board(params JsonObject[] panels) =>
        new(new JsonArray(Athlete("alice", panels)), Now.UtcDateTime);

    private static JsonObject Athlete(string slug, params JsonObject[] panels) => new()
    {
        ["AthleteSlug"] = slug, ["Name"] = slug, ["Biomarkers"] = new JsonArray(panels),
        ["DateOfBirth"] = new JsonObject { ["Year"] = 1970, ["Month"] = 12, ["Day"] = 31 }
    };

    internal static JsonObject Panel(string date, double rdw, bool pro = false)
    {
        var panel = new JsonObject
        {
            ["Date"] = date, ["AlbGL"] = 44d, ["AlpUL"] = 58d, ["CreatUmolL"] = 82d,
            ["CrpMgL"] = 1d, ["GluMmolL"] = 5d, ["LymPc"] = 31d, ["McvFL"] = 90d,
            ["RdwPc"] = rdw, ["Wbc1000cellsuL"] = 5d
        };
        if (pro)
        {
            panel["UreaMmolL"] = 5d;
            panel["CholesterolMmolL"] = 4d;
            panel["CystatinCMgL"] = 0.8;
            panel["Hba1cMmolMol"] = 32d;
            panel["GgtUL"] = 13d;
            panel["Rbc10e12L"] = 5d;
            panel["MonocytePc"] = 7d;
            panel["NeutrophilPc"] = 60d;
            panel["AltUL"] = 20d;
            panel["ShbgNmolL"] = 38d;
            panel["VitaminDNmolL"] = 85d;
            panel["MchPg"] = 30d;
            panel["ApoA1GL"] = 1.5;
        }
        return panel;
    }
}
