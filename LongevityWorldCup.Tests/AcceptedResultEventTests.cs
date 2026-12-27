using System.Globalization;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Business;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class AcceptedResultEventTests
{
    private const string Slug = "result_history";
    private static readonly DateTime AcceptedAt = new(2026, 9, 5, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task PublishedNonImprovementCreatesOneHighlightOnReloadAndSurvivesRestart()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteAthlete(Result("2025-01-01", crp: 1));
        string eventId;
        using (var factory = workspace.CreateFactory())
        {
            var athletes = factory.Services.GetRequiredService<AthleteDataService>();
            var events = factory.Services.GetRequiredService<EventDataService>();
            Assert.Empty(events.GetEvents(EventType.TestResultAccepted));

            var reloadCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void ObserveReload()
            {
                if (events.GetEvents(EventType.TestResultAccepted).Count == 1)
                    reloadCompleted.TrySetResult();
            }
            athletes.AthletesChanged += ObserveReload;
            var before = DateTime.UtcNow;
            workspace.WriteAthlete(Result("2025-01-01", crp: 1), Result("2026-08-31", crp: 20));
            try
            {
                await reloadCompleted.Task.WaitAsync(TimeSpan.FromSeconds(15));
            }
            finally
            {
                athletes.AthletesChanged -= ObserveReload;
            }

            var highlight = Assert.Single(events.GetEvents(EventType.TestResultAccepted));
            eventId = highlight.Id;
            Assert.Equal($"slug[{Slug}] date[2026-08-31]", highlight.Text);
            Assert.InRange(highlight.OccurredAtUtc, before, DateTime.UtcNow);
            Assert.Empty(events.GetEvents(EventType.BiologicalAgeImproved));
            Assert.Equal(0, events.SyncAcceptedResultEvents(athletes.GetAthletesSnapshot(), AcceptedAt));

            using var client = factory.CreateClient();
            var response = JsonNode.Parse(await client.GetStringAsync("/api/events"))!.AsArray();
            Assert.Single(response.OfType<JsonObject>(), e => e["Type"]!.GetValue<int>() == 13);
            AssertNoSocialDelivery(factory, highlight.Id);
        }

        // Corrections and reordering between deployments are the same two tests.
        workspace.WriteAthlete(Result("2026-08-31", crp: 19), Result("2025-01-01", crp: 1));
        using var restarted = workspace.CreateFactory();
        var restartedEvents = restarted.Services.GetRequiredService<EventDataService>();
        Assert.Equal(eventId, Assert.Single(restartedEvents.GetEvents(EventType.TestResultAccepted)).Id);
    }

    [Fact]
    public void StartupRecognizesEveryNewDateIncludingBackfillsAndNewAthletes()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteAthlete(Result("2025-01-01", crp: 20));
        using (var baseline = workspace.CreateFactory())
            Assert.Empty(baseline.Services.GetRequiredService<EventDataService>().GetEvents(EventType.TestResultAccepted));

        workspace.WriteAthlete(Result("2024-03-06", crp: 20), Result("2025-01-01", crp: 20), Result("2026-08-31", crp: 0.6));
        workspace.WriteAthleteFor("new_athlete", Result("2026-08-31"));
        using (var restarted = workspace.CreateFactory())
        {
            var events = restarted.Services.GetRequiredService<EventDataService>();
            Assert.Equal(3, events.GetEvents(EventType.TestResultAccepted).Count);
            Assert.Contains(events.GetEvents(EventType.TestResultAccepted), e => e.Text == $"slug[{Slug}] date[2024-03-06]");
            Assert.Contains(events.GetEvents(EventType.TestResultAccepted), e => e.Text == "slug[new_athlete] date[2026-08-31]");
            Assert.Contains(events.GetEvents(EventType.BiologicalAgeImproved), e => e.Text.StartsWith($"slug[{Slug}] clock[pheno]", StringComparison.Ordinal));
        }

        using var again = workspace.CreateFactory();
        Assert.Equal(3, again.Services.GetRequiredService<EventDataService>().GetEvents(EventType.TestResultAccepted).Count);
    }

    [Fact]
    public void SameDatePanelsAndCorrectionsDoNotRepeatAnEventEvenAfterRemovalAndRestoration()
    {
        using var workspace = new TestWorkspace();
        workspace.WriteAthlete(Result("2025-01-01"));
        using var factory = workspace.CreateFactory();
        var events = factory.Services.GetRequiredService<EventDataService>();

        var partial = JsonNode.Parse("""{"Date":"2026-8-31","GluMmolL":4.7}""")!.AsObject();
        var snapshot = Snapshot(partial, partial.DeepClone().AsObject());
        Assert.Equal(1, events.SyncAcceptedResultEvents(snapshot, AcceptedAt));
        var highlight = Assert.Single(events.GetEvents(EventType.TestResultAccepted));
        Assert.Equal(AcceptedAt, highlight.OccurredAtUtc);

        snapshot = Snapshot(Result("2026-08-31", crp: 5), Result("2026-08-31", crp: 2));
        Assert.Equal(0, events.SyncAcceptedResultEvents(snapshot, AcceptedAt.AddDays(1)));
        Assert.Equal(0, events.SyncAcceptedResultEvents(Snapshot(), AcceptedAt.AddDays(2)));
        Assert.Equal(0, events.SyncAcceptedResultEvents(snapshot, AcceptedAt.AddDays(3)));
        Assert.Equal(highlight, Assert.Single(events.GetEvents(EventType.TestResultAccepted)));
    }

    [Fact]
    public void MissingInvalidAndEmptyTestRecordsDoNotCreateHighlights()
    {
        using var workspace = new TestWorkspace();
        using var factory = workspace.CreateFactory();
        var events = factory.Services.GetRequiredService<EventDataService>();
        var invalid = new[]
        {
            "{}", "{\"Date\":\"2026-08-31\"}", "{\"GluMmolL\":4.7}",
            "{\"Date\":\"not a date\",\"GluMmolL\":4.7}",
            "{\"Date\":42,\"GluMmolL\":4.7}", "{\"Date\":\"2026-08-31\",\"GluMmolL\":null}"
        }.Select(json => JsonNode.Parse(json)!.AsObject()).ToArray();
        Assert.Equal(0, events.SyncAcceptedResultEvents(Snapshot(invalid), AcceptedAt));
        Assert.Empty(events.GetEvents(EventType.TestResultAccepted));
    }

    [Fact]
    public void AClimbAndAJoinUseUnroundedScoresAndTheSamePreviousStandings()
    {
        using var workspace = new TestWorkspace();
        const string date = "2026-08-31";
        workspace.WriteAthlete(Result(date, crp: 1.00004));
        workspace.WriteAthleteFor("alpha", Result(date, crp: 1.00002));
        workspace.WriteAthleteFor("bravo", Result(date, crp: 1.00003));
        using (var baseline = workspace.CreateFactory())
        {
            var before = baseline.Services.GetRequiredService<AthleteDataService>();
            Assert.Equal(["alpha", "bravo", Slug], before.GetAthletesForX().Select(a => a.Slug));
        }

        workspace.WriteAthlete(Result(date, crp: 1));
        workspace.WriteAthleteFor("entrant", Result(date, crp: 1.00001));
        using var updated = workspace.CreateFactory();
        var athletes = updated.Services.GetRequiredService<AthleteDataService>();
        var order = athletes.GetRankingsOrder();
        Assert.Single(order.Select(row => row!["AgeDifference"]!.GetValue<double>()).Distinct());
        string[] expected = [Slug, "entrant", "alpha", "bravo"];
        Assert.Equal(expected, order.Select(row => row!["AthleteSlug"]!.GetValue<string>()));
        Assert.Equal(expected, athletes.GetAthletesForX().Select(a => a.Slug));
        Assert.Equal(expected, athletes.GetAthletesSnapshot().OfType<JsonObject>()
            .OrderBy(row => row["CurrentPlacement"]!.GetValue<int>()).Select(row => row["AthleteSlug"]!.GetValue<string>()));

        var ranks = updated.Services.GetRequiredService<EventDataService>().GetEvents(EventType.NewRank);
        Assert.Single(ranks, e => e.Text == $"slug[{Slug}] rank[1] prev[alpha] prevPlace[3]");
        Assert.Single(ranks, e => e.Text == "slug[entrant] rank[2] prev[bravo]");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedReloadKeepsThePublishedRosterAndRetriesTheResultOnce(bool failAfterAcceptance)
    {
        using var workspace = new TestWorkspace();
        using var factory = workspace.CreateFactory();
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        var events = factory.Services.GetRequiredService<EventDataService>();
        var database = factory.Services.GetRequiredService<DatabaseManager>();
        database.Run(sqlite =>
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = failAfterAcceptance
                ? """
                  CREATE TRIGGER FailReload BEFORE UPDATE OF TestSig ON Athletes
                  BEGIN SELECT RAISE(ABORT, 'Simulated signature write failure'); END;
                  """
                : """
                  CREATE TRIGGER FailReload BEFORE INSERT ON Events WHEN NEW.Type = 13
                  BEGIN SELECT RAISE(ABORT, 'Simulated event write failure'); END;
                  """;
            command.ExecuteNonQuery();
        });

        workspace.WriteAthlete(Result("2026-08-31"));
        await Assert.ThrowsAsync<SqliteException>(() => Reload(athletes));
        var published = athletes.GetAthleteSnapshot(Slug)!;
        Assert.Empty(published["Biomarkers"]!.AsArray());
        Assert.Equal(1, published["CurrentPlacement"]!.GetValue<int>());
        database.Run(sqlite =>
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM AcceptedAthleteResults;";
            // Only a committed acceptance survives a later failure.
            Assert.Equal(failAfterAcceptance ? 1L : 0L, command.ExecuteScalar());
            command.CommandText = "DROP TRIGGER FailReload;";
            command.ExecuteNonQuery();
        });
        await Reload(athletes);
        Assert.Single(athletes.GetAthleteSnapshot(Slug)!["Biomarkers"]!.AsArray());
        Assert.Single(events.GetEvents(EventType.TestResultAccepted));
    }

    [Theory]
    [InlineData(EventType.AgeImprovementTop10Change)]
    [InlineData(EventType.BiologicalAgeImproved)]
    [InlineData(EventType.NewRank)]
    [InlineData(null)] // The last placement write fails after all Event inserts.
    public async Task InterruptedClimbPublishesTheCompleteResultOnceAfterRestart(EventType? failOn)
    {
        using var workspace = new TestWorkspace();
        var first = RedemptionArcTests.Panel("2025-01-01", 1);
        first.Remove("CystatinCMgL");
        workspace.WriteAthlete(first);
        workspace.WriteAthleteFor("leader", Result("2025-01-01", crp: 5), Result("2026-01-01", crp: 4));
        HashSet<string> existing;
        EventItem accepted;
        using (var factory = workspace.CreateFactory())
        {
            var athletes = factory.Services.GetRequiredService<AthleteDataService>();
            var events = factory.Services.GetRequiredService<EventDataService>();
            Assert.Equal(2, athletes.GetAthleteSnapshot(Slug)!["CurrentPlacement"]!.GetValue<int>());
            var preview = athletes.GetPreviewRevision(Slug);
            Assert.NotNull(preview);
            existing = events.GetEvents().Select(item => item.Id).ToHashSet();
            var failure = failOn.HasValue
                ? $"INSERT ON Events WHEN NEW.Type = {(int)failOn.Value}"
                : $"UPDATE OF CurrentPlacement ON Athletes WHEN NEW.Key = '{Slug}'";
            workspace.Execute($"""
                CREATE TRIGGER FailClimb BEFORE {failure}
                BEGIN SELECT RAISE(ABORT, 'Simulated standings write failure'); END;
                """);
            workspace.WriteAthlete(first, RedemptionArcTests.Panel("2026-08-31", 0));
            await Assert.ThrowsAsync<SqliteException>(() => Reload(athletes));
            // A reviewer can open this edit only after the entire roster is published.
            Assert.Equal(preview, athletes.GetPreviewRevision(Slug));
            // Acceptance has its own durable timestamp. No partial standings should escape the failed reload.
            accepted = Assert.Single(events.GetEvents(), item => !existing.Contains(item.Id));
            Assert.Equal(EventType.TestResultAccepted, accepted.Type);
        }

        workspace.Execute("DROP TRIGGER FailClimb;");
        using var restarted = workspace.CreateFactory();
        var recovered = restarted.Services.GetRequiredService<AthleteDataService>();
        await Reload(recovered);
        var published = restarted.Services.GetRequiredService<EventDataService>().GetEvents()
            .Where(item => !existing.Contains(item.Id)).ToArray();
        Assert.Equal(1, recovered.GetAthleteSnapshot(Slug)!["CurrentPlacement"]!.GetValue<int>());
        Assert.Equal(accepted, Assert.Single(published, item => item.Type == EventType.TestResultAccepted));
        var climb = Assert.Single(published, item => item.Type == EventType.NewRank);
        Assert.Equal($"slug[{Slug}] rank[1] prev[leader] prevPlace[2]", climb.Text);
        var pro = Assert.Single(published, item => item.Type == EventType.BecamePro);
        AssertNoSocialDelivery(restarted, pro.Id);
        var best = Assert.Single(published, item => item.Type == EventType.BiologicalAgeImproved);
        Assert.Equal(new DateTime(2026, 8, 31, 0, 0, 0, DateTimeKind.Utc), best.OccurredAtUtc);
        AssertNoSocialDelivery(restarted, best.Id);
        Assert.Single(published, item => item.Type == EventType.AgeImprovementTop10Change);
        Assert.Single(published, item => item.Type == EventType.PhenoAgeTop10Change);
    }

    [Theory]
    [InlineData(EventType.TestResultAccepted)]
    [InlineData(EventType.NewRank)]
    public async Task InterruptedJoinSurvivesRestartWithoutReannouncingHistoricalAthletes(EventType failOn)
    {
        using var workspace = new TestWorkspace();
        workspace.WriteAthlete(Result("2026-08-31", crp: 20));
        // A pre-existing athlete can legitimately have no historical join Event.
        workspace.Execute($"""
            CREATE TABLE Athletes (Key TEXT PRIMARY KEY, AgeGuesses TEXT NOT NULL, JoinedAt TEXT);
            INSERT INTO Athletes VALUES ('{Slug}', '[]', '2024-01-01T00:00:00Z');
            """);

        using (var factory = workspace.CreateFactory())
        {
            var athletes = factory.Services.GetRequiredService<AthleteDataService>();
            var events = factory.Services.GetRequiredService<EventDataService>();
            workspace.Execute($"""
                CREATE TRIGGER FailPublication BEFORE INSERT ON Events WHEN NEW.Type = {(int)failOn}
                BEGIN SELECT RAISE(ABORT, 'Simulated publication failure'); END;
                """);
            workspace.PublishTogether("entrant", "withdrawn");
            await Assert.ThrowsAsync<SqliteException>(() => Reload(athletes));
            Assert.Null(athletes.GetAthleteSnapshot("entrant"));
            Assert.Empty(events.GetEvents(EventType.Joined));
            Assert.Empty(events.GetEvents(EventType.NewRank));
        }

        var registered = Assert.IsType<string>(workspace.Execute("SELECT JoinedAt FROM Athletes WHERE Key='entrant';"));
        var joinedAt = DateTime.Parse(registered, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        workspace.WithdrawFromBatch("withdrawn");
        workspace.Execute("DROP TRIGGER FailPublication;");
        using var restarted = workspace.CreateFactory();
        var recovered = restarted.Services.GetRequiredService<AthleteDataService>();
        var published = restarted.Services.GetRequiredService<EventDataService>();
        await Reload(recovered);

        var join = Assert.Single(published.GetEvents(EventType.Joined));
        Assert.Equal("slug[entrant]", join.Text);
        Assert.Equal(joinedAt, join.OccurredAtUtc);
        var rank = Assert.Single(published.GetEvents(EventType.NewRank));
        Assert.Equal($"slug[entrant] rank[1] prev[{Slug}]", rank.Text);
        Assert.Equal(joinedAt, rank.OccurredAtUtc);
        Assert.Single(published.GetEvents(EventType.TestResultAccepted), e => e.Text == "slug[entrant] date[2026-08-31]");
    }

    [Fact]
    public async Task EmptyAthleteDirectoryKeepsStandingsForRecoveryWithoutRepeatingEvents()
    {
        using var workspace = new TestWorkspace();
        var panel = RedemptionArcTests.Panel("2026-08-31", 0);
        workspace.WriteAthlete(panel);
        string[] original;
        using (var factory = workspace.CreateFactory())
        {
            var athletes = factory.Services.GetRequiredService<AthleteDataService>();
            factory.Services.GetRequiredService<BadgeDataService>();
            original = factory.Services.GetRequiredService<EventDataService>().GetEvents().Select(item => item.Id).Order().ToArray();
            workspace.WithdrawAthlete();
            await Reload(athletes);
            Assert.Empty(athletes.GetAthletesSnapshot());
            Assert.Equal(1L, workspace.Execute("SELECT CurrentPlacement FROM Athletes;"));
        }

        using var restarted = workspace.CreateFactory();
        restarted.Services.GetRequiredService<BadgeDataService>();
        using var client = restarted.CreateClient();
        using var missing = await client.GetAsync("/health");
        Assert.Equal(System.Net.HttpStatusCode.ServiceUnavailable, missing.StatusCode);
        Assert.Equal(1L, workspace.Execute("SELECT HadBortz FROM Athletes;"));

        workspace.WriteAthlete(panel);
        var recovered = restarted.Services.GetRequiredService<AthleteDataService>();
        await Reload(recovered);
        using var healthy = await client.GetAsync("/health");
        Assert.Equal(System.Net.HttpStatusCode.OK, healthy.StatusCode);
        Assert.Equal(1, recovered.GetAthleteSnapshot(Slug)!["CurrentPlacement"]!.GetValue<int>());
        Assert.Equal(original, restarted.Services.GetRequiredService<EventDataService>().GetEvents().Select(item => item.Id).Order());
    }

    [Fact]
    public async Task DuplicatePublicSlugsCannotRegisterEitherProfileUntilResolved()
    {
        using var workspace = new TestWorkspace();
        using var factory = workspace.CreateFactory();
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        var events = factory.Services.GetRequiredService<EventDataService>();
        workspace.PublishTogether("new-one", "new_one");

        var failed = await Record.ExceptionAsync(() => Reload(athletes));
        Assert.Equal(0L, workspace.Execute("SELECT COUNT(*) FROM Athletes WHERE Key='new_one';"));
        Assert.IsType<InvalidDataException>(failed);
        Assert.Equal(Slug, Assert.Single(athletes.GetAthletesSnapshot())!["AthleteSlug"]!.GetValue<string>());
        Assert.DoesNotContain(events.GetEvents(EventType.Joined), e => e.Text == "slug[new_one]");

        workspace.WithdrawFromBatch("new-one");
        await Reload(athletes);
        Assert.Equal("new_one", athletes.GetAthleteSnapshot("new_one")!["Name"]!.GetValue<string>());
        Assert.Single(events.GetEvents(EventType.Joined), e => e.Text == "slug[new_one]");
    }

    [Fact]
    public async Task FailedRegistrationKeepsPublishedRosterAndRetriesBothJoins()
    {
        using var workspace = new TestWorkspace();
        using var factory = workspace.CreateFactory();
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        var events = factory.Services.GetRequiredService<EventDataService>();
        workspace.Execute("""
            CREATE TRIGGER FailSecondJoin BEFORE INSERT ON Athletes
            WHEN NEW.Key IN ('new_one', 'new_two') AND EXISTS (
                SELECT 1 FROM Athletes WHERE Key IN ('new_one', 'new_two'))
            BEGIN SELECT RAISE(ABORT, 'Simulated second registration failure'); END;
            """);
        workspace.PublishTogether("new_one", "new_two");
        await Assert.ThrowsAsync<SqliteException>(() => Reload(athletes));

        Assert.Equal(0L, workspace.Execute("SELECT COUNT(*) FROM Athletes WHERE Key IN ('new_one', 'new_two');"));
        Assert.Equal(Slug, Assert.Single(athletes.GetAthletesSnapshot())!["AthleteSlug"]!.GetValue<string>());

        var retryStarted = DateTime.UtcNow;
        workspace.Execute("DROP TRIGGER FailSecondJoin;");
        await Reload(athletes);
        await Reload(athletes);
        Assert.Equal(3, athletes.GetAthletesSnapshot().Count);
        var joined = athletes.GetAthletesJoinedData()
            .ToDictionary(row => row.Athlete["AthleteSlug"]!.GetValue<string>(), row => row.JoinedAt);
        foreach (var slug in new[] { "new_one", "new_two" })
        {
            var announcement = Assert.Single(events.GetEvents(EventType.Joined), e => e.Text == $"slug[{slug}]");
            Assert.InRange(announcement.OccurredAtUtc, retryStarted, DateTime.UtcNow);
            Assert.Equal(announcement.OccurredAtUtc, joined[slug]);
        }
    }

    private static Task Reload(AthleteDataService athletes)
    {
        var reload = typeof(AthleteDataService).GetMethod("ReloadFromSourceAsync",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        return (Task)reload.Invoke(athletes, [CancellationToken.None])!;
    }

    private static void AssertNoSocialDelivery(TestWebApplicationFactory factory, string eventId)
    {
        factory.Services.GetRequiredService<DatabaseManager>().Run(sqlite =>
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = "SELECT VisibleOnWebsite, SlackProcessed, XProcessed, ThreadsProcessed, FacebookProcessed FROM Events WHERE Id=@id;";
            command.Parameters.AddWithValue("@id", eventId);
            using var reader = command.ExecuteReader();
            Assert.True(reader.Read());
            for (var i = 0; i < 5; i++)
                Assert.Equal(1, reader.GetInt32(i));
        });
    }

    private static JsonArray Snapshot(params JsonObject[] results) => new(new JsonObject
    {
        ["AthleteSlug"] = Slug,
        ["Biomarkers"] = new JsonArray(results.Select(result => result.DeepClone()).ToArray())
    });

    private static JsonObject Result(string date, double crp = 2) => JsonNode.Parse(
        $$"""
        {"Date":"{{date}}","AlbGL":45,"CreatUmolL":95,"GluMmolL":4,"CrpMgL":{{crp.ToString(CultureInfo.InvariantCulture)}},
         "LymPc":35.2,"McvFL":86.5,"RdwPc":12.5,"AlpUL":50,"Wbc1000cellsuL":5.48}
        """)!.AsObject();

    private sealed class TestWorkspace : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "lwc-accepted-results-" + Guid.NewGuid().ToString("N"));
        private string WebRoot => Path.Combine(_root, "wwwroot");
        private string DatabasePath => Path.Combine(_root, "test.db");

        public TestWorkspace() => WriteAthlete();

        public object? Execute(string sql)
        {
            var options = new SqliteConnectionStringBuilder { DataSource = DatabasePath, Pooling = false };
            using var connection = new SqliteConnection(options.ToString());
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            return command.ExecuteScalar();
        }

        public void WriteAthlete(params JsonObject[] results) => WriteAthleteFor(Slug, results);

        public void WriteAthleteFor(string slug, params JsonObject[] results) =>
            WriteAthleteFile(Path.Combine(WebRoot, "athletes"), slug, results);

        public void PublishTogether(params string[] slugs)
        {
            var batch = Path.Combine(_root, "incoming");
            foreach (var slug in slugs) WriteAthleteFile(batch, slug, [Result("2026-08-31")]);
            Directory.Move(batch, Path.Combine(WebRoot, "athletes", "incoming"));
        }

        public void WithdrawFromBatch(string slug) =>
            Directory.Move(Path.Combine(WebRoot, "athletes", "incoming", slug), Path.Combine(_root, slug));

        public void WithdrawAthlete() =>
            Directory.Move(Path.Combine(WebRoot, "athletes", Slug), Path.Combine(_root, Slug));

        private static void WriteAthleteFile(string parent, string slug, JsonObject[] results)
        {
            var directory = Path.Combine(parent, slug);
            Directory.CreateDirectory(directory);
            var athlete = Snapshot(results)[0]!.DeepClone().AsObject();
            athlete["Name"] = slug;
            athlete["DateOfBirth"] = new JsonObject { ["Year"] = 1980, ["Month"] = 1, ["Day"] = 2 };
            athlete["Division"] = "Open";
            athlete["Flag"] = "Earth";
            File.WriteAllText(Path.Combine(directory, "athlete.json"), athlete.ToJsonString());
        }

        public TestWebApplicationFactory CreateFactory() => new(builder =>
        {
            builder.UseWebRoot(WebRoot);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<DatabaseManager>();
                services.AddSingleton(_ => new DatabaseManager(dbPath: DatabasePath));
            });
        });

        public void Dispose() => Directory.Delete(_root, recursive: true);
    }
}
