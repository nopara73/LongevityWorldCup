using System.Text.Json;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class SameDrawTests
{
    private const string Date = "2026-03-01";

    private static PhenoStatsCalculator.Result Score(params JsonObject[] entries) =>
        PhenoStatsCalculator.Compute(RedemptionArcTests.Athlete("split", entries), RedemptionArcTests.AsOf);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SameDraw_CompletesEachClockOnceInEitherOrder(bool reversed)
    {
        var whole = RedemptionArcTests.Panel(Date, 0);
        whole["LymPc"] = 39d; // 39 + 55 + 6 = 100
        var expected = Score(whole);
        var first = whole.DeepClone().AsObject();
        first.Remove("LymPc");
        first.Remove("VitaminDNmolL");
        var second = new JsonObject { ["Date"] = Date, ["LymPc"] = 39d };
        var third = new JsonObject { ["Date"] = Date, ["VitaminDNmolL"] = whole["VitaminDNmolL"]!.DeepClone() };
        var intermediate = Score(first.DeepClone().AsObject(), second.DeepClone().AsObject());
        Assert.Equal(expected.PhenoRankResult, intermediate.PhenoRankResult);
        Assert.Null(intermediate.BortzRankResult);
        var result = reversed ? Score(third, second, first) : Score(first, second, third);
        Assert.Equal(1, result.SubmissionCount);
        Assert.Equal(1, result.BortzSubmissionCount);
        Assert.Equal(expected.PhenoRankResult, result.PhenoRankResult);
        Assert.Equal(expected.BortzRankResult, result.BortzRankResult);
        Assert.False(first.ContainsKey("LymPc"));
        Assert.Equal(2, second.Count);
    }

    [Theory]
    [InlineData(Date, "2026-03-02", 39)]
    [InlineData(null, null, 39)]
    [InlineData("2026-02-30", "2026-02-30", 39)]
    [InlineData(Date, Date, 39.0001)]
    public void SameDraw_DoesNotScoreDifferentUnknownOrInconsistentDraws(string? date, string? otherDate, double percent)
    {
        var first = RedemptionArcTests.Panel(Date, 0);
        first["Date"] = date;
        first.Remove("LymPc");
        var second = new JsonObject { ["Date"] = otherDate, ["LymPc"] = percent };
        var result = Score(first, second);
        Assert.Null(result.PhenoRankResult);
        Assert.Null(result.BortzRankResult);
    }

    [Fact]
    public void SameDraw_NewMeasurementReplacesOnlyThatMarker()
    {
        var whole = RedemptionArcTests.Panel(Date, 0);
        var first = whole.DeepClone().AsObject();
        first["Date"] = "2026-03-01T00:00:00+13:00";
        first["LymPc"] = 20d;
        first.Remove("AlbGL");
        var second = new JsonObject { ["Date"] = Date, ["LymPc"] = 32d, ["AlbGL"] = whole["AlbGL"]!.DeepClone(), ["CrpMgL"] = null };
        var result = Score(first, second);
        var expected = Score(whole);
        Assert.Equal(expected.PhenoRankResult, result.PhenoRankResult);
        Assert.Equal(expected.BortzRankResult, result.BortzRankResult);
    }

    [Fact]
    public void SameDraw_SubmittedAgeDifferencesMatchOneCompleteReport()
    {
        var dob = new DateOfBirthData { Year = 1980, Month = 5, Day = 20 };
        var panel = RedemptionArcTests.Panel(Date, 0).Deserialize<BiomarkerData>()!;
        var expected = SubmittedAgeDifferenceCalculator.Calculate(dob, [panel], true, true);
        var last = new BiomarkerData { Date = Date, LymPc = panel.LymPc };
        panel.Date = "2026-3-1";
        panel.LymPc = null;
        Assert.NotNull(expected.BortzDifference);
        Assert.Equal(expected, SubmittedAgeDifferenceCalculator.Calculate(dob, [panel, last], true, true));
        Assert.Null(panel.LymPc);
        last.LymPc = 39.01;
        Assert.Equal(default, SubmittedAgeDifferenceCalculator.Calculate(dob, [panel, last], true, true));
        last.Date = "2026-03-02";
        last.LymPc = 32;
        Assert.Equal(default, SubmittedAgeDifferenceCalculator.Calculate(dob, [panel, last], true, true));
    }
}
