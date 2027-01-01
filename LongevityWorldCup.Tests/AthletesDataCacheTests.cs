using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LongevityWorldCup.Tests;

[Collection(HttpTestCollections.ReadOnly)]
public sealed class AthletesDataCacheTests(TestWebApplicationFactory sharedFactory)
{
    [Theory]
    [InlineData("/api/data/athletes")]
    [InlineData("/api/data/archived-athletes")]
    public async Task AthletesEndpoint_ReturnsETagAndHonorsConditionalGet(string path)
    {
        using var client = sharedFactory.CreateClient();

        using var firstResponse = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
        Assert.NotNull(firstResponse.Headers.ETag);
        Assert.True(firstResponse.Headers.ETag!.IsWeak);
        Assert.True(firstResponse.Headers.CacheControl?.Public);
        Assert.Equal(TimeSpan.FromSeconds(60), firstResponse.Headers.CacheControl?.MaxAge);
        Assert.True(firstResponse.Headers.CacheControl?.MustRevalidate);

        var firstBody = await firstResponse.Content.ReadAsByteArrayAsync();
        Assert.Equal("application/json", firstResponse.Content.Headers.ContentType?.MediaType);
        Assert.Equal(PublicGetCacheHeaders.BuildWeakContentETag(firstBody), firstResponse.Headers.ETag.ToString());
        Assert.IsType<JsonArray>(JsonNode.Parse(firstBody));

        using var conditionalRequest = new HttpRequestMessage(HttpMethod.Get, path);
        conditionalRequest.Headers.IfNoneMatch.Add(firstResponse.Headers.ETag);

        using var secondResponse = await client.SendAsync(conditionalRequest);

        Assert.Equal(HttpStatusCode.NotModified, secondResponse.StatusCode);
        Assert.NotNull(secondResponse.Headers.ETag);
        Assert.Equal(firstResponse.Headers.ETag.Tag, secondResponse.Headers.ETag!.Tag);
        Assert.Equal(firstResponse.Headers.ETag.IsWeak, secondResponse.Headers.ETag.IsWeak);
        Assert.Equal("", await secondResponse.Content.ReadAsStringAsync());
    }
}

