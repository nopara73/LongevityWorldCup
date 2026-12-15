using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using static LongevityWorldCup.Tests.RedemptionArcTests;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class SeasonFinalizerTests
{
    private static readonly DateTime Close = new(2027, 1, 16, 7, 41, 50, DateTimeKind.Utc);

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
            using var factory = new TestWebApplicationFactory(builder => builder.UseWebRoot(root.FullName));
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
            """);
        var resumed = service.TryFinalizeActiveSeason(Close.AddHours(1));
        Assert.Equal(0, resumed.ComputedResultsCount);
        Assert.Equal(messages, events.GetEvents(EventType.SeasonFinalResult).Select(e => e.Text).Order());
        var repeat = service.TryFinalizeActiveSeason(Close.AddDays(1));
        Assert.True(repeat.AlreadyFinalized);
        Assert.Equal(0, repeat.ComputedResultsCount);
        var announcement = Assert.Single(events.GetEvents(EventType.CustomEvent), e => e.Text.StartsWith("2026 Season Concluded"));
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
