using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Jobs;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Quartz;
using SixLabors.ImageSharp;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class SocialJobIntegrationTests
{
    [Fact]
    public void ScoringRebaselineAtomicallyStopsQueuedAwardsAndPreservesPublishedReceipts()
    {
        using var fixture = SocialJobFixture.Create(seedLeaderboardAssets: true);
        using var badges = new BadgeDataService(fixture.Athletes, fixture.Events, fixture.Database, NullLogger<BadgeDataService>.Instance);
        fixture.Athletes.Dispose();
        var now = DateTimeOffset.UtcNow;
        var id = fixture.InsertEvent(EventType.BadgeAward,
            "slug[former_holder] badge[Pheno Age – lowest] cat[Global] val[] place[1]", now.UtcDateTime,
            xProcessed: 0, threadsProcessed: 0, facebookProcessed: 0);
        var store = new SocialDeliveryStore(fixture.Database);
        store.Prepare(SocialDeliveryStore.Bluesky, id, "prepared under the old rule", "former_holder", now);
        store.Complete(SocialDeliveryStore.Mastodon, id, new("published-id", "https://mastodon.social/@lwc/published"), now);
        fixture.Database.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = """
                UPDATE BadgeAwards SET DefinitionHash='old-rule' WHERE BadgeLabel='Pheno Age – lowest';
                CREATE TRIGGER FailAwards BEFORE INSERT ON BadgeAwards BEGIN SELECT RAISE(ABORT, 'test rollback'); END;
                """;
            cmd.ExecuteNonQuery();
        });

        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(badges.ComputeAndPersistAwards);
        Assert.Equal((0, null), fixture.ReadPlatformState(id, "X"));
        Assert.Contains(store.GetPending(SocialDeliveryStore.Bluesky, true, now), p => p.Event.Id == id);
        fixture.Database.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = "DROP TRIGGER FailAwards;";
            cmd.ExecuteNonQuery();
        });
        badges.ComputeAndPersistAwards();
        badges.ComputeAndPersistAwards();

        // A response from work already in flight must not undo the correction.
        store.Fail(SocialDeliveryStore.Bluesky, id, "NetworkError", TimeSpan.FromMinutes(2), true, now);

        foreach (var platform in new[] { "X", "Threads", "Facebook" })
            Assert.Equal((1, "ScoringCorrection"), fixture.ReadPlatformState(id, platform));
        fixture.Database.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = "SELECT Platform,Status,LastErrorCode,RemoteUri FROM SocialDeliveries WHERE EventId=@id;";
            cmd.Parameters.AddWithValue("@id", id);
            using var reader = cmd.ExecuteReader();
            var count = 0;
            while (reader.Read())
            {
                count++;
                if (reader.GetString(0) == SocialDeliveryStore.Mastodon)
                {
                    Assert.Equal("sent", reader.GetString(1));
                    Assert.Equal("https://mastodon.social/@lwc/published", reader.GetString(3));
                }
                else
                {
                    Assert.Equal("skipped", reader.GetString(1));
                    Assert.Equal("ScoringCorrection", reader.GetString(2));
                }
            }
            Assert.Equal(7, count);
        });
    }

    [Theory]
    [InlineData("X", false)]
    [InlineData("Threads", false)]
    [InlineData("Facebook", false)]
    [InlineData("X", true)]
    [InlineData("Threads", true)]
    [InlineData("Facebook", true)]
    public async Task DailyJobsValidateTheAthleteWhoCurrentlyHoldsTheAward(string platform, bool current)
    {
        using var fixture = SocialJobFixture.Create(enableThreads: true, seedLeaderboardAssets: true);
        using var badges = new BadgeDataService(fixture.Athletes, fixture.Events, fixture.Database, NullLogger<BadgeDataService>.Instance);
        BlockPeriodicReminders(fixture);
        var winner = fixture.Database.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = "SELECT AthleteSlug FROM BadgeAwards WHERE BadgeLabel='Pheno Age – lowest' AND LeagueCategory='Global' AND Place=1 LIMIT 1;";
            return (string)cmd.ExecuteScalar()!;
        });
        var subject = current ? winner : fixture.Athletes.GetAthletesForX().First(a => a.Slug != winner).Slug;
        var id = fixture.InsertEvent(EventType.BadgeAward, $"slug[{subject}] badge[Pheno Age – lowest] cat[Global] val[] place[1]",
            DateTime.UtcNow, xProcessed: 0, threadsProcessed: 0, facebookProcessed: 0);

        await DonationJob(fixture, platform).Execute(TestJobExecutionContext.At(XDailyPostSlot()));

        Assert.Equal((1, current ? null : nameof(SocialEventSkipReason.SupersededBadgeAward)), fixture.ReadPlatformState(id, platform));
        if (current) Assert.NotEmpty(DonationRequests(fixture, platform));
    }

    [Theory]
    [InlineData("bluesky", false)]
    [InlineData("mastodon", false)]
    [InlineData("nostr", false)]
    [InlineData("instagram", false)]
    [InlineData("webpush", false)]
    [InlineData("mastodon", true)]
    [InlineData("nostr", true)]
    [InlineData("instagram", true)]
    public void PreparedAwardsAreRecheckedAndUnconfirmedAttemptsRetainTheirHistory(string platform, bool attempted)
    {
        using var fixture = SocialJobFixture.Create();
        var now = DateTimeOffset.UtcNow;
        SocialDeliveryStore.InitializeChannel(fixture.Database, platform);
        var text = "slug[alice] badge[Pheno Age best improvement] cat[Global] val[] place[1]";
        var id = fixture.InsertEvent(EventType.BadgeAward, text, now.UtcDateTime);
        var store = new SocialDeliveryStore(fixture.Database);
        store.Prepare(platform, id, "saved immutable request", "alice", now);
        Assert.False(store.SuppressIfSuperseded(platform, id, null, now));
        if (attempted) Assert.True(store.BeginAttempt(platform, id, now));

        Assert.True(store.SuppressIfSuperseded(platform, id, SocialEventSkipReason.SupersededBadgeAward, now));
        store.Fail(platform, id, "NetworkError", TimeSpan.FromMinutes(2), true, now);
        Assert.False(store.BeginAttempt(platform, id, now.AddMinutes(3)));
        Assert.Empty(store.GetPending(platform, customOnly: true, now));
        fixture.Database.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = "SELECT Status,LastErrorCode,RecordJson,FirstAttemptAtUtc FROM SocialDeliveries WHERE EventId=@id AND Platform=@platform;";
            cmd.Parameters.AddWithValue("@id", id);
            cmd.Parameters.AddWithValue("@platform", platform);
            using var reader = cmd.ExecuteReader();
            Assert.True(reader.Read());
            Assert.Equal(attempted ? "review" : "skipped", reader.GetString(0));
            Assert.Equal(nameof(SocialEventSkipReason.SupersededBadgeAward), reader.GetString(1));
            Assert.Equal("saved immutable request", reader.GetString(2));
            Assert.Equal(attempted, !reader.IsDBNull(3));
        });
    }

    [Fact]
    public async Task BlueskyDonation_FailedSendRetriesAndCompletesExactlyOnce()
    {
        using var fixture = SocialJobFixture.Create();
        var time = new ScheduledTimeProvider(DateTimeOffset.UtcNow);
        var succeeds = false;
        var writes = new List<JsonObject>();
        var service = fixture.CreateBlueskyService(time, request =>
        {
            if (!request.RequestUri!.AbsolutePath.EndsWith("createRecord")) return BlueskyReadResponse(request);
            var body = JsonNode.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult())!.AsObject();
            writes.Add(body);
            return succeeds ? BlueskyWriteResponse(body) : new(HttpStatusCode.ServiceUnavailable)
                { Content = new StringContent("""{"error":"UpstreamError"}""") };
        });
        var donation = ("bluesky-donation", DateTime.UtcNow, 8455L);
        fixture.Events.CreateDonationReceivedEvents([donation]);

        await service.DispatchAsync(false);
        var pending = Assert.Single(new SocialDeliveryStore(fixture.Database).GetPending(SocialDeliveryStore.Bluesky, false, time.GetUtcNow().AddMinutes(3)));
        Assert.Equal(1, pending.Attempts);
        Assert.Contains("0.00008455 BTC", writes[0]["record"]!["text"]!.GetValue<string>());
        Assert.Contains("contribute", writes[0]["record"]!["embed"]!["external"]!["uri"]!.GetValue<string>());
        succeeds = true;
        time.Advance(TimeSpan.FromMinutes(3));
        await service.DispatchAsync(false);
        Assert.Equal(writes[0]["rkey"]!.GetValue<string>(), writes[1]["rkey"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(writes[0]["record"], writes[1]["record"]));
        fixture.Events.CreateDonationReceivedEvents([donation]);
        await service.DispatchAsync(false);
        Assert.Equal(2, writes.Count);
        Assert.Empty(new SocialDeliveryStore(fixture.Database).GetPending(SocialDeliveryStore.Bluesky, false, time.GetUtcNow()));
    }

    [Fact]
    public async Task BlueskyCustomImage_PostsSelectedDestinationWithAltTextAndSkipsAcceptedResults()
    {
        using var fixture = SocialJobFixture.Create(seedLeaderboardAssets: true);
        var records = new List<JsonObject>();
        var uploads = new List<string>();
        var service = fixture.CreateBlueskyService(TimeProvider.System, request =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("uploadBlob"))
            {
                var mime = request.Content!.Headers.ContentType!.MediaType!;
                uploads.Add(mime);
                return new(HttpStatusCode.OK) { Content = new StringContent(
                    $$$"""{"blob":{"$type":"blob","ref":{"$link":"bafy-image"},"mimeType":"{{{mime}}}","size":100}}""") };
            }
            if (!request.RequestUri.AbsolutePath.EndsWith("createRecord")) return BlueskyReadResponse(request);
            var body = JsonNode.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult())!.AsObject();
            records.Add(body["record"]!.AsObject());
            return BlueskyWriteResponse(body);
        });
        fixture.Events.CreateCustomEvent("Not selected", "No Bluesky post", deliveryTargets: new(false, false, false, false, false));
        var content = string.Join(" ", Enumerable.Repeat("Still getting younger.", 30));
        fixture.Events.CreateCustomEvent("A community update", content, deliveryTargets: new(false, false, false, false, false, SendToBluesky: true));
        var accepted = fixture.InsertEvent(EventType.TestResultAccepted, "slug[nopara73] testDate[2026-10-06]", DateTime.UtcNow, 1, 1, 1);

        await service.DispatchAsync(true);

        Assert.Equal(["image/png"], uploads);
        var record = Assert.Single(records);
        Assert.Equal("app.bsky.embed.images", record["embed"]!["$type"]!.GetValue<string>());
        Assert.Contains(content, record["embed"]!["images"]![0]!["alt"]!.GetValue<string>());
        Assert.DoesNotContain("events?event=", record["text"]!.GetValue<string>());

        // The daily run skips the accepted test and can now choose a link post even with no other events.
        await service.DispatchAsync(false);
        Assert.Equal(["image/png", "image/jpeg"], uploads);
        Assert.Equal(2, records.Count);
        Assert.Contains("2018", records[1]["text"]!.GetValue<string>());
        Assert.Equal("bafy-image", records[1]["embed"]!["external"]!["thumb"]!["ref"]!["$link"]!.GetValue<string>());
        Assert.Empty(new SocialDeliveryStore(fixture.Database).GetPending(SocialDeliveryStore.Bluesky, false, DateTimeOffset.UtcNow));
        Assert.Equal((1, null), fixture.ReadPlatformState(accepted, "X"));
    }

    private static HttpResponseMessage BlueskyReadResponse(HttpRequestMessage request) => new(
        request.RequestUri!.AbsolutePath.EndsWith("createSession") ? HttpStatusCode.OK : HttpStatusCode.BadRequest)
    {
        Content = new StringContent(request.RequestUri!.AbsolutePath.EndsWith("createSession")
            ? """{"accessJwt":"test-access","refreshJwt":"test-refresh","did":"did:plc:lwc-test"}"""
            : """{"error":"RecordNotFound"}""")
    };

    private static HttpResponseMessage BlueskyWriteResponse(JsonObject body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(new JsonObject
        {
            ["uri"] = $"at://did:plc:lwc-test/app.bsky.feed.post/{body["rkey"]!.GetValue<string>()}", ["cid"] = "bafy-post"
        }.ToJsonString())
    };

    [Fact]
    public async Task NostrCustomOnly_PreservesLongTextHumanNamesAndIndependentDestinations()
    {
        using var fixture = SocialJobFixture.Create(seedLeaderboardAssets: true);
        var clock = new MastodonClock(DateTimeOffset.UtcNow);
        var transport = new NostrRelayTests.RecordingRelays();
        var client = new NostrRelayClient(NostrRelayTests.Configured(), transport);
        var id = fixture.Events.CreateCustomEvent("A sport for time 🏆", "[mention](benjamin_garden) " + new string('x', 600),
            deliveryTargets: new(false, false, false, false, false, false, true));
        await NostrService(fixture, client, clock).DispatchAsync(true);
        Assert.Equal(2, transport.Writes.Count);
        Assert.All(transport.Writes, write =>
        {
            Assert.Equal(1, write.Item.Kind);
            Assert.Contains(fixture.Athletes.GetAthletesForX().Single(a => a.Slug == "benjamin_garden").Name, write.Item.Content);
            Assert.Contains(new string('x', 600), write.Item.Content);
            Assert.DoesNotContain("[mention]", write.Item.Content);
            Assert.DoesNotContain("@", write.Item.Content);
        });
        Assert.Empty(fixture.XRequests);
        Assert.Empty(fixture.ThreadsRequests);
        Assert.Empty(fixture.FacebookRequests);
        var store = new SocialDeliveryStore(fixture.Database);
        Assert.Empty(store.GetPending(SocialDeliveryStore.Nostr, true, clock.Current));
        Assert.Empty(store.GetPending(SocialDeliveryStore.Mastodon, true, clock.Current));
        Assert.Equal((1, null), fixture.ReadPlatformState(id, "X"));
    }

    [Fact]
    public void CombinedResultsAreOnlyRecordedAfterDeliveryToTheSelectedAccount()
    {
        using var fixture = SocialJobFixture.Create();
        var now = DateTimeOffset.UtcNow;
        var a = fixture.InsertEvent(EventType.NewRank, "slug[alice] rank[1]", now.UtcDateTime);
        var b = fixture.InsertEvent(EventType.BadgeAward, "slug[alice] badge[Age reduction] cat[Division] val[Women's] place[1]", now.UtcDateTime);
        var store = new SocialDeliveryStore(fixture.Database);
        const string destination = SocialDeliveryStore.Mastodon;
        var log = store.DailyHistory(SocialPlatform.Mastodon);
        var coverage = new DailyCoverage([a, b], [new(null, "event[lead]|league[womens] slugs[alice, beth]", "alice")]);
        store.Prepare(destination, a, "{}", "alice", now, coverage: coverage);
        Assert.True(store.BeginAttempt(destination, a, now));
        store.Fail(destination, a, "retry", TimeSpan.FromMinutes(3), false, now);
        Assert.Null(log.LastToken(FillerType.Top3Leaderboard, "league[womens]"));
        Assert.Equal(2, store.GetPending(destination, false, now.AddMinutes(4)).Count);
        store.Complete(destination, a, new("id", "url"), now.AddMinutes(4), log);
        Assert.Empty(store.GetPending(destination, false, now.AddMinutes(5)));
        Assert.Equal("league[womens] slugs[alice, beth]", log.LastToken(FillerType.Top3Leaderboard, "league[womens]"));
        Assert.Equal(2, store.GetPending(SocialDeliveryStore.Nostr, false, now.AddMinutes(5)).Count);
    }

    [Fact]
    public async Task NostrDailyReminderRetriesTheSameNoteAndOnlyThenRecordsItsDetail()
    {
        using var fixture = SocialJobFixture.Create();
        var clock = new MastodonClock(DateTimeOffset.UtcNow);
        var transport = new NostrRelayTests.RecordingRelays { FailSecond = true };
        var client = new NostrRelayClient(NostrRelayTests.Configured(), transport);
        var history = new SocialDeliveryStore(fixture.Database).DailyHistory(SocialPlatform.Nostr);

        var service = NostrService(fixture, client, clock);
        await service.DispatchAsync(true);
        Assert.Empty(transport.Writes);
        await service.DispatchAsync(false);
        Assert.Null(history.LastToken(FillerType.HistoryDocument, ""));
        var note = transport.Writes.First().Item;
        Assert.Contains("2018", note.Content);

        clock.Current = clock.Current.AddMinutes(3);
        transport.FailSecond = false;
        await NostrService(fixture, client, clock).DispatchAsync(true);
        await service.DispatchAsync(false);
        Assert.Equal(4, transport.Writes.Count);
        Assert.All(transport.Writes, write => Assert.Equal(note.Id, write.Item.Id));
        Assert.Contains("detail[zolman]", history.LastToken(FillerType.HistoryDocument, ""));
        Assert.Null(fixture.XFillerLog.LastToken(FillerType.HistoryDocument, ""));
    }

    [Fact]
    public async Task NostrLostRelayReply_RestartAndLaterRetryReuseTheExactSignedEvent()
    {
        using var fixture = SocialJobFixture.Create();
        var clock = new MastodonClock(DateTimeOffset.UtcNow);
        var transport = new NostrRelayTests.RecordingRelays { FailSecond = true };
        var client = new NostrRelayClient(NostrRelayTests.Configured(), transport);
        var id = fixture.Events.CreateCustomEvent("Original announcement", "Keep this content", deliveryTargets: new(false, false, false, false, false, true, true));
        await NostrService(fixture, client, clock).DispatchAsync(true);
        var original = JsonSerializer.Serialize(transport.Writes[0].Item);
        Assert.Equal(2, transport.Writes.Count);
        fixture.Database.Run(sqlite =>
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = "UPDATE Events SET Text = 'Changed after publishing' WHERE Id = @id";
            command.Parameters.AddWithValue("@id", id);
            command.ExecuteNonQuery();
        });
        clock.Current = clock.Current.AddDays(2);
        transport.FailSecond = false;
        await NostrService(fixture, client, clock).DispatchAsync(true);
        Assert.Equal(4, transport.Writes.Count);
        Assert.All(transport.Writes, write => Assert.Equal(original, JsonSerializer.Serialize(write.Item)));
        var store = new SocialDeliveryStore(fixture.Database);
        Assert.Empty(store.GetPending(SocialDeliveryStore.Nostr, true, clock.Current));
        Assert.Equal(id, Assert.Single(store.GetPending(SocialDeliveryStore.Mastodon, true, clock.Current)).Event.Id);
        Assert.DoesNotContain(NostrProtocolTests.TestPrivateKey, original);
    }

    [Fact]
    public async Task NostrDailyAndCustomJobs_ShareTheirDispatchGate()
    {
        using var fixture = SocialJobFixture.Create();
        var clock = new MastodonClock(DateTimeOffset.UtcNow);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var transport = new NostrRelayTests.RecordingRelays
        {
            BeforeReceipt = async ct => { started.TrySetResult(); await release.Task.WaitAsync(ct); }
        };
        fixture.Events.CreateCustomEvent("One announcement", "", deliveryTargets: new(false, false, false, false, false, false, true));
        var service = NostrService(fixture, new NostrRelayClient(NostrRelayTests.Configured(), transport), clock);
        var first = service.DispatchAsync(false);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await service.DispatchAsync(true);
        release.SetResult();
        await first;
        Assert.Equal(2, transport.Writes.Count);
    }

    [Fact]
    public async Task NostrDelayedDonation_IsAcknowledgedOnceWithoutCompletingOtherChannels()
    {
        using var fixture = SocialJobFixture.Create();
        var clock = new MastodonClock(DateTimeOffset.UtcNow);
        var transport = new NostrRelayTests.RecordingRelays();
        var service = NostrService(fixture, new NostrRelayClient(NostrRelayTests.Configured(), transport), clock);
        var donation = ("nostr-donation", DateTime.UtcNow.AddDays(-30), 8455L);
        fixture.Events.CreateDonationReceivedEvents([donation]);
        var receipt = Assert.Single(fixture.Events.GetPendingXEvents());
        await service.DispatchAsync(false);
        fixture.Events.CreateDonationReceivedEvents([donation]);
        await service.DispatchAsync(false);
        Assert.Equal(2, transport.Writes.Count);
        Assert.All(transport.Writes, write => Assert.Contains("0.00008455 BTC", write.Item.Content));
        Assert.Equal((0, null), fixture.ReadPlatformState(receipt.Id, "X"));
    }

    private static NostrAnnouncementService NostrService(SocialJobFixture fixture, NostrRelayClient client, TimeProvider clock) => new(
        fixture.Events, new SocialDeliveryStore(fixture.Database), client, fixture.DailyMedia, fixture.Athletes,
        new CustomEventImageService(fixture.Env, NullLogger<CustomEventImageService>.Instance),
        clock, NullLogger<NostrAnnouncementService>.Instance);

    [Fact]
    public async Task MastodonDonation_DelayedReceiptPublishesOnceAndOtherChannelsRemainPending()
    {
        using var fixture = SocialJobFixture.Create();
        var writes = new List<string>();
        var clock = new MastodonClock(DateTimeOffset.UtcNow);
        var api = MastodonIntegrationTests.Client(async request =>
        {
            if (request.Method == HttpMethod.Get) return MastodonIntegrationTests.Json("""{"id":"account-1"}""");
            writes.Add(WebUtility.UrlDecode(await request.Content!.ReadAsStringAsync()));
            return MastodonIntegrationTests.Receipt();
        }, clock);
        var service = MastodonService(fixture, api, clock);
        var donation = ("mastodon-donation", DateTime.UtcNow.AddDays(-30), 8455L);
        fixture.Events.CreateDonationReceivedEvents([donation]);
        var receipt = Assert.Single(fixture.Events.GetPendingXEvents());
        await service.DispatchAsync(false);
        fixture.Events.CreateDonationReceivedEvents([donation]);
        await service.DispatchAsync(false);
        var text = Assert.Single(writes);
        Assert.Contains("0.00008455 BTC", text);
        Assert.Contains("utm_content=donation-" + receipt.Id, text);
        Assert.Equal((0, null), fixture.ReadPlatformState(receipt.Id, "X"));
        Assert.Empty(new SocialDeliveryStore(fixture.Database).GetPending(SocialDeliveryStore.Mastodon, false, clock.GetUtcNow()));
    }

    [Fact]
    public async Task MastodonCustomImage_UsesHumanNamesAndAltTextForTheSelectedDestination()
    {
        using var fixture = SocialJobFixture.Create(seedLeaderboardAssets: true);
        var clock = new MastodonClock(DateTimeOffset.UtcNow);
        string? alt = null;
        string? posted = null;
        var api = MastodonIntegrationTests.Client(async request =>
        {
            if (request.Method == HttpMethod.Get) return MastodonIntegrationTests.Json("""{"id":"account-1"}""");
            if (request.RequestUri!.AbsolutePath == "/api/v2/media")
            {
                var parts = Assert.IsType<MultipartFormDataContent>(request.Content);
                alt = await parts.Single(part => part.Headers.ContentDisposition!.Name!.Trim('"') == "description").ReadAsStringAsync();
                return MastodonIntegrationTests.Json("""{"id":"media-1","url":"https://files.mastodon.social/image.png"}""");
            }
            posted = WebUtility.UrlDecode(await request.Content!.ReadAsStringAsync());
            return MastodonIntegrationTests.Receipt();
        }, clock);
        fixture.Events.CreateCustomEvent("A long announcement", "[mention](benjamin_garden) " + new string('x', 550),
            deliveryTargets: new(false, false, false, false, false, true));
        await MastodonService(fixture, api, clock).DispatchAsync(true);
        Assert.Contains(fixture.Athletes.GetAthletesForX().Single(a => a.Slug == "benjamin_garden").Name, alt);
        Assert.Contains("media_ids[]=media-1", posted);
        Assert.Contains("status=A long announcement", posted);
        Assert.Empty(fixture.XRequests);
        Assert.Empty(fixture.ThreadsRequests);
        Assert.Empty(fixture.FacebookRequests);
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(46, true)]
    public async Task MastodonLostReply_ReusesThePreparedRequestOrRequiresReviewAfterTheRetryWindow(int elapsedMinutes, bool review)
    {
        using var fixture = SocialJobFixture.Create();
        var clock = new MastodonClock(DateTimeOffset.UtcNow);
        var writes = new List<(string Key, string Body)>();
        var api = MastodonIntegrationTests.Client(async request =>
        {
            if (request.Method == HttpMethod.Get) return MastodonIntegrationTests.Json("""{"id":"account-1"}""");
            writes.Add((Assert.Single(request.Headers.GetValues("Idempotency-Key")), await request.Content!.ReadAsStringAsync()));
            if (writes.Count == 1) throw new HttpRequestException("Response lost after the server created the post");
            return MastodonIntegrationTests.Receipt();
        }, clock);
        var id = fixture.Events.CreateCustomEvent("Original announcement", "Keep this content", deliveryTargets: new(false, false, false, false, false, true));
        await MastodonService(fixture, api, clock).DispatchAsync(true);
        fixture.Database.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = "UPDATE Events SET Text = 'Changed after publishing' WHERE Id = @id";
            cmd.Parameters.AddWithValue("@id", id);
            cmd.ExecuteNonQuery();
        });
        clock.Current = clock.Current.AddMinutes(elapsedMinutes);
        await MastodonService(fixture, api, clock).DispatchAsync(true);
        if (review) Assert.Single(writes);
        else
        {
            Assert.Equal(2, writes.Count);
            Assert.Equal(writes[0], writes[1]);
        }
        Assert.Empty(new SocialDeliveryStore(fixture.Database).GetPending(SocialDeliveryStore.Mastodon, true, clock.Current));
        Assert.Equal(review ? "review" : "sent", fixture.Database.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = "SELECT Status FROM SocialDeliveries WHERE Platform = 'mastodon' AND EventId = @id";
            cmd.Parameters.AddWithValue("@id", id);
            return (string)cmd.ExecuteScalar()!;
        }));
    }

    [Fact]
    public async Task MastodonDailyAndCustomJobs_CannotPublishTheSameEventConcurrently()
    {
        using var fixture = SocialJobFixture.Create();
        var clock = new MastodonClock(DateTimeOffset.UtcNow);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writes = 0;
        var api = MastodonIntegrationTests.Client(async request =>
        {
            if (request.Method == HttpMethod.Get) return MastodonIntegrationTests.Json("""{"id":"account-1"}""");
            writes++;
            started.SetResult();
            await release.Task;
            return MastodonIntegrationTests.Receipt();
        }, clock);
        fixture.Events.CreateCustomEvent("One announcement", "", deliveryTargets: new(false, false, false, false, false, true));
        var service = MastodonService(fixture, api, clock);
        var first = service.DispatchAsync(false);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await service.DispatchAsync(true);
        release.SetResult();
        await first;
        Assert.Equal(1, writes);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task MastodonStaleAccountCheckCannotOverrideANewerAttempt(bool verificationFails, bool replyLost)
    {
        var clock = new MastodonClock(DateTimeOffset.UtcNow);
        using var fixture = SocialJobFixture.Create(clock: clock);
        fixture.Events.CreateCustomEvent("One announcement", "", clock.Current.UtcDateTime,
            deliveryTargets: new(true, false, false, false, false, SendToMastodon: true));
        var checking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var delay = TimeSpan.FromMinutes(7);
        var writes = 0;
        MastodonAnnouncementService Worker(bool wait) => MastodonService(fixture, MastodonIntegrationTests.Client(async request =>
        {
            if (request.Method == HttpMethod.Get)
            {
                if (wait)
                {
                    checking.SetResult();
                    await release.Task;
                    if (verificationFails) return MastodonIntegrationTests.Json("{}", HttpStatusCode.ServiceUnavailable);
                }
                return MastodonIntegrationTests.Json("""{"id":"account-1"}""");
            }
            if (++writes > 1) return MastodonIntegrationTests.Receipt();
            if (replyLost) throw new HttpRequestException("Response lost after acceptance");
            var rejection = MastodonIntegrationTests.Json("{}", HttpStatusCode.TooManyRequests);
            rejection.Headers.RetryAfter = new(delay);
            return rejection;
        }, clock), clock);

        var daily = Worker(true).DispatchAsync(false);
        var minute = Worker(false);
        var attemptedAt = clock.Current;
        try
        {
            await checking.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await minute.DispatchAsync(true);
            Assert.Equal(1, writes);
            clock.Current = attemptedAt.AddSeconds(1);
        }
        finally
        {
            release.SetResult();
            await daily;
        }

        if (replyLost)
        {
            clock.Current = attemptedAt.AddHours(2);
            await Worker(false).DispatchAsync(true);
            Assert.Equal(1, writes);
            Assert.Empty(new SocialDeliveryStore(fixture.Database).GetPending(SocialDeliveryStore.Mastodon, true, clock.Current));
            return;
        }

        clock.Current = attemptedAt.Add(delay).AddTicks(-1);
        await minute.DispatchAsync(true);
        Assert.Equal(1, writes);
        clock.Current = clock.Current.AddTicks(1);
        await minute.DispatchAsync(true);
        Assert.Equal(2, writes);
        await minute.DispatchAsync(true);
        Assert.Equal(2, writes);
    }

    [Fact]
    public async Task UnconfiguredMastodon_LeavesSelectedAnnouncementsPending()
    {
        using var fixture = SocialJobFixture.Create();
        var clock = new MastodonClock(DateTimeOffset.UtcNow);
        var requests = new List<HttpRequestMessage>();
        var api = new MastodonApiClient(new Config(), new TestHttpClientFactory(new HttpClient(new RecordingHttpHandler(
            _ => throw new InvalidOperationException("An unconfigured channel must not make requests"), requests))), clock);
        var id = fixture.Events.CreateCustomEvent("Ready when configured", "", deliveryTargets: new(false, false, false, false, false, true));
        await MastodonService(fixture, api, clock).DispatchAsync(true);
        Assert.Empty(requests);
        Assert.Equal(id, Assert.Single(new SocialDeliveryStore(fixture.Database).GetPending(SocialDeliveryStore.Mastodon, true, clock.Current)).Event.Id);
    }

    private static MastodonAnnouncementService MastodonService(SocialJobFixture fixture, MastodonApiClient api, TimeProvider clock) => new(
        fixture.Events, new SocialDeliveryStore(fixture.Database), api, fixture.DailyMedia, fixture.Athletes,
        new CustomEventImageService(fixture.Env, NullLogger<CustomEventImageService>.Instance),
        clock, NullLogger<MastodonAnnouncementService>.Instance);

    private sealed class MastodonClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Current { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Current;
    }

    [Theory]
    [InlineData("X")]
    [InlineData("Threads")]
    [InlineData("Facebook")]
    public async Task DonationReceivedEvent_PublishesOnceEvenAfterDelayedDeliveryAndRepeatedDetection(string platform)
    {
        using var fixture = SocialJobFixture.Create(enableThreads: true);
        BlockPeriodicReminders(fixture);
        var donation = ("donation-transaction", DateTime.UtcNow.AddDays(-30), 8455L);
        fixture.Events.CreateDonationReceivedEvents([donation]);
        var receipt = Assert.Single(fixture.Events.GetPendingXEvents());
        Assert.Equal(SocialHeadlineTier.Community, receipt.Headline.Tier);
        Assert.Equal(
            $"0.00008455 BTC donated to the Longevity World Cup.\n\nhttps://longevityworldcup.com/contribute?utm_content=donation-{receipt.Id}#contribute",
            fixture.FacebookEvents.TryBuildMessage(receipt.Type, receipt.Text, receipt.Id));

        await DonationJob(fixture, platform).Execute(TestJobExecutionContext.At(XDailyPostSlot()));

        Assert.Equal((1, null), fixture.ReadPlatformState(receipt.Id, platform));
        var requests = DonationRequests(fixture, platform);
        Assert.NotEmpty(requests);
        var bodies = await Task.WhenAll(requests
            .Where(request => request.Content is not null)
            .Select(request => request.Content!.ReadAsStringAsync()));
        Assert.Contains(bodies, body => WebUtility.UrlDecode(body)
            .Contains("0.00008455 BTC donated to the Longevity World Cup.", StringComparison.Ordinal));
        Assert.Contains(bodies, body => WebUtility.UrlDecode(body)
            .Contains($"https://longevityworldcup.com/contribute?utm_content=donation-{receipt.Id}#contribute", StringComparison.Ordinal));
        var requestCount = requests.Count;

        fixture.Events.CreateDonationReceivedEvents([donation]);
        await DonationJob(fixture, platform).Execute(TestJobExecutionContext.At(XDailyPostSlot()));

        Assert.Equal(requestCount, requests.Count);
        Assert.Equal((1, null), fixture.ReadPlatformState(receipt.Id, platform));

        fixture.Events.CreateDonationReceivedEvents([("second-donation", donation.Item2, 8455L)]);
        var secondReceipt = Assert.Single(fixture.Events.GetPendingXEvents(), item => item.Text.Contains("tx[second-donation]", StringComparison.Ordinal));
        await DonationJob(fixture, platform).Execute(TestJobExecutionContext.At(XDailyPostSlot()));

        Assert.Equal((1, null), fixture.ReadPlatformState(secondReceipt.Id, platform));
        var secondBodies = await Task.WhenAll(requests.Skip(requestCount)
            .Where(request => request.Content is not null)
            .Select(request => request.Content!.ReadAsStringAsync()));
        Assert.Contains(secondBodies, body => WebUtility.UrlDecode(body)
            .Contains($"https://longevityworldcup.com/contribute?utm_content=donation-{secondReceipt.Id}#contribute", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("X")]
    [InlineData("Threads")]
    [InlineData("Facebook")]
    public async Task DonationReceivedEvent_FailedSendRemainsPendingUntilSuccessfulRetry(string platform)
    {
        var sendSucceeds = false;
        using var fixture = SocialJobFixture.Create(
            enableThreads: true,
            responseOverride: _ => sendSucceeds
                ? new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"data":{"id":"tweet-1"},"id":"post-1","status":"FINISHED"}""")
                }
                : new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent("""{"error":{"message":"Invalid parameter","code":100}}""")
                });
        fixture.Events.CreateDonationReceivedEvents([("donation-transaction", DateTime.UtcNow, 8455L)]);
        var receipt = Assert.Single(fixture.Events.GetPendingXEvents());

        await DonationJob(fixture, platform).Execute(TestJobExecutionContext.At(XDailyPostSlot()));

        Assert.NotEmpty(DonationRequests(fixture, platform));
        Assert.Equal((0, null), fixture.ReadPlatformState(receipt.Id, platform));

        sendSucceeds = true;
        await DonationJob(fixture, platform).Execute(TestJobExecutionContext.At(XDailyPostSlot()));

        Assert.Equal((1, null), fixture.ReadPlatformState(receipt.Id, platform));
    }

    [Theory]
    [InlineData("X", SocialEventSkipReason.UnsupportedEventPayload)]
    [InlineData("Threads", SocialEventSkipReason.UnsupportedEventPayload)]
    [InlineData("Facebook", SocialEventSkipReason.UnsupportedEventPayload)]
    public async Task DonationReceivedEvent_InvalidReceiptDoesNotSend(string platform, SocialEventSkipReason expectedReason)
    {
        using var fixture = SocialJobFixture.Create(enableThreads: true);
        BlockPeriodicReminders(fixture);
        var eventId = fixture.InsertEvent(
            EventType.DonationReceived,
            "tx[donation-transaction] sats[0]",
            DateTime.UtcNow,
            xProcessed: 0,
            threadsProcessed: 0,
            facebookProcessed: 0);

        await DonationJob(fixture, platform).Execute(TestJobExecutionContext.At(XDailyPostSlot()));

        Assert.Empty(DonationRequests(fixture, platform));
        Assert.Equal((1, expectedReason.ToString()), fixture.ReadPlatformState(eventId, platform));
    }

    [Fact]
    public async Task CancelledSocialJobs_DoNotSendRequests()
    {
        using var fixture = SocialJobFixture.Create();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        IJob[] jobs = [fixture.CreateXJob(), fixture.CreateThreadsJob(), fixture.CreateFacebookJob()];

        foreach (var job in jobs)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                await job.Execute(TestJobExecutionContext.Now(), cancellation.Token));
        }

        Assert.Empty(fixture.XRequests);
        Assert.Empty(fixture.ThreadsRequests);
        Assert.Empty(fixture.FacebookRequests);
    }

    [Fact]
    public void BecameProAndBiologicalAgeImprovedEvents_AreWebsiteOnly()
    {
        using var fixture = SocialJobFixture.Create();
        var occurredAtUtc = new DateTime(2026, 6, 7, 12, 0, 0, DateTimeKind.Utc);

        fixture.Events.CreateBecameProEvents(new[] { ("alice", occurredAtUtc) });
        fixture.Events.CreateBiologicalAgeImprovementEvents(new[] { ("bob", occurredAtUtc, "pheno", 44.2, 41.8) });

        var rows = fixture.Database.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText =
                """
                SELECT Type, VisibleOnWebsite, SlackProcessed, XProcessed, ThreadsProcessed, FacebookProcessed
                FROM Events
                WHERE Type IN (@becamePro, @bioImproved)
                ORDER BY Type;
                """;
            cmd.Parameters.AddWithValue("@becamePro", (int)EventType.BecamePro);
            cmd.Parameters.AddWithValue("@bioImproved", (int)EventType.BiologicalAgeImproved);

            var result = new List<(EventType Type, int VisibleOnWebsite, int SlackProcessed, int XProcessed, int ThreadsProcessed, int FacebookProcessed)>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                result.Add((
                    (EventType)reader.GetInt32(0),
                    reader.GetInt32(1),
                    reader.GetInt32(2),
                    reader.GetInt32(3),
                    reader.GetInt32(4),
                    reader.GetInt32(5)));
            }

            return result;
        });

        Assert.Collection(
            rows,
            row =>
            {
                Assert.Equal(EventType.BecamePro, row.Type);
                Assert.Equal(1, row.VisibleOnWebsite);
                Assert.Equal(1, row.SlackProcessed);
                Assert.Equal(1, row.XProcessed);
                Assert.Equal(1, row.ThreadsProcessed);
                Assert.Equal(1, row.FacebookProcessed);
            },
            row =>
            {
                Assert.Equal(EventType.BiologicalAgeImproved, row.Type);
                Assert.Equal(1, row.VisibleOnWebsite);
                Assert.Equal(1, row.SlackProcessed);
                Assert.Equal(1, row.XProcessed);
                Assert.Equal(1, row.ThreadsProcessed);
                Assert.Equal(1, row.FacebookProcessed);
            });
    }

    [Fact]
    public void RankEventRetriesRecognizeBothLegacyAndEnrichedPlacements()
    {
        using var fixture = SocialJobFixture.Create();
        var old = DateTime.UtcNow.AddHours(-1);
        var current = DateTime.UtcNow;
        var before = new Dictionary<string, int?> { ["alice"] = 10 };
        void Emit(DateTime at, bool known) => fixture.Events.CreateNewRankEvents(
            [("alice", at, 6, "bob")], skipIfExists: true, previousRanks: known ? before : null);

        Emit(old, false);
        Emit(old, true);
        Emit(current, true);
        Emit(current, false);
        var rows = fixture.Events.GetPendingXEvents();
        Assert.Collection(rows,
            newer => Assert.Equal("slug[alice] rank[6] prev[bob] prevPlace[10]", newer.Text),
            older => Assert.Equal("slug[alice] rank[6] prev[bob]", older.Text));
    }

    [Fact]
    public async Task BroadcastQueuesLeadWithTheOverallClimbEvenWhenTheSecondaryPodiumIsNewer()
    {
        using var fixture = SocialJobFixture.Create(seedLeaderboardAssets: true, seedMatureRoster: true, seedUnrankedAthlete: true);
        BlockPeriodicReminders(fixture);
        var now = DateTime.UtcNow;
        var store = new SocialDeliveryStore(fixture.Database);
        string Add(EventType type, string text, int seconds) => fixture.InsertEvent(type, text, now.AddSeconds(seconds),
            xProcessed: 0, threadsProcessed: 0, facebookProcessed: 0);

        // Use the published roster so database refreshes preserve the queue's test ranks.
        var rankedSlugs = fixture.Athletes.GetLeagueSlugsInRankOrder("ultimate");
        Assert.True(rankedSlugs.Count >= 10);
        var overallSlug = rankedSlugs[5];
        var previousSlug = rankedSlugs[9];
        var overallAthlete = fixture.Athletes.GetAthleteSnapshot(overallSlug)!;
        var overallName = overallAthlete["Name"]!.GetValue<string>();
        var unrankedAthlete = fixture.Athletes.GetAthleteSnapshot("unranked_fixture");
        Assert.NotNull(unrankedAthlete);
        Assert.Null(unrankedAthlete["CurrentPlacement"]);
        var rank = $"slug[{overallSlug}] rank[6] prev[{previousSlug}] prevPlace[10]";
        var unranked = Add(EventType.NewRank, "slug[unranked_fixture] rank[2]", -7);
        var superseded = Add(EventType.NewRank, $"slug[{overallSlug}] rank[4]", -6);
        var overall = Add(EventType.NewRank, rank, -5);
        var clock = Add(EventType.PhenoAgeTop10Change, $"slug[{overallSlug}] place[9] ageReduction[-18]", -4);
        var title = Add(EventType.BadgeAward, $"slug[{overallSlug}] badge[Age reduction] cat[Generation] val[Millennial] place[1]", -3);
        var improvement = Add(EventType.AgeImprovementTop10Change,
            $"slug[{overallSlug}] clock[pheno] place[3] improvement[-6.36] ageReduction[-18]", -2);
        var lowerOverall = Add(EventType.NewRank, "slug[another] rank[10]", -1);

        string[] expected = [unranked, superseded, overall, lowerOverall, clock, title, improvement];
        Assert.Equal(expected, fixture.Events.GetPendingXEvents().Select(e => e.Id));
        Assert.Equal(expected, fixture.Events.GetPendingThreadsEvents().Select(e => e.Id));
        Assert.Equal(unranked, Assert.Single(fixture.Events.GetPendingFacebookEvents(limit: 1)).Id);
        var ids = expected.ToHashSet();
        Assert.Equal(expected, store.GetPending(SocialDeliveryStore.WebPush, false, now)
            .Where(candidate => ids.Contains(candidate.Event.Id)).Select(candidate => candidate.Event.Id));

        await fixture.CreateFacebookJob().Execute(TestJobExecutionContext.Now());
        var post = Assert.Single(fixture.FacebookRequests);
        Assert.Equal((1, nameof(SocialEventSkipReason.SupersededUltimateRank)), fixture.ReadPlatformState(unranked, "Facebook"));
        Assert.Equal((1, nameof(SocialEventSkipReason.SupersededUltimateRank)), fixture.ReadPlatformState(superseded, "Facebook"));
        Assert.Contains($"{overallName} went from #10 to #6 in the Ultimate League.",
            WebUtility.UrlDecode(await post.Content!.ReadAsStringAsync()));
        Assert.Contains("from #10 to #6", XMessageBuilder.ForEventText(EventType.NewRank, rank, slug => slug));
        Assert.Equal((1, null), fixture.ReadPlatformState(overall, "Facebook"));
        Assert.Equal((0, null), fixture.ReadPlatformState(improvement, "Facebook"));
    }

    [Fact]
    public async Task FacebookJob_SkipsUnsupportedRowsBeforePostingCustomEvent()
    {
        using var fixture = SocialJobFixture.Create(facebookSendSucceeds: true);
        var rankId = fixture.InsertEvent(EventType.NewRank, "slug[alice] rank[11]", DateTime.UtcNow, facebookProcessed: 0);
        var badgeId = fixture.InsertEvent(EventType.BadgeAward, "slug[alice] badge[Crowd Age - lowest] cat[Global] val[] place[1]", DateTime.UtcNow.AddMinutes(-1), facebookProcessed: 0);
        var customId = fixture.InsertEvent(
            EventType.CustomEvent,
            "Announcement\n\nThis should still publish after unsupported Facebook rows are cleared.",
            DateTime.UtcNow.AddMinutes(-2),
            xProcessed: 1,
            threadsProcessed: 1,
            facebookProcessed: 0,
            facebookSkipReason: SocialEventSkipReason.EmptyMessage.ToString());

        await fixture.CreateFacebookJob().Execute(TestJobExecutionContext.Now());

        Assert.Equal((1, SocialEventSkipReason.UnsupportedEventPayload.ToString()), fixture.ReadPlatformState(rankId, "Facebook"));
        Assert.Equal((1, SocialEventSkipReason.YoungestLookingBadge.ToString()), fixture.ReadPlatformState(badgeId, "Facebook"));
        Assert.Equal((1, null), fixture.ReadPlatformState(customId, "Facebook"));
        Assert.Single(fixture.Events.PublishedCustomPostsSince(SocialPlatform.Facebook, DateTime.UtcNow.AddMinutes(-1)));
        Assert.Single(fixture.FacebookRequests);
    }

    [Theory]
    [InlineData(EventType.NewRank)]
    [InlineData(EventType.AgeImprovementTop10Change)]
    [InlineData(EventType.PhenoAgeTop10Change)]
    public async Task FacebookJob_PostsEligibleAthleteEventsOnceAndKeepsSubjectCooldown(EventType type)
    {
        using var fixture = SocialJobFixture.Create(seedLeaderboardAssets: true, seedMatureRoster: true);
        BlockPeriodicReminders(fixture);
        fixture.FacebookFillerLog.LogPost(DateTime.UtcNow, FillerType.Top3Leaderboard, "test cooldown");
        fixture.FacebookFillerLog.LogPost(DateTime.UtcNow, FillerType.StatisticalInsight, "test cooldown");
        var field = fixture.Athletes.GetPublicLeaderboard();
        var slug = type switch
        {
            EventType.AgeImprovementTop10Change => field.Order("ultimate").First(a =>
                field.ImprovementEntry(a.Row.Slug, "pheno") is { Rank: <= 3, Improvement: < 0 }).Row.Slug,
            EventType.PhenoAgeTop10Change => field.Order("pheno")[2].Row.Slug,
            _ => field.Order("ultimate")[0].Row.Slug
        };
        var raw = type switch
        {
            EventType.NewRank => $"slug[{slug}] rank[1] prev[siim_land]",
            EventType.PhenoAgeTop10Change => $"slug[{slug}] place[3] prevPlace[8] ageReduction[-20.4]",
            _ => $"slug[{slug}] clock[pheno] place[{field.ImprovementEntry(slug, "pheno")!.Rank}] prevPlace[8] improvement[-4.5] ageReduction[-20.4]"
        };
        var other = field.Order("ultimate").First(a => a.Row.Slug != slug && field.CrowdEntry(a.Row.Slug) is null);
        var stale = fixture.InsertEvent(EventType.CrowdAgeTop10Change,
            $"slug[{other.Row.Slug}] place[3] prevPlace[8] crowdAge[35.2] crowdCount[123]", DateTime.UtcNow.AddMinutes(-1), facebookProcessed: 0);
        var id = fixture.InsertEvent(type, raw, DateTime.UtcNow, facebookProcessed: 0);
        await fixture.CreateFacebookJob().Execute(TestJobExecutionContext.Now());
        Assert.Equal((1, null), fixture.ReadPlatformState(id, "Facebook"));
        var request = Assert.Single(fixture.FacebookRequests);
        var body = WebUtility.UrlDecode(await request.Content!.ReadAsStringAsync());
        Assert.EndsWith("/photos", request.RequestUri!.AbsolutePath);
        Assert.Contains("url=https://", body);
        Assert.Contains(field.Standings.SocialDirectory.DisplayName(slug), body);
        Assert.DoesNotContain("slug[", body);
        // Force the startup-rescan ordering that used to recreate cleared milestones.
        // This must not queue another post while the athlete is on subject cooldown.
        await (Task)typeof(AthleteDataService)
            .GetMethod("ReloadFromSourceAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(fixture.Athletes, [CancellationToken.None])!;
        var duplicateSubject = fixture.InsertEvent(type, raw, DateTime.UtcNow.AddSeconds(1), facebookProcessed: 0);
        await fixture.CreateFacebookJob().Execute(TestJobExecutionContext.Now());
        Assert.Single(fixture.FacebookRequests);
        Assert.Equal((0, null), fixture.ReadPlatformState(duplicateSubject, "Facebook"));
        Assert.Equal((1, nameof(SocialEventSkipReason.SupersededResult)), fixture.ReadPlatformState(stale, "Facebook"));
    }

    [Fact]
    public async Task XJob_MarksStalePrimaryEventSkipped()
    {
        using var fixture = SocialJobFixture.Create(xSendSucceeds: true);
        var eventId = fixture.InsertEvent(
            EventType.NewRank,
            "slug[alice] rank[1]",
            DateTime.UtcNow.AddDays(-8),
            xProcessed: 0);

        await fixture.CreateXJob().Execute(TestJobExecutionContext.At(XDailyPostSlot()));

        Assert.Equal((1, SocialEventSkipReason.StalePrimaryEvent.ToString()), fixture.ReadPlatformState(eventId, "X"));
    }

    [Fact]
    public async Task ThreadsJob_MarksUnsupportedBadgeSkipped()
    {
        using var fixture = SocialJobFixture.Create();
        var eventId = fixture.InsertEvent(
            EventType.BadgeAward,
            "slug[alice] badge[Crowd Age - lowest] cat[Global] val[] place[1]",
            DateTime.UtcNow,
            threadsProcessed: 0);

        await fixture.CreateThreadsJob().Execute(TestJobExecutionContext.Now());

        Assert.Equal((1, SocialEventSkipReason.YoungestLookingBadge.ToString()), fixture.ReadPlatformState(eventId, "Threads"));
        Assert.Empty(fixture.ThreadsRequests);
    }

    [Fact]
    public async Task XLeaderUsesCurrentRunnerUpAndOnlySkipsAfterPublishedCustomCoverage()
    {
        using var fixture = SocialJobFixture.Create(seedLeaderboardAssets: true);
        BlockPeriodicReminders(fixture);
        var field = fixture.Athletes.GetPublicLeaderboard();
        var slug = field.Order("ultimate")[0].Row.Slug;
        var now = DateTime.UtcNow.AddMinutes(-3);
        var rank = $"slug[{slug}] rank[1] prev[stale]";
        var custom = fixture.InsertEvent(EventType.CustomEvent, $"[mention]({slug}) took first place.", now);
        var first = fixture.InsertEvent(EventType.NewRank, rank, now, xProcessed: 0);
        var context = TestJobExecutionContext.At(XDailyPostSlot());
        await fixture.CreateXJob().Execute(context);
        Assert.Equal((1, null), fixture.ReadPlatformState(first, "X"));
        Assert.Equal(2, fixture.XRequests.Count);
        var text = JsonNode.Parse(await fixture.XRequests.Last().Content!.ReadAsStringAsync())!["text"]!.GetValue<string>();
        Assert.Contains("Ultimate League", text);
        Assert.DoesNotContain("stale", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("utm_campaign=newrank", text);
        Assert.DoesNotContain("🔥", text);
        var front = field.Order("ultimate").Take(2).Select(a => a.Row.Slug);
        Assert.Equal($"league[ultimate] slugs[{string.Join(", ", front)}]",
            fixture.XFillerLog.LastToken(FillerType.Top3Leaderboard, "league[ultimate]"));

        fixture.XEvents.History!.Record("988", "CustomEvent", null, custom, null);
        fixture.XFillerLog.LogPost(DateTime.UtcNow, FillerType.Top3Leaderboard, "league[ultimate]");
        var next = fixture.InsertEvent(EventType.NewRank, rank, now, xProcessed: 0);
        await fixture.CreateXJob().Execute(context);
        Assert.Equal((1, nameof(SocialEventSkipReason.AlreadyCoveredOnX)), fixture.ReadPlatformState(next, "X"));
        Assert.Equal(2, fixture.XRequests.Count);
    }

    [Fact]
    public void XRoundupRequiresDistinctAthletesOnOneClockAndRespectsThePostLimit()
    {
        static XRacePosts.Move Move(string slug, string clock) => new(new RankedSocialEvent(slug, EventType.AgeImprovementTop10Change,
            "", DateTime.UtcNow, 5, true, new SocialHeadline(SocialHeadlineTier.SecondaryLeaderboard, 5, slug)),
            clock, false, $"#5  {slug}, down 2 years");
        var first = Move("alice", "pheno");
        var otherClock = Move("bob", "bortz");
        Assert.Null(XRacePosts.Roundup([first, first, otherClock]));
        var roundup = XRacePosts.Roundup([first, otherClock, Move("chris", "pheno"), Move(new string('a', 250), "pheno")]);
        Assert.True(roundup.HasValue);
        Assert.Equal(["alice", "chris"], roundup.Value.Moves.Select(m => m.Event.Id));
        Assert.DoesNotContain("bob", roundup.Value.Message);
        Assert.EndsWith("/league/improvement", roundup.Value.Message);
    }

    [Fact]
    public async Task XReceiptIsMeasuredOnceAfterSevenDaysWithUserContext()
    {
        var clock = new ScheduledTimeProvider(DateTimeOffset.UtcNow);
        using var fixture = SocialJobFixture.Create(clock: clock, responseOverride: request =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(request.Method == HttpMethod.Post ? """{"data":{"id":"999"}}""" :
                    """{"data":{"id":"999","public_metrics":{"impression_count":141},"non_public_metrics":{"url_link_clicks":0}}}""")
            });
        const string link = "https://longevityworldcup.com/athlete/someone?ctx=pheno#results";
        Assert.True(await fixture.XEvents.TrySendPostAsync("Two tests.\n\n" + link, null, "Top3Leaderboard", variant: "race"));
        var text = JsonNode.Parse(await Assert.Single(fixture.XRequests).Content!.ReadAsStringAsync())!["text"]!.GetValue<string>();
        Assert.Contains("?ctx=pheno&utm_source=x&utm_medium=social&utm_campaign=top3leaderboard&utm_content=race-", text);
        Assert.EndsWith("#results", text);
        Assert.Null(XPostHistory.TagLink("https://example.org/article", "CustomEvent", null).Code);
        Assert.Null(XPostHistory.TagLink(link.Replace("ctx", "utm_content"), "CustomEvent", null).Code);

        var job = fixture.CreateXJob();
        var offSlot = TestJobExecutionContext.At(XDailyPostSlot().AddMinutes(10));
        clock.Advance(TimeSpan.FromDays(7) - TimeSpan.FromSeconds(1));
        await job.Execute(offSlot);
        Assert.Single(fixture.XRequests);
        clock.Advance(TimeSpan.FromSeconds(1));
        await job.Execute(offSlot);
        await job.Execute(offSlot);
        var read = Assert.Single(fixture.XRequests, r => r.Method == HttpMethod.Get);
        Assert.Equal("/2/tweets/999", read.RequestUri!.AbsolutePath);
        Assert.Equal("OAuth", read.Headers.Authorization!.Scheme);
        fixture.Database.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = "SELECT LinkCode, Impressions, UrlClicks, ProfileClicks FROM XPosts WHERE TweetId = '999'";
            using var row = cmd.ExecuteReader();
            Assert.True(row.Read());
            Assert.Contains(row.GetString(0), text);
            Assert.Equal(141, row.GetInt32(1));
            Assert.Equal(0, row.GetInt32(2));
            Assert.True(row.IsDBNull(3));
        });
    }

    [Fact]
    public async Task XJob_SubjectCooldownLeavesEventUnprocessed()
    {
        using var fixture = SocialJobFixture.Create(xSendSucceeds: true);
        fixture.XFillerLog.LogSubjectPost(DateTime.UtcNow.AddHours(-1), "event[seed]", "alice");
        var eventId = fixture.InsertEvent(
            EventType.NewRank,
            "slug[alice] rank[1]",
            DateTime.UtcNow,
            xProcessed: 0);

        await fixture.CreateXJob().Execute(TestJobExecutionContext.At(XDailyPostSlot()));

        Assert.Equal((0, null), fixture.ReadPlatformState(eventId, "X"));
    }

    [Fact]
    public async Task DailyReminders_RespectPlatformOrderAfterCooldownExpires()
    {
        using var fixture = SocialJobFixture.Create(enableThreads: true);
        var now = DateTime.UtcNow;
        FillerPostLogStore[] histories = [fixture.XFillerLog, fixture.ThreadsFillerLog, fixture.FacebookFillerLog];
        foreach (var history in histories)
            history.LogPost(now.AddYears(-1), FillerType.HistoryDocument, HistoryDocumentReminderPost.InfoToken);

        await fixture.CreateXJob().Execute(TestJobExecutionContext.At(XDailyPostSlot()));
        await fixture.CreateThreadsJob().Execute(TestJobExecutionContext.At(XDailyPostSlot()));
        await fixture.CreateFacebookJob().Execute(TestJobExecutionContext.At(XDailyPostSlot()));

        // X and Threads lead with History. Facebook chooses the never-posted Ruleset first.
        foreach (var history in histories)
        {
            var facebook = history == fixture.FacebookFillerLog;
            Assert.Equal(!facebook, history.IsOnCooldownForType(FillerType.HistoryDocument, TimeSpan.FromDays(1)));
            Assert.Equal(facebook, history.IsOnCooldownForType(FillerType.Ruleset, TimeSpan.FromDays(1)));
        }

        var page = new XFallbackPosts(fixture.Athletes.GetPublicLeaderboard(), fixture.FacebookFillerLog);
        var historyDetail = FillerPostOptions.ReminderFor(FillerType.HistoryDocument)!;
        Assert.Null(page.Reminder(historyDetail, DateTime.UtcNow.AddDays(27)));
        Assert.NotNull(page.Reminder(historyDetail, DateTime.UtcNow.AddDays(29)));
    }

    [Fact]
    public async Task XJob_Top3FillerUploadsCurrentLeagueImageAndKeepsLeagueLink()
    {
        using var fixture = SocialJobFixture.Create(xSendSucceeds: true, seedLeaderboardAssets: true);
        var nowUtc = DateTime.UtcNow;
        BlockPeriodicReminders(fixture);
        var runnerUp = fixture.Athletes.GetTop3SlugsForLeague("ultimate")[1];
        fixture.XFillerLog.LogPost(nowUtc.AddDays(-8), FillerType.Top3Leaderboard, $"league[ultimate] slugs[{runnerUp}, second, third]");

        Assert.True(fixture.LeagueImages.TryGetCurrentPayload("ultimate", out var expectedPayload));
        Assert.Equal(3, expectedPayload.Top3Slugs.Count);

        await fixture.CreateXJob().Execute(TestJobExecutionContext.At(XDailyPostSlot()));

        Assert.Collection(
            fixture.XRequests,
            request => Assert.Equal("/1.1/media/upload.json", request.RequestUri?.AbsolutePath),
            request => Assert.Equal("/2/tweets", request.RequestUri?.AbsolutePath));

        var tweetJson = await fixture.XRequests[1].Content!.ReadAsStringAsync();
        Assert.Contains("https://longevityworldcup.com/leaderboard", tweetJson, StringComparison.Ordinal);
        Assert.Contains("\"media_ids\":[\"media-1\"]", tweetJson, StringComparison.Ordinal);

        Assert.Contains("utm_campaign=top3leaderboard", tweetJson);
        Assert.Contains(" overtook ", tweetJson);

        var renderDirectory = Path.Combine(fixture.Env.WebRootPath, "generated", "og", "league");
        var renderedImagePath = Assert.Single(Directory.GetFiles(renderDirectory, "ultimate-*.png"));
        using var image = await Image.LoadAsync(renderedImagePath);
        Assert.Equal(1200, image.Width);
        Assert.Equal(630, image.Height);
        Assert.True(fixture.XFillerLog.IsOnCooldownForType(FillerType.Top3Leaderboard, TimeSpan.FromDays(7), nowUtc.AddMinutes(1)));
    }

    [Fact]
    public async Task XJob_Top3FillerUploadFailureLeavesPostRetryable()
    {
        using var fixture = SocialJobFixture.Create(
            xSendSucceeds: true,
            seedLeaderboardAssets: true,
            xMediaUploadSucceeds: false);
        var nowUtc = DateTime.UtcNow;
        BlockPeriodicReminders(fixture);
        var runnerUp = fixture.Athletes.GetTop3SlugsForLeague("ultimate")[1];
        fixture.XFillerLog.LogPost(nowUtc.AddDays(-8), FillerType.Top3Leaderboard, $"league[ultimate] slugs[{runnerUp}, second, third]");

        await fixture.CreateXJob().Execute(TestJobExecutionContext.At(XDailyPostSlot()));

        var uploadRequest = Assert.Single(fixture.XRequests);
        Assert.Equal("/1.1/media/upload.json", uploadRequest.RequestUri?.AbsolutePath);
        Assert.False(fixture.XFillerLog.IsOnCooldownForType(FillerType.Top3Leaderboard, TimeSpan.FromDays(7), nowUtc.AddMinutes(1)));
    }

    [Fact]
    public async Task FacebookJob_SendFailureLeavesCustomEventRetryable()
    {
        using var fixture = SocialJobFixture.Create(facebookSendSucceeds: false);
        var eventId = fixture.InsertEvent(
            EventType.CustomEvent,
            "Retry me\n\nFacebook should leave this pending when the API send fails.",
            DateTime.UtcNow,
            xProcessed: 1,
            threadsProcessed: 1,
            facebookProcessed: 0);

        await fixture.CreateFacebookJob().Execute(TestJobExecutionContext.Now());

        Assert.Equal((0, null), fixture.ReadPlatformState(eventId, "Facebook"));
        Assert.Equal(2, fixture.FacebookRequests.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task XSend_RetriesMissingPostIdWithTheSameTextAndMedia(bool retrySucceeds)
    {
        var attempts = 0;
        using var fixture = SocialJobFixture.Create(responseOverride: _ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(++attempts == 2 && retrySucceeds
                    ? """{"data":{"id":"tweet-1"}}"""
                    : "{}")
            });

        var sent = await fixture.XEvents.TrySendAsync("Keep the original caption", ["media-1"]);

        Assert.Equal(retrySucceeds, sent);
        Assert.Equal(2, attempts);
        foreach (var request in fixture.XRequests)
        {
            Assert.Equal("/2/tweets", request.RequestUri?.AbsolutePath);
            var body = await request.Content!.ReadAsStringAsync();
            Assert.Contains("\"text\":\"Keep the original caption\"", body, StringComparison.Ordinal);
            Assert.Contains("\"media_ids\":[\"media-1\"]", body, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("/me/threads")]
    [InlineData("/container")]
    [InlineData("/me/threads_publish")]
    public async Task ThreadsJob_KeepsEventPendingUntilAccountCheckpointClears(string blockedPath)
    {
        var blocked = true;
        using var fixture = SocialJobFixture.Create(enableThreads: true, seedLeaderboardAssets: true, responseOverride: request =>
        {
            if (blocked && request.RequestUri!.AbsolutePath == blockedPath)
                return new HttpResponseMessage(HttpStatusCode.Unauthorized)
                {
                    Content = new StringContent("""{"error":{"type":"OAuthException","code":190,"error_subcode":0,"message":"Error validating access token: This Threads account needs to complete a checkpoint before it can access this app."}}""")
                };

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"id":"container","status":"FINISHED"}""") };
        });
        var winner = fixture.Athletes.GetLeagueSlugsInRankOrder("ultimate").First();
        var id = fixture.InsertEvent(EventType.NewRank, $"slug[{winner}] rank[1]", DateTime.UtcNow, threadsProcessed: 0);
        var job = fixture.CreateThreadsJob();

        await job.Execute(TestJobExecutionContext.Now());

        Assert.Equal((0, null), fixture.ReadPlatformState(id, "Threads"));
        Assert.Equal(blockedPath, fixture.ThreadsRequests.Last().RequestUri!.AbsolutePath);
        Assert.DoesNotContain(fixture.ThreadsRequests, r => r.RequestUri!.AbsolutePath == "/refresh_access_token");

        blocked = false;
        fixture.ThreadsRequests.Clear();
        await job.Execute(TestJobExecutionContext.Now());

        Assert.Equal((1, null), fixture.ReadPlatformState(id, "Threads"));
        Assert.Equal(["/me/threads", "/container", "/me/threads_publish"], fixture.ThreadsRequests.Select(r => r.RequestUri!.AbsolutePath));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThreadsSend_DoesNotRestartAfterPermanentClientFailure(bool imagePost)
    {
        using var fixture = SocialJobFixture.Create(
            enableThreads: true,
            responseOverride: _ => new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent("""{"error":{"message":"Invalid parameter","code":100}}""")
            });

        var sent = imagePost
            ? await fixture.ThreadsEvents.TrySendImageAsync("Keep the original caption", " https://example.test/image.png ")
            : await fixture.ThreadsEvents.TrySendAsync("Keep the original caption");

        Assert.False(sent);
        var request = Assert.Single(fixture.ThreadsRequests);
        Assert.Equal("/me/threads", request.RequestUri?.AbsolutePath);
        var body = await request.Content!.ReadAsStringAsync();
        Assert.Contains(imagePost ? "media_type=IMAGE" : "media_type=TEXT", body, StringComparison.Ordinal);
        if (imagePost)
            Assert.Contains("image_url=https%3A%2F%2Fexample.test%2Fimage.png", body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task FacebookSend_RetriesMissingPostIdWithTheSamePayload(bool imagePost, bool retrySucceeds)
    {
        var attempts = 0;
        using var fixture = SocialJobFixture.Create(
            seedLeaderboardAssets: imagePost,
            responseOverride: _ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(++attempts == 2 && retrySucceeds
                    ? """{"id":"facebook-1"}"""
                    : "{}")
            });

        // A long title selects image mode; the rendered headline stays bounded.
        var sent = imagePost
            ? await fixture.FacebookEvents.TrySendEventAsync(
                EventType.CustomEvent,
                new string('a', 63207) + "\n\nRead [details](https://example.test).",
                "retry-image")
            : await fixture.FacebookEvents.TrySendAsync("Keep the original caption");

        Assert.Equal(retrySucceeds, sent);
        Assert.Equal(2, attempts);
        Assert.All(fixture.FacebookRequests, request =>
            Assert.Equal(imagePost ? "/v23.0/page-id/photos" : "/v23.0/page-id/feed", request.RequestUri?.AbsolutePath));
        var firstBody = await fixture.FacebookRequests[0].Content!.ReadAsStringAsync();
        Assert.Equal(firstBody, await fixture.FacebookRequests[1].Content!.ReadAsStringAsync());
        if (imagePost)
        {
            var directory = Path.Combine(fixture.Env.WebRootPath, "generated", "custom-events");
            var path = Assert.Single(Directory.GetFiles(directory, "retry-image-*.png"));
            var png = await File.ReadAllBytesAsync(path);
            var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(png));
            Assert.Equal($"retry-image-{hash}.png", Path.GetFileName(path));
            var fields = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(firstBody);
            Assert.Equal($"https://longevityworldcup.com/generated/custom-events/retry-image-{hash}.png", fields["url"].ToString());
        }
        else
        {
            Assert.Contains("message=Keep+the+original+caption", firstBody, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task FacebookJob_CustomEventClaimPreventsImmediateDispatchDuplicate()
    {
        SocialJobFixture? callbackFixture = null;
        var immediateDispatchTriggered = false;
        using var fixture = SocialJobFixture.Create(
            facebookSendSucceeds: true,
            onFacebookRequest: async () =>
            {
                if (immediateDispatchTriggered)
                    return;

                immediateDispatchTriggered = true;
                await callbackFixture!.Events.DispatchPendingEventsAsync();
            });
        callbackFixture = fixture;
        var eventId = fixture.InsertEvent(
            EventType.CustomEvent,
            "Race test\n\nOnly one Facebook request should be made.",
            DateTime.UtcNow,
            slackProcessed: 1,
            xProcessed: 1,
            threadsProcessed: 1,
            facebookProcessed: 0);

        await fixture.CreateFacebookJob().Execute(TestJobExecutionContext.Now());

        Assert.True(immediateDispatchTriggered);
        Assert.Equal((1, null), fixture.ReadPlatformState(eventId, "Facebook"));
        Assert.Single(fixture.FacebookRequests);
    }

    [Fact]
    public async Task ImmediateDispatch_SchedulesItsOwnWakeupForAFutureArticle()
    {
        var clock = new ScheduledTimeProvider(DateTimeOffset.UtcNow);
        var sent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var fixture = SocialJobFixture.Create(clock: clock, enableEventDispatch: true,
            onFacebookRequest: () => { sent.TrySetResult(); return Task.CompletedTask; });
        var delay = TimeSpan.FromMinutes(5);
        var events = fixture.Events;
        events.CreateCustomEvent("Future news", "Read the new article.", clock.GetUtcNow().Add(delay).UtcDateTime,
            deliveryTargets: new(true, false, false, false, true));

        await events.StartAsync(default);
        try
        {
            events.StartEventDispatch();
            var alarm = await clock.Scheduled.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(delay, alarm.Delay);
            Assert.Empty(fixture.FacebookRequests);
            clock.Advance(delay);
            alarm.Wake();
            await sent.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            await events.StopAsync(default);
        }
        Assert.Single(fixture.FacebookRequests);
    }

    [Fact]
    public async Task AthleteMediaStartsQuietlyAndPublishesOneSharedStoryAcrossTheSelectedQueues()
    {
        var clock = new ScheduledTimeProvider(new DateTimeOffset(2030, 1, 1, 23, 55, 0, TimeSpan.Zero));
        using var fixture = SocialJobFixture.Create(clock: clock, enableEventDispatch: true, seedLeaderboardAssets: true);
        var events = fixture.Events;
        var (_, placements) = fixture.Athletes.GetMediaForAnnouncements();
        var targets = new CustomEventDeliveryTargets(true, false, true, false, true, SendToBluesky: true);
        var archive = new AthleteMediaStory("original", "Old interview", "Immortal Combat", "listen", "audio", new() { ["max"] = "with" }, "https://example.org/original");
        events.PublishNextAthleteStory([archive], placements, targets);
        Assert.DoesNotContain(events.PublicFeed.Items, e => e.Type == EventType.CustomEvent);

        var merged = archive with { Id = "full-interview", FormerIds = [archive.Id] };
        var episode = archive with { Id = "training", Title = "Training", Url = "https://example.org/training" };
        var panel = new AthleteMediaStory("panel", "Race day", "Immortal Combat", "watch", "panel",
            new() { ["max"] = "with", ["benjamin_garden"] = "with" }, "https://www.youtube.com/watch?v=se17uhF1WK8&t=23", new DateOnly(2030, 1, 1));
        events.PublishNextAthleteStory([episode, merged, panel], placements, targets);
        var first = Assert.Single(events.PublicFeed.Items, e => e.Type == EventType.CustomEvent);
        Assert.Equal("Max and Benjamin Garden were featured in a new episode of our podcast",
            CustomEventMarkup.ToPlainText(CustomEventMarkup.SplitTitleAndContent(first.Text).Title));
        Assert.Contains("[Race day · Immortal Combat]", first.Text);
        Assert.Equal(panel.Url, CustomEventMarkup.GetSingleHyperlink(first.Text));
        Assert.Equal(panel.Url, first.MediaUrl);
        var deliveries = new SocialDeliveryStore(fixture.Database);
        var queued = Assert.Single(deliveries.GetPending(SocialDeliveryStore.Bluesky, true, clock.GetUtcNow())).Event;
        Assert.Equal(first.Id, queued.Id);
        Assert.Equal(panel.Url, queued.MediaUrl);
        Assert.EndsWith(panel.Url, RedditPost.Build(queued, "", slug => slug)!.Text);
        Assert.Empty(deliveries.GetPending(SocialDeliveryStore.WebPush, true, clock.GetUtcNow()));
        await events.DispatchPendingEventsAsync();
        await events.DispatchPendingEventsAsync();
        var tweet = JsonNode.Parse(await Assert.Single(fixture.XRequests).Content!.ReadAsStringAsync())!["text"]!.GetValue<string>();
        Assert.StartsWith("Race day\n\n", tweet);
        Assert.Contains(" on Immortal Combat", tweet);
        Assert.EndsWith(panel.Url, tweet);
        Assert.DoesNotContain("/stories", tweet);
        Assert.Contains(panel.Url, WebUtility.UrlDecode(await Assert.Single(fixture.FacebookRequests).Content!.ReadAsStringAsync()));

        var edited = panel with { Title = "Race day, revisited", Url = "https://example.org/panel",
            Format = "interview", Credits = new() { ["max"] = "with" } };
        events.SyncAthleteMediaAnnouncements([edited], AthleteSlug.ToDisplayName);
        var updated = Assert.Single(events.PublicFeed.Items, e => e.Id == first.Id);
        Assert.StartsWith("[mention](max) was featured in a new episode of our podcast\n\n", updated.Text);
        Assert.Equal(edited.Url, updated.MediaUrl);
        Assert.DoesNotContain("our podcast", (edited with { Source = "Another show" }).Announcement());
        await events.DispatchPendingEventsAsync();
        Assert.Single(fixture.XRequests);
        Assert.Single(fixture.FacebookRequests);
        clock.Advance(TimeSpan.FromDays(1) - TimeSpan.FromTicks(1));
        events.PublishNextAthleteStory([edited, episode], placements, targets);
        Assert.Single(events.PublicFeed.Items, e => e.Type == EventType.CustomEvent);
        clock.Advance(TimeSpan.FromTicks(1));
        events.PublishNextAthleteStory([edited, episode with { Title = "Training for the mile" }], placements, targets);
        var second = Assert.Single(events.PublicFeed.Items, e => e.Type == EventType.CustomEvent && e.Id != first.Id);
        Assert.Contains("[Training for the mile · Immortal Combat]", second.Text);
        Assert.Equal(episode.Url, second.MediaUrl);
        clock.Advance(TimeSpan.FromDays(1));
        events.PublishNextAthleteStory([merged, edited, episode, archive], placements, targets);
        Assert.Equal(2, events.PublicFeed.Items.Count(e => e.Type == EventType.CustomEvent));
    }

    [Fact]
    public void AthleteMediaKeepsOutsideStoriesOutOfAnnouncementsEvenWhenAlreadyQueued()
    {
        var clock = new ScheduledTimeProvider(new DateTimeOffset(2030, 1, 1, 8, 0, 0, TimeSpan.Zero));
        using var fixture = SocialJobFixture.Create(clock: clock, enableEventDispatch: true);
        var placements = new Dictionary<string, int?> { ["host"] = 1, ["guest"] = 20 };
        void Sync(params AthleteMediaStory[] stories) =>
            fixture.Events.PublishNextAthleteStory(stories, placements, new(true, true, true, true, true, SendToBluesky: true));
        var episode = new AthleteMediaStory("episode", "Race day", "Immortal Combat", "watch", "interview",
            new() { ["guest"] = "with" }, "https://example.org/episode");
        Sync(episode with { Id = "archive" });
        var podcast = new AthleteMediaStory("holiday", "Holiday stress", "Weekly show", "listen", "audio",
            new() { ["host"] = "by", ["guest"] = "by" }, "https://example.org/holiday", new(2030, 1, 1));
        var outside = episode with { Id = "outside", Source = "Another show", Url = "https://example.org/outside" };
        var noGuest = episode with { Id = "host-only", Credits = new() { ["host"] = "by" } };
        Sync(podcast, noGuest);
        Assert.Empty(fixture.Events.GetEvents(EventType.CustomEvent));
        Sync(podcast, episode, outside with { Source = "Immortal Combat", Featured = true });
        Assert.Equal(episode.Url, Assert.Single(fixture.Events.GetEvents(EventType.CustomEvent)).MediaUrl);
        clock.Advance(TimeSpan.FromDays(1));
        Sync(podcast, episode, outside);
        Assert.Single(fixture.Events.GetEvents(EventType.CustomEvent));
        fixture.Database.Run(db =>
        {
            using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM AthleteMediaAnnouncements WHERE QueuedAtUtc IS NOT NULL;";
            Assert.Equal(0L, cmd.ExecuteScalar());
        });
    }

    [Fact]
    public void OriginalMediaAnnouncementsKeepTheirIdentityAndReceiptsWhenLinksAreRepaired()
    {
        using var fixture = SocialJobFixture.Create();
        const string old = "Interview\n\n[Watch the interview](https://longevityworldcup.com/stories#story/old)";
        var published = DateTime.UtcNow.AddDays(-1);
        var id = fixture.InsertEvent(EventType.CustomEvent, old, published);
        var manual = fixture.InsertEvent(EventType.CustomEvent, old, published.AddSeconds(1));
        fixture.Database.Run(db =>
        {
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                ALTER TABLE Events DROP COLUMN MediaStoryId;
                INSERT INTO AthleteMediaAnnouncements(StoryId,PublishedAtUtc)
                SELECT 'old', OccurredAt FROM Events WHERE Id = @id;
                """;
            cmd.Parameters.AddWithValue("@id", id);
            cmd.ExecuteNonQuery();
            EventDataService.InitializeEventSchema(db);
        });

        var story = new AthleteMediaStory("current", "M. Example — Revised title", "Radio", "listen", "audio",
            new() { ["max"] = "with" }, "https://example.org/episode?a=1&b=2#start", FormerIds: ["old"]);
        Assert.Throws<InvalidDataException>(() => (story with { Url = "https://longevityworldcup.com/stories#story/old" }).Announcement());
        var events = fixture.Events;
        events.SyncAthleteMediaAnnouncements([story], _ => "M. Example");
        events.SyncAthleteMediaAnnouncements([story], _ => "M. Example");
        var repaired = Assert.Single(events.PublicFeed.Items, item => item.Id == id);
        Assert.Equal(published, repaired.OccurredAtUtc);
        Assert.Equal(story.Url, repaired.MediaUrl);
        Assert.StartsWith("[mention](max) — Revised title\n\nRadio\n", repaired.Text);
        Assert.Equal(old, Assert.Single(events.PublicFeed.Items, item => item.Id == manual).Text);
        Assert.Equal((1, null), fixture.ReadPlatformState(id, "X"));
        foreach (var atom in new[] { false, true })
        {
            var feed = System.Xml.Linq.XDocument.Parse(System.Text.Encoding.UTF8.GetString(
                EventSyndication.Build([repaired], slug => slug, atom)));
            var entry = feed.Descendants().Single(e => e.Name.LocalName == (atom ? "entry" : "item"));
            var link = entry.Elements().Single(e => e.Name.LocalName == "link");
            Assert.Equal(story.Url, atom ? link.Attribute("href")!.Value : link.Value);
            Assert.EndsWith(id, entry.Elements().Single(e => e.Name.LocalName == (atom ? "id" : "guid")).Value);
        }
    }

    [Fact]
    public void AthleteMediaRanksEveryTurnAndNeverCatchesUpInABurst()
    {
        var clock = new ScheduledTimeProvider(new DateTimeOffset(2030, 1, 1, 8, 0, 0, TimeSpan.Zero));
        using var fixture = SocialJobFixture.Create(clock: clock, enableEventDispatch: true);
        var events = fixture.Events;
        var placements = new Dictionary<string, int?> { ["zhivko_gichev"] = null };
        void Sync(params AthleteMediaStory[] stories) =>
            events.PublishNextAthleteStory(stories, placements, new(true, false, false, false, false));
        var story = new AthleteMediaStory("archive", "Endurance", "Immortal Combat", "listen", "audio", new() { ["zhivko_gichev"] = "with" }, "https://example.org/archive");
        Sync(story);
        var older = story with { Id = "older", Url = "https://example.org/older" };
        var withdrawn = story with { Id = "withdrawn" };
        var releases = Enumerable.Range(1, 4).Select(day => story with { Id = $"episode-{day}", Url = $"https://example.org/episode-{day}", Date = new(2030, 1, day) }).ToArray();
        Sync([older, withdrawn, .. releases]);
        clock.Advance(TimeSpan.FromDays(1));
        Sync([older, .. releases]);
        clock.Advance(TimeSpan.FromDays(1));
        Sync([older, .. releases]);
        IEnumerable<string> Published() => events.PublicFeed.Items.Where(e => e.Type == EventType.CustomEvent)
            .OrderBy(e => e.OccurredAtUtc).Select(e => CustomEventMarkup.GetSingleHyperlink(e.Text)!.Split('/').Last());
        Assert.Equal(["episode-1", "episode-2", "episode-3"], Published());
        clock.Advance(TimeSpan.FromDays(10));
        Sync([older, .. releases]);
        Sync([older, .. releases]);
        Assert.Equal(4, events.PublicFeed.Items.Count(e => e.Type == EventType.CustomEvent));
        clock.Advance(TimeSpan.FromDays(1));
        Sync([older, .. releases]);
        Assert.Equal(["episode-1", "episode-2", "episode-3", "episode-4", "older"], Published());
    }

    [Fact]
    public void AthleteMediaUsesTheBestCreditAndRefreshesRankWithoutResettingRepeatBonuses()
    {
        var clock = new ScheduledTimeProvider(new DateTimeOffset(2030, 1, 1, 8, 0, 0, TimeSpan.Zero));
        using var fixture = SocialJobFixture.Create(clock: clock, enableEventDispatch: true);
        var placements = new Dictionary<string, int?> { ["first"] = 1, ["other"] = 100, ["contender"] = 200 };
        static AthleteMediaStory Story(string id, int age, Dictionary<string, string> credits) =>
            new(id, id, "Immortal Combat", "watch", "panel", credits, $"https://example.org/{id}", new DateOnly(2030, 1, 1).AddDays(-age));
        var archive = Story("archive", 30, new() { ["other"] = "with" });
        void Sync(params AthleteMediaStory[] stories) =>
            fixture.Events.PublishNextAthleteStory(stories, placements, new(true, false, false, false, false));
        Sync(archive);
        AthleteMediaStory[] batch = [
            Story("inactive", 0, new() { ["first"] = "by", ["missing"] = "with" }),
            Story("today", 0, new() { ["other"] = "with" }),
            Story("repeat", 4, new() { ["first"] = "with" }),
            Story("shared", 3, new() { ["other"] = "by", ["first"] = "with" }),
            Story("challenger", 4, new() { ["contender"] = "with" })
        ];
        Sync(batch);
        clock.Advance(TimeSpan.FromDays(1));
        Sync(batch);
        (placements["first"], placements["contender"]) = (200, 1);
        clock.Advance(TimeSpan.FromDays(1));
        Sync(batch);
        var published = fixture.Events.PublicFeed.Items.Where(e => e.Type == EventType.CustomEvent)
            .OrderBy(e => e.OccurredAtUtc).Select(e => e.MediaUrl);
        Assert.Equal(["https://example.org/shared", "https://example.org/today", "https://example.org/challenger"], published);
    }

    [Fact]
    public async Task ScheduledArticleStaysPendingAcrossDeliveryQueuesUntilItIsPublic()
    {
        var clock = new ScheduledTimeProvider(new DateTimeOffset(2030, 1, 1, 8, 0, 0, TimeSpan.Zero));
        using var fixture = SocialJobFixture.Create(clock: clock);
        var events = fixture.Events;
        var deliveries = new SocialDeliveryStore(fixture.Database);
        var publication = clock.GetUtcNow().AddMinutes(5);
        var id = events.CreateCustomEvent("Scheduled announcement", "Read the new article.",
            occurredAtUtc: publication.UtcDateTime,
            deliveryTargets: new(SendToWebpage: true, SendToSlack: true, SendToX: true, SendToThreads: true,
                SendToFacebook: true, SendToWebPush: true, SendToTelegram: true));

        int SlackState() => fixture.Database.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = "SELECT SlackProcessed FROM Events WHERE Id = @id";
            cmd.Parameters.AddWithValue("@id", id);
            return Convert.ToInt32(cmd.ExecuteScalar());
        });

        clock.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromTicks(1));
        Assert.DoesNotContain(events.PublicFeed.Items, item => item.Id == id);
        Assert.DoesNotContain(events.GetPendingXEvents(), item => item.Id == id);
        Assert.DoesNotContain(events.GetPendingThreadsEvents(), item => item.Id == id);
        Assert.DoesNotContain(events.GetPendingFacebookEvents(), item => item.Id == id);
        Assert.False(events.TryClaimPendingCustomEventForDispatch(id, SocialPlatform.Facebook));
        Assert.Empty(deliveries.GetPending(SocialDeliveryStore.WebPush, customOnly: true, clock.GetUtcNow()));
        Assert.Empty(deliveries.GetPending(SocialDeliveryStore.Telegram, customOnly: false, clock.GetUtcNow()));

        await events.DispatchPendingEventsAsync();
        Assert.Equal(0, SlackState());
        Assert.Equal((0, null), fixture.ReadPlatformState(id, "Threads"));
        Assert.Empty(fixture.XRequests);
        Assert.Empty(fixture.FacebookRequests);

        clock.Advance(TimeSpan.FromTicks(1));
        Assert.Contains(events.PublicFeed.Items, item => item.Id == id);
        Assert.Contains(events.GetPendingFacebookEvents(), item => item.Id == id);
        Assert.Equal(id, Assert.Single(deliveries.GetPending(SocialDeliveryStore.WebPush, true, clock.GetUtcNow())).Event.Id);
        Assert.Equal(id, Assert.Single(deliveries.GetPending(SocialDeliveryStore.Telegram, false, clock.GetUtcNow())).Event.Id);
        await events.DispatchPendingEventsAsync();
        await events.DispatchPendingEventsAsync();
        Assert.Equal(1, SlackState());
        Assert.Equal((1, null), fixture.ReadPlatformState(id, "Facebook"));
        Assert.Equal((1, "PlatformNotConfigured"), fixture.ReadPlatformState(id, "Threads"));
        Assert.Single(fixture.FacebookRequests);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task ImmediateDispatch_KeepsTheSiteResponsiveAndSettlesOnlyStartedRequests(bool queuedAtStartup, bool stopDuringSend)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var timeout = TimeSpan.FromSeconds(10);
        using var fixture = SocialJobFixture.Create(enableEventDispatch: true, onFacebookRequest: async () =>
        {
            if (started.TrySetResult())
                await release.Task.WaitAsync(timeout);
            else
                second.TrySetResult();
        });

        var events = fixture.Events;
        string Publish(string title) => events.CreateCustomEvent(title, "News", deliveryTargets: new(true, false, false, false, true));
        await events.StartAsync(default);
        Task? stopping = null;
        string firstId, nextId;
        try
        {
            if (!queuedAtStartup) events.StartEventDispatch();
            firstId = Publish("First announcement");
            if (queuedAtStartup) events.StartEventDispatch();

            await started.Task.WaitAsync(timeout);
            Assert.Equal((2, null), fixture.ReadPlatformState(firstId, "Facebook"));
            nextId = Publish("Second announcement");
            Assert.Contains(events.PublicFeed.Items, e => e.Id == nextId);
            Assert.Equal((0, null), fixture.ReadPlatformState(nextId, "Facebook"));

            if (stopDuringSend) stopping = events.StopAsync(default);
            release.TrySetResult();
            if (!stopDuringSend) await second.Task.WaitAsync(timeout);
        }
        finally
        {
            release.TrySetResult();
            await (stopping ?? events.StopAsync(default)).WaitAsync(timeout);
        }

        Assert.Equal((1, null), fixture.ReadPlatformState(firstId, "Facebook"));
        Assert.Equal((stopDuringSend ? 0 : 1, null), fixture.ReadPlatformState(nextId, "Facebook"));
        Assert.Equal(stopDuringSend ? 1 : 2, fixture.FacebookRequests.Count);
    }

    [Fact]
    public async Task ImmediateDispatchClaimsOnlyThePostItIsSending()
    {
        Action? duringFirstSend = null;
        using var fixture = SocialJobFixture.Create(onFacebookRequest: () =>
        {
            duringFirstSend?.Invoke();
            return Task.CompletedTask;
        });
        var now = DateTime.UtcNow;
        var first = fixture.InsertEvent(EventType.CustomEvent, "First\n\nIn flight.", now.AddMinutes(-1), facebookProcessed: 0);
        var next = fixture.InsertEvent(EventType.CustomEvent, "Next\n\nStill queued.", now, facebookProcessed: 0);
        var claimedByDailyJob = false;
        duringFirstSend = () =>
        {
            duringFirstSend = null;
            claimedByDailyJob = fixture.Events.TryClaimPendingCustomEventForDispatch(next, SocialPlatform.Facebook);
        };

        await fixture.Events.DispatchPendingEventsAsync();

        Assert.True(claimedByDailyJob);
        Assert.Single(fixture.FacebookRequests);
        Assert.Equal((1, null), fixture.ReadPlatformState(first, "Facebook"));
        Assert.Equal((2, null), fixture.ReadPlatformState(next, "Facebook"));

        fixture.Events.FinalizeClaimedCustomEventForDispatch(next, SocialPlatform.Facebook, succeeded: false);
        await fixture.Events.DispatchPendingEventsAsync();
        Assert.Equal(2, fixture.FacebookRequests.Count);
        Assert.Equal((1, null), fixture.ReadPlatformState(next, "Facebook"));
    }

    [Fact]
    public async Task ImmediateCustomDispatch_SuccessClearsStaleSkipReason()
    {
        using var fixture = SocialJobFixture.Create(facebookSendSucceeds: true);
        var eventId = fixture.InsertEvent(
            EventType.CustomEvent,
            "Immediate custom event\n\nThis should clear a previous skip reason on success.",
            DateTime.UtcNow,
            slackProcessed: 1,
            xProcessed: 1,
            threadsProcessed: 1,
            facebookProcessed: 0,
            facebookSkipReason: SocialEventSkipReason.EmptyMessage.ToString());

        await fixture.Events.DispatchPendingEventsAsync();

        Assert.Equal((1, null), fixture.ReadPlatformState(eventId, "Facebook"));
        Assert.Single(fixture.FacebookRequests);
    }

    [Theory]
    [InlineData("X")]
    [InlineData("Threads")]
    [InlineData("Facebook")]
    public async Task ImmediateCustomDispatch_ExhaustedDeliveryIsHeldUntilThisDestinationIsReset(string platform)
    {
        var repaired = false;
        using var fixture = SocialJobFixture.Create(enableThreads: true, responseOverride: request =>
            new HttpResponseMessage(repaired ? HttpStatusCode.OK : HttpStatusCode.BadRequest)
            {
                Content = new StringContent(!repaired
                    ? """{"error":{"message":"Rejected"}}"""
                    : request.RequestUri?.AbsolutePath == "/2/tweets"
                        ? """{"data":{"id":"tweet-1"}}"""
                        : """{"id":"post-1","status":"FINISHED"}""")
            });
        var eventId = fixture.InsertEvent(EventType.CustomEvent, "Original announcement\n\nKeep this exact copy.", DateTime.UtcNow,
            xProcessed: platform == "X" ? 0 : 1,
            threadsProcessed: platform == "Threads" ? 0 : 1,
            facebookProcessed: platform == "Facebook" ? 0 : 1);

        for (var attempt = 1; attempt <= 3; attempt++)
        {
            await fixture.Events.DispatchPendingEventsAsync();
            Assert.Equal(attempt < 3 ? (0, null) : (3, SocialEventSkipReason.DeliveryRetriesExhausted.ToString()),
                fixture.ReadPlatformState(eventId, platform));
        }
        var failedRequestCount = DonationRequests(fixture, platform).Count;
        await fixture.Events.DispatchPendingEventsAsync();
        Assert.Equal(failedRequestCount, DonationRequests(fixture, platform).Count);
        foreach (var other in new[] { "X", "Threads", "Facebook" }.Where(other => other != platform))
            Assert.Empty(DonationRequests(fixture, other));

        repaired = true;
        fixture.ResetDelivery(eventId, platform);
        await fixture.Events.DispatchPendingEventsAsync();
        Assert.Equal((1, null), fixture.ReadPlatformState(eventId, platform));
        var sentRequestCount = DonationRequests(fixture, platform).Count;
        Assert.True(sentRequestCount > failedRequestCount);
        await fixture.Events.DispatchPendingEventsAsync();
        Assert.Equal(sentRequestCount, DonationRequests(fixture, platform).Count);
        foreach (var other in new[] { "X", "Threads", "Facebook" }.Where(other => other != platform))
            Assert.Empty(DonationRequests(fixture, other));
    }

    [Fact]
    public async Task CustomDispatch_PermanentMediaFailureIsHeldUntilResetAcrossSenders()
    {
        var status = HttpStatusCode.Forbidden;
        using var fixture = SocialJobFixture.Create(seedLeaderboardAssets: true, responseOverride: _ =>
            new HttpResponseMessage(status)
            {
                Content = new StringContent("""{"error":"Media upload rejected"}""")
            });
        var eventId = fixture.InsertEvent(EventType.CustomEvent, "Image announcement\n\n" + new string('a', 300), DateTime.UtcNow,
            xProcessed: 0);

        await fixture.Events.DispatchPendingEventsAsync();
        await VerifyHeldAndResetAsync(1);

        // Two temporary failures precede a permanent rejection in the daily job.
        status = HttpStatusCode.ServiceUnavailable;
        await fixture.Events.DispatchPendingEventsAsync();
        await fixture.Events.DispatchPendingEventsAsync();
        Assert.Equal(0, fixture.ReadPlatformState(eventId, "X").Processed);
        status = HttpStatusCode.Forbidden;
        await fixture.CreateXJob().Execute(TestJobExecutionContext.At(XDailyPostSlot()));
        await VerifyHeldAndResetAsync(4);

        // The old attempts cannot exhaust the repaired destination's retry budget.
        status = HttpStatusCode.ServiceUnavailable;
        await fixture.Events.DispatchPendingEventsAsync();
        Assert.Equal(5, fixture.XRequests.Count);
        Assert.Equal(0, fixture.ReadPlatformState(eventId, "X").Processed);
        Assert.All(fixture.XRequests, request => Assert.Equal("/1.1/media/upload.json", request.RequestUri?.AbsolutePath));

        async Task VerifyHeldAndResetAsync(int attempts)
        {
            Assert.Equal((3, nameof(SocialEventSkipReason.PermanentDeliveryFailure)), fixture.ReadPlatformState(eventId, "X"));
            await fixture.Events.DispatchPendingEventsAsync();
            Assert.Equal(attempts, fixture.XRequests.Count);
            fixture.ResetDelivery(eventId, "X");
        }
    }

    private static IJob DonationJob(SocialJobFixture fixture, string platform) => platform switch
    {
        "X" => fixture.CreateXJob(),
        "Threads" => fixture.CreateThreadsJob(),
        "Facebook" => fixture.CreateFacebookJob(),
        _ => throw new ArgumentOutOfRangeException(nameof(platform))
    };

    private static List<HttpRequestMessage> DonationRequests(SocialJobFixture fixture, string platform) => platform switch
    {
        "X" => fixture.XRequests,
        "Threads" => fixture.ThreadsRequests,
        "Facebook" => fixture.FacebookRequests,
        _ => throw new ArgumentOutOfRangeException(nameof(platform))
    };

    private static void BlockPeriodicReminders(SocialJobFixture fixture)
    {
        foreach (var type in new[] { FillerType.HistoryDocument, FillerType.Ruleset, FillerType.GitHubRepository, FillerType.Donation })
        {
            fixture.XFillerLog.LogPost(DateTime.UtcNow, type, "test cooldown");
            fixture.ThreadsFillerLog.LogPost(DateTime.UtcNow, type, "test cooldown");
            fixture.FacebookFillerLog.LogPost(DateTime.UtcNow, type, "test cooldown");
        }
    }

    private static DateTimeOffset XDailyPostSlot()
    {
        var slots = new[] { 8, 12, 16, 20 };
        var day = new DateOnly(2026, 6, 6);
        return new DateTimeOffset(day.Year, day.Month, day.Day, slots[Math.Abs(day.DayNumber) % slots.Length], 0, 0, TimeSpan.Zero);
    }

    internal sealed class SocialJobFixture : IDisposable
    {
        private readonly string _root;

        private SocialJobFixture(
            string root,
            TestWebHostEnvironment env,
            DatabaseManager database,
            EventDataService events,
            AthleteDataService athletes,
            XEventService xEvents,
            ThreadsEventService threadsEvents,
            FacebookEventService facebookEvents,
            XFillerPostLogService xFillerLog,
            ThreadsFillerPostLogService threadsFillerLog,
            FacebookFillerPostLogService facebookFillerLog,
            XApiClient xApiClient,
            XImageService xImageService,
            LeagueOgImageService leagueImages,
            AthleteCountMilestoneMemeService milestoneMemes,
            List<HttpRequestMessage> xRequests,
            List<HttpRequestMessage> threadsRequests,
            List<HttpRequestMessage> facebookRequests)
        {
            _root = root;
            Env = env;
            Database = database;
            Events = events;
            Athletes = athletes;
            XEvents = xEvents;
            ThreadsEvents = threadsEvents;
            FacebookEvents = facebookEvents;
            XFillerLog = xFillerLog;
            ThreadsFillerLog = threadsFillerLog;
            FacebookFillerLog = facebookFillerLog;
            XApiClient = xApiClient;
            XImageService = xImageService;
            LeagueImages = leagueImages;
            MilestoneMemes = milestoneMemes;
            XRequests = xRequests;
            ThreadsRequests = threadsRequests;
            FacebookRequests = facebookRequests;
        }

        public TestWebHostEnvironment Env { get; }
        public DatabaseManager Database { get; }
        public EventDataService Events { get; }
        public AthleteDataService Athletes { get; }
        public XEventService XEvents { get; }
        public ThreadsEventService ThreadsEvents { get; }
        public FacebookEventService FacebookEvents { get; }
        public XFillerPostLogService XFillerLog { get; }
        public ThreadsFillerPostLogService ThreadsFillerLog { get; }
        public FacebookFillerPostLogService FacebookFillerLog { get; }
        public XApiClient XApiClient { get; }
        public XImageService XImageService { get; }
        public LeagueOgImageService LeagueImages { get; }
        public AthleteCountMilestoneMemeService MilestoneMemes { get; }
        public List<HttpRequestMessage> XRequests { get; }
        public List<HttpRequestMessage> ThreadsRequests { get; }
        public List<HttpRequestMessage> FacebookRequests { get; }

        public static SocialJobFixture Create(
            bool xSendSucceeds = true,
            bool facebookSendSucceeds = true,
            Func<Task>? onFacebookRequest = null,
            bool seedLeaderboardAssets = false,
            bool seedMatureRoster = false,
            bool xMediaUploadSucceeds = true,
            bool enableThreads = false,
            Func<HttpRequestMessage, HttpResponseMessage>? responseOverride = null,
            bool seedUnrankedAthlete = false,
            TimeProvider? clock = null,
            bool enableEventDispatch = false)
        {
            var root = Path.Combine(Path.GetTempPath(), "lwc-social-job-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(root, "athletes"));
            Directory.CreateDirectory(Path.Combine(root, "generated", "thumbs", "athletes"));
            if (seedLeaderboardAssets)
                SeedLeaderboardFiles(root);
            if (seedMatureRoster)
            {
                var source = Path.Combine(FindRepositoryRoot(), "LongevityWorldCup.Website", "wwwroot", "athletes");
                foreach (var json in Directory.EnumerateFiles(source, "athlete.json", SearchOption.AllDirectories).Order().Take(40))
                {
                    var destination = Path.Combine(root, "athletes", Path.GetFileName(Path.GetDirectoryName(json)!), "athlete.json");
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    File.Copy(json, destination, overwrite: true);
                }
            }
            if (seedUnrankedAthlete)
            {
                var directory = Path.Combine(root, "athletes", "unranked_fixture");
                Directory.CreateDirectory(directory);
                File.WriteAllText(Path.Combine(directory, "athlete.json"), """{"Name":"Unranked Fixture","Biomarkers":[]}""");
            }

            var env = new TestWebHostEnvironment(root);
            var database = new DatabaseManager(dbPath: Path.Combine(root, "test.db"));
            var config = new Config
            {
                XAccessToken = "x-token",
                XConsumerKey = "x-consumer-key",
                XConsumerSecret = "x-consumer-secret",
                XUserAccessToken = "x-user-token",
                XUserAccessTokenSecret = "x-user-token-secret",
                ThreadsAccessToken = enableThreads ? "threads-token" : null,
                ThreadsAccessTokenExpiresAtUtc = DateTimeOffset.UtcNow.AddDays(60).ToString("o"),
                FacebookPageId = "page-id",
                FacebookPageAccessToken = "facebook-token"
            }.UseFilePathsForTesting(Path.Combine(root, "config.json"), Path.Combine(root, "runtime-config.json"));
            var appConfig = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["EnableEventDispatch"] = enableEventDispatch.ToString(),
                    ["EnableXDevPreviewBrowser"] = "false"
                })
                .Build();

            var xRequests = new List<HttpRequestMessage>();
            var threadsRequests = new List<HttpRequestMessage>();
            var facebookRequests = new List<HttpRequestMessage>();
            var serviceProvider = new TestServiceProvider();
            var httpFactory = new TestHttpClientFactory(new HttpClient(new RecordingHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK), [])));

            var xClient = new XApiClient(
                new HttpClient(new RecordingHttpHandler(
                    request => responseOverride?.Invoke(request) ?? (request.RequestUri?.AbsolutePath == "/1.1/media/upload.json"
                        ? xMediaUploadSucceeds
                            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"media_id_string":"media-1"}""") }
                            : new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("""{"error":"media boom"}""") }
                        : xSendSucceeds
                            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"data":{"id":"tweet-1"}}""") }
                            : new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("""{"error":"boom"}""") }),
                    xRequests)),
                config,
                env,
                NullLogger<XApiClient>.Instance,
                new XDevPreviewService(NullLogger<XDevPreviewService>.Instance, httpFactory, appConfig));
            var threadsClient = new ThreadsApiClient(
                new HttpClient(new RecordingHttpHandler(
                    request => responseOverride?.Invoke(request) ?? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"id":"threads-1","status":"FINISHED"}""") },
                    threadsRequests)),
                config,
                NullLogger<ThreadsApiClient>.Instance, _ => Task.CompletedTask);
            var facebookClient = new FacebookApiClient(
                new HttpClient(new RecordingHttpHandler(
                    request =>
                    {
                        return responseOverride?.Invoke(request) ?? (facebookSendSucceeds
                            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"id":"facebook-1"}""") }
                            : new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("""{"error":"boom"}""") });
                    },
                    facebookRequests, onFacebookRequest)),
                config,
                NullLogger<FacebookApiClient>.Instance);
            var customImages = new CustomEventImageService(env, NullLogger<CustomEventImageService>.Instance);
            var xEvents = new XEventService(xClient, NullLogger<XEventService>.Instance, serviceProvider, customImages,
                new XPostHistory(database, clock ?? TimeProvider.System));
            var threadsEvents = new ThreadsEventService(threadsClient, NullLogger<ThreadsEventService>.Instance, serviceProvider, customImages);
            var facebookEvents = new FacebookEventService(facebookClient, NullLogger<FacebookEventService>.Instance, customImages);
            var slackEvents = new SlackEventService(
                new SlackWebhookClient(new HttpClient(new RecordingHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.OK), [])), config, NullLogger<SlackWebhookClient>.Instance),
                NullLogger<SlackEventService>.Instance);
            var events = new EventDataService(env, slackEvents, xEvents, threadsEvents, facebookEvents, database, NullLogger<EventDataService>.Instance, appConfig, clock: clock);
            var athletes = new AthleteDataService(env, events, database);
            serviceProvider.Athletes = athletes;

            var xFillerLog = new XFillerPostLogService(database);
            var threadsFillerLog = new ThreadsFillerPostLogService(database);
            var facebookFillerLog = new FacebookFillerPostLogService(database);
            var xImages = new XImageService(env, athletes, NullLogger<XImageService>.Instance);
            var leagueImages = new LeagueOgImageService(env, athletes, NullLogger<LeagueOgImageService>.Instance);
            var milestoneMemes = new AthleteCountMilestoneMemeService(env);

            database.Run(sqlite =>
            {
                using var cmd = sqlite.CreateCommand();
                // Keep startup history for event deduplication. Deleting it lets the
                // asynchronous roster rescan recreate athlete-count milestones and
                // race the events explicitly inserted by each dispatch test.
                cmd.CommandText = """
                    UPDATE Events SET SlackProcessed=1, XProcessed=1, ThreadsProcessed=1, FacebookProcessed=1;
                    INSERT OR REPLACE INTO SocialDeliveries (EventId, Platform, Status, LastErrorCode, UpdatedAtUtc)
                    SELECT e.Id, c.Platform, 'skipped', 'FixtureBaseline', @now
                    FROM Events e CROSS JOIN SocialDeliveryChannels c;
                    """;
                cmd.Parameters.AddWithValue("@now", DateTime.UtcNow.ToString("o"));
                cmd.ExecuteNonQuery();
            });

            return new SocialJobFixture(
                root,
                env,
                database,
                events,
                athletes,
                xEvents,
                threadsEvents,
                facebookEvents,
                xFillerLog,
                threadsFillerLog,
                facebookFillerLog,
                xClient,
                xImages,
                leagueImages,
                milestoneMemes,
                xRequests,
                threadsRequests,
                facebookRequests);
        }

        public DailyPostMedia DailyMedia => new(XImageService, LeagueImages, MilestoneMemes,
            new CustomEventImageService(Env, NullLogger<CustomEventImageService>.Instance));

        public XDailyPostJob CreateXJob() => new(NullLogger<XDailyPostJob>.Instance, Events, XEvents, Athletes, XFillerLog, XApiClient, DailyMedia);

        public ThreadsDailyPostJob CreateThreadsJob() => new(NullLogger<ThreadsDailyPostJob>.Instance, Events, ThreadsEvents, Athletes, ThreadsFillerLog, DailyMedia);

        public FacebookDailyPostJob CreateFacebookJob() => new(NullLogger<FacebookDailyPostJob>.Instance, Events, FacebookEvents, Athletes, FacebookFillerLog, DailyMedia, LinkCards);

        private SocialLinkCard LinkCards => new(Env, new AthleteOgImageService(Env, Athletes, NullLogger<AthleteOgImageService>.Instance),
            LeagueImages, new PageOgImageService(Env, NullLogger<PageOgImageService>.Instance));

        public BlueskyAnnouncementService CreateBlueskyService(TimeProvider time, Func<HttpRequestMessage, HttpResponseMessage> response)
        {
            var factory = new TestHttpClientFactory(new HttpClient(new RecordingHttpHandler(response, [])));
            var api = new BlueskyApiClient(factory, new Config { BlueskyIdentifier = "lwc-test.bsky.social", BlueskyAppPassword = "test-password" });
            var images = new CustomEventImageService(Env, NullLogger<CustomEventImageService>.Instance);
            var youtube = new YouTubePreviewService(factory, NullLogger<YouTubePreviewService>.Instance);
            var links = new CustomEventLinkPreviewService(factory, NullLogger<CustomEventLinkPreviewService>.Instance, youtube);
            return new BlueskyAnnouncementService(Events, new SocialDeliveryStore(Database), api, DailyMedia, Athletes,
                images, links, LinkCards, time, NullLogger<BlueskyAnnouncementService>.Instance);
        }

        public string InsertEvent(
            EventType type,
            string text,
            DateTime occurredAtUtc,
            double relevance = 10d,
            int visibleOnWebsite = 1,
            int slackProcessed = 1,
            int xProcessed = 1,
            int threadsProcessed = 1,
            int facebookProcessed = 1,
            string? xSkipReason = null,
            string? threadsSkipReason = null,
            string? facebookSkipReason = null)
        {
            var id = Guid.NewGuid().ToString("N");
            Database.Run(sqlite =>
            {
                using var cmd = sqlite.CreateCommand();
                cmd.CommandText =
                    """
                    INSERT INTO Events (
                        Id, Type, Text, OccurredAt, Relevance, VisibleOnWebsite,
                        SlackProcessed, XProcessed, ThreadsProcessed, FacebookProcessed,
                        XSkipReason, ThreadsSkipReason, FacebookSkipReason)
                    VALUES (
                        @id, @type, @text, @occurredAt, @relevance, @visibleOnWebsite,
                        @slackProcessed, @xProcessed, @threadsProcessed, @facebookProcessed,
                        @xSkipReason, @threadsSkipReason, @facebookSkipReason);
                    """;
                cmd.Parameters.AddWithValue("@id", id);
                cmd.Parameters.AddWithValue("@type", (int)type);
                cmd.Parameters.AddWithValue("@text", text);
                cmd.Parameters.AddWithValue("@occurredAt", occurredAtUtc.ToUniversalTime().ToString("o"));
                cmd.Parameters.AddWithValue("@relevance", relevance);
                cmd.Parameters.AddWithValue("@visibleOnWebsite", visibleOnWebsite);
                cmd.Parameters.AddWithValue("@slackProcessed", slackProcessed);
                cmd.Parameters.AddWithValue("@xProcessed", xProcessed);
                cmd.Parameters.AddWithValue("@threadsProcessed", threadsProcessed);
                cmd.Parameters.AddWithValue("@facebookProcessed", facebookProcessed);
                cmd.Parameters.AddWithValue("@xSkipReason", (object?)xSkipReason ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@threadsSkipReason", (object?)threadsSkipReason ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@facebookSkipReason", (object?)facebookSkipReason ?? DBNull.Value);
                cmd.ExecuteNonQuery();
            });
            Events.ReloadIntoCache();
            return id;
        }

        public void ResetDelivery(string id, string platform)
        {
            Database.Run(sqlite =>
            {
                using var command = sqlite.CreateCommand();
                command.CommandText = $"UPDATE Events SET {platform}Processed = 0 WHERE Id = @id AND {platform}Processed = 3;";
                command.Parameters.AddWithValue("@id", id);
                Assert.Equal(1, command.ExecuteNonQuery());
            });
        }

        public (int Processed, string? SkipReason) ReadPlatformState(string id, string platform)
        {
            return Database.Run(sqlite =>
            {
                using var cmd = sqlite.CreateCommand();
                cmd.CommandText = $"SELECT {platform}Processed, {platform}SkipReason FROM Events WHERE Id = @id";
                cmd.Parameters.AddWithValue("@id", id);
                using var reader = cmd.ExecuteReader();
                Assert.True(reader.Read());
                return (reader.GetInt32(0), reader.IsDBNull(1) ? null : reader.GetString(1));
            });
        }

        private static void SeedLeaderboardFiles(string destinationRoot)
        {
            var repositoryRoot = FindRepositoryRoot();
            var sourceWebRoot = Path.Combine(repositoryRoot, "LongevityWorldCup.Website", "wwwroot");
            foreach (var relativePath in new[]
                     {
                         Path.Combine("assets", "HdLogo.png"),
                         Path.Combine("assets", "custom_event.png"),
                         Path.Combine("assets", "fonts", "Poppins-Bold.ttf"),
                         Path.Combine("assets", "fonts", "Poppins-Regular.ttf")
                     })
            {
                var destinationPath = Path.Combine(destinationRoot, relativePath);
                Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
                File.Copy(Path.Combine(sourceWebRoot, relativePath), destinationPath);
            }

            // League cards use the same bundled font family as the public OG endpoint.
            var fontsDirectory = Path.Combine(sourceWebRoot, "assets", "fonts");
            foreach (var source in Directory.EnumerateFiles(fontsDirectory, "*.ttf", SearchOption.AllDirectories))
            {
                var destination = Path.Combine(destinationRoot, "assets", "fonts", Path.GetRelativePath(fontsDirectory, source));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(source, destination, overwrite: true);
            }

            foreach (var slug in new[] { "benjamin_garden", "siim_land", "tiat_lim", "max", "nopara73" })
            {
                var sourceAthleteDirectory = Path.Combine(sourceWebRoot, "athletes", slug);
                var destinationAthleteDirectory = Path.Combine(destinationRoot, "athletes", slug);
                Directory.CreateDirectory(destinationAthleteDirectory);
                File.Copy(
                    Path.Combine(sourceAthleteDirectory, "athlete.json"),
                    Path.Combine(destinationAthleteDirectory, "athlete.json"));

                var profilePath = Directory.EnumerateFiles(sourceAthleteDirectory, $"{slug}.*")
                    .Single(path => Path.GetExtension(path) is ".webp" or ".png" or ".jpg" or ".jpeg");
                File.Copy(profilePath, Path.Combine(destinationAthleteDirectory, Path.GetFileName(profilePath)));
            }
        }

        private static string FindRepositoryRoot()
        {
            for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
                 directory is not null;
                 directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "LongevityWorldCup.sln")))
                    return directory.FullName;
            }

            throw new DirectoryNotFoundException($"Could not find repository root from {AppContext.BaseDirectory}.");
        }

        public void Dispose()
        {
            Athletes.Dispose();
            Events.Dispose();
            Database.Dispose();
            try
            {
                Directory.Delete(_root, recursive: true);
            }
            catch
            {
            }
        }
    }

    private sealed class RecordingHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> respond, List<HttpRequestMessage> requests, Func<Task>? beforeResponse = null) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var recorded = new HttpRequestMessage(request.Method, request.RequestUri);
            recorded.Headers.Authorization = request.Headers.Authorization;
            if (request.Content?.Headers.ContentType?.MediaType is "application/json" or "application/x-www-form-urlencoded")
            {
                var body = await request.Content!.ReadAsStringAsync(cancellationToken);
                recorded.Content = new StringContent(body, System.Text.Encoding.UTF8, request.Content.Headers.ContentType.MediaType);
            }
            else if (request.Content?.Headers.ContentType is { } contentType)
            {
                recorded.Content = new ByteArrayContent([]);
                recorded.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(contentType.ToString());
            }

            requests.Add(recorded);
            if (beforeResponse is not null) await beforeResponse();
            return respond(request);
        }
    }

    private sealed class TestServiceProvider : IServiceProvider
    {
        public AthleteDataService? Athletes { get; set; }
        public object? GetService(Type serviceType) => serviceType == typeof(AthleteDataService) ? Athletes : null;
    }

    private sealed class TestHttpClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    internal sealed class TestWebHostEnvironment(string root) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "LongevityWorldCup.Tests";
        public IFileProvider WebRootFileProvider { get; set; } = new PhysicalFileProvider(root);
        public string WebRootPath { get; set; } = root;
        public string EnvironmentName { get; set; } = "Production";
        public string ContentRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new PhysicalFileProvider(root);
    }

    private sealed class TestJobExecutionContext(DateTimeOffset fireTimeUtc) : IJobExecutionContext
    {
        public static TestJobExecutionContext Now() => new(DateTimeOffset.UtcNow);
        public static TestJobExecutionContext At(DateTimeOffset fireTimeUtc) => new(fireTimeUtc);

        public IScheduler Scheduler => null!;
        public ITrigger Trigger => null!;
        public ICalendar Calendar => null!;
        public bool Recovering => false;
        public TriggerKey RecoveringTriggerKey => null!;
        public int RefireCount => 0;
        public int RetryAttempt => 0;
        public JobDataMap MergedJobDataMap { get; } = new();
        public IJobDetail JobDetail => null!;
        public IJob JobInstance => null!;
        public DateTimeOffset FireTimeUtc { get; } = fireTimeUtc;
        public DateTimeOffset? ScheduledFireTimeUtc { get; } = fireTimeUtc;
        public DateTimeOffset? PreviousFireTimeUtc => null;
        public DateTimeOffset? NextFireTimeUtc => null;
        public string FireInstanceId { get; } = Guid.NewGuid().ToString("N");
        public object? Result { get; set; }
        public TimeSpan JobRunTime => TimeSpan.Zero;
        public CancellationToken CancellationToken => CancellationToken.None;

    }
}
