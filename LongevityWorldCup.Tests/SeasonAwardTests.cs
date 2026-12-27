using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Jobs;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class SeasonAwardTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lwc-season-awards-");
    private readonly TestWebApplicationFactory _factory;
    private readonly DatabaseManager _db;
    private readonly BadgeDataService _badges;

    public SeasonAwardTests()
    {
        // Keep a stable roster across refreshes, with no live scores to rank.
        foreach (var number in Enumerable.Range(1, 21))
        {
            var folder = _root.CreateSubdirectory($"athletes/finisher_{number}");
            File.WriteAllText(Path.Combine(folder.FullName, "athlete.json"), $$"""{"Name":"Finisher {{number}}"}""");
        }

        _factory = new(builder => builder.UseWebRoot(_root.FullName));
        _db = _factory.Services.GetRequiredService<DatabaseManager>();
        _badges = _factory.Services.GetRequiredService<BadgeDataService>();
    }

    [Fact]
    public async Task ScheduledRefreshRetriesMissingMedalsAndPublishesThemOnProfiles()
    {
        // Only the scheduled job should award this medal. A database notification
        // can otherwise publish it as soon as the finish is inserted.
        var athletes = _factory.Services.GetRequiredService<AthleteDataService>();
        _db.DatabaseChanged -= athletes.OnDatabaseChanged;
        Finish(2026, 1, "finisher_1", "BortzAge");
        var finalizer = _factory.Services.GetRequiredService<SeasonFinalizerService>();
        var clock = new AfterClose();
        finalizer.TryFinalizeActiveSeason(clock.GetUtcNow().UtcDateTime);
        Execute("""
            CREATE TRIGGER InterruptMedals BEFORE INSERT ON BadgeAwards WHEN NEW.BadgeLabel='S26'
            BEGIN SELECT RAISE(ABORT, 'Interrupted medals'); END;
            """);
        var error = await Assert.ThrowsAsync<SqliteException>(async () =>
            await new SeasonFinalizerJob(finalizer, _badges, clock).Execute(null!));
        Assert.Contains("Interrupted medals", error.Message);
        Execute("DROP TRIGGER InterruptMedals;");

        // Quartz creates a new job on the next scheduled run.
        await new SeasonFinalizerJob(finalizer, _badges, clock).Execute(null!);
        var profile = athletes.GetAthleteSnapshot("finisher_1")!;
        var medal = Assert.Single(profile["Badges"]!.AsArray(), badge => badge!["Label"]!.GetValue<string>() == "S26");
        Assert.Equal(1, medal!["Place"]!.GetValue<int>());

        void Execute(string sql) => _db.Run(connection =>
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        });
    }

    private sealed class AfterClose : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(SeasonFinalizerService.ClosesAtUtc.AddMinutes(10));
    }

    [Fact]
    public void ReversingTheFieldIn2026PreservesEveryInauguralMedal()
    {
        foreach (var place in Enumerable.Range(1, 21))
            Finish(2025, place, $"finisher_{place}");

        var inaugural = Enumerable.Range(1, 20).Select(place => ("S25", place, $"finisher_{place}")).ToArray();
        Assert.Equal(inaugural, RefreshMedals());

        // The first Amateur takes the final medal. The next is still a finisher.
        foreach (var place in Enumerable.Range(1, 21))
            Finish(2026, place, $"finisher_{22 - place}", place <= 9 ? "BortzAge" : "PhenoAge");

        var next = Enumerable.Range(1, 10).Select(place => ("S26", place, $"finisher_{22 - place}"));
        var bothSeasons = RefreshMedals();
        Assert.Equal(inaugural.Concat(next), bothSeasons);
        Assert.Equal(bothSeasons, RefreshMedals());
    }

    [Fact]
    public void ProfileKeepsBothTenthPlaceMedalsAfterAnOlderFinishIsBackfilled()
    {
        const string slug = "finisher_10";
        Finish(2026, 10, slug, "BortzAge");
        Assert.Equal([("S26", 10, slug)], RefreshMedals());

        Finish(2025, 10, slug);
        Finish(2027, 11, slug, "BortzAge");
        RefreshMedals();

        var athletes = _factory.Services.GetRequiredService<AthleteDataService>();
        athletes.RefreshBadgesFromDatabase();
        var profile = athletes.GetAthleteSnapshot(slug);
        Assert.NotNull(profile);
        var medals = from badge in profile["Badges"]!.AsArray()
                     let label = badge!["Label"]!.GetValue<string>()
                     where label is "S25" or "S26" or "S27"
                     orderby label
                     select (label, badge!["Place"]!.GetValue<int>());

        Assert.Equal([("S25", 10), ("S26", 10)], medals);
    }

    [Theory]
    [InlineData(2025, "S25", 20)]
    [InlineData(2026, "S26", 10)]
    [InlineData(2030, "S30", 10)]
    public void SparseHistoricalResultsUseRecordedPlacesEvenForAthletesOffTheRoster(int year, string label, int lastMedal)
    {
        Finish(year, lastMedal + 1, "outside");
        Finish(year, 0, "unplaced");
        Finish(year, lastMedal, "last");
        Finish(year, -1, "negative");
        Finish(year, 1, "first");

        Assert.Equal([(label, 1, "first"), (label, lastMedal, "last")], RefreshMedals());
    }

    private void Finish(int year, int place, string slug, string clock = "PhenoAge") => _db.Run(connection =>
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO SeasonFinalResults
                (SeasonId, ClockId, AthleteSlug, Place, AgeDiff, SeasonClosesAtUtc, FinalizedAtUtc)
            VALUES ($year, $clock, $slug, $place, $place - 22.5,
                    ($year + 1) || '-01-16T07:41:50Z', ($year + 1) || '-01-17T00:00:00Z');
            """;
        command.Parameters.AddWithValue("$year", year);
        command.Parameters.AddWithValue("$clock", clock);
        command.Parameters.AddWithValue("$slug", slug);
        command.Parameters.AddWithValue("$place", place);
        command.ExecuteNonQuery();
    });

    private List<(string Label, int Place, string Slug)> RefreshMedals()
    {
        var finishes = ReadFinishes();
        _badges.ComputeAndPersistAwards();
        Assert.Equal(finishes, ReadFinishes());

        return _db.Run(connection =>
        {
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT BadgeLabel, Place, AthleteSlug, LeagueCategory, LeagueValue
                FROM BadgeAwards WHERE BadgeLabel GLOB 'S[0-9][0-9]'
                ORDER BY BadgeLabel, Place;
                """;
            using var reader = command.ExecuteReader();
            var medals = new List<(string, int, string)>();
            while (reader.Read())
            {
                Assert.Equal("Global", reader.GetString(3));
                Assert.True(reader.IsDBNull(4));
                medals.Add((reader.GetString(0), reader.GetInt32(1), reader.GetString(2)));
            }
            return medals;
        });
    }

    private List<string> ReadFinishes() => _db.Run(connection =>
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT json_array(SeasonId, ClockId, AthleteSlug, Place, AgeDiff, SeasonClosesAtUtc, FinalizedAtUtc)
            FROM SeasonFinalResults ORDER BY SeasonId, Place;
            """;
        using var reader = command.ExecuteReader();
        var finishes = new List<string>();
        while (reader.Read()) finishes.Add(reader.GetString(0));
        return finishes;
    });

    public void Dispose()
    {
        try
        {
            _factory.Dispose();
        }
        finally
        {
            _root.Delete(recursive: true);
        }
    }
}
