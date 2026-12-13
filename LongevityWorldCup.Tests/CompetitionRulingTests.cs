using LongevityWorldCup.Website.Business;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class CompetitionRulingTests
{
    [Fact]
    public void BothResultsAreVoidedTogetherWithoutLosingHistoryOrAnnouncingTheRedistribution()
    {
        var root = Directory.CreateTempSubdirectory("lwc-ruling-");
        TestWebApplicationFactory Open(bool beforeRuling = false) => new(builder =>
        {
            builder.UseSetting("EnableStartupBadgeRefresh", "true");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<DatabaseManager>();
                services.AddSingleton(_ => new DatabaseManager(dbPath: Path.Combine(root.FullName, "competition.db")));
                if (beforeRuling) services.RemoveAll<CompetitionRuling>();
            });
        });

        var ruling = CompetitionRuling.MacLeod;
        var disqualified = ruling.Disqualified.Select(person => person.Slug).ToHashSet();
        try
        {
            string[] remaining;
            HashSet<string> original;
            string? recordedRestorations = null;
            using (var before = Open(beforeRuling: true))
            {
                var rows = Standings(before);
                Assert.True(disqualified.IsSubsetOf(rows));
                remaining = rows.Where(slug => !disqualified.Contains(slug)).ToArray();
                original = Events(before).Select(item => item.Id).ToHashSet();
                Assert.Equal(2, Count(before, "(SELECT DISTINCT AthleteSlug FROM BadgeAwards WHERE AthleteSlug IN ('connor_macleod','duncan_macleod'))"));
            }

            // The same database must remain quiet on subsequent restarts, including after
            // the ordinary form-submission deduplication window has elapsed.
            for (var restart = 0; restart < 2; restart++)
            {
                using var after = Open();
                Assert.Equal(remaining, Standings(after));
                var athletes = after.Services.GetRequiredService<AthleteDataService>();
                foreach (var person in ruling.Disqualified)
                {
                    Assert.Null(athletes.GetAthleteSnapshot(person.Slug));
                    Assert.False(athletes.TryGetBiologicalAgeLeaderboardEntry(person.Slug, "pheno", out _));
                    Assert.False(athletes.TryGetBiologicalAgeLeaderboardEntry(person.Slug, "bortz", out _));
                    var archive = athletes.GetArchivedProfile(person.Slug)!;
                    Assert.Equal(person.Deceased, archive["Disqualification"]!["Deceased"]!.GetValue<bool>());
                    Assert.NotEmpty(archive["Proofs"]!.AsArray());
                }

                Assert.Equal(0, Count(after, "BadgeAwards WHERE AthleteSlug IN ('connor_macleod','duncan_macleod')"));
                Assert.Equal(0, Count(after, "Athletes WHERE Key IN ('connor_macleod','duncan_macleod') AND CurrentPlacement IS NOT NULL"));
                Assert.Equal(3, Count(after, "Athletes WHERE CurrentPlacement BETWEEN 1 AND 3"));
                Assert.Equal(2, Count(after, """
                    Events WHERE Type=1 AND Text IN ('slug[connor_macleod]', 'slug[duncan_macleod]')
                        AND VisibleOnWebsite=1 AND XProcessed=1 AND XSkipReason='Disqualified'
                    """));
                Assert.Equal(0, Count(after, """
                    Events WHERE XSkipReason='Disqualified'
                        AND Text NOT LIKE 'slug[connor_macleod]%' AND Text NOT LIKE 'slug[duncan_macleod]%'
                    """));
                var events = Events(after);
                Assert.True(original.IsSubsetOf(events.Select(item => item.Id)));
                var decision = Assert.Single(events, item => !original.Contains(item.Id));
                Assert.Equal(EventType.CustomEvent, decision.Type);
                Assert.Equal(ruling.Id.ToString("N"), decision.Id);
                Assert.Contains(ruling.Evidence, decision.Text);
                Assert.Contains(ruling.Permalink, decision.Text);
                var published = decision.ToJson();
                Assert.EndsWith(CompetitionRuling.Amendment, published["Artwork"]!["LinkUrl"]!.GetValue<string>());
                var changes = published["Restorations"]!.AsArray();
                recordedRestorations ??= changes.ToJsonString();
                Assert.Equal(recordedRestorations, changes.ToJsonString());
                Assert.DoesNotContain(changes, row => disqualified.Contains(row!["AthleteSlug"]!.GetValue<string>()));
                var winner = Assert.Single(changes, row => row!["Rank"]?.GetValue<int>() == 1)!;
                Assert.Equal(remaining[0], winner["AthleteSlug"]!.GetValue<string>());
                var winnerGold = winner["Badges"]!.AsArray().Where(b =>
                    b!["BadgeLabel"]!.GetValue<string>() == "Age reduction" && b["Place"]!.GetValue<int>() == 1)
                    .Select(b => b!["LeagueCategory"]!.GetValue<string>()).Order().ToArray();
                Assert.Equal(new[] { "Division", "Global" }, winnerGold);
                var pheno = Assert.Single(changes, row => row!["PhenoRank"]?.GetValue<int>() == 1);
                Assert.Equal(athletes.GetBiologicalAgeLeaderboard("pheno")[0].Slug, pheno!["AthleteSlug"]!.GetValue<string>());
                Assert.Equal(1, Count(after, $"Events WHERE Id='{decision.Id}' AND SlackProcessed=1 AND XProcessed=1 AND FacebookProcessed=1 AND ThreadsProcessed=1"));
                Assert.Equal(7, Count(after, $"SocialDeliveries WHERE EventId='{decision.Id}' AND Status='skipped'"));
            }
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static string[] Standings(TestWebApplicationFactory app) =>
        app.Services.GetRequiredService<LeaderboardFactsService>().GetLeaderboardSnapshot().Rows.Select(row => row.Slug).ToArray();

    private static IReadOnlyList<EventItem> Events(TestWebApplicationFactory app) =>
        app.Services.GetRequiredService<EventDataService>().GetEvents(visibleOnWebsite: true);

    private static long Count(TestWebApplicationFactory app, string query) =>
        app.Services.GetRequiredService<DatabaseManager>().Run(database =>
        {
            using var command = database.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM " + query;
            return (long)command.ExecuteScalar()!;
        });
}
