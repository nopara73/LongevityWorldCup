using System.IO.Compression;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Tools;
using Xunit;
using Reviewer = LongevityWorldCup.ApplicationReviewer.Program;

namespace LongevityWorldCup.Tests;

public sealed class ApplicationReviewerApprovalTests : IDisposable
{
    private const string Draw = "2026-09-01";
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory();
    private string Folder => Path.Combine(root.FullName, "sample");
    private string AthleteFile => Path.Combine(Folder, "athlete.json");

    public void Dispose() => root.Delete(recursive: true);

    private bool Apply(string zip, out string? reason) =>
        Reviewer.TryApplyApplication(root.FullName, zip, Folder, out reason);

    [Theory]
    [InlineData(false, 11)]
    [InlineData(true, 11)]
    [InlineData(false, 10.0001)]
    [InlineData(false, 10)]
    [InlineData(true, 10)]
    public void PendingUpdatesAreRecheckedInEitherOrder(bool reversed, double monocytes)
    {
        Seed(RedemptionArcTests.Panel("2026-06-01", 0));
        var first = RedemptionArcTests.Panel(Draw, 0);
        first["LymPc"] = 30d;
        first["NeutrophilPc"] = 60d;
        first.Remove("MonocytePc");
        var second = new JsonObject { ["Date"] = Draw, ["MonocytePc"] = monocytes };
        var a = Package("a", first);
        var b = Package("b", second);
        if (reversed) (a, b) = (b, a);
        Assert.True(Apply(a, out var reason), reason);
        Assert.False(File.Exists(a));
        Assert.Equal(reversed ? 1 : 2, Score().SubmissionCount);
        Assert.Equal(1, Score().BortzSubmissionCount);

        if (monocytes > 10)
        {
            AssertPending(b);
            Assert.Equal(reversed ? 1 : 2, Score().SubmissionCount);
            Assert.Equal(1, Score().BortzSubmissionCount);
            return;
        }

        Assert.True(Apply(b, out reason), reason);
        Assert.False(File.Exists(b));
        Assert.Equal(2, Score().SubmissionCount);
        Assert.Equal(2, Score().BortzSubmissionCount);
        Assert.Equal(3, JsonNode.Parse(File.ReadAllText(AthleteFile))!["Biomarkers"]!.AsArray().Count);
        Assert.Equal(reversed ? "a" : "b", File.ReadAllText(Path.Combine(Folder, "proof_3.png")));
    }

    [Theory]
    [InlineData(59, true)]
    [InlineData(58, true)]
    [InlineData(59.0001, false)]
    public void SameDayCorrectionRechecksPendingArchiveAutomatically(double neutrophils, bool accepted)
    {
        var original = RedemptionArcTests.Panel(Draw, 0);
        original["LymPc"] = 30d;
        original["NeutrophilPc"] = 55d;
        original["MonocytePc"] = 10d;
        Seed(original, new JsonObject { ["Date"] = Draw, ["NeutrophilPc"] = 60d });
        var pending = Package("sample",
            new JsonObject { ["Date"] = "2026-09-02", ["LymPc"] = 75d },
            new JsonObject { ["Date"] = Draw, ["MonocytePc"] = 11d, ["NeutrophilPc"] = null });
        AssertPending(pending);
        Assert.Equal(1, Score().BortzSubmissionCount);

        var archive = File.ReadAllBytes(pending);
        var held = Reviewer.MoveToPending(root.FullName, pending);
        Assert.False(File.Exists(pending));
        Assert.Equal("sample.zip", Path.GetFileName(held));
        Assert.StartsWith(Path.Combine(root.FullName, ".artifacts", "pending-athlete-updates"), held);
        Assert.Equal(archive, File.ReadAllBytes(held));
        var correction = Package("sample", new JsonObject { ["Date"] = Draw, ["NeutrophilPc"] = neutrophils });
        Assert.True(Apply(correction, out var reason), reason);
        Assert.False(File.Exists(correction));
        var records = JsonNode.Parse(File.ReadAllText(AthleteFile))!["Biomarkers"]!.AsArray();
        if (!accepted)
        {
            Assert.Equal(archive, File.ReadAllBytes(held));
            Assert.Equal(3, records.Count);
            Assert.Equal(2, Directory.GetFiles(Folder, "proof_*").Length);
            return;
        }
        Assert.False(File.Exists(held));
        Assert.Equal(1, Score().BortzSubmissionCount);
        Assert.Equal(5, records.Count);
        Assert.Equal(3, Directory.GetFiles(Folder, "proof_*").Length);
    }

