using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using static LongevityWorldCup.Tests.RedemptionArcTests;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class SeasonFinalizerTests
{
    private static readonly DateTime Close = new(2027, 1, 16, 7, 41, 50, DateTimeKind.Utc);

    [Fact]
    public void CompletingAnExistingDrawAfterCloseCannotChangeThePodiumOnRestart()
    {
        var root = Directory.CreateTempSubdirectory("lwc-season-restart-");
        try
        {
            var athletes = root.CreateSubdirectory("athletes");
            var winner = athletes.CreateSubdirectory("winner");
            var challenger = athletes.CreateSubdirectory("challenger");
            var partial = Panel("2026-12-31", 0);
            partial.Remove("CystatinCMgL");
            File.WriteAllText(Path.Combine(challenger.FullName, "athlete.json"), Athlete("challenger", partial).ToJsonString());
            var winnerPath = Path.Combine(winner.FullName, "athlete.json");
            File.WriteAllText(winnerPath, Athlete("winner", Panel("2026-06-01", 2)).ToJsonString());
            using (var original = StartAt(root, Close.AddDays(-2)))
                Assert.Empty(original.Services.GetRequiredService<SeasonFinalizerService>().ReadFinalResults(2026));

            // Only the December draw counts toward this season's Pro score.
            var improved = Athlete("winner", Panel("2026-06-01", 2), Panel("2026-12-31", 1), Panel("2027-01-01", 0.5));
            File.WriteAllText(winnerPath, improved.ToJsonString());
            using (var updated = StartAt(root, Close.AddSeconds(-1)))
                Assert.Empty(updated.Services.GetRequiredService<EventDataService>().GetEvents(EventType.SeasonFinalResult));

            // The same test date was already accepted. The final missing marker
            // upgrades this athlete to Pro, but only after the season has ended.
            File.WriteAllText(Path.Combine(challenger.FullName, "athlete.json"),
                Athlete("challenger", Panel("2026-12-31", 0)).ToJsonString());
            using var restarted = StartAt(root, Close);
            var services = restarted.Services;
            Assert.Equal(1, services.GetRequiredService<AthleteDataService>()
                .GetAthleteSnapshot("challenger")!["CurrentPlacement"]!.GetValue<int>());
            var finalizer = services.GetRequiredService<SeasonFinalizerService>();
            Assert.Equal(2, finalizer.TryFinalizeActiveSeason(Close.AddMinutes(9)).ComputedResultsCount);
            var rows = finalizer.ReadFinalResults(2026);
            Assert.Equal(["winner", "challenger"], rows.Select(row => row.AthleteSlug));
            Assert.Equal(["BortzAge", "PhenoAge"], rows.Select(row => row.ClockId));
            var eligible = PhenoStatsCalculator.Compute(improved, Close, bortzSeasonYear: 2026);
            Assert.Equal(Math.Round(eligible.BortzAgeReduction!.Value, 2), rows[0].AgeDiff);
            Assert.True(finalizer.TryFinalizeActiveSeason(Close.AddHours(1)).AlreadyFinalized);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static TestWebApplicationFactory StartAt(DirectoryInfo root, DateTime now) => new(builder =>
    {
        builder.UseWebRoot(root.FullName);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<DatabaseManager>();
            services.AddSingleton(_ => new DatabaseManager(dbPath: Path.Combine(root.FullName, "season.db")));
            services.AddSingleton<TimeProvider>(new FixedTime(now));
        });
    });

    private sealed class FixedTime(DateTime utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utcNow);
    }

    [Fact]
    public void UltimateUsesSeasonalBortzAndAllTimePhenoWithTheExistingTieBreaks()
    {
        var eligible = Athlete("eligible", Panel("2026-12-31", 1));
        var expected = PhenoStatsCalculator.Compute(eligible, Close).BortzAgeReduction!.Value;
        var old = Athlete("old", Panel("2025-12-31", 0));
        var expectedPheno = PhenoStatsCalculator.Compute(old, Close).AgeReduction!.Value;
        var early = Close.AddDays(-1);
        var rows = SeasonFinalizerService.BuildRows(
            [
                (old, early),
                (Athlete("b", Panel("2026-12-31", 1)), early),
                (Athlete("a", Panel("2025-12-31", 0), Panel("2026-12-31", 1), Panel("2027-01-01", 0)), early),
                (Athlete("late", Panel("2026-12-30", 0)), early),
                (Athlete("new", Panel("2026-11-11", 0)), Close.AddHours(1)),
                (Athlete("missing", Panel("invalid", 0)), early)
            ],
            [new EventItem("late", EventType.TestResultAccepted, "slug[late] date[2026-12-30]", Close.AddMinutes(1), 5, true)]);

        Assert.Equal(["a", "b", "old"], rows.Select(row => row.AthleteSlug));
        Assert.Equal([1, 2, 3], rows.Select(row => row.Place));
        Assert.Equal(["BortzAge", "BortzAge", "PhenoAge"], rows.Select(row => row.ClockId));
        Assert.Equal(Math.Round(expected, 2), rows[0].AgeDiff);
        Assert.Equal(Math.Round(expectedPheno, 2), rows[2].AgeDiff);
    }

    [Fact]
    public void CloseWaitsForTheDeadlineAndKeepsLastYearsResults()
    {
        var root = Directory.CreateTempSubdirectory("lwc-season-close-");
        try
        {
            // Both clocks share the same season badge cutoff.
            for (var i = 0; i < 21; i++)
            {
                var slug = $"finisher_{i:00}";
                var folder = Directory.CreateDirectory(Path.Combine(root.FullName, "athletes", slug));
                var panel = Panel("2026-12-31", 0);
                if (i >= 2) panel.Remove("CystatinCMgL");
                File.WriteAllText(Path.Combine(folder.FullName, "athlete.json"), Athlete(slug, panel).ToJsonString());
            }
            // An installation first started after close must still be able to
            // reconstruct the season from historical join and acceptance dates.
            using var factory = StartAt(root, Close.AddMinutes(1));
            VerifyClose(factory);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static void VerifyClose(TestWebApplicationFactory factory)
    {
        var service = factory.Services.GetRequiredService<SeasonFinalizerService>();
        var db = factory.Services.GetRequiredService<DatabaseManager>();
        var events = factory.Services.GetRequiredService<EventDataService>();
        int Count(string query) => db.Run(connection =>
        {
            using var command = connection.CreateCommand();
            command.CommandText = query;
            return Convert.ToInt32(command.ExecuteScalar());
        });

        void Run(string sql) => db.Run(connection =>
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        });

        Run("""
            INSERT INTO SeasonFinalResults VALUES
                (2025, 'PhenoAge', 'previous', 1, -22.1, '2026-01-16T07:41:50Z', '2026-01-16T07:41:50Z');
            UPDATE Athletes SET JoinedAt = '2026-02-01T00:00:00Z';
            """);

        var pending = service.TryFinalizeActiveSeason(Close.AddTicks(-1));
        Assert.False(pending.IsDue);
        Assert.Equal(2026, pending.SeasonId);
        Assert.Equal(0, Count("SELECT COUNT(*) FROM SeasonFinalResults WHERE SeasonId=2026"));

        var result = service.TryFinalizeActiveSeason(Close);
        Assert.True(result.IsDue);
        Assert.False(result.AlreadyFinalized);
        Assert.Equal(21, result.ComputedResultsCount);
        Assert.Equal(result.ComputedResultsCount, Count("SELECT COUNT(DISTINCT Place) FROM SeasonFinalResults WHERE SeasonId=2026"));
        Assert.Equal(result.ComputedResultsCount, events.GetEvents(EventType.SeasonFinalResult)
            .Count(e => e.Text.Contains("season[2026]") && e.OccurredAtUtc == Close));
        Assert.Equal(1, Count("SELECT COUNT(*) FROM SeasonFinalResults WHERE SeasonId=2025 AND AthleteSlug='previous' AND AgeDiff=-22.1"));
        var messages = events.GetEvents(EventType.SeasonFinalResult).Select(e => e.Text).Order().ToArray();
        Assert.Contains(messages, text => text.Contains("clock[BortzAge]"));
        Assert.Contains(messages, text => text.Contains("clock[PhenoAge]"));
        Assert.Equal(1, Count("""
            SELECT COUNT(*) FROM Events WHERE Text LIKE '2026 Season Concluded%'
                AND VisibleOnWebsite=1 AND SlackProcessed=1 AND XProcessed=1 AND ThreadsProcessed=1 AND FacebookProcessed=1
            """));

        // Simulate a restart after the standings committed but before either event write.
        Run("""
            DELETE FROM Events WHERE Type=7 OR Text LIKE '2026 Season Concluded%';
            UPDATE Athletes SET JoinedAt='2027-01-17T00:00:00Z';
            CREATE TRIGGER FailSeasonAnnouncement BEFORE INSERT ON Events
                WHEN NEW.Text LIKE '2026 Season Concluded%'
                BEGIN SELECT RAISE(ABORT, 'Interrupted season announcement'); END;
            """);
        events.ReloadIntoCache();
        Assert.Throws<SqliteException>(() => service.TryFinalizeActiveSeason(Close.AddMinutes(1)));
        Assert.Empty(events.GetEvents(EventType.SeasonFinalResult));
        Assert.DoesNotContain(events.PublicFeed.Items, e => e.Type == EventType.SeasonFinalResult);
        Assert.False(events.HasCustomEventWithTitle("2026 Season Concluded"));
        Run("DROP TRIGGER FailSeasonAnnouncement;");

        var resumed = service.TryFinalizeActiveSeason(Close.AddMinutes(1));
        Assert.Equal(0, resumed.ComputedResultsCount);
        Assert.Equal(messages, events.GetEvents(EventType.SeasonFinalResult).Select(e => e.Text).Order());
        Assert.Equal(messages, events.PublicFeed.Items.Where(e => e.Type == EventType.SeasonFinalResult).Select(e => e.Text).Order());
        var repeat = service.TryFinalizeActiveSeason(Close.AddDays(1));
        Assert.True(repeat.AlreadyFinalized);
        Assert.Equal(0, repeat.ComputedResultsCount);
        var announcement = Assert.Single(events.GetEvents(EventType.CustomEvent), e => e.Text.StartsWith("2026 Season Concluded"));
        Assert.Contains(announcement, events.PublicFeed.Items);
        Assert.Equal(0, Count("""
            SELECT COUNT(*) FROM SocialDeliveries d JOIN Events e ON d.EventId=e.Id
            WHERE e.Text LIKE '2026 Season Concluded%' AND d.Status <> 'skipped'
            """));
        Assert.Contains("1. [bold](finisher_00)", announcement.Text);
        Assert.Contains("3. [bold](finisher_02)", announcement.Text);
        Assert.DoesNotContain("finisher_03", announcement.Text);
        // Compare the same 21 places across seasons, including a future one.
        Run("""
            INSERT INTO SeasonFinalResults
                SELECT 2025, 'PhenoAge', AthleteSlug, Place, AgeDiff, '2026-01-16T07:41:50Z', '2026-01-16T07:41:50Z'
                FROM SeasonFinalResults WHERE SeasonId=2026 AND Place>1;
            INSERT INTO SeasonFinalResults
                SELECT 2027, ClockId, AthleteSlug, Place, AgeDiff, '2028-01-16T07:41:50Z', '2028-01-16T07:41:50Z'
                FROM SeasonFinalResults WHERE SeasonId=2026;
            """);
        factory.Services.GetRequiredService<BadgeDataService>().ComputeAndPersistAwards();
        Assert.Equal(20, Count("SELECT COUNT(*) FROM BadgeAwards WHERE BadgeLabel='S25'"));
        Assert.Equal(1, Count("SELECT COUNT(*) FROM BadgeAwards WHERE BadgeLabel='S25' AND AthleteSlug='previous'"));
        Assert.Equal(1, Count("SELECT COUNT(*) FROM BadgeAwards WHERE BadgeLabel='S25' AND Place=20 AND AthleteSlug='finisher_19'"));
        Assert.Equal(10, Count("SELECT COUNT(*) FROM BadgeAwards WHERE BadgeLabel='S26'"));
        Assert.Equal(1, Count("SELECT COUNT(*) FROM BadgeAwards WHERE BadgeLabel='S26' AND Place=10 AND AthleteSlug='finisher_09'"));
        Assert.Equal(10, Count("SELECT COUNT(*) FROM BadgeAwards WHERE BadgeLabel='S27'"));
        Assert.Equal(0, Count("SELECT COUNT(*) FROM BadgeAwards WHERE BadgeLabel IN ('S26','S27') AND Place>10"));
        Assert.Equal(21, Count("SELECT COUNT(*) FROM SeasonFinalResults WHERE SeasonId=2026"));
    }
}