public sealed class AthletePublicationTests
{
    [Fact]
    public void LegacyDrawPublishesTheRankedDayInIsoFormatForHydration()
    {
        var root = Directory.CreateTempSubdirectory("lwc-ranked-day-");
        try
        {
            var day = new DateTime(2026, 2, 1);
            var athlete = RedemptionArcTests.Athlete("legacy", RedemptionArcTests.Panel(day.ToLongDateString(), 0));
            var folder = root.CreateSubdirectory("athletes/legacy");
            File.WriteAllText(Path.Combine(folder.FullName, "athlete.json"), athlete.ToJsonString());
            using var factory = new TestWebApplicationFactory(builder => builder.UseWebRoot(root.FullName));
            var athletes = factory.Services.GetRequiredService<AthleteDataService>();

            var ranked = Assert.Single(athletes.GetPublicLeaderboard().Athletes);
            Assert.Equal(day, ranked.Stats.BortzRankResult?.DateUtc);
            // Both charts use the age at this draw and the original inputs.
            var comparison = JsonSerializer.SerializeToElement(athletes.GetPlayComparison("legacy"));
            var peers = comparison.GetProperty("peers");
            Assert.Equal(2, peers.GetArrayLength());
            Assert.All(peers.EnumerateArray(), peer =>
                Assert.Equal(ranked.Stats.BortzRankResult!.ChronologicalAge, peer.GetProperty("age").GetDouble()));
            Assert.Equal(ranked.Stats.BestCrpMgL, peers[0].GetProperty("pheno")[4].GetDouble());
            Assert.Equal(ranked.Stats.LowestBortzCells.MonocytePc, peers[1].GetProperty("bortz")[13].GetDouble());
            Assert.Equal(ranked.Stats.LowestBortzCells.NeutrophilPc, peers[1].GetProperty("bortz")[14].GetDouble());

            var published = JsonNode.Parse(athletes.GetAthletesJson().Content);
            Assert.Equal("2026-02-01", published![0]!["Biomarkers"]![0]!["Date"]!.GetValue<string>());
            Assert.Equal(athletes.GetAthletesJson().ETag, athletes.GetSelectedAthlete("legacy", null).ETag);
            var original = athletes.GetAthleteSnapshot("legacy");
            Assert.Equal(day.ToLongDateString(), original!["Biomarkers"]![0]!["Date"]!.GetValue<string>());
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void SelectedProfileRequiresUniqueIdentifiersAfterEveryRosterChange()
    {
        var root = Directory.CreateTempSubdirectory("lwc-selected-");
        try
        {
            foreach (var slug in new[] { "one", "two" })
            {
                var folder = root.CreateSubdirectory($"athletes/{slug}");
                File.WriteAllText(Path.Combine(folder.FullName, "athlete.json"), RedemptionArcTests.Athlete(slug).ToJsonString());
            }
            using var factory = new TestWebApplicationFactory(builder => builder.UseWebRoot(root.FullName));
            var athletes = factory.Services.GetRequiredService<AthleteDataService>();
            athletes.UpdateAthletesJsonInPlace(row => row["ProfileImageId"] = "photo-" + row["AthleteSlug"]!.GetValue<string>());

            var first = athletes.GetSelectedAthlete("one", null);
            Assert.Equal("one", JsonNode.Parse(first.Content)![0]!["AthleteSlug"]!.GetValue<string>());
            Assert.Same(first, athletes.GetSelectedAthlete(null, "photo-one"));
            IAthleteSnapshotProvider roster = athletes;
            var before = roster.GetActiveIdentities();

            void ChangeOther(string name, string portrait) => athletes.UpdateAthletesJsonInPlace(row =>
            {
                if (row["AthleteSlug"]!.GetValue<string>() != "two") return;
                row["Name"] = name;
                row["ProfileImageId"] = portrait;
                row["Disqualification"] = new JsonObject();
            });

            ChangeOther("two", "photo-one");
            Assert.Empty(JsonNode.Parse(athletes.GetSelectedAthlete(null, "photo-one").Content)!.AsArray());
            Assert.Equal(first.ETag, athletes.GetSelectedAthlete("one", null).ETag);

            ChangeOther("one", "photo-two");
            Assert.Equal("two", before.Single(a => a.Slug == "two").Name);
            Assert.Equal("one", roster.GetActiveIdentities().Single(a => a.Slug == "two").Name);
            Assert.Empty(JsonNode.Parse(athletes.GetSelectedAthlete("one", null).Content)!.AsArray());
            Assert.Empty(JsonNode.Parse(athletes.GetSelectedAthlete(null, "photo-one").Content)!.AsArray());
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task RenderedRowsTrackTheRosterAndKeepNamesLiteralAcrossRequests()
    {
        using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateClient();
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        var slug = FlagLeaderboard.Build(athletes.GetPublicLeaderboard().Athletes, "ultimate")[0].Athletes[0].Slug;
        const string route = "/leaderboard";
        const string name = "Alex {{REQUEST_COUNTRY_CODE}} {{ASSET_MOTION_JS}} & Co";
        const string rendered = ">Alex {{REQUEST_COUNTRY_CODE}} {{ASSET_MOTION_JS}} &amp; Co</";
        Assert.DoesNotContain(rendered, await client.GetStringAsync(route));

        void Rename(string value) => athletes.UpdateAthletesJsonInPlace(row =>
        {
            if (row["AthleteSlug"]?.GetValue<string>() == slug) row["DisplayName"] = value;
        });

        Rename(name);
        client.DefaultRequestHeaders.Add("CF-IPCountry", "HU");
        Assert.Contains(rendered, await client.GetStringAsync(route));
        var flags = await client.GetStringAsync(route + "?group=flags");
        Assert.Contains("data-athlete-name=\"Alex {{REQUEST_COUNTRY_CODE}} {{ASSET_MOTION_JS}} &amp; Co\"", flags);
        var profile = await client.GetStringAsync("/athlete/" + slug.Replace('_', '-'));
        Assert.Contains(rendered, profile);
        Assert.DoesNotContain("Alex {{REQUEST_COUNTRY_CODE}} /js/motion.js", profile);
        Assert.DoesNotContain(rendered, await client.GetStringAsync(route + "?search=Alex"));
        Assert.Contains(rendered, await client.GetStringAsync(route));

        Rename("Alex after review");
        var refreshed = await client.GetStringAsync(route);
        Assert.DoesNotContain(rendered, refreshed);
        Assert.Contains(">Alex after review</", refreshed);
    }

    [Fact]
    public void UnrelatedAndRolledBackWritesLeaveThePublishedLeaderboardIntact()
    {
        using var factory = new TestWebApplicationFactory();
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        var database = factory.Services.GetRequiredService<DatabaseManager>();
        var today = DateTime.UtcNow.Date;
        athletes.OnDatabaseChanged();
        var field = athletes.GetPublicLeaderboard(today);
        var body = athletes.GetAthletesJson();

        database.Run(connection =>
        {
            using var write = connection.CreateCommand();
            write.CommandText = """
                CREATE TABLE Visits AS SELECT 1 AS Count;
                BEGIN;
                UPDATE Athletes SET Placements='[7]';
                ROLLBACK;
                """;
            write.ExecuteNonQuery();
        });

        athletes.OnDatabaseChanged();
        Assert.Same(field, athletes.GetPublicLeaderboard(today));
        Assert.Same(body, athletes.GetAthletesJson());

        // A second connection must be able to change the field, including by
        // deleting the last row of a table without a WHERE clause.
        var slug = field.Athletes[0].Row.Slug;
        using var writer = new SqliteConnection($"Data Source={database.DbPath};Pooling=False");
        writer.Open();
        using var command = writer.CreateCommand();
        command.Parameters.AddWithValue("@slug", slug);
        command.CommandText = """
            INSERT INTO BadgeAwards(BadgeLabel, LeagueCategory, AthleteSlug, UpdatedAt)
            VALUES ('Age reduction', 'Global', @slug, datetime('now'));
            """;
        command.ExecuteNonQuery();
        athletes.OnDatabaseChanged();
        Assert.Single(athletes.GetAthleteSnapshot(slug)!["Badges"]!.AsArray());

        command.CommandText = "DELETE FROM BadgeAwards;";
        command.ExecuteNonQuery();
        athletes.OnDatabaseChanged();
        Assert.Empty(athletes.GetAthleteSnapshot(slug)!["Badges"]!.AsArray());
        Assert.Equal(body.ETag, athletes.GetAthletesJson().ETag);
    }

    [Fact]
    public void PublishedVoteDoesNotHideAnInterveningRosterWrite()
    {
        using var factory = new TestWebApplicationFactory();
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        var database = factory.Services.GetRequiredService<DatabaseManager>();
        // Deliver notifications explicitly so both writes precede the second refresh.
        database.DatabaseChanged -= athletes.OnDatabaseChanged;
        athletes.OnDatabaseChanged();
        var subject = athletes.GetPublicLeaderboard().Athletes.First(a => a.Source["ProfileImageId"] is not null);
        var slug = subject.Row.Slug;
        var imageId = subject.Source["ProfileImageId"]!.GetValue<string>();

        Assert.True(athletes.TryAddAgeGuess(slug, imageId, 40));
        var afterVote = athletes.GetPublicLeaderboard();
        athletes.OnDatabaseChanged();
        Assert.Same(afterVote, athletes.GetPublicLeaderboard());

        database.Run(connection =>
        {
            using var write = connection.CreateCommand();
            write.CommandText = "UPDATE Athletes SET Placements='[7]' WHERE Key=@slug";
            write.Parameters.AddWithValue("@slug", slug);
            write.ExecuteNonQuery();
        });
        Assert.True(athletes.TryAddAgeGuess(slug, imageId, 56));
        athletes.OnDatabaseChanged();
        var updated = athletes.GetAthleteSnapshot(slug)!;
        Assert.Equal(7, updated["Placements"]![0]!.GetValue<int>());
        Assert.Equal(48d, updated["CrowdAge"]!.GetValue<double>());
        Assert.Equal(2, updated["CrowdCount"]!.GetValue<int>());
    }

    [Fact]
    public void CrowdAgeAnnouncementsHaveTheCurrentAgeBeforeTheFirstBadgeRefresh()
    {
        var clock = new RosterClock();
        using var factory = FactoryAt(clock);
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        var slack = factory.Services.GetRequiredService<SlackEventService>();
        var athlete = athletes.GetPublicLeaderboard(clock.Now.UtcDateTime).Athletes.First(a => a.Stats.ChronoAge.HasValue);
        var raw = FormattableString.Invariant(
            $"slug[{athlete.Row.Slug}] place[1] crowdAge[{athlete.Stats.ChronoAge:0.00}] crowdCount[100]");

        var message = slack.BuildMessage(EventType.CrowdAgeTop10Change, raw);

        Assert.EndsWith("(same as actual age).", message);
    }

    [Fact]
    public void NewcomersExpireWithinTheDayEvenWithoutAnotherCompetitionWrite()
    {
        var clock = new RosterClock();
        using var factory = FactoryAt(clock);
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        var database = factory.Services.GetRequiredService<DatabaseManager>();
        var slug = athletes.GetActiveAthleteSlugs().First();
        database.Run(connection =>
        {
            using var update = connection.CreateCommand();
            update.CommandText = "UPDATE Athletes SET JoinedAt=@joined WHERE Key=@slug;";
            update.Parameters.AddWithValue("@joined", clock.Now.AddDays(-30).UtcDateTime.ToString("O"));
            update.Parameters.AddWithValue("@slug", slug);
            update.ExecuteNonQuery();
        });

        athletes.OnDatabaseChanged();
        Assert.True(athletes.GetAthleteSnapshot(slug)!["IsNew"]!.GetValue<bool>());
        clock.Now = clock.Now.AddSeconds(1);
        athletes.OnDatabaseChanged();
        Assert.False(athletes.GetAthleteSnapshot(slug)!["IsNew"]!.GetValue<bool>());
        var field = athletes.GetPublicLeaderboard(clock.Now.UtcDateTime);

        clock.Now = clock.Now.AddDays(1);
        athletes.OnDatabaseChanged();
        Assert.NotSame(field, athletes.GetPublicLeaderboard(field.AsOf));
    }

    private static TestWebApplicationFactory FactoryAt(TimeProvider clock) =>
        new(builder => builder.ConfigureTestServices(services => services.AddSingleton(clock)));

    private sealed class RosterClock : TimeProvider
    {
        internal DateTimeOffset Now { get; set; } = new(2026, 8, 1, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task ConcurrentReadersShareTheFieldUntilTheUtcDateOrRosterChanges()
    {
        var clock = new RosterClock { Now = new(2026, 12, 31, 23, 59, 59, TimeSpan.Zero) };
        using var factory = FactoryAt(clock);
        var source = factory.Services.GetRequiredService<IAthleteSnapshotProvider>();
        var day = clock.Now.UtcDateTime.Date;
        var reads = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(hour => Task.Run(() => source.GetPublicLeaderboard(day.AddHours(hour)))));
        Assert.All(reads, field => Assert.Same(reads[0], field));

        var first = reads[0].Athletes.First(a => a.Stats.ChronoAge.HasValue);
        Assert.Same(reads[0], source.GetPublicLeaderboard());
        var midnight = day.AddDays(1);
        Assert.Equal(midnight, source.GetPublicLeaderboard(midnight).AsOf);

        // An outstanding startup write can reach the watcher after the fake clock
        // jumps. Complete that refresh before comparing references on the new day.
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        clock.Now = clock.Now.AddSeconds(1);
        athletes.OnDatabaseChanged();
        var tomorrow = source.GetPublicLeaderboard();
        Assert.Equal(midnight, tomorrow.AsOf);
        var (tag, published) = source.GetLeaderboardIfChanged(tomorrow.AsOf, null);
        Assert.Same(tomorrow, published);
        Assert.Null(source.GetLeaderboardIfChanged(tomorrow.AsOf, tag).Board);
        var next = tomorrow.Athletes.Single(a => a.Row.Slug == first.Row.Slug);
        Assert.True(next.Stats.ChronoAge > first.Stats.ChronoAge);
        var directory = tomorrow.Standings.SocialDirectory;
        var social = directory.Athletes.Single(row => row.Slug == first.Row.Slug);
        Assert.Equal(next.Row.Rank, social.CurrentRank);
        Assert.Equal(Math.Round(next.Stats.ChronoAge!.Value, 2), social.ChronoAge);
        var images = factory.Services.GetRequiredService<AthleteOgImageService>();
        Assert.True(images.TryGetCurrentPayload(tomorrow, next.Row.Slug, null, out var originalCard));

        Assert.Same(directory, athletes.GetSocialDirectory());
        Assert.Same(directory.Athletes, athletes.GetAthletesForX());
        var profiles = athletes.GetPublicProfileDirectory();
        Assert.Same(profiles, athletes.GetPublicProfileDirectory());
        athletes.UpdateAthletesJsonInPlace(row =>
        {
            if (row["AthleteSlug"]?.GetValue<string>() != first.Row.Slug) return;
            row["DisplayName"] = "Updated name";
            row["Flag"] = "Revised Flag";
        });
        var revised = source.GetPublicLeaderboard();
        var updated = athletes.GetPublicProfileDirectory();
        Assert.Equal("/flag/revised-flag", updated.Flags["revised-flag"].Path);
        Assert.DoesNotContain("revised-flag", profiles.Flags.Keys);
        Assert.Equal("Updated name", updated.Links.Single(p => p.Slug == first.Row.Slug).DisplayName);
        Assert.NotEqual("Updated name", profiles.Links.Single(p => p.Slug == first.Row.Slug).DisplayName);
        Assert.Same(revised, source.GetLeaderboardIfChanged(tomorrow.AsOf, tag).Board);
        Assert.Equal("Updated name", revised.Athletes.Single(a => a.Row.Slug == first.Row.Slug).Row.DisplayName);
        Assert.NotEqual("Updated name", next.Source["DisplayName"]?.GetValue<string>());
        Assert.Equal("Updated name", revised.Standings.SocialDirectory.DisplayName(first.Row.Slug));
        Assert.NotEqual("Updated name", social.Name);
        Assert.True(images.TryGetCurrentPayload(revised, next.Row.Slug, null, out var updatedCard));
        Assert.Equal("Updated name", updatedCard.Name);
        Assert.NotEqual(originalCard.Signature, updatedCard.Signature);
        Assert.True(images.TryGetCurrentPayload(tomorrow, next.Row.Slug, null, out var earlierCard));
        Assert.Equal(originalCard, earlierCard);
    }

    [Fact]
    public async Task MonthlyPlacementsRefreshTheApiAndStandingsWithoutChangingEarlierReads()
    {
        using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateClient();
        var athletes = factory.Services.GetRequiredService<AthleteDataService>();
        var standings = factory.Services.GetRequiredService<PublicStandingsService>();
        var previous = standings.Get();
        Assert.All(previous.Rows, row => Assert.Null(row.LastMonthRank));
        using var initial = await client.GetAsync("/api/data/athletes");
        var original = await initial.Content.ReadAsByteArrayAsync();

        await athletes.RecordPlacementsAsync(PlacementPeriod.Monthly, CancellationToken.None);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/data/athletes");
        request.Headers.IfNoneMatch.Add(initial.Headers.ETag!);
        using var updated = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.NotEqual(initial.Headers.ETag, updated.Headers.ETag);
        var rows = JsonNode.Parse(await updated.Content.ReadAsByteArrayAsync())!.AsArray();
        Assert.All(rows.OfType<JsonObject>(), row =>
            Assert.Equal(row["CurrentPlacement"]?.GetValue<int>(), row["Placements"]![(int)PlacementPeriod.Monthly]?.GetValue<int>()));

        var current = standings.Get();
        Assert.All(current.Rows, row => Assert.Equal(row.Rank, row.LastMonthRank));
        Assert.All(previous.Rows, row => Assert.Null(row.LastMonthRank));
        Assert.Equal(PublicGetCacheHeaders.BuildWeakContentETag(original), initial.Headers.ETag!.ToString());
    }
}