    [Fact]
    public void EachRetryUsesThePreviousApprovalAndNeverDuplicatesProofs()
    {
        Seed(Total100());
        var higherLymphocytes = Hold(new JsonObject { ["Date"] = Draw, ["LymPc"] = 31d });
        var higherMonocytes = Hold(new JsonObject { ["Date"] = Draw, ["MonocytePc"] = 11d });

        // Either request fits after this correction, but together they would total 101%.
        Approve(new JsonObject { ["Date"] = Draw, ["NeutrophilPc"] = 59d });
        var remaining = Assert.Single(new[] { higherLymphocytes, higherMonocytes }, File.Exists);
        Assert.Equal(3, Directory.GetFiles(Folder, "proof_*").Length);
        Assert.Equal(1, Score().BortzSubmissionCount);

        Approve(new JsonObject { ["Date"] = Draw, ["NeutrophilPc"] = 58d });
        Assert.False(File.Exists(remaining));
        Approve(new JsonObject { ["Date"] = Draw, ["NeutrophilPc"] = 57d });
        Assert.Equal(6, Directory.GetFiles(Folder, "proof_*").Length);
        var panels = JsonNode.Parse(File.ReadAllText(AthleteFile))!["Biomarkers"]!.AsArray();
        Assert.Equal(6, panels.Count);
        Assert.Single(panels, panel => panel!["LymPc"]?.GetValue<double>() == 31d);
        Assert.Single(panels, panel => panel!["MonocytePc"]?.GetValue<double>() == 11d);
        Assert.Equal(1, Score().BortzSubmissionCount);
    }

    [Fact]
    public void TwoHeldValuesForOneMarkerMustEachFitTheCorrectedDraw()
    {
        Seed(Total100());
        var eleven = Hold(new JsonObject { ["Date"] = Draw, ["MonocytePc"] = 11d });
        var twelve = Hold(new JsonObject { ["Date"] = Draw, ["MonocytePc"] = 12d });
        Approve(new JsonObject { ["Date"] = Draw, ["NeutrophilPc"] = 59d });
        Assert.False(File.Exists(eleven));
        Assert.True(File.Exists(twelve));
        Assert.Equal(3, Directory.GetFiles(Folder, "proof_*").Length);

        Approve(new JsonObject { ["Date"] = Draw, ["NeutrophilPc"] = 58d });
        Assert.False(File.Exists(twelve));
        Assert.Equal(5, Directory.GetFiles(Folder, "proof_*").Length);
        var records = JsonNode.Parse(File.ReadAllText(AthleteFile))!["Biomarkers"]!.AsArray();
        Assert.Equal(12d, records.Last(r => r!["MonocytePc"] is not null)!["MonocytePc"]!.GetValue<double>());
        Assert.Equal(1, Score().BortzSubmissionCount);
    }

    [Fact]
    public void ReleasedMarkerCompletesBortzWithTheCorrectedValue()
    {
        var expected = Total100();
        expected["NeutrophilPc"] = 59d;
        expected["MonocytePc"] = 11d;
        var first = Total100();
        first.Remove("MonocytePc");
        Seed(first);
        var pending = Hold(new JsonObject { ["Date"] = Draw, ["MonocytePc"] = 11d });
        Assert.Null(Score().BortzRankResult);
        Approve(new JsonObject { ["Date"] = Draw, ["NeutrophilPc"] = 59d });
        Assert.False(File.Exists(pending));
        var combined = Score();
        Assert.Equal(1, combined.SubmissionCount);
        Assert.Equal(1, combined.BortzSubmissionCount);
        var complete = PhenoStatsCalculator.Compute(
            RedemptionArcTests.Athlete("sample", expected), RedemptionArcTests.AsOf);
        Assert.Equal(complete.PhenoRankResult, combined.PhenoRankResult);
        Assert.Equal(complete.BortzRankResult, combined.BortzRankResult);
    }

    [Fact]
    public void NewerCorrectionsOverrideOldNumbersInTheHeldReportEvenAcrossSeparateReviews()
    {
        Seed(new JsonObject { ["Date"] = Draw, ["MonocytePc"] = 12d });
        var original = Total100();
        original.Remove("MonocytePc");
        var held = Hold(original);
        var bytes = File.ReadAllBytes(held);

        // The older report says 60. Correcting it to 59 still leaves 30 + 59 + 12 = 101.
        Approve(new JsonObject { ["Date"] = Draw, ["NeutrophilPc"] = 59d });
        Assert.Equal(bytes, File.ReadAllBytes(held));
        Assert.Null(Score().BortzRankResult);
        Approve(new JsonObject { ["Date"] = Draw, ["MonocytePc"] = 11d });
        Assert.False(File.Exists(held));
        var history = JsonNode.Parse(File.ReadAllText(AthleteFile))!["Biomarkers"]!.AsArray();
        Assert.Equal(4, history.Count);
        Assert.Equal(60d, history[1]!["NeutrophilPc"]!.GetValue<double>());
        Assert.Equal(59d, history[2]!["NeutrophilPc"]!.GetValue<double>());
        Assert.Equal(1, Score().BortzSubmissionCount);
    }

