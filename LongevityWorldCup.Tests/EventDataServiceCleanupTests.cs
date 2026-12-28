using LongevityWorldCup.Website;
using LongevityWorldCup.Website.Business;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class EventDataServiceCleanupTests(TestWebApplicationFactory sharedFactory)
    : IClassFixture<TestWebApplicationFactory>
{
    [Fact]
    public async Task Startup_SuppressesArchivedResultsBeforeClaimingPendingAnnouncements()
    {
        var db = sharedFactory.Services.GetRequiredService<DatabaseManager>();
        db.Run(sqlite =>
        {
            using var clear = sqlite.CreateCommand();
            clear.CommandText = "DELETE FROM Events;";
            clear.ExecuteNonQuery();
            InsertEvent(sqlite, "archived", EventType.NewRank, "slug[connor_macleod] rank[1]");
            InsertEvent(sqlite, "active", EventType.NewRank, "slug[alice] rank[2] prev[connor_macleod]");
        });
        string? Pending() => db.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = "SELECT group_concat(Id, ',' ORDER BY Id) FROM Events WHERE SlackProcessed = 0;";
            return cmd.ExecuteScalar() as string;
        });

        var config = new ConfigurationManager { ["EnableEventDispatch"] = "true" };
        using var events = ActivatorUtilities.CreateInstance<EventDataService>(sharedFactory.Services, config);
        Assert.Equal("active,archived", Pending());
        var active = Enumerable.Range(1, 10).Select(i => $"athlete_{i}").Append("alice").ToHashSet();
        events.CleanupEventsForMissingAthletes(active, new HashSet<string> { "connor_macleod" });
        Assert.Equal("active", Pending());
        await events.StartAsync(default);
        events.StartEventDispatch();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (Pending() is not null)
            await Task.Delay(10, timeout.Token);
        await events.StopAsync(timeout.Token);
        Assert.Equal(2, events.GetEvents(visibleOnWebsite: true).Count);
    }

    [Fact]
    public void CleanupEventsForMissingAthletes_HidesOnlyAthleteEventsWithMissingSlugReferences()
    {
        var factory = sharedFactory;
        var events = factory.Services.GetRequiredService<EventDataService>();
        var db = factory.Services.GetRequiredService<DatabaseManager>();

        db.Run(sqlite =>
        {
            using var clear = sqlite.CreateCommand();
            clear.CommandText = "DELETE FROM Events;";
            clear.ExecuteNonQuery();

            InsertEvent(sqlite, "valid-rank", EventType.NewRank, "slug[alice] rank[1] prev[bob]");
            InsertEvent(sqlite, "missing-primary", EventType.NewRank, "slug[ghost] rank[1]");
            InsertEvent(sqlite, "missing-test", EventType.TestResultAccepted, "slug[ghost] date[2026-08-31]");
            InsertEvent(sqlite, "valid-test", EventType.TestResultAccepted, "slug[alice] date[2026-08-31]");
            InsertEvent(sqlite, "missing-prev", EventType.BadgeAward, "slug[alice] badge[Test] cat[Global] val[] place[1] prev[ghost]");
            InsertEvent(sqlite, "custom", EventType.CustomEvent, "slug[ghost]\n\nEditorial note");
            InsertEvent(sqlite, "milestone", EventType.AthleteCountMilestone, "athletes[100]");
            InsertEvent(sqlite, "challenge", EventType.LongevitymaxxingChallengeResult, "challenge[longevitymaxxing] pid[p1] name[Former athlete] place[1] checkedIn[14] points[120] days[14]");
        });

        var hidden = events.CleanupEventsForMissingAthletes(new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "alice",
            "bob",
            "charlie",
            "dana",
            "eve",
            "frank",
            "grace",
            "heidi",
            "ivan",
            "judy"
        });

        Assert.Equal(3, hidden);
        var visibleIds = events.GetEvents(visibleOnWebsite: true).Select(e => e.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains("valid-rank", visibleIds);
        Assert.Contains("valid-test", visibleIds);
        Assert.DoesNotContain("missing-test", visibleIds);
        Assert.Contains("custom", visibleIds);
        Assert.Contains("milestone", visibleIds);
        Assert.Contains("challenge", visibleIds);
        Assert.DoesNotContain("missing-primary", visibleIds);
        Assert.DoesNotContain("missing-prev", visibleIds);

        var allIds = events.GetEvents().Select(e => e.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains("missing-primary", allIds);
        Assert.Contains("missing-prev", allIds);
    }

    [Fact]
    public void AReturningAthleteRestoresTheResultEvenWhenEveryChannelAlreadyHasASkipReason()
    {
        var events = sharedFactory.Services.GetRequiredService<EventDataService>();
        var db = sharedFactory.Services.GetRequiredService<DatabaseManager>();
        db.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = "DELETE FROM Events;";
            cmd.ExecuteNonQuery();
            InsertEvent(sqlite, "quiet-rank", EventType.NewRank, "slug[alice] rank[1] prev[bob]");
            cmd.CommandText = """
                UPDATE Events SET XProcessed=1, ThreadsProcessed=1, FacebookProcessed=1,
                  XSkipReason='AlreadySkipped', ThreadsSkipReason='Old', FacebookSkipReason='Superseded';
                """;
            cmd.ExecuteNonQuery();
        });
        var active = Enumerable.Range(1, 10).Select(i => $"athlete_{i}").Append("alice").ToHashSet();
        Assert.Equal(1, events.CleanupEventsForMissingAthletes(active));
        Assert.Empty(events.GetEvents(visibleOnWebsite: true));
        active.Add("bob");
        events.CleanupEventsForMissingAthletes(active);
        Assert.Equal("quiet-rank", Assert.Single(events.GetEvents(visibleOnWebsite: true)).Id);
        db.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = "SELECT XSkipReason || ThreadsSkipReason || FacebookSkipReason FROM Events;";
            Assert.Equal("AlreadySkippedOldSuperseded", cmd.ExecuteScalar());
        });
    }

    [Fact]
    public void RemovingAthleteRetiresQueuedNotificationsEvenAfterTheResultReturns()
    {
        var events = sharedFactory.Services.GetRequiredService<EventDataService>();
        var db = sharedFactory.Services.GetRequiredService<DatabaseManager>();
        var push = sharedFactory.Services.GetRequiredService<WebPushStore>();
        var social = sharedFactory.Services.GetRequiredService<SocialDeliveryStore>();
        const string id = "queued-before-removal";
        db.Run(sqlite =>
        {
            using var clear = sqlite.CreateCommand();
            clear.CommandText = "DELETE FROM Events;";
            clear.ExecuteNonQuery();
            InsertEvent(sqlite, id, EventType.NewRank, "slug[alice] rank[1]");
        });

        var now = DateTimeOffset.UtcNow;
        push.QueueAutomatic(Assert.Single(events.GetEvents()), "alice", now);
        Assert.Single(push.Pending());
        social.Prepare(SocialDeliveryStore.Mastodon, id, "{}", "alice", now);
        Assert.True(social.BeginAttempt(SocialDeliveryStore.Mastodon, id, now));

        var active = Enumerable.Range(1, 10).Select(i => $"athlete_{i}").ToHashSet();
        Assert.Equal(1, events.CleanupEventsForMissingAthletes(active));
        Assert.Empty(push.Pending());
        active.Add("alice");
        events.CleanupEventsForMissingAthletes(active);
        Assert.Equal(id, Assert.Single(events.GetEvents(visibleOnWebsite: true)).Id);
        Assert.Empty(push.Pending());
        Assert.Empty(social.GetPending(SocialDeliveryStore.Bluesky, false, now));
        db.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = "SELECT Status FROM SocialDeliveries WHERE EventId=@id AND Platform='mastodon';";
            cmd.Parameters.AddWithValue("@id", id);
            Assert.Equal("review", cmd.ExecuteScalar());
        });
    }

    [Fact]
    public void CleanupEventsForMissingAthletes_SkipsWhenActiveSlugSetLooksInvalid()
    {
        var factory = sharedFactory;
        var events = factory.Services.GetRequiredService<EventDataService>();
        var db = factory.Services.GetRequiredService<DatabaseManager>();

        db.Run(sqlite =>
        {
            using var clear = sqlite.CreateCommand();
            clear.CommandText = "DELETE FROM Events;";
            clear.ExecuteNonQuery();

            InsertEvent(sqlite, "would-be-missing", EventType.NewRank, "slug[alice] rank[1]");
        });

        var hidden = events.CleanupEventsForMissingAthletes(new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        Assert.Equal(0, hidden);
        Assert.Contains("would-be-missing", events.GetEvents(visibleOnWebsite: true).Select(e => e.Id));
    }

    [Fact]
    public void CleanupEventsForMissingAthletes_RestoresEventsHiddenForAthletesWhoReturned()
    {
        var factory = sharedFactory;
        var events = factory.Services.GetRequiredService<EventDataService>();
        var db = factory.Services.GetRequiredService<DatabaseManager>();

        db.Run(sqlite =>
        {
            using var clear = sqlite.CreateCommand();
            clear.CommandText = "DELETE FROM Events;";
            clear.ExecuteNonQuery();

            InsertEvent(sqlite, "restorable-rank", EventType.NewRank, "slug[alice] rank[10] prev[bob]");
            InsertEvent(sqlite, "intentionally-hidden", EventType.NewRank, "slug[alice] rank[9] prev[bob]");

            using var hide = sqlite.CreateCommand();
            hide.CommandText =
                "UPDATE Events SET VisibleOnWebsite=0, XSkipReason=CASE WHEN Id='restorable-rank' THEN 'MissingAthlete' ELSE NULL END;";
            hide.ExecuteNonQuery();
        });

        var hidden = events.CleanupEventsForMissingAthletes(new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "alice", "bob", "charlie", "dana", "eve", "frank", "grace", "heidi", "ivan", "judy"
        });

        Assert.Equal(0, hidden);
        var visibleIds = events.GetEvents(visibleOnWebsite: true).Select(e => e.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains("restorable-rank", visibleIds);
        Assert.DoesNotContain("intentionally-hidden", visibleIds);
    }

    [Fact]
    public void ReconcileBiologicalAgeImprovementEventDates_MovesExistingUploadTimeEventToResultDate()
    {
        var factory = sharedFactory;
        var events = factory.Services.GetRequiredService<EventDataService>();
        var db = factory.Services.GetRequiredService<DatabaseManager>();

        db.Run(sqlite =>
        {
            using var clear = sqlite.CreateCommand();
            clear.CommandText = "DELETE FROM Events;";
            clear.ExecuteNonQuery();
            InsertEvent(
                sqlite,
                "backfilled-best",
                EventType.BiologicalAgeImproved,
                "slug[nopara73] clock[pheno] from[26.69] to[22.28]",
                new DateTime(2026, 7, 11, 8, 0, 0, DateTimeKind.Utc));
        });

        var updated = events.ReconcileBiologicalAgeImprovementEventDates(new[]
        {
            ("nopara73", "pheno", 22.2846889937892, new DateTime(2023, 8, 27, 0, 0, 0, DateTimeKind.Utc))
        });

        Assert.Equal(1, updated);
        var occurredAtUtc = events.GetEvents().Single(e => e.Id == "backfilled-best").OccurredAtUtc;
        Assert.Equal(new DateTime(2023, 8, 27, 0, 0, 0, DateTimeKind.Utc), occurredAtUtc);
    }

    [Fact]
    public void CleanupAmateurAgeReductionGraduationLinks_RemovesOnlyCurrentProPreviousLinks()
    {
        var factory = sharedFactory;
        var events = factory.Services.GetRequiredService<EventDataService>();
        var db = factory.Services.GetRequiredService<DatabaseManager>();

        db.Run(sqlite =>
        {
            using var clear = sqlite.CreateCommand();
            clear.CommandText = "DELETE FROM Events;";
            clear.ExecuteNonQuery();

            InsertEvent(sqlite, "wen-pro", EventType.BecamePro, "slug[wen_z]");
            InsertEvent(sqlite, "graduation", EventType.BadgeAward, "slug[philipp_schmeing] badge[Age reduction] cat[Amateur] val[Amateur] place[1] prev[wen_z]");
            InsertEvent(sqlite, "normal", EventType.BadgeAward, "slug[philipp_schmeing] badge[Age reduction] cat[Amateur] val[Amateur] place[1] prev[alice]");
            InsertEvent(sqlite, "global", EventType.BadgeAward, "slug[philipp_schmeing] badge[Age reduction] cat[Global] val[] place[1] prev[wen_z]");
            InsertEvent(sqlite, "multi", EventType.BadgeAward, "slug[philipp_schmeing] badge[Age reduction] cat[Amateur] val[Amateur] place[1] prevs[wen_z,alice]");
            InsertEvent(sqlite, "historical", EventType.BadgeAward, "slug[philipp_schmeing] badge[Age reduction] cat[Amateur] val[Amateur] place[1] prev[wen_z]", DateTime.UtcNow.AddDays(-1));
        });

        var updated = events.CleanupAmateurAgeReductionGraduationLinks(new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "wen-z"
        });

        Assert.Equal(2, updated);
        Assert.Equal("slug[philipp_schmeing] badge[Age reduction] cat[Amateur] val[Amateur] place[1]", ReadEventText(db, "graduation"));
        Assert.Equal("slug[philipp_schmeing] badge[Age reduction] cat[Amateur] val[Amateur] place[1] prev[alice]", ReadEventText(db, "normal"));
        Assert.Equal("slug[philipp_schmeing] badge[Age reduction] cat[Global] val[] place[1] prev[wen_z]", ReadEventText(db, "global"));
        Assert.Equal("slug[philipp_schmeing] badge[Age reduction] cat[Amateur] val[Amateur] place[1] prevs[alice]", ReadEventText(db, "multi"));
        Assert.Equal("slug[philipp_schmeing] badge[Age reduction] cat[Amateur] val[Amateur] place[1] prev[wen_z]", ReadEventText(db, "historical"));
    }

    [Fact]
    public void ExtractReferencedAthleteSlugs_NormalizesPrimaryAndPreviousSlugTokens()
    {
        var slugs = EventDataService.ExtractReferencedAthleteSlugs("slug[alice-smith] rank[1] prev[bob] prevs[charlie-one,dana]")
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Equal(new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "alice_smith",
            "bob",
            "charlie_one",
            "dana"
        }, slugs);
    }

    private static string ReadEventText(DatabaseManager db, string id)
    {
        return db.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = "SELECT Text FROM Events WHERE Id=@id;";
            cmd.Parameters.AddWithValue("@id", id);
            return Assert.IsType<string>(cmd.ExecuteScalar());
        });
    }

    private static void InsertEvent(Microsoft.Data.Sqlite.SqliteConnection sqlite, string id, EventType type, string text, DateTime? occurredAtUtc = null)
    {
        using var insert = sqlite.CreateCommand();
        insert.CommandText =
            """
            INSERT INTO Events (Id, Type, Text, OccurredAt, Relevance)
            VALUES (@id, @type, @text, @occurredAt, @relevance);
            """;
        insert.Parameters.AddWithValue("@id", id);
        insert.Parameters.AddWithValue("@type", (int)type);
        insert.Parameters.AddWithValue("@text", text);
        insert.Parameters.AddWithValue("@occurredAt", (occurredAtUtc ?? DateTime.UtcNow).ToString("o"));
        insert.Parameters.AddWithValue("@relevance", 5d);
        insert.ExecuteNonQuery();
    }
}
