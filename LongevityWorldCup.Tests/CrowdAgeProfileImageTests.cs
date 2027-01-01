using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Controllers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class CrowdAgeProfileImageTests
{
    private const string AthleteSlug = "profile_history";

    [Fact]
    public async Task IncompleteBirthDateLeavesGuessUnavailable()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteAthleteJson("Profile History", """{ "Year": 1980, "Month": 1 }""");
        workspace.WriteProfileImage(CreateProfileImage(new Rgba32(35, 120, 210)));
        using var factory = CreateFactory(workspace);
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        Assert.True(athletes.TryGetProfileImageId(AthleteSlug, out var imageId));

        using var client = factory.CreateClient();
        using var response = await client.PostAsync(
            $"/api/Guess/athlete-age?athleteName={AthleteSlug}&ageGuess=40&profileImageId={imageId}", null);

        Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal((0d, 0), athletes.GetCrowdStats(AthleteSlug));
    }

    [Fact]
    public void RefreshClearsRemovedVotesAndIgnoresHistoryOutsideTheCurrentRoster()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteProfileImage(CreateProfileImage(new Rgba32(35, 120, 210)));
        workspace.SeedLegacyGuesses(40, 42);
        using var factory = CreateFactory(workspace);
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        var before = Assert.Single(athletes.GetAthletesSnapshot().OfType<JsonObject>());
        Assert.Equal(2, before["CrowdCount"]!.GetValue<int>());

        // A response must see votes changed in SQLite even before the next roster refresh.
        Assert.True(athletes.TryGetProfileImageId(AthleteSlug, out var portrait));
        Execute(factory, "UPDATE Athletes SET AgeGuesses=json_remove(AgeGuesses, '$[0]');");
        Assert.True(athletes.TryGetCrowdStatsForProfileImage(AthleteSlug, portrait, out var current));
        Assert.Equal((42d, 1), current);

        factory.Services.GetRequiredService<DatabaseManager>().Run(sqlite =>
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = """
                UPDATE Athletes SET Key = upper(Key) WHERE Key = @slug;
                INSERT INTO Athletes (Key, AgeGuesses) VALUES (@slug, '[]'), ('retired', 'invalid');
                """;
            command.Parameters.AddWithValue("@slug", AthleteSlug);
            command.ExecuteNonQuery();
        });

        athletes.ReloadCrowdStats();
        var after = Assert.Single(athletes.GetAthletesSnapshot().OfType<JsonObject>());
        Assert.Equal(0, after["CrowdCount"]!.GetValue<int>());
        Assert.Equal(0d, after["CrowdAge"]!.GetValue<double>());
        Assert.Equal((0d, 0), athletes.GetCrowdStats(AthleteSlug));
    }

    [Fact]
    public void ReplacedDatabasePortraitRejectsVotesAndReplaysFromAnOlderRoster()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteProfileImage(CreateProfileImage(new Rgba32(35, 120, 210)));
        using var factory = CreateFactory(workspace);
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        Assert.True(athletes.TryGetProfileImageId(AthleteSlug, out var original));
        var id = Guid.NewGuid();
        Assert.Equal(AthleteDataService.GuessOutcome.Recorded,
            athletes.SubmitAgeGuess(AthleteSlug, original, 40, id, null, out _));

        // A second process has already published a new portrait to SQLite.
        // This process still has the old profile in memory.
        Execute(factory, "UPDATE Athletes SET CrowdAgeProfileImageId='replacement';");
        Assert.False(athletes.TryAddAgeGuess(AthleteSlug, original, 42));

        var controller = ActivatorUtilities.CreateInstance<GuessController>(factory.Services);
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        Assert.IsType<ConflictObjectResult>(controller.PostAthleteAgeGuess(AthleteSlug, 40, original, id));
        Assert.Single(ReadStoredGuesses(factory));
    }

    [Fact]
    public void GuessRetryAfterRestartKeepsTheOriginalComparisonWithoutCountingAgain()
    {
        using var workspace = new TestWorkspace();
        var portrait = CreateProfileImage(new Rgba32(35, 120, 210));
        workspace.WriteProfileImage(portrait);
        var imageId = Hash(portrait);
        var id = Guid.NewGuid();
        using (var first = CreateFactory(workspace))
        {
            var athletes = first.Services.GetRequiredService<AthleteDataService>();
            Assert.Equal(AthleteDataService.GuessOutcome.Recorded,
                athletes.SubmitAgeGuess(AthleteSlug, imageId, 40, id, null, out var previous));
            Assert.Null(previous);
            Assert.True(athletes.TryAddAgeGuess(AthleteSlug, imageId, 56));
        }

        using var second = CreateFactory(workspace);
        var restored = second.Services.GetRequiredService<AthleteDataService>();
        Assert.Equal(AthleteDataService.GuessOutcome.Replayed, restored.SubmitAgeGuess(
            AthleteSlug, imageId, 40, id, () => throw new InvalidOperationException("Replay consumed a vote"), out var original));
        Assert.Null(original);
        Assert.Throws<FormSubmissionConflictException>(() =>
            restored.SubmitAgeGuess(AthleteSlug, imageId, 41, id, null, out _));
        Assert.Equal(AthleteDataService.GuessOutcome.RateLimited,
            restored.SubmitAgeGuess(AthleteSlug, imageId, 40, Guid.NewGuid(), () => null, out _));
        Assert.Equal((48d, 2), restored.GetCrowdStats(AthleteSlug));
        Assert.Equal(2, ReadStoredGuesses(second).Count);
    }

    [Theory]
    [InlineData(1, 101)] // A one-day lead wins even though both ages round to 45.00.
    [InlineData(0, 100)] // An exact tie uses Name, even when the display labels sort in reverse.
    public void QualifyingVoteUsesThePublicCrowdRankBeforeAndAfterRestart(int daysOlder, int leaderCount)
    {
        using var workspace = new TestWorkspace();
        var leaderDob = DateTime.UtcNow.Date.AddDays(-16435);
        static string BirthDate(DateTime date) => JsonSerializer.Serialize(new { date.Year, date.Month, date.Day });
        workspace.WriteAthleteJson("Alpha", BirthDate(leaderDob));
        workspace.PrepareQualifyingVote(leaderAge: 41, leaderCount: leaderCount);
        workspace.WriteAthleteJson("Zulu", BirthDate(leaderDob.AddDays(-daysOlder)), name: "First");

        using (var factory = CreateFactory(workspace))
        {
            var athletes = factory.Services.GetRequiredService<AthleteDataService>();
            Assert.True(athletes.TryGetProfileImageId(AthleteSlug, out var imageId));
            Assert.True(athletes.TryAddAgeGuess(AthleteSlug, imageId, 42));
            AssertStandings(factory);
            var announcement = Assert.Single(factory.Services.GetRequiredService<EventDataService>().GetEvents(EventType.CrowdAgeTop10Change));
            Assert.Equal($"slug[{AthleteSlug}] place[1] prev[leader] crowdAge[41] crowdCount[100]", announcement.Text);
        }

        using var restarted = CreateFactory(workspace);
        AssertStandings(restarted);

        static void AssertStandings(TestWebApplicationFactory factory)
        {
            var athletes = factory.Services.GetRequiredService<AthleteDataService>();
            var board = new PublicLeaderboardSnapshot(athletes.GetAthletesSnapshot(), DateTime.UtcNow.Date);
            var rows = board.Select("/league/crowd", QueryCollection.Empty).Snapshot.Rows;
            Assert.Equal([AthleteSlug, "leader"], rows.Select(row => row.Slug));
            Assert.Equal(rows.Select(row => row.Slug), athletes.GetLeagueSlugsInRankOrder("crowd"));
            Assert.True(athletes.TryGetCrowdAgeLeaderboardEntry(AthleteSlug, out var entry));
            Assert.Equal(rows[0].EffectiveAgeReductionYears, entry.CrowdAgeDifference);
            Assert.Equal(1, entry.Rank);
            Assert.Equal("Zulu", entry.Name);
            Assert.Equal(AthleteSlug, Execute(factory, "SELECT Key FROM Athletes WHERE CrowdAgeTop10Placement=1;"));
        }
    }

    [Fact]
    public void SecondGuessInFiveSecondsSilentlyCutsOffTheAddressAcrossRestarts()
    {
        using var workspace = new TestWorkspace();
        workspace.PrepareQualifyingVote();
        var clock = new ScheduledTimeProvider(DateTimeOffset.UtcNow);
        var browser = Guid.NewGuid();
        var first = Guid.NewGuid();
        const string ip = "203.0.113.7";
        using (var factory = CreateFactory(workspace, clock: clock))
        {
            Assert.True(Vote(factory, AthleteSlug, browser, ip, first));
            Assert.True(Vote(factory, AthleteSlug, browser, ip, first));
            Assert.False(Vote(factory, AthleteSlug, browser, "203.0.113.8", Guid.NewGuid()));
            Assert.Equal(0L, Execute(factory, "SELECT COUNT(*) FROM CrowdAgeIgnoredSources"));
            clock.Advance(TimeSpan.FromSeconds(5));
            Assert.False(Vote(factory, "leader", Guid.NewGuid(), "::ffff:" + ip, Guid.NewGuid()));
            Assert.Equal(1L, Execute(factory, "SELECT COUNT(*) FROM CrowdAgeIgnoredSources WHERE Reason='rapid'"));
        }
        clock.Advance(TimeSpan.FromDays(1));
        using var restarted = CreateFactory(workspace, clock: clock);
        var ballots = Execute(restarted, "SELECT COUNT(*) FROM CrowdAgeBallots");
        Assert.False(Vote(restarted, "leader", Guid.NewGuid(), ip, Guid.NewGuid()));
        Assert.Equal(ballots, Execute(restarted, "SELECT COUNT(*) FROM CrowdAgeBallots"));
        Assert.True(Vote(restarted, "leader", browser, "203.0.113.8", Guid.NewGuid()));
        Assert.Equal(101, restarted.Services.GetRequiredService<AthleteDataService>().GetCrowdStats("leader").Count);

        static bool Vote(TestWebApplicationFactory factory, string slug, Guid browser, string ip, Guid id)
        {
            var athletes = factory.Services.GetRequiredService<AthleteDataService>();
            Assert.True(athletes.TryGetProfileImageId(slug, out var image));
            var controller = ActivatorUtilities.CreateInstance<GuessController>(factory.Services);
            var http = new DefaultHttpContext();
            http.Connection.RemoteIpAddress = System.Net.IPAddress.Parse(ip);
            http.Request.Headers.Cookie = $"LwcGuessBrowser={browser:N}";
            http.Request.Headers["X-Guess-Ticket"] = factory.Services.GetRequiredService<CrowdAgeTickets>().Issue(http, slug, image);
            controller.ControllerContext = new ControllerContext { HttpContext = http };
            var response = Assert.IsType<OkObjectResult>(controller.PostAthleteAgeGuess(slug, 40, image, id));
            var body = JsonSerializer.SerializeToNode(response.Value)!;
            Assert.True(body["ActualAge"]!.GetValue<int>() > 0);
            Assert.False(http.Response.Headers.ContainsKey("Retry-After"));
            return body["GuessAccepted"]!.GetValue<bool>();
        }
    }

    [Fact]
    public void SimilarGuessesAcrossSourcesRemoveOnlyTheClusterAndRestoreStandings()
    {
        using var workspace = new TestWorkspace();
        workspace.PrepareQualifyingVote();
        var clock = new ScheduledTimeProvider(DateTimeOffset.UtcNow);
        using var factory = CreateFactory(workspace, clock: clock);
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        Assert.True(athletes.TryGetProfileImageId(AthleteSlug, out var image));
        var prior = athletes.GetCrowdStats(AthleteSlug);
        var first = Guid.NewGuid();
        AthleteDataService.GuessOutcome Vote(string source, int guess, Guid? id = null, string slug = AthleteSlug)
            => athletes.SubmitAgeGuess(slug, image, guess, id ?? Guid.NewGuid(), null, out _, new(source, Guid.NewGuid()));

        Assert.Equal(AthleteDataService.GuessOutcome.Recorded, Vote("one", 40, first));
        Assert.Equal(AthleteDataService.GuessOutcome.Recorded, Vote("two", 42));
        Assert.Equal(101, athletes.GetCrowdStats(AthleteSlug).Count);
        clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(AthleteDataService.GuessOutcome.Corrected, Vote("three", 41));
        Assert.Equal(prior, athletes.GetCrowdStats(AthleteSlug));
        Assert.Equal(99, ReadStoredGuesses(factory).Count);
        Assert.Equal("leader", Execute(factory, "SELECT Key FROM Athletes WHERE CrowdAgeTop10Placement=1;"));
        Assert.Equal(AthleteDataService.GuessOutcome.Ignored, Vote("one", 40, first));
        clock.Advance(TimeSpan.FromMinutes(11));
        foreach (var source in new[] { "one", "two", "three" })
            Assert.Equal(AthleteDataService.GuessOutcome.Ignored, Vote(source, 39, slug: "leader"));
        Assert.Equal(AthleteDataService.GuessOutcome.Recorded, Vote("four", 40));
        Assert.Equal(AthleteDataService.GuessOutcome.Recorded, Vote("five", 43));
        Assert.Equal(AthleteDataService.GuessOutcome.Recorded, Vote("six", 42));
        Assert.Equal(102, athletes.GetCrowdStats(AthleteSlug).Count);
    }

    [Fact]
    public void FailedCrowdAgeDraftLeavesTheQualifyingVoteRetryable()
    {
        using var workspace = new TestWorkspace();
        workspace.PrepareQualifyingVote();
        using var factory = CreateFactory(workspace);
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        var events = factory.Services.GetRequiredService<EventDataService>();
        var controller = ActivatorUtilities.CreateInstance<GuessController>(factory.Services);
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        Assert.True(athletes.TryGetProfileImageId(AthleteSlug, out var imageId));
        var submission = Guid.NewGuid();
        var http = controller.HttpContext;
        http.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("203.0.113.58");
        http.Request.Headers.Cookie = $"LwcGuessBrowser={Guid.NewGuid():N}";
        http.Request.Headers["X-Guess-Ticket"] = factory.Services.GetRequiredService<CrowdAgeTickets>()
            .Issue(http, AthleteSlug, imageId);
        JsonNode Vote(Guid id)
        {
            var result = Assert.IsType<OkObjectResult>(controller.PostAthleteAgeGuess(AthleteSlug, 42, imageId, id));
            return JsonSerializer.SerializeToNode(result.Value)!;
        }

        Execute(factory, """
            CREATE TRIGGER FailDraft BEFORE INSERT ON PendingCrowdAgeMilestones
            BEGIN SELECT RAISE(ABORT, 'Simulated draft failure'); END;
            """);
        Assert.Throws<SqliteException>(() => Vote(submission));
        Assert.Equal((40d, 99), athletes.GetCrowdStats(AthleteSlug));
        Assert.False(athletes.TryGetCrowdAgeLeaderboardEntry(AthleteSlug, out _));
        Assert.Equal("leader", Execute(factory, "SELECT Key FROM Athletes WHERE CrowdAgeTop10Placement=1;"));
        Assert.Empty(events.GetEvents(EventType.CrowdAgeTop10Change));

        Execute(factory, "DROP TRIGGER FailDraft;");
        var result = Vote(submission);
        Assert.True(result["GuessAccepted"]!.GetValue<bool>());
        Assert.Equal(40d, result["PreviousCrowdAge"]!.GetValue<double>());
        Assert.True(JsonNode.DeepEquals(result, Vote(submission)));
        Assert.False(Vote(Guid.NewGuid())["GuessAccepted"]!.GetValue<bool>());
        Assert.Equal((41d, 100), athletes.GetCrowdStats(AthleteSlug));
        Assert.Equal(AthleteSlug, Execute(factory, "SELECT Key FROM Athletes WHERE CrowdAgeTop10Placement=1;"));
        Assert.Equal("leader", Execute(factory, "SELECT Key FROM Athletes WHERE CrowdAgeTop10Placement=2;"));
        var announced = Assert.Single(events.GetEvents(EventType.CrowdAgeTop10Change));
        Assert.Equal($"slug[{AthleteSlug}] place[1] prev[leader] crowdAge[41] crowdCount[100]", announced.Text);
    }

    [Fact]
    public void FailedCrowdAgePublicationPreservesTheVoteAndDraftForThePublisher()
    {
        using var workspace = new TestWorkspace();
        workspace.PrepareQualifyingVote();
        using var factory = CreateFactory(workspace);
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        var events = factory.Services.GetRequiredService<EventDataService>();
        Assert.True(athletes.TryGetProfileImageId(AthleteSlug, out var imageId));
        Execute(factory, $"""
            CREATE TRIGGER FailPublication BEFORE INSERT ON Events WHEN NEW.Type={(int)EventType.CrowdAgeTop10Change}
            BEGIN SELECT RAISE(ABORT, 'Simulated publication failure'); END;
            """);

        Assert.True(athletes.TryAddAgeGuess(AthleteSlug, imageId, 42, out var previous));
        Assert.Equal(40d, previous);
        Assert.Equal((41d, 100), athletes.GetCrowdStats(AthleteSlug));
        Assert.Empty(events.GetEvents(EventType.CrowdAgeTop10Change));
        Assert.Equal(1L, Execute(factory, "SELECT COUNT(*) FROM PendingCrowdAgeMilestones;"));

        Execute(factory, "DROP TRIGGER FailPublication;");
        Assert.Equal(1, events.PublishPendingCrowdAgeAnnouncements());
        Assert.Equal(0, events.PublishPendingCrowdAgeAnnouncements());
        Assert.Single(events.GetEvents(EventType.CrowdAgeTop10Change));
    }

    private static object? Execute(TestWebApplicationFactory factory, string sql) =>
        factory.Services.GetRequiredService<DatabaseManager>().Run(sqlite =>
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = sql;
            return command.ExecuteScalar();
        });

    [Fact]
    public async Task ConcurrentGuessesCompeteAgainstOnlyTheEarlierVotesForTheirPhoto()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteProfileImage(CreateProfileImage(new Rgba32(35, 120, 210)));
        using var factory = CreateFactory(workspace);
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        Assert.True(athletes.TryGetProfileImageId(AthleteSlug, out var imageId));
        using var client = factory.CreateClient();
        using var before = await client.GetAsync("/api/data/athletes");

        (int Guess, double? Previous) Record(int guess)
        {
            Assert.True(athletes.TryAddAgeGuess(AthleteSlug, imageId, guess, out var previous));
            return (guess, previous);
        }

        var rounds = await Task.WhenAll(Task.Run(() => Record(40)), Task.Run(() => Record(56)));
        var first = Assert.Single(rounds, round => round.Previous is null);
        var second = Assert.Single(rounds, round => round.Previous.HasValue);
        Assert.Equal((double)first.Guess, second.Previous);
        Assert.Equal((48d, 2), athletes.GetCrowdStats(AthleteSlug));

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/data/athletes");
        request.Headers.IfNoneMatch.Add(before.Headers.ETag!);
        using var after = await client.SendAsync(request);
        Assert.Equal(System.Net.HttpStatusCode.OK, after.StatusCode);
        Assert.NotEqual(before.Headers.ETag, after.Headers.ETag);
        var profile = Assert.Single(JsonNode.Parse(await after.Content.ReadAsByteArrayAsync())!.AsArray());
        Assert.Equal(2, profile!["CrowdCount"]!.GetValue<int>());
        Assert.Equal(48, profile["CrowdAge"]!.GetValue<double>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OneFailedThumbnailGetsOneRepairAttemptWithoutRereadingTheRoster(bool unblock)
    {
        using var workspace = new TestWorkspace();
        var original = CreateProfileImage(new Rgba32(35, 120, 210));
        workspace.WriteProfileImage(original);
        var id = Hash(original);
        // Start from an already published roster. Only the generated output changes between starts.
        using (var seed = CreateFactory(workspace))
            _ = seed.Services.GetRequiredService<AthleteDataService>();
        var smallPath = Path.Combine(workspace.WebRoot, "generated", "thumbs", "athletes", $"{AthleteSlug}_thumb_sm_{id}.webp");
        File.Delete(smallPath);
        var blocked = Directory.CreateDirectory(smallPath);
        var log = new PortraitLog(scan =>
        {
            if (scan == 1 && unblock)
                blocked.Delete();
        });
        using var factory = CreateFactory(workspace, log);
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();

        var repaired = await log.Repair.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal((unblock ? 1 : 0, 1), repaired);
        var row = Assert.Single(athletes.GetAthletesSnapshot().OfType<JsonObject>());
        Assert.Equal(id, row["ProfileImageId"]!.GetValue<string>());
        Assert.Equal(unblock ? $"/generated/thumbs/athletes/{blocked.Name}?v={id}" : row["ProfilePic"]!.GetValue<string>(),
            row["ProfilePicThumb"]!.GetValue<string>());
        Assert.EndsWith($"_thumb_md_{id}.webp?v={id}", row["ProfilePicLeaderboardThumb"]!.GetValue<string>());
        if (unblock)
        {
            using var thumb = Image.Load(blocked.FullName);
            Assert.Equal(new Size(96, 96), thumb.Size);
        }

        // Leave a permanent failure in place for several debounce windows.
        if (!unblock)
            await Task.Delay(TimeSpan.FromMilliseconds(450));
        Assert.Equal(1, log.RepairAttempts);
        Assert.Equal(1, log.Scans);
    }

    [Fact]
    public async Task SourceChangesDuringStartupSupersedeRepairsForTheOldPortrait()
    {
        using var workspace = new TestWorkspace();
        var original = CreateProfileImage(new Rgba32(35, 120, 210));
        var replacement = CreateProfileImage(new Rgba32(225, 95, 55));
        var replacementId = Hash(replacement);
        workspace.WriteProfileImage(original);
        workspace.SeedLegacyGuesses(40);
        var thumbs = Path.Combine(workspace.WebRoot, "generated", "thumbs", "athletes");
        var oldSmall = Directory.CreateDirectory(Path.Combine(thumbs, $"{AthleteSlug}_thumb_sm_{Hash(original)}.webp"));
        var newSmall = Directory.CreateDirectory(Path.Combine(thumbs, $"{AthleteSlug}_thumb_sm_{replacementId}.webp"));
        var log = new PortraitLog(scan =>
        {
            // The first scan has read the original. Both edits precede startup's database hydration.
            if (scan == 1)
            {
                oldSmall.Delete();
                workspace.WriteProfileImage(replacement);
                workspace.WriteAthleteJson("Changed during startup");
            }
            if (scan == 2)
                newSmall.Delete();
        });
        using var factory = CreateFactory(workspace, log);
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        JsonObject row;
        while (true)
        {
            row = Assert.Single(athletes.GetAthletesSnapshot().OfType<JsonObject>());
            if (row["ProfilePicThumb"]!.GetValue<string>().EndsWith($"{newSmall.Name}?v={replacementId}", StringComparison.Ordinal))
                break;
            await Task.Delay(20, timeout.Token);
        }
        Assert.Equal("Changed during startup", row["DisplayName"]!.GetValue<string>());
        Assert.Equal(replacementId, row["ProfileImageId"]!.GetValue<string>());
        Assert.True(File.Exists(newSmall.FullName));
        Assert.Equal((0d, 0), athletes.GetCrowdStats(AthleteSlug));
        Assert.True(GuessBelongsTo(Assert.Single(ReadStoredGuesses(factory)), Hash(original)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RestartRepairsDamagedPortraitAndTruncatedThumbnailWithoutChangingVotes(bool sameLength)
    {
        using var workspace = new TestWorkspace();
        var original = CreateProfileImage(new Rgba32(35, 120, 210));
        workspace.WriteProfileImage(original);
        workspace.SeedLegacyGuesses(42);
        var id = Hash(original);
        using (var seed = CreateFactory(workspace))
            _ = seed.Services.GetRequiredService<AthleteDataService>();

        var generated = Path.Combine(workspace.WebRoot, "generated");
        var published = Path.Combine(generated, "profiles", "athletes", $"{AthleteSlug}_{id}.png");
        var thumb = Path.Combine(generated, "thumbs", "athletes", $"{AthleteSlug}_thumb_md_{id}.webp");
        File.WriteAllBytes(published, new byte[sameLength ? original.Length : 1]);
        File.WriteAllBytes(thumb, File.ReadAllBytes(thumb)[..24]);

        using var restarted = CreateFactory(workspace);
        var athletes = restarted.Services.GetRequiredService<AthleteDataService>();
        Assert.Equal((42d, 1), athletes.GetCrowdStats(AthleteSlug));
        Assert.Equal(original, File.ReadAllBytes(published));
        using var image = Image.Load(thumb);
        Assert.Equal(new Size(320, 320), image.Size);
        Assert.Empty(Directory.EnumerateFiles(generated, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public void EachPortraitIsPublishedWithItsExactLengthAndHash()
    {
        using var workspace = new TestWorkspace();
        var first = CreateProfileImage(new Rgba32(35, 120, 210), 256);
        var second = CreateProfileImage(new Rgba32(225, 95, 55), 17);
        Assert.True(first.Length > second.Length);
        workspace.WriteProfileImage(first);

        const string secondSlug = "second_portrait";
        var sourceRoot = Path.Combine(workspace.WebRoot, "athletes");
        var secondFolder = Directory.CreateDirectory(Path.Combine(sourceRoot, secondSlug));
        File.Copy(Path.Combine(sourceRoot, AthleteSlug, "athlete.json"), Path.Combine(secondFolder.FullName, "athlete.json"));
        File.WriteAllBytes(Path.Combine(secondFolder.FullName, $"{secondSlug}.png"), second);

        using var factory = CreateFactory(workspace);
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        foreach (var (slug, bytes) in new[] { (AthleteSlug, first), (secondSlug, second) })
        {
            Assert.True(athletes.TryGetProfileImageId(slug, out var id));
            Assert.Equal(Hash(bytes), id);
            var published = Path.Combine(workspace.WebRoot, "generated", "profiles", "athletes", $"{slug}_{id}.png");
            Assert.Equal(bytes, File.ReadAllBytes(published));
        }
    }

    [Fact]
    public async Task ReplacingTheRosterDirectoryPublishesTheNewSnapshotAndTracksLaterEdits()
    {
        using var current = new TestWorkspace();
        using var replacement = new TestWorkspace();
        replacement.WriteAthleteJson("Replacement");
        using var factory = CreateFactory(current);
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        var replaced = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var edited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        athletes.AthletesChanged += () =>
        {
            var name = athletes.GetAthleteSnapshot(AthleteSlug)?["DisplayName"]?.GetValue<string>();
            if (name == "Replacement") replaced.TrySetResult();
            if (name == "Edited") edited.TrySetResult();
        };

        var folder = Path.Combine(current.WebRoot, "athletes");
        Directory.Move(folder, folder + "-previous");
        Directory.Move(Path.Combine(replacement.WebRoot, "athletes"), folder);
        await replaced.Task.WaitAsync(TimeSpan.FromSeconds(10));

        current.WriteAthleteJson("Edited");
        await edited.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("Edited", Assert.Single(athletes.GetAthletesSnapshot())!["DisplayName"]!.GetValue<string>());
    }

    [Fact]
    public async Task SourceReloadPublishesCrowdStatsAsOneCompleteSnapshot()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteProfileImage(CreateProfileImage(new Rgba32(35, 120, 210)));
        workspace.SeedLegacyGuesses(40, 42);
        using var factory = CreateFactory(workspace);
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        var reloadCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void ObserveReload()
        {
            var athlete = Assert.Single(athletes.GetAthletesSnapshot().OfType<JsonObject>());
            if (athlete["DisplayName"]?.GetValue<string>() == "Reloaded Profile History")
                reloadCompleted.TrySetResult();
        }

        athletes.AthletesChanged += ObserveReload;
        workspace.WriteAthleteJson("Reloaded Profile History");

        var snapshotsRead = 0;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            while (!reloadCompleted.Task.IsCompleted)
            {
                timeout.Token.ThrowIfCancellationRequested();
                var athlete = Assert.Single(athletes.GetAthletesSnapshot().OfType<JsonObject>());
                Assert.Equal(41d, athlete["CrowdAge"]!.GetValue<double>());
                Assert.Equal(2, athlete["CrowdCount"]!.GetValue<int>());
                snapshotsRead++;
                await Task.Yield();
            }

            await reloadCompleted.Task;
        }
        finally
        {
            athletes.AthletesChanged -= ObserveReload;
        }

        Assert.True(snapshotsRead > 0);
    }

    [Fact]
    public void LegacyGuessesFollowExactProfileImageAcrossAtoBtoA()
    {
        using var workspace = new TestWorkspace();
        var imageA = CreateProfileImage(new Rgba32(35, 120, 210));
        var imageB = CreateProfileImage(new Rgba32(225, 95, 55));
        var imageAId = Hash(imageA);
        var imageBId = Hash(imageB);
        var publishedImageAPath = Path.Combine(
            workspace.WebRoot,
            "generated",
            "profiles",
            "athletes",
            $"{AthleteSlug}_{imageAId}.png");

        workspace.WriteProfileImage(imageA);
        workspace.SeedLegacyGuesses(40, 42);

        using (var factory = CreateFactory(workspace))
        {
            var athletes = factory.Services.GetRequiredService<AthleteDataService>();
            Assert.True(athletes.TryGetProfileImageId(AthleteSlug, out var currentImageId));
            Assert.Equal(imageAId, currentImageId);
            Assert.Equal((41d, 2), athletes.GetCrowdStats(AthleteSlug));

            var athlete = Assert.Single(athletes.GetAthletesSnapshot().OfType<JsonObject>());
            Assert.Equal(imageAId, athlete["ProfileImageId"]!.GetValue<string>());
            Assert.Equal(
                $"/generated/profiles/athletes/{AthleteSlug}_{imageAId}.png?v={imageAId}",
                athlete["ProfilePic"]!.GetValue<string>());
            Assert.Equal(
                $"/generated/thumbs/athletes/{AthleteSlug}_thumb_sm_{imageAId}.webp?v={imageAId}",
                athlete["ProfilePicThumb"]!.GetValue<string>());
            Assert.Equal(
                $"/generated/thumbs/athletes/{AthleteSlug}_thumb_md_{imageAId}.webp?v={imageAId}",
                athlete["ProfilePicLeaderboardThumb"]!.GetValue<string>());

            var guesses = ReadStoredGuesses(factory);
            Assert.Equal(2, guesses.Count);
            Assert.All(guesses, guess => Assert.Equal(imageAId, guess["ProfileImageId"]!.GetValue<string>()));
        }

        // Retention starts when an asset becomes inactive, not when a long-lived
        // active file happened to be generated.
        File.SetLastWriteTimeUtc(publishedImageAPath, DateTime.UtcNow.AddDays(-30));
        workspace.WriteProfileImage(imageB);

        using (var factory = CreateFactory(workspace))
        {
            var athletes = factory.Services.GetRequiredService<AthleteDataService>();
            Assert.True(athletes.TryGetProfileImageId(AthleteSlug, out var currentImageId));
            Assert.Equal(imageBId, currentImageId);
            Assert.Equal((0d, 0), athletes.GetCrowdStats(AthleteSlug));

            Assert.False(athletes.TryAddAgeGuess(AthleteSlug, imageAId, 50));
            Assert.Equal((0d, 0), athletes.GetCrowdStats(AthleteSlug));

            Assert.True(athletes.TryAddAgeGuess(AthleteSlug.ToUpperInvariant(), imageBId, 50));
            Assert.Equal((50d, 1), athletes.GetCrowdStats(AthleteSlug));

            var guesses = ReadStoredGuesses(factory);
            Assert.Equal(3, guesses.Count);
            Assert.Equal(2, guesses.Count(guess => GuessBelongsTo(guess, imageAId)));
            Assert.Single(guesses, guess => GuessBelongsTo(guess, imageBId));
            Assert.True(File.Exists(publishedImageAPath));
            Assert.True(File.Exists(publishedImageAPath + ".inactive"));
        }

        workspace.WriteProfileImage(imageA);

        using (var factory = CreateFactory(workspace))
        {
            var athletes = factory.Services.GetRequiredService<AthleteDataService>();
            Assert.True(athletes.TryGetProfileImageId(AthleteSlug, out var currentImageId));
            Assert.Equal(imageAId, currentImageId);
            Assert.Equal((41d, 2), athletes.GetCrowdStats(AthleteSlug));

            var guesses = ReadStoredGuesses(factory);
            Assert.Equal(3, guesses.Count);
            Assert.Equal(2, guesses.Count(guess => GuessBelongsTo(guess, imageAId)));
            Assert.Single(guesses, guess => GuessBelongsTo(guess, imageBId));
            Assert.False(File.Exists(publishedImageAPath + ".inactive"));
        }
    }

    [Fact]
    public void LegacyGuessesMigratedWithoutAnImageDoNotAttachToALaterImage()
    {
        using var workspace = new TestWorkspace();
        workspace.SeedLegacyGuesses(40, 42);

        using (var factory = CreateFactory(workspace))
        {
            var athletes = factory.Services.GetRequiredService<AthleteDataService>();
            Assert.False(athletes.TryGetProfileImageId(AthleteSlug, out _));
            Assert.Equal((0d, 0), athletes.GetCrowdStats(AthleteSlug));
            Assert.Equal(string.Empty, ReadStoredImageMarker(factory));
        }

        workspace.AppendUnversionedGuess(44);
        using (var factory = CreateFactory(workspace))
        {
            var athletes = factory.Services.GetRequiredService<AthleteDataService>();
            Assert.False(athletes.TryGetProfileImageId(AthleteSlug, out _));
            Assert.Equal((0d, 0), athletes.GetCrowdStats(AthleteSlug));
            Assert.Equal(string.Empty, ReadStoredImageMarker(factory));
            Assert.All(
                ReadStoredGuesses(factory),
                guess => Assert.Equal(
                    "legacy-without-profile-image",
                    guess["ProfileImageId"]!.GetValue<string>()));
        }

        var image = CreateProfileImage(new Rgba32(60, 175, 95));
        workspace.WriteProfileImage(image);

        using (var factory = CreateFactory(workspace))
        {
            var athletes = factory.Services.GetRequiredService<AthleteDataService>();
            Assert.True(athletes.TryGetProfileImageId(AthleteSlug, out var currentImageId));
            Assert.Equal(Hash(image), currentImageId);
            Assert.Equal((0d, 0), athletes.GetCrowdStats(AthleteSlug));

            var guesses = ReadStoredGuesses(factory);
            Assert.Equal(3, guesses.Count);
            Assert.All(
                guesses,
                guess => Assert.Equal(
                    "legacy-without-profile-image",
                    guess["ProfileImageId"]!.GetValue<string>()));
        }
    }

    [Fact]
    public void RollbackGuessWithoutAnImageIdDoesNotAttachAfterTheImageChanges()
    {
        using var workspace = new TestWorkspace();
        var imageA = CreateProfileImage(new Rgba32(80, 120, 210));
        var imageB = CreateProfileImage(new Rgba32(220, 105, 65));
        var imageAId = Hash(imageA);
        var imageBId = Hash(imageB);
        workspace.WriteProfileImage(imageA);
        workspace.SeedLegacyGuesses(40);

        using (var factory = CreateFactory(workspace))
        {
            var athletes = factory.Services.GetRequiredService<AthleteDataService>();
            Assert.Equal((40d, 1), athletes.GetCrowdStats(AthleteSlug));
            Assert.Equal(imageAId, ReadStoredImageMarker(factory));
        }

        workspace.AppendUnversionedGuess(55);
        workspace.WriteProfileImage(imageB);

        using (var factory = CreateFactory(workspace))
        {
            var athletes = factory.Services.GetRequiredService<AthleteDataService>();
            Assert.True(athletes.TryGetProfileImageId(AthleteSlug, out var currentImageId));
            Assert.Equal(imageBId, currentImageId);
            Assert.Equal((0d, 0), athletes.GetCrowdStats(AthleteSlug));
            Assert.Equal(imageBId, ReadStoredImageMarker(factory));

            var guesses = ReadStoredGuesses(factory);
            Assert.Equal(2, guesses.Count);
            Assert.Equal(
                "legacy-without-profile-image",
                guesses.Single(guess => guess["AgeGuess"]!.GetValue<int>() == 55)["ProfileImageId"]!.GetValue<string>());
        }

        // A second startup must not reinterpret the now-current row marker as
        // proof that the rollback-era guess belonged to image B.
        using (var factory = CreateFactory(workspace))
        {
            var athletes = factory.Services.GetRequiredService<AthleteDataService>();
            Assert.Equal((0d, 0), athletes.GetCrowdStats(AthleteSlug));
            Assert.Equal(imageBId, ReadStoredImageMarker(factory));
            Assert.Equal(
                "legacy-without-profile-image",
                ReadStoredGuesses(factory)
                    .Single(guess => guess["AgeGuess"]!.GetValue<int>() == 55)["ProfileImageId"]!.GetValue<string>());
        }
    }

    [Fact]
    public void RollbackGuessWithoutAnImageIdBindsWhenTheImageDidNotChange()
    {
        using var workspace = new TestWorkspace();
        var imageA = CreateProfileImage(new Rgba32(105, 150, 205));
        var imageAId = Hash(imageA);
        workspace.WriteProfileImage(imageA);
        workspace.SeedLegacyGuesses(40);

        using (var factory = CreateFactory(workspace))
        {
            var athletes = factory.Services.GetRequiredService<AthleteDataService>();
            Assert.Equal((40d, 1), athletes.GetCrowdStats(AthleteSlug));
            Assert.Equal(imageAId, ReadStoredImageMarker(factory));
        }

        workspace.AppendUnversionedGuess(42);

        using (var factory = CreateFactory(workspace))
        {
            var athletes = factory.Services.GetRequiredService<AthleteDataService>();
            Assert.Equal((41d, 2), athletes.GetCrowdStats(AthleteSlug));
            Assert.Equal(imageAId, ReadStoredImageMarker(factory));
            Assert.All(
                ReadStoredGuesses(factory),
                guess => Assert.Equal(imageAId, guess["ProfileImageId"]!.GetValue<string>()));
        }
    }

    private static TestWebApplicationFactory CreateFactory(TestWorkspace workspace, PortraitLog? log = null, TimeProvider? clock = null)
    {
        return new TestWebApplicationFactory(builder =>
        {
            builder.UseWebRoot(workspace.WebRoot);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<DatabaseManager>();
                services.AddSingleton(_ => new DatabaseManager(dbPath: workspace.DatabasePath));
                if (clock is not null) services.AddSingleton(clock);
                if (log is not null)
                    services.AddSingleton<ILogger<AthleteDataService>>(log);
            });
        });
    }

    private static List<JsonObject> ReadStoredGuesses(TestWebApplicationFactory factory)
    {
        var json = factory.Services.GetRequiredService<DatabaseManager>().Run(sqlite =>
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = "SELECT AgeGuesses FROM Athletes WHERE Key=@slug";
            command.Parameters.AddWithValue("@slug", AthleteSlug);
            return Assert.IsType<string>(command.ExecuteScalar());
        });

        return (JsonNode.Parse(json) as JsonArray)!
            .OfType<JsonObject>()
            .ToList();
    }

    private static string ReadStoredImageMarker(TestWebApplicationFactory factory)
    {
        return factory.Services.GetRequiredService<DatabaseManager>().Run(sqlite =>
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = "SELECT CrowdAgeProfileImageId FROM Athletes WHERE Key=@slug";
            command.Parameters.AddWithValue("@slug", AthleteSlug);
            return Assert.IsType<string>(command.ExecuteScalar());
        });
    }

    private static bool GuessBelongsTo(JsonObject guess, string profileImageId)
        => string.Equals(
            guess["ProfileImageId"]?.GetValue<string>(),
            profileImageId,
            StringComparison.Ordinal);

    private static byte[] CreateProfileImage(Rgba32 color, int size = 32)
    {
        using var image = new Image<Rgba32>(size, size, color);
        using var stream = new MemoryStream();
        image.SaveAsPng(stream);
        return stream.ToArray();
    }

    private static string Hash(byte[] bytes)
        => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private sealed class PortraitLog(Action<int> afterScan) : ILogger<AthleteDataService>
    {
        private int _scans;
        private int _repairs;
        public int Scans => Volatile.Read(ref _scans);
        public int RepairAttempts => Volatile.Read(ref _repairs);
        public TaskCompletionSource<(int Recovered, int Failed)> Repair { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool IsEnabled(LogLevel level) => true;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error, Func<TState, Exception?, string> formatter)
        {
            if (state is not IReadOnlyList<KeyValuePair<string, object?>> fields)
                return;
            if (fields.Any(f => f.Key == "PortraitElapsedMs"))
                afterScan(Interlocked.Increment(ref _scans));
            if (fields.FirstOrDefault(f => f.Key == "RecoveredCount").Value is int recovered &&
                fields.FirstOrDefault(f => f.Key == "FailedCount").Value is int failed)
            {
                Interlocked.Increment(ref _repairs);
                Repair.TrySetResult((recovered, failed));
            }
        }
    }

    private sealed class TestWorkspace : IDisposable
    {
        private readonly string _athleteDirectory;
        private readonly string _profileImagePath;

        public TestWorkspace()
        {
            Root = Path.Combine(Path.GetTempPath(), "lwc-crowd-image-tests-" + Guid.NewGuid().ToString("N"));
            WebRoot = Path.Combine(Root, "wwwroot");
            DatabasePath = Path.Combine(Root, "test.db");
            _athleteDirectory = Path.Combine(WebRoot, "athletes", AthleteSlug);
            _profileImagePath = Path.Combine(_athleteDirectory, $"{AthleteSlug}.png");

            Directory.CreateDirectory(_athleteDirectory);
            WriteAthleteJson("Profile History");
        }

        public string Root { get; }
        public string WebRoot { get; }
        public string DatabasePath { get; }

        public void WriteAthleteJson(string displayName, string dateOfBirth = """{ "Year": 1980, "Month": 1, "Day": 2 }""",
            string name = "Profile History")
        {
            File.WriteAllText(
                Path.Combine(_athleteDirectory, "athlete.json"),
                $$"""
                {
                  "Name": "{{name}}",
                  "DisplayName": "{{displayName}}",
                  "DateOfBirth": {{dateOfBirth}},
                  "Biomarkers": [],
                  "Division": "Open",
                  "Flag": "Earth"
                }
                """);
        }

        public void WriteProfileImage(byte[] bytes)
            => File.WriteAllBytes(_profileImagePath, bytes);

        public void PrepareQualifyingVote(int leaderAge = 43, int leaderCount = 100)
        {
            WriteProfileImage(CreateProfileImage(new Rgba32(35, 120, 210)));
            var leader = Directory.CreateDirectory(Path.Combine(WebRoot, "athletes", "leader"));
            File.Copy(Path.Combine(_athleteDirectory, "athlete.json"), Path.Combine(leader.FullName, "athlete.json"));
            File.Copy(_profileImagePath, Path.Combine(leader.FullName, "leader.png"));
            SeedGuesses("leader", Enumerable.Repeat(leaderAge, leaderCount));
            SeedGuesses(AthleteSlug, Enumerable.Repeat(40, 50).Concat(Enumerable.Repeat(42, 49)));
        }

        public void SeedLegacyGuesses(params int[] ages) => SeedGuesses(AthleteSlug, ages);

        private void SeedGuesses(string slug, IEnumerable<int> ages)
        {
            var guesses = ages.Select((age, index) => new
            {
                TimestampUtc = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc).AddDays(index).ToString("o"),
                AgeGuess = age
            });

            using var database = new DatabaseManager(dbPath: DatabasePath);
            database.Run(sqlite =>
            {
                using var command = sqlite.CreateCommand();
                command.CommandText =
                    """
                    CREATE TABLE IF NOT EXISTS Athletes (
                        Key TEXT PRIMARY KEY,
                        AgeGuesses TEXT NOT NULL
                    );
                    INSERT INTO Athletes (Key, AgeGuesses) VALUES (@slug, @ageGuesses);
                    """;
                command.Parameters.AddWithValue("@slug", slug);
                command.Parameters.AddWithValue("@ageGuesses", JsonSerializer.Serialize(guesses));
                command.ExecuteNonQuery();
            });
        }

        public void AppendUnversionedGuess(int age)
        {
            using var database = new DatabaseManager(dbPath: DatabasePath);
            database.Run(sqlite =>
            {
                using var select = sqlite.CreateCommand();
                select.CommandText = "SELECT AgeGuesses FROM Athletes WHERE Key=@slug";
                select.Parameters.AddWithValue("@slug", AthleteSlug);
                var guesses = JsonNode.Parse(Assert.IsType<string>(select.ExecuteScalar()))!.AsArray();
                guesses.Add(new JsonObject
                {
                    ["TimestampUtc"] = new DateTime(2026, 2, 1, 12, 0, 0, DateTimeKind.Utc).ToString("o"),
                    ["AgeGuess"] = age
                });

                using var update = sqlite.CreateCommand();
                update.CommandText = "UPDATE Athletes SET AgeGuesses=@ageGuesses WHERE Key=@slug";
                update.Parameters.AddWithValue("@ageGuesses", guesses.ToJsonString());
                update.Parameters.AddWithValue("@slug", AthleteSlug);
                Assert.Equal(1, update.ExecuteNonQuery());
            });
        }

        public void Dispose()
        {
            if (Directory.Exists(Root))
                Directory.Delete(Root, recursive: true);
        }
    }
}