    [Fact]
    public void OnlySuccessfulCorrectionsForThisAthleteAndDrawTriggerApproval()
    {
        Seed(Total100());
        var other = Reviewer.MoveToPending(root.FullName,
            Package("sample_other", new JsonObject { ["Date"] = Draw, ["MonocytePc"] = 5d }));
        var otherDate = Reviewer.MoveToPending(root.FullName,
            Package("sample", new JsonObject { ["Date"] = "2026-09-02", ["MonocytePc"] = 5d }));
        var eligible = Reviewer.MoveToPending(root.FullName,
            Package("sample", new JsonObject { ["Date"] = Draw, ["MonocytePc"] = 9d }));
        AssertPending(Package("bad", new JsonObject { ["Date"] = Draw, ["NeutrophilPc"] = 61d }));
        Approve();
        Approve(new JsonObject { ["Date"] = "2026-09-03", ["NeutrophilPc"] = 59d });
        Assert.True(File.Exists(eligible));
        Approve(new JsonObject { ["Date"] = Draw, ["NeutrophilPc"] = 59d });
        Assert.False(File.Exists(eligible));
        Assert.True(File.Exists(other));
        Assert.True(File.Exists(otherDate));
    }

    [Fact]
    public void MultiDateArchiveWaitsUntilEveryDrawFits()
    {
        const string otherDate = "2026-09-02";
        Seed(Total100(), Total100(otherDate));
        var held = Hold(new JsonObject { ["Date"] = Draw, ["MonocytePc"] = 11d },
            new JsonObject { ["Date"] = otherDate, ["LymPc"] = 31d });
        var archive = File.ReadAllBytes(held);
        Approve(new JsonObject { ["Date"] = Draw, ["NeutrophilPc"] = 59d });
        Assert.Equal(archive, File.ReadAllBytes(held));
        Assert.Equal(2, Directory.GetFiles(Folder, "proof_*").Length);
        Approve(new JsonObject { ["Date"] = otherDate, ["NeutrophilPc"] = 59d });
        Assert.False(File.Exists(held));
        Assert.Equal(2, Score().BortzSubmissionCount);
        Assert.Equal(4, Directory.GetFiles(Folder, "proof_*").Length);
    }

    [Fact]
    public void AutoApprovalAddsProofButPreservesTheMoreRecentProfile()
    {
        Seed(Total100());
        var held = Hold(new JsonObject { ["Date"] = Draw, ["MonocytePc"] = 11d });
        var updated = Package("updated", new JsonObject { ["Date"] = Draw, ["NeutrophilPc"] = 59d });
        var correction = Path.Combine(root.FullName, "sample.zip");
        File.Move(updated, correction);
        Assert.True(Apply(correction, out var reason), reason);
        Assert.False(File.Exists(held));
        Assert.Equal("updated", JsonNode.Parse(File.ReadAllText(AthleteFile))!["Why"]!.GetValue<string>());
        Assert.Equal("updated", File.ReadAllText(Path.Combine(Folder, "sample.png")));
        Assert.Equal("updated", File.ReadAllText(Path.Combine(Folder, "proof_2.png")));
        Assert.Equal("sample", File.ReadAllText(Path.Combine(Folder, "proof_3.png")));
    }

    [Fact]
    public void UnreadablePendingFileCannotBlockAnotherReportOrUndoACorrection()
    {
        Seed(Total100());
        var damaged = Path.Combine(root.FullName, "sample.zip");
        File.WriteAllText(damaged, "damaged");
        damaged = Reviewer.MoveToPending(root.FullName, damaged);
        var held = Hold(new JsonObject { ["Date"] = Draw, ["MonocytePc"] = 11d });
        Approve(new JsonObject { ["Date"] = Draw, ["NeutrophilPc"] = 59d });
        Assert.Equal("damaged", File.ReadAllText(damaged));
        Assert.False(File.Exists(held));
        Assert.Equal(1, Score().BortzSubmissionCount);
    }

    [Fact]
    public void OnlyAffectedDatesAreCheckedAndConvertedCountsCanTotalExactlyOneHundred()
    {
        Seed(new JsonObject { ["Date"] = "2026-08-01", ["LymPc"] = 40d, ["NeutrophilPc"] = 61d },
            new JsonObject { ["Date"] = Draw, ["LymPc"] = 2.1 / 5 * 100 });
        var valid = Package("valid",
            new JsonObject { ["Date"] = Draw, ["NeutrophilPc"] = 2.2 / 5 * 100 },
            new JsonObject { ["Date"] = Draw, ["MonocytePc"] = 0.7 / 5 * 100 });
        Assert.True(Apply(valid, out var reason), reason);
        Assert.Equal(4, JsonNode.Parse(File.ReadAllText(AthleteFile))!["Biomarkers"]!.AsArray().Count);
    }

