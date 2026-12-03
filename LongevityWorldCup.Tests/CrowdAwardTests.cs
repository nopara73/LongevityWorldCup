using LongevityWorldCup.Website;
using LongevityWorldCup.Website.Business;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class CrowdAwardTests
{
    [Fact]
    public void AProfileWithoutABirthDateCanWinCrowdAgeButOnlyDatedProfilesCanWinAgeGap()
    {
        var root = Directory.CreateTempSubdirectory("lwc-crowd-awards-");
        try
        {
            foreach (var slug in new[] { "dated", "undated" })
            {
                var folder = Directory.CreateDirectory(Path.Combine(root.FullName, "athletes", slug));
                var profile = new { Name = slug, DateOfBirth = slug == "dated" ? new { Year = 1970, Month = 1, Day = 1 } : null };
                File.WriteAllText(Path.Combine(folder.FullName, "athlete.json"), JsonSerializer.Serialize(profile));
                using var portrait = new Image<Rgba32>(12, 12);
                portrait.SaveAsPng(Path.Combine(folder.FullName, slug + ".png"));
            }
            using var factory = new TestWebApplicationFactory(builder => builder.UseWebRoot(root.FullName));
            var athletes = factory.Services.GetRequiredService<AthleteDataService>();
            var badges = factory.Services.GetRequiredService<BadgeDataService>();
            foreach (var (slug, guess) in new[] { ("dated", 42), ("undated", 25) })
            {
                Assert.True(athletes.TryGetProfileImageId(slug, out var imageId));
                Assert.True(athletes.TryAddAgeGuess(slug, imageId, guess));
            }
            badges.ComputeAndPersistAwards();
            var awards = factory.Services.GetRequiredService<DatabaseManager>().Run(connection =>
            {
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT BadgeLabel, AthleteSlug FROM BadgeAwards WHERE Place = 1 AND BadgeLabel LIKE 'Crowd%';";
                using var reader = command.ExecuteReader();
                var winners = new List<(string, string)>();
                while (reader.Read()) winners.Add((reader.GetString(0), reader.GetString(1)));
                return winners;
            });
            Assert.Contains(("Crowd Age – lowest", "undated"), awards);
            Assert.Contains(("Crowd – age gap (chrono−crowd)", "dated"), awards);
            Assert.DoesNotContain(("Crowd – age gap (chrono−crowd)", "undated"), awards);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void RecomputingAwardsAfterMidnightPublishesTheCurrentChronologicalAge()
    {
        var clock = new SummaryClock();
        using var factory = new TestWebApplicationFactory(builder => builder.ConfigureTestServices(
            services => services.AddSingleton<TimeProvider>(clock)));
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        var badges = factory.Services.GetRequiredService<BadgeDataService>();
        badges.ComputeAndPersistAwards();
        var first = athletes.GetAthletesSnapshot().OfType<JsonObject>().First(athlete => athlete["ChronoAge"] is not null);
        var age = first["ChronoAge"]!.GetValue<double>();
        clock.Advance(TimeSpan.FromDays(1));
        badges.ComputeAndPersistAwards();
        var updated = athletes.GetAthleteSnapshot(first["AthleteSlug"]!.GetValue<string>())!;
        Assert.Equal(age + 1 / 365.2425, updated["ChronoAge"]!.GetValue<double>(), 8);
    }

    [Fact]
    public void CrowdAwardsPreserveLowestCrowdAgeBadge()
    {
        using var factory = new TestWebApplicationFactory();
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        var badges = factory.Services.GetRequiredService<BadgeDataService>();
        var database = factory.Services.GetRequiredService<DatabaseManager>();

        Assert.True(athletes.TryGetProfileImageId("ron_lugbill", out var profileImageId));
        Assert.True(athletes.TryAddAgeGuess("ron_lugbill", profileImageId, 40));
        badges.ComputeAndPersistAwards();

        var labels = database.Run(sqlite =>
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = "SELECT DISTINCT BadgeLabel FROM BadgeAwards WHERE BadgeLabel LIKE 'Crowd%';";
            using var reader = command.ExecuteReader();
            var result = new List<string>();
            while (reader.Read())
                result.Add(reader.GetString(0));
            return result;
        });

        Assert.Contains("Crowd – most guessed", labels);
        Assert.Contains("Crowd Age – lowest", labels);
    }
}
