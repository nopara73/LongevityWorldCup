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
        Assert.True(Reviewer.TryApplyApplication(a, Folder, out var reason), reason);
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

        Assert.True(Reviewer.TryApplyApplication(b, Folder, out reason), reason);
        Assert.False(File.Exists(b));
        Assert.Equal(2, Score().SubmissionCount);
        Assert.Equal(2, Score().BortzSubmissionCount);
        Assert.Equal(3, JsonNode.Parse(File.ReadAllText(AthleteFile))!["Biomarkers"]!.AsArray().Count);
        Assert.Equal(reversed ? "a" : "b", File.ReadAllText(Path.Combine(Folder, "proof_3.png")));
    }

    [Fact]
    public void PendingArchiveCanBeRetriedAfterASameDayCorrection()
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
        var correction = Package("sample", new JsonObject { ["Date"] = Draw, ["NeutrophilPc"] = 59d });
        Assert.True(Reviewer.TryApplyApplication(correction, Folder, out var reason), reason);
        Assert.True(Reviewer.TryApplyApplication(held, Folder, out reason), reason);
        Assert.False(File.Exists(held));
        Assert.Equal(1, Score().BortzSubmissionCount);
        Assert.Equal(5, JsonNode.Parse(File.ReadAllText(AthleteFile))!["Biomarkers"]!.AsArray().Count);
    }

    [Fact]
    public void OnlyAffectedDatesAreCheckedAndConvertedCountsCanTotalExactlyOneHundred()
    {
        Seed(new JsonObject { ["Date"] = "2026-08-01", ["LymPc"] = 40d, ["NeutrophilPc"] = 61d },
            new JsonObject { ["Date"] = Draw, ["LymPc"] = 2.1 / 5 * 100 });
        var valid = Package("valid",
            new JsonObject { ["Date"] = Draw, ["NeutrophilPc"] = 2.2 / 5 * 100 },
            new JsonObject { ["Date"] = Draw, ["MonocytePc"] = 0.7 / 5 * 100 });
        Assert.True(Reviewer.TryApplyApplication(valid, Folder, out var reason), reason);
        Assert.Equal(4, JsonNode.Parse(File.ReadAllText(AthleteFile))!["Biomarkers"]!.AsArray().Count);
    }

    [Fact]
    public void ConflictingPanelsInOneArchiveDoNotCreateAnAthlete()
    {
        var pending = Package("pending",
            new JsonObject { ["Date"] = Draw, ["LymPc"] = 45d },
            new JsonObject { ["Date"] = Draw, ["NeutrophilPc"] = 56d });
        Assert.False(Reviewer.TryApplyApplication(pending, Folder, out var reason));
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
        Assert.True(Reviewer.TryApplyApplication(first, Folder, out var reason), reason);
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
        Assert.True(Reviewer.TryApplyApplication(edit, Folder, out var reason), reason);
        var after = JsonNode.Parse(File.ReadAllText(AthleteFile))!;
        Assert.True(JsonNode.DeepEquals(before, after["Biomarkers"]));
        Assert.Equal("edit", after["Why"]!.GetValue<string>());
        Assert.Equal("edit", File.ReadAllText(Path.Combine(Folder, "sample.png")));
        Assert.False(File.Exists(Path.Combine(Folder, "sample.jpg")));
    }

    private void AssertPending(string zip)
    {
        var pending = File.ReadAllBytes(zip);
        var approved = Directory.GetFiles(Folder).ToDictionary(path => path, File.ReadAllBytes);
        Assert.False(Reviewer.TryApplyApplication(zip, Folder, out var reason));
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