    [Fact]
    public void ConflictingPanelsInOneArchiveDoNotCreateAnAthlete()
    {
        var pending = Package("pending",
            new JsonObject { ["Date"] = Draw, ["LymPc"] = 45d },
            new JsonObject { ["Date"] = Draw, ["NeutrophilPc"] = 56d });
        Assert.False(Apply(pending, out var reason));
        Assert.Contains(Draw, reason);
        Assert.True(File.Exists(pending));
        Assert.False(Directory.Exists(Folder));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FirstValidDrawCanBeApprovedWithOrWithoutAnExistingFolder(bool existingFolder)
    {
        if (existingFolder) Directory.CreateDirectory(Folder);
        var first = Package("sample", new JsonObject
        {
            ["Date"] = Draw, ["LymPc"] = 30d, ["NeutrophilPc"] = 60d, ["MonocytePc"] = 10d
        });
        Assert.True(Apply(first, out var reason), reason);
        Assert.False(File.Exists(first));
        Assert.Single(JsonNode.Parse(File.ReadAllText(AthleteFile))!["Biomarkers"]!.AsArray());
        Assert.Equal("sample", File.ReadAllText(Path.Combine(Folder, "proof_1.png")));
    }

    [Fact]
    public void ProfileEditDoesNotRevalidateOrReplaceHistory()
    {
        Seed(new JsonObject { ["Date"] = Draw, ["LymPc"] = 40d, ["NeutrophilPc"] = 61d });
        var before = JsonNode.Parse(File.ReadAllText(AthleteFile))!["Biomarkers"];
        var edit = Package("edit");
        Assert.True(Apply(edit, out var reason), reason);
        var after = JsonNode.Parse(File.ReadAllText(AthleteFile))!;
        Assert.True(JsonNode.DeepEquals(before, after["Biomarkers"]));
        Assert.Equal("edit", after["Why"]!.GetValue<string>());
        Assert.Equal("edit", File.ReadAllText(Path.Combine(Folder, "sample.png")));
        Assert.False(File.Exists(Path.Combine(Folder, "sample.jpg")));
    }

    private static JsonObject Total100(string date = Draw)
    {
        var panel = RedemptionArcTests.Panel(date, 0);
        panel["LymPc"] = 30d;
        panel["NeutrophilPc"] = 60d;
        panel["MonocytePc"] = 10d;
        return panel;
    }

    private string Hold(params JsonObject[] panels)
    {
        var zip = Package("sample", panels);
        AssertPending(zip);
        return Reviewer.MoveToPending(root.FullName, zip);
    }

    private void Approve(params JsonObject[] panels)
    {
        var zip = Package("sample", panels);
        Assert.True(Apply(zip, out var reason), reason);
        Assert.False(File.Exists(zip));
    }

    private void AssertPending(string zip)
    {
        var pending = File.ReadAllBytes(zip);
        var approved = Directory.GetFiles(Folder).ToDictionary(path => path, File.ReadAllBytes);
        Assert.False(Apply(zip, out var reason));
        Assert.Contains(Draw, reason);
        Assert.Contains("100%", reason);
        Assert.Equal(pending, File.ReadAllBytes(zip));
        Assert.Equal(approved.Count, Directory.GetFiles(Folder).Length);
        foreach (var (path, bytes) in approved)
            Assert.Equal(bytes, File.ReadAllBytes(path));
    }

    private PhenoStatsCalculator.Result Score() => PhenoStatsCalculator.Compute(
        JsonNode.Parse(File.ReadAllText(AthleteFile))!.AsObject(), RedemptionArcTests.AsOf);

    private void Seed(params JsonObject[] panels)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(AthleteFile, RedemptionArcTests.Athlete("sample", panels).ToJsonString());
        File.WriteAllText(Path.Combine(Folder, "proof_1.png"), "original");
        File.WriteAllText(Path.Combine(Folder, "sample.jpg"), "original");
    }

    private string Package(string id, params JsonObject[] panels)
    {
        var zip = Path.Combine(root.FullName, id + ".zip");
        using var archive = ZipFile.Open(zip, ZipArchiveMode.Create);
        void Add(string path, string contents)
        {
            using var writer = new StreamWriter(archive.CreateEntry(path).Open());
            writer.Write(contents);
        }
        Add("proof_1.png", id);
        Add("sample.png", id);
        var update = new JsonObject { ["Why"] = id };
        if (panels.Length > 0)
            update["Biomarkers"] = new JsonArray(panels);
        Add("athlete.json", update.ToJsonString());
        return zip;
    }
}
