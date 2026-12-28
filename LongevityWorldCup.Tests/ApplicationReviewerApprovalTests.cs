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
    private readonly StringWriter notices = new();
    private string Folder => Path.Combine(root.FullName, "sample");
    private string AthleteFile => Path.Combine(Folder, "athlete.json");

    public void Dispose() => root.Delete(recursive: true);

    private bool Apply(string zip, out string? reason) =>
        Reviewer.TryApplyApplication(root.FullName, zip, Folder, out reason, notices);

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

    [Fact]
    public void SameDayCorrectionFlagsThePendingArchiveWithoutApplyingIt()
    {
        const string recorded = "2026-09-01T23:30:00-10:00";
        var original = RedemptionArcTests.Panel(recorded, 0);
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
        Assert.True(Apply(correction, out var reason), reason);
        Assert.Contains("manual review", notices.ToString());
        Assert.Contains(held, notices.ToString());
        Assert.Equal(archive, File.ReadAllBytes(held));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(held)!));
        Assert.Equal(2, Directory.GetFiles(Folder, "proof_*").Length);
        var panels = JsonNode.Parse(File.ReadAllText(AthleteFile))!["Biomarkers"]!.AsArray();
        Assert.Equal(3, panels.Count);
        Assert.Equal(recorded, panels[0]!["Date"]!.GetValue<string>());

        // Only the explicit retry can add these measurements and their proof.
        Assert.True(Apply(held, out reason), reason);
        Assert.False(File.Exists(held));
        Assert.Equal(1, Score().BortzSubmissionCount);
        Assert.Equal(5, JsonNode.Parse(File.ReadAllText(AthleteFile))!["Biomarkers"]!.AsArray().Count);
    }

    [Fact]
    public void OnlyNewlyValidUpdatesAreFlaggedAndEachManualRetryChecksTheLatestTotal()
    {
        Seed(new JsonObject { ["Date"] = Draw, ["LymPc"] = 30d, ["NeutrophilPc"] = 60d, ["MonocytePc"] = 10d });
        string Hold(string marker, double value)
        {
            var zip = Package("sample", new JsonObject { ["Date"] = Draw, [marker] = value });
            AssertPending(zip);
            return Reviewer.MoveToPending(root.FullName, zip);
        }
        var first = Hold("LymPc", 31);
        var second = Hold("MonocytePc", 11);
        var blocked = Hold("MonocytePc", 12);
        Reviewer.MoveToPending(root.FullName, Package("other", new JsonObject { ["Date"] = Draw, ["LymPc"] = 31d }));
        void Correct(string date, double neutrophils)
        {
            var zip = Package("sample", new JsonObject { ["Date"] = date, ["NeutrophilPc"] = neutrophils });
            Assert.True(Apply(zip, out var reason), reason);
        }

        Correct("2026-09-02", 59);
        Correct(Draw, 59.0001);
        Assert.Empty(notices.ToString());
        Correct(Draw, 59);
        var flagged = notices.ToString();
        Assert.Equal(2, flagged.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.Contains(first, flagged);
        Assert.Contains(second, flagged);
        Assert.DoesNotContain(blocked, flagged);
        Correct(Draw, 59);
        Assert.Equal(flagged, notices.ToString());

        // Both fit separately. Accepting the first puts the second back over 100%.
        Assert.True(Apply(first, out var reason), reason);
        AssertPending(second);
        Assert.True(File.Exists(blocked));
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
        var draft = Path.Combine(Folder, "sample.draft.png");
        File.WriteAllText(draft, "unrelated");
        var before = JsonNode.Parse(File.ReadAllText(AthleteFile))!["Biomarkers"];
        var edit = Package("edit");
        Assert.True(Apply(edit, out var reason), reason);
        var after = JsonNode.Parse(File.ReadAllText(AthleteFile))!;
        Assert.True(JsonNode.DeepEquals(before, after["Biomarkers"]));
        Assert.Equal("edit", after["Why"]!.GetValue<string>());
        Assert.Equal("edit", File.ReadAllText(Path.Combine(Folder, "sample.png")));
        Assert.False(File.Exists(Path.Combine(Folder, "sample.jpg")));
        Assert.Equal("unrelated", File.ReadAllText(draft));
    }

    [Fact]
    public void ReviewRetainsThePackageWhenAnotherFolderUsesTheSamePublicSlug()
    {
        var approved = Directory.CreateDirectory(Path.Combine(root.FullName, "sample_name"));
        var path = Path.Combine(approved.FullName, "athlete.json");
        var json = RedemptionArcTests.Athlete("sample_name", RedemptionArcTests.Panel(Draw, 0)).ToJsonString();
        File.WriteAllText(path, json);
        var zip = Package("sample-name", RedemptionArcTests.Panel(Draw, 0));
        var target = Path.Combine(root.FullName, "sample-name");

        Assert.False(Reviewer.TryApplyApplication(root.FullName, zip, target, out var reason));
        Assert.Contains("sample_name", reason);
        Assert.True(File.Exists(zip));
        Assert.False(Directory.Exists(target));
        Assert.Equal(json, File.ReadAllText(path));
        Assert.Single(approved.GetFiles());
    }

    [Fact]
    public void BlockedNewFolderKeepsTheOriginalPackageAvailableForRetry()
    {
        var zip = Package("new");
        var submitted = File.ReadAllBytes(zip);
        File.WriteAllText(Folder, "occupied");

        Assert.False(Apply(zip, out _));
        Assert.Equal("occupied", File.ReadAllText(Folder));
        Assert.Equal(submitted, File.ReadAllBytes(zip));

        File.Delete(Folder);
        Assert.True(Apply(zip, out var reason), reason);
        Assert.False(File.Exists(zip));
        Assert.Equal("new", File.ReadAllText(Path.Combine(Folder, "proof_1.png")));
    }

    [Theory]
    [InlineData("proof_3.png")]
    [InlineData("z.txt")]
    public void FailedUpdateCanBeRetriedWithoutDuplicatingPagesOrReplacingThePortrait(string blockedName)
    {
        Seed();
        var original = File.ReadAllText(AthleteFile);
        var portrait = Path.Combine(Folder, "sample.png");
        File.WriteAllText(portrait, "previous");
        var zip = Package("first");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Update))
        {
            using (var writer = new StreamWriter(archive.CreateEntry("proof_2.png").Open()))
                writer.Write("second");
            archive.CreateEntry("z.txt"); // Published after the new portrait.
        }

        var blocked = Directory.CreateDirectory(Path.Combine(Folder, blockedName));
        Assert.False(Apply(zip, out var reason));
        Assert.Contains("could not be applied", reason);
        Assert.Equal(original, File.ReadAllText(AthleteFile));
        Assert.False(File.Exists(Path.Combine(Folder, "proof_2.png")));
        Assert.Equal("previous", File.ReadAllText(portrait));
        Assert.Equal("original", File.ReadAllText(Path.Combine(Folder, "sample.jpg")));
        Assert.True(File.Exists(zip));
        blocked.Delete();

        Assert.True(Apply(zip, out var retry), retry);
        Assert.Equal("first", File.ReadAllText(portrait));
        Assert.False(File.Exists(Path.Combine(Folder, "sample.jpg")));
        Assert.Equal("original", File.ReadAllText(Path.Combine(Folder, "proof_1.png")));
        Assert.Equal("first", File.ReadAllText(Path.Combine(Folder, "proof_2.png")));
        Assert.Equal("second", File.ReadAllText(Path.Combine(Folder, "proof_3.png")));
        Assert.False(File.Exists(Path.Combine(Folder, "proof_4.png")));
    }

    [Fact]
    public void ApprovedProofsAppendInPageOrderAcrossTheTenthPage()
    {
        Seed();
        var zip = Package("first");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Update))
        {
            foreach (var page in new[] { 10, 3, 8, 12, 5, 4, 11, 6, 7, 2, 9 })
            {
                var extension = page % 2 == 0 ? "webp" : "png";
                using var writer = new StreamWriter(archive.CreateEntry($"proof_{page}.{extension}").Open());
                writer.Write($"page {page}");
            }
        }

        Assert.True(Apply(zip, out var reason), reason);

        Assert.Equal("original", File.ReadAllText(Path.Combine(Folder, "proof_1.png")));
        Assert.Equal("first", File.ReadAllText(Path.Combine(Folder, "proof_2.png")));
        for (var page = 2; page <= 12; page++)
        {
            var extension = page % 2 == 0 ? "webp" : "png";
            Assert.Equal($"page {page}", File.ReadAllText(Path.Combine(Folder, $"proof_{page + 1}.{extension}")));
        }
    }

    [Theory]
    [InlineData("archive")]
    [InlineData("missing")]
    [InlineData("json")]
    [InlineData("records")]
    public void UnreadableSubmissionStaysPendingAndDoesNotBlockTheNextApproval(string invalid)
    {
        Seed();
        var initial = File.ReadAllBytes(AthleteFile);
        var zip = Path.Combine(root.FullName, "broken.zip");
        if (invalid == "archive")
            File.WriteAllText(zip, "incomplete");
        else
        {
            using var archive = ZipFile.Open(zip, ZipArchiveMode.Create);
            archive.CreateEntry("proof_1.png");
            if (invalid != "missing")
            {
                using var writer = new StreamWriter(archive.CreateEntry("athlete.json").Open());
                writer.Write(invalid == "json" ? "{" : """{"Biomarkers":["unreadable"]}""");
            }
        }

        var original = File.ReadAllBytes(zip);
        Assert.False(Apply(zip, out var reason));
        Assert.False(string.IsNullOrWhiteSpace(reason));
        Assert.Equal(original, File.ReadAllBytes(zip));
        Assert.Equal(initial, File.ReadAllBytes(AthleteFile));
        Assert.Single(Directory.GetFiles(Folder, "proof_*"));

        Assert.True(Apply(Package("next"), out reason), reason);
        Assert.Equal("next", File.ReadAllText(Path.Combine(Folder, "proof_2.png")));
    }

    [Fact]
    public void AnOpenReaderKeepsTheCompletePreviousAthleteDuringApproval()
    {
        Seed();
        var initial = File.ReadAllBytes(AthleteFile);
        using var reader = File.Open(AthleteFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        Assert.True(Apply(Package("next"), out var reason), reason);

        using var previous = new MemoryStream();
        reader.CopyTo(previous);
        Assert.Equal(initial, previous.ToArray());
        Assert.Equal("next", JsonNode.Parse(File.ReadAllText(AthleteFile))!["Why"]!.GetValue<string>());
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
