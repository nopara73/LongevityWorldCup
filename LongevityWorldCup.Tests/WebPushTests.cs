using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LongevityWorldCup.Website;
using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class WebPushTests
{
    [Fact]
    public void Encryption_MatchesRfc8291PublishedVector()
    {
        // Public RFC 8291 Appendix A test material, never operational credentials.
        var senderKey = WebPushTransport.PublicParameters(D("BP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A8"));
        senderKey.D = D("yfWPiYE-n46HLnH0KqZOF1fJJU3MYrct3AELtAQ-oRw");
        using var sender = ECDiffieHellman.Create(senderKey);
        var result = WebPushTransport.Encrypt(Encoding.UTF8.GetBytes("When I grow up, I want to be a watermelon"),
            D("BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4"),
            D("BTBZMqHH6r4Tts7J_aSIgg"), sender, D("DGv6ra1nlYgDCS1FRnbzlw"));
        byte[] expected = [.. D("DGv6ra1nlYgDCS1FRnbzlwAAEABBBP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A8"),
            .. D("8pfeW0KbunFT06SuDKoJH9Ql87S1QUrdirN6GcG7sFz1y1sqLgVi1VhjVkHsUoEsbI_0LpXMuGvnzQ")];
        Assert.Equal(expected, result);
    }

    [Fact]
    public void Vapid_BindsSignedJwtToProviderOriginAndExpiresWithin24Hours()
    {
        var config = Configured();
        var sender = Transport(config);
        var now = DateTimeOffset.UtcNow;
        var auth = sender.Authorization(new("https://fcm.googleapis.com/fcm/send/opaque"), now);
        var token = auth.Split("t=")[1].Split(',')[0];
        var parts = token.Split('.');
        using var claims = JsonDocument.Parse(D(parts[1]));
        Assert.Equal("https://fcm.googleapis.com", claims.RootElement.GetProperty("aud").GetString());
        Assert.Equal(now.AddHours(12).ToUnixTimeSeconds(), claims.RootElement.GetProperty("exp").GetInt64());
        using var publicKey = ECDsa.Create(WebPushTransport.PublicParameters(D(config.WebPushVapidPublicKey!)));
        Assert.True(publicKey.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), D(parts[2]), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
        Assert.True(sender.IsConfigured);
        config.WebPushVapidPrivateKey = Configured().WebPushVapidPrivateKey;
        Assert.False(sender.IsConfigured);
    }

    [Theory]
    [InlineData("http://fcm.googleapis.com/send/x")]
    [InlineData("https://127.0.0.1/send/x")]
    [InlineData("https://fcm.googleapis.com.evil.example/send/x")]
    [InlineData("https://evil.example@fcm.googleapis.com/send/x")]
    [InlineData("https://fcm.googleapis.com:444/send/x")]
    [InlineData("https://fcm.googleapis.com/send/x#fragment")]
    public void Subscriptions_RejectArbitraryServersAndMalformedKeys(string endpoint)
    {
        Assert.False(WebPushTransport.IsValid(Subscription(endpoint)));
        Assert.False(WebPushTransport.IsValid(new("https://fcm.googleapis.com/send/x", new("broken", "broken"))));
    }

    [Fact]
    public async Task SubscriberApi_RequiresSameOriginIntentAndKeepsKeysPrivate()
    {
        var config = Configured();
        using var factory = new TestWebApplicationFactory(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<Config>(); services.AddSingleton(config);
        }));
        using var client = factory.CreateClient();
        var subscription = Subscription();
        using var crossSite = new HttpRequestMessage(HttpMethod.Post, "/api/web-push/subscribe") { Content = JsonContent.Create(subscription) };
        crossSite.Headers.Add("Origin", "https://unrelated.example");
        crossSite.Headers.Add("X-LWC-Push", "1");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(crossSite)).StatusCode);
        client.DefaultRequestHeaders.Add("Origin", client.BaseAddress!.GetLeftPart(UriPartial.Authority));
        client.DefaultRequestHeaders.Add("X-LWC-Push", "1");
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/web-push/subscribe", subscription)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/web-push/subscribe", subscription)).StatusCode);
        var publicConfig = await client.GetStringAsync("/api/web-push/configuration");
        Assert.Contains(config.WebPushVapidPublicKey!, publicConfig);
        Assert.DoesNotContain(config.WebPushVapidPrivateKey!, publicConfig);
        Assert.DoesNotContain(subscription.Endpoint, publicConfig);
        Assert.DoesNotContain(subscription.Keys.Auth, publicConfig);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/web-push/subscribe", Subscription(subscription.Endpoint))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/web-push/unsubscribe", subscription)).StatusCode);
        Assert.Equal(0L, Count(factory.Services.GetRequiredService<DatabaseManager>(), "WebPushSubscriptions"));
    }

    [Fact]
    public async Task SubscriberApi_AcceptsPublicHttpsOriginBehindLoopbackProxyAndRejectsCrossSiteRequests()
    {
        await using var app = await BrowserTestApp.StartAsync();
        var runtime = app.Services.GetRequiredService<Config>();
        var signing = Configured();
        runtime.WebPushVapidSubject = signing.WebPushVapidSubject;
        runtime.WebPushVapidPublicKey = signing.WebPushVapidPublicKey;
        runtime.WebPushVapidPrivateKey = signing.WebPushVapidPrivateKey;
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Host = "longevityworldcup.com";
        client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
        client.DefaultRequestHeaders.Add("X-Forwarded-For", "198.51.100.17");
        client.DefaultRequestHeaders.Add("Origin", "https://longevityworldcup.com");
        client.DefaultRequestHeaders.Add("Sec-Fetch-Site", "same-origin");
        client.DefaultRequestHeaders.Add("X-LWC-Push", "1");
        var subscription = Subscription();
        using var accepted = await client.PostAsJsonAsync("/api/web-push/subscribe", subscription);
        Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);
        Assert.Equal(1L, Count(app.Services.GetRequiredService<DatabaseManager>(), "WebPushSubscriptions"));
        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Add("Origin", "https://unrelated.example");
        using var crossSite = await client.PostAsJsonAsync("/api/web-push/subscribe", Subscription());
        Assert.Equal(HttpStatusCode.BadRequest, crossSite.StatusCode);
        Assert.Equal("Open the website to manage notifications.", await crossSite.Content.ReadAsStringAsync());
        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Add("Origin", "https://longevityworldcup.com");
        using var removed = await client.PostAsJsonAsync("/api/web-push/unsubscribe", subscription);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Equal(0L, Count(app.Services.GetRequiredService<DatabaseManager>(), "WebPushSubscriptions"));
    }

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("::1", true)]
    [InlineData("203.0.113.44", false)]
    public async Task ProxyHeaders_TrustOneLoopbackHopAndPreserveHost(string remote, bool trusted)
    {
        using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateClient();
        var options = factory.Services.GetRequiredService<IOptions<ForwardedHeadersOptions>>();
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(remote);
        context.Request.Scheme = "http";
        context.Request.Host = new("longevityworldcup.com");
        context.Request.Headers["X-Forwarded-Proto"] = "https";
        context.Request.Headers["X-Forwarded-For"] = "192.0.2.1, 198.51.100.17";
        context.Request.Headers["X-Forwarded-Host"] = "unrelated.example";
        var middleware = new ForwardedHeadersMiddleware(_ => Task.CompletedTask, NullLoggerFactory.Instance, options);
        await middleware.Invoke(context);
        Assert.Equal(trusted ? "https" : "http", context.Request.Scheme);
        Assert.Equal(trusted ? IPAddress.Parse("198.51.100.17") : IPAddress.Parse(remote), context.Connection.RemoteIpAddress);
        Assert.Equal("longevityworldcup.com", context.Request.Host.Value);
        Assert.Equal(1, options.Value.ForwardLimit);
    }

    [Fact]
    public async Task AdminQueue_PushCanBeSelectedIndependentlyAndRequiresConfiguredSigningKeys()
    {
        var config = Configured();
        config.CustomEventDesignerSecretHash = SecretHashVerifier.CreateHash("test-designer-secret");
        using var factory = new TestWebApplicationFactory(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<Config>(); services.AddSingleton(config);
        }));
        using var client = factory.CreateClient();
        var request = new { secret = "test-designer-secret", title = "A selected notification", content = "Just website push", sendToWebPush = true };
        using var response = await client.PostAsJsonAsync("/api/custom-events", request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var result = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("webpush", Assert.Single(result.RootElement.GetProperty("queuedTargets").EnumerateArray()).GetString());
        var store = factory.Services.GetRequiredService<WebPushStore>();
        var queued = Assert.Single(store.Pending());
        Assert.False(queued.VisibleOnWebsite);
        Assert.Equal(result.RootElement.GetProperty("eventId").GetString(), queued.Id);
        config.WebPushVapidPrivateKey = null;
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsJsonAsync("/api/custom-events", request)).StatusCode);
        Assert.Single(store.Pending());
    }

    [Fact]
    public async Task CustomAnnouncement_MentionsUseTheDisplayNameInThePreview()
    {
        using var fixture = SocialJobIntegrationTests.SocialJobFixture.Create(seedLeaderboardAssets: true);
        fixture.Athletes.Dispose(); // Finish the startup rescan before changing the test profile.
        fixture.Athletes.UpdateAthletesJsonInPlace(athlete =>
        {
            if ((string?)athlete["AthleteSlug"] == "benjamin_garden") athlete["DisplayName"] = "Bénji Garden Jr.";
        });
        var store = new WebPushStore(fixture.Database);
        var now = new Clock(DateTimeOffset.UtcNow);
        store.Subscribe(Subscription(), now.GetUtcNow().AddMinutes(-1));
        fixture.Events.CreateCustomEvent("[bold]([mention](benjamin_garden)) won",
            "Read about [mention](benjamin_garden) in the [standings](https://longevityworldcup.com/) with [mention](new_visitor).",
            deliveryTargets: new(false, false, false, false, false, SendToWebPush: true));

        // Leave the first delivery pending so we can inspect the exact payload saved for retries.
        var transport = Transport(Configured(), _ => new(HttpStatusCode.ServiceUnavailable));
        var service = new WebPushAnnouncementService(fixture.Events, store, transport, new(fixture.Database), new(fixture.Env),
            NullLogger<WebPushAnnouncementService>.Instance, now, fixture.Athletes, fixture.ThreadsEvents);
        await service.DispatchAsync();

        using var payload = JsonDocument.Parse(Assert.Single(store.Pending()).Payload!);
        Assert.Equal("Bénji Garden Jr. won", payload.RootElement.GetProperty("title").GetString());
        Assert.Equal("Read about Bénji Garden Jr. in the standings with New Visitor.", payload.RootElement.GetProperty("body").GetString());
    }

    [Fact]
    public async Task ScheduledWebsitePushWaitsForPublicationButPushOnlyDoesNot()
    {
        var clock = new Clock(DateTimeOffset.UtcNow);
        using var fixture = SocialJobIntegrationTests.SocialJobFixture.Create(clock: clock);
        var store = new WebPushStore(fixture.Database);
        store.Subscribe(Subscription(), clock.GetUtcNow().AddMinutes(-1));
        var due = clock.GetUtcNow().AddMinutes(5);
        var targets = new CustomEventDeliveryTargets(true, false, false, false, false, SendToWebPush: true);
        var scheduled = fixture.Events.CreateCustomEvent("Upcoming article", "Read it here.", due.UtcDateTime, deliveryTargets: targets);
        var pushOnly = fixture.Events.CreateCustomEvent("Push only", "No article.", due.UtcDateTime,
            deliveryTargets: targets with { SendToWebpage = false });
        var requests = 0;
        var transport = Transport(Configured(), _ => { requests++; return new(HttpStatusCode.Created); });
        var service = new WebPushAnnouncementService(fixture.Events, store, transport, new(fixture.Database),
            new(fixture.Env), NullLogger<WebPushAnnouncementService>.Instance, clock, fixture.Athletes, fixture.ThreadsEvents);

        clock.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromTicks(1));
        await service.DispatchAsync();
        Assert.Equal(1, requests);
        Assert.Equal((0, 1, 1), store.Progress(pushOnly));
        Assert.Equal((0, 0, 0), store.Progress(scheduled));
        Assert.Null(Assert.Single(store.Pending()).Payload);

        clock.Advance(TimeSpan.FromTicks(1));
        await service.DispatchAsync();
        Assert.Equal(2, requests);
        Assert.Equal((0, 1, 1), store.Progress(scheduled));
        Assert.Empty(store.Pending());
    }

    [Fact]
    public async Task ConcurrentWorkersSendOncePerRecipientEvenWithAnOlderBatch()
    {
        var clock = new Clock(DateTimeOffset.UtcNow);
        using var fixture = SocialJobIntegrationTests.SocialJobFixture.Create(clock: clock);
        using var other = new DatabaseManager(dbPath: fixture.Database.DbPath);
        var store = new WebPushStore(fixture.Database);
        foreach (var device in new[] { "one", "two" })
            store.Subscribe(Subscription("https://fcm.googleapis.com/send/" + device), clock.GetUtcNow().AddMinutes(-1));
        var id = fixture.Events.CreateCustomEvent("New article", "One push per device.",
            deliveryTargets: new(true, false, false, false, false, SendToWebPush: true));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = new List<string>();
        var transport = AsyncTransport(Configured(), async request =>
        {
            requests.Add(request.RequestUri!.AbsolutePath);
            if (started.TrySetResult()) await finish.Task.WaitAsync(TimeSpan.FromSeconds(10));
            return new(HttpStatusCode.Created);
        });
        WebPushAnnouncementService Worker(DatabaseManager db) => new(fixture.Events, new(db), transport, new(db),
            new(fixture.Env), NullLogger<WebPushAnnouncementService>.Instance, clock, fixture.Athletes, fixture.ThreadsEvents);

        // Let another poll finish while the first request is in flight.
        var first = Worker(fixture.Database).DispatchAsync();
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await Worker(other).DispatchAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            finish.TrySetResult();
            await first;
        }
        clock.Advance(TimeSpan.FromHours(1));
        await Worker(other).DispatchAsync();
        Assert.Equal(["/send/one", "/send/two"], requests.Order());
        Assert.Equal((0, 2, 2), store.Progress(id));
        Assert.Empty(store.Pending());
    }

    [Theory]
    [InlineData("unsubscribe")]
    [InlineData("renew")]
    [InlineData("suppress")]
    [InlineData("merge-away")]
    [InlineData("merge-here")]
    [InlineData("suppress-last")]
    public async Task Dispatch_RespectsChangesWhileWaitingForTheFirstProviderResponse(string change)
    {
        using var fixture = SocialJobIntegrationTests.SocialJobFixture.Create();
        var clock = new Clock(DateTimeOffset.UtcNow);
        var store = new WebPushStore(fixture.Database);
        var deliveries = new SocialDeliveryStore(fixture.Database);
        var one = Subscription("https://fcm.googleapis.com/send/one");
        var two = Subscription("https://fcm.googleapis.com/send/two");
        var renewed = Subscription("https://fcm.googleapis.com/send/renewed");
        store.Subscribe(one, clock.GetUtcNow().AddMinutes(-1));
        if (change != "suppress-last") store.Subscribe(two, clock.GetUtcNow().AddMinutes(-1));
        var id = fixture.Events.CreateCustomEvent("Changing subscribers", "Example",
            deliveryTargets: new(false, false, false, false, false, SendToWebPush: true));
        var requests = new List<string>();
        var transport = Transport(Configured(), request =>
        {
            var endpoint = request.RequestUri!.AbsoluteUri;
            requests.Add(endpoint);
            if (requests.Count == 1)
            {
                var other = endpoint == one.Endpoint ? two : one;
                var current = endpoint == one.Endpoint ? one : two;
                if (change == "merge-away") store.Subscribe(other, clock.GetUtcNow(), [current]);
                else if (change == "merge-here") store.Subscribe(current, clock.GetUtcNow(), [other]);
                else if (change == "unsubscribe") store.Unsubscribe(other);
                else if (change == "renew") store.Subscribe(renewed, clock.GetUtcNow(), [other]);
                else deliveries.Skip(SocialDeliveryStore.WebPush, id, "Corrected", clock.GetUtcNow());
            }
            return new(HttpStatusCode.Created);
        });
        var service = new WebPushAnnouncementService(fixture.Events, store, transport, deliveries, new(fixture.Env),
            NullLogger<WebPushAnnouncementService>.Instance, clock, fixture.Athletes, fixture.ThreadsEvents);

        await service.DispatchAsync();
        await service.DispatchAsync();

        if (change == "renew") Assert.Equal(renewed.Endpoint, Assert.Single(requests.Skip(1)));
        else Assert.Single(requests);
        Assert.Empty(store.Pending());
        if (change.StartsWith("merge", StringComparison.Ordinal)) Assert.Equal((0, 1, 1), store.Progress(id));
        if (change.StartsWith("suppress", StringComparison.Ordinal))
        {
            fixture.Database.Run(db =>
            {
                using var command = db.CreateCommand();
                command.CommandText = "SELECT LastErrorCode FROM SocialDeliveries WHERE EventId = @id AND Platform = 'webpush'";
                command.Parameters.AddWithValue("@id", id);
                Assert.Equal("Corrected", command.ExecuteScalar());
            });
        }
    }

    [Fact]
    public void WithdrawalBetweenSelectionAndPreparationSkipsThatAnnouncement()
    {
        using var fixture = SocialJobIntegrationTests.SocialJobFixture.Create();
        var store = new WebPushStore(fixture.Database);
        var now = DateTimeOffset.UtcNow;
        store.Subscribe(Subscription(), now.AddMinutes(-1));
        var id = fixture.Events.CreateCustomEvent("Withdrawn", "Example",
            deliveryTargets: new(false, false, false, false, false, SendToWebPush: true));
        var selected = Assert.Single(store.Pending());
        new SocialDeliveryStore(fixture.Database).Skip(SocialDeliveryStore.WebPush, id, "Corrected", now);

        Assert.Null(store.Prepare(selected, "{}", now));
        Assert.Equal((0, 0, 0), store.Progress(id));
    }

    [Fact]
    public async Task Dispatch_FreezeRecipientsAndRetryOnlyFailedDevicesAcrossServiceRestart()
    {
        using var fixture = SocialJobIntegrationTests.SocialJobFixture.Create();
        var store = new WebPushStore(fixture.Database);
        var now = new Clock(DateTimeOffset.UtcNow);
        var first = Subscription("https://fcm.googleapis.com/send/first");
        var second = Subscription("https://fcm.googleapis.com/send/second");
        store.Subscribe(first, now.GetUtcNow().AddMinutes(-1));
        store.Subscribe(second, now.GetUtcNow().AddMinutes(-1));
        fixture.Events.CreateCustomEvent("Website only", "No push", deliveryTargets: new(true, false, false, false, false));
        fixture.Events.CreateCustomEvent("Legacy defaults", "No push");
        var id = fixture.Events.CreateCustomEvent("[bold](A sport for time) 🏆", "Selected announcement", deliveryTargets: new(false, false, false, false, false, SendToWebPush: true));
        var requests = new List<string>();
        var succeeds = false;
        var transport = Transport(Configured(), request =>
        {
            requests.Add(request.RequestUri!.AbsolutePath);
            Assert.Equal("aes128gcm", Assert.Single(request.Content!.Headers.ContentEncoding));
            Assert.Equal("86400", Assert.Single(request.Headers.GetValues("TTL")));
            return new(request.RequestUri.AbsolutePath.EndsWith("second") && !succeeds ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.Created);
        });
        WebPushAnnouncementService Service() => new(fixture.Events, new WebPushStore(fixture.Database), transport, new(fixture.Database), new(fixture.Env), NullLogger<WebPushAnnouncementService>.Instance, now, fixture.Athletes, fixture.ThreadsEvents);
        await Service().DispatchAsync();
        Assert.Equal(2, requests.Count);
        Assert.Equal((1, 1, 2), store.Progress(id));
        store.Subscribe(Subscription("https://fcm.googleapis.com/send/late"), now.GetUtcNow().AddMinutes(1));
        succeeds = true;
        now.Advance(TimeSpan.FromMinutes(3));
        await Service().DispatchAsync();
        await Service().DispatchAsync();
        Assert.Equal(3, requests.Count);
        Assert.Equal(1, requests.Count(path => path.EndsWith("first")));
        Assert.Equal(2, requests.Count(path => path.EndsWith("second")));
        Assert.DoesNotContain(requests, path => path.EndsWith("late"));
        Assert.Empty(store.Pending());
        Assert.DoesNotContain("[bold]", fixture.Database.Run(db =>
        {
            using var cmd = db.CreateCommand(); cmd.CommandText = "SELECT RecordJson FROM SocialDeliveries WHERE EventId = @id AND Platform = 'webpush';";
            cmd.Parameters.AddWithValue("@id", id); return (string)cmd.ExecuteScalar()!;
        }));
    }

    [Fact]
    public async Task DeferredRetriesLeaveRoomForNewAnnouncementsInTheNextBatch()
    {
        using var fixture = SocialJobIntegrationTests.SocialJobFixture.Create();
        var store = new WebPushStore(fixture.Database);
        var clock = new Clock(DateTimeOffset.UtcNow);
        store.Subscribe(Subscription(), clock.GetUtcNow().AddMinutes(-1));
        var ids = Enumerable.Range(0, 21).Select(i => fixture.Events.CreateCustomEvent(
            $"Announcement {i}", "", clock.GetUtcNow().UtcDateTime.AddSeconds(i - 20),
            deliveryTargets: new(false, false, false, false, false, SendToWebPush: true))).ToArray();
        var requests = 0;
        var status = HttpStatusCode.ServiceUnavailable;
        var transport = Transport(Configured(), _ => { requests++; return new(status); });
        var service = new WebPushAnnouncementService(fixture.Events, store, transport, new(fixture.Database),
            new(fixture.Env), NullLogger<WebPushAnnouncementService>.Instance, clock, fixture.Athletes, fixture.ThreadsEvents);

        await service.DispatchAsync();
        Assert.Equal(20, requests);
        Assert.Equal((0, 0, 0), store.Progress(ids[^1]));

        status = HttpStatusCode.Created;
        clock.Advance(TimeSpan.FromMinutes(1));
        await service.DispatchAsync();
        Assert.Equal((0, 1, 1), store.Progress(ids[^1]));
        Assert.Equal(21, requests);
        Assert.All(ids[..^1], id => Assert.Equal((1, 0, 1), store.Progress(id)));

        clock.Advance(TimeSpan.FromMinutes(1));
        await service.DispatchAsync();
        Assert.Equal(41, requests);
        Assert.All(ids, id => Assert.Equal((0, 1, 1), store.Progress(id)));
        Assert.Empty(store.Pending());
    }

    [Fact]
    public void DeferredDeviceDoesNotHideAnUntriedRecipientOrBlockFinalizationAfterOptOut()
    {
        using var fixture = SocialJobIntegrationTests.SocialJobFixture.Create();
        var store = new WebPushStore(fixture.Database);
        var now = DateTimeOffset.UtcNow;
        store.Subscribe(Subscription("https://fcm.googleapis.com/send/one"), now.AddMinutes(-1));
        store.Subscribe(Subscription("https://fcm.googleapis.com/send/two"), now.AddMinutes(-1));
        var id = fixture.Events.CreateCustomEvent("Mixed recipients", "",
            deliveryTargets: new(false, false, false, false, false, SendToWebPush: true));
        store.Prepare(Assert.Single(store.Pending(now)), "{}", now);
        var first = Assert.IsType<PushRecipient>(store.TryClaim(id, now));

        store.Record(id, first, "pending", "HTTP503", now.AddHours(1), now);
        Assert.Equal(id, Assert.Single(store.Pending(now)).Id);
        var other = Assert.IsType<PushRecipient>(store.TryClaim(id, now));
        Assert.NotEqual(first.Id, other.Id);
        store.Record(id, other, "sent", null, null, now);
        Assert.Empty(store.Pending(now));

        store.Unsubscribe(first.Subscription);
        Assert.Equal(id, Assert.Single(store.Pending(now)).Id);
        Assert.Equal((0, 1, 1), store.Progress(id));
    }

    [Theory]
    [InlineData("delay")]
    [InlineData("date")]
    [InlineData("network")]
    public async Task RetryTimingAccountsForTimeSpentWaitingForTheProvider(string failure)
    {
        using var fixture = SocialJobIntegrationTests.SocialJobFixture.Create();
        var store = new WebPushStore(fixture.Database);
        var clock = new Clock(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        store.Subscribe(Subscription(), clock.GetUtcNow().AddMinutes(-1));
        var id = fixture.Events.CreateCustomEvent("Slow provider", "",
            deliveryTargets: new(false, false, false, false, false, SendToWebPush: true));
        var delay = TimeSpan.FromMinutes(failure == "network" ? 2 : 5);
        var transport = Transport(Configured(), _ =>
        {
            clock.Advance(TimeSpan.FromSeconds(12));
            if (failure == "network") throw new HttpRequestException();
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = failure == "date" ? new(clock.GetUtcNow() + delay) : new(delay);
            return response;
        });
        var service = new WebPushAnnouncementService(fixture.Events, store, transport, new(fixture.Database),
            new(fixture.Env), NullLogger<WebPushAnnouncementService>.Instance, clock, fixture.Athletes, fixture.ThreadsEvents);

        await service.DispatchAsync();

        var due = clock.GetUtcNow() + delay;
        Assert.Null(store.TryClaim(id, due.AddTicks(-1)));
        Assert.Equal(1, Assert.IsType<PushRecipient>(store.TryClaim(id, due)).Attempts);
    }

    [Fact]
    public async Task ExpiredSubscriptions_AreRemovedAndNoSubscribersDoesNotBecomeABacklog()
    {
        using var fixture = SocialJobIntegrationTests.SocialJobFixture.Create();
        var store = new WebPushStore(fixture.Database);
        var clock = new Clock(DateTimeOffset.UtcNow);
        WebPushAnnouncementService Service() => new(fixture.Events, store, Transport(Configured(), _ => new(HttpStatusCode.Gone)), new(fixture.Database), new(fixture.Env), NullLogger<WebPushAnnouncementService>.Instance, clock, fixture.Athletes, fixture.ThreadsEvents);
        fixture.Events.CreateCustomEvent("Nobody subscribed", "Skip forever", deliveryTargets: new(false, false, false, false, false, SendToWebPush: true));
        await Service().DispatchAsync();
        var subscription = Subscription();
        store.Subscribe(subscription, clock.GetUtcNow().AddMinutes(-1));
        fixture.Events.CreateCustomEvent("Expired browser", "Remove stale endpoint", deliveryTargets: new(false, false, false, false, false, SendToWebPush: true));
        await Service().DispatchAsync();
        Assert.Equal(0L, Count(fixture.Database, "WebPushSubscriptions"));
        Assert.Empty(store.Pending());
    }

    [Fact]
    public void FlagAnnouncementsFitAfterJsonEscapingWithoutSplittingAFlag()
    {
        using var fixture = SocialJobIntegrationTests.SocialJobFixture.Create();
        const string flag = "🇭🇺";
        var flags = string.Concat(Enumerable.Repeat(flag, 240));
        var payload = WebPushAnnouncementService.BuildPayload(new("flag", flags + "\n\n" + flags, true, "", null), new(fixture.Env));
        var bytes = Encoding.UTF8.GetByteCount(payload);
        Assert.True(bytes <= WebPushTransport.MaxPayloadBytes, $"Serialized payload was {bytes} bytes.");
        using var document = JsonDocument.Parse(payload);
        foreach (var field in new[] { "title", "body" })
        {
            var text = document.RootElement.GetProperty(field).GetString()!;
            Assert.StartsWith(flag, text);
            Assert.EndsWith("…", text);
            Assert.Equal(string.Concat(Enumerable.Repeat(flag, (text.Length - 1) / flag.Length)), text[..^1]);
        }
        Assert.Equal("/events?event=flag", document.RootElement.GetProperty("url").GetString());
    }

    [Theory]
    [InlineData(12)]
    [InlineData(5000)]
    public void LandingPageQueryKeepsThePageAndMessage(int length)
    {
        using var fixture = SocialJobIntegrationTests.SocialJobFixture.Create();
        var message = "[Meet the team](https://longevityworldcup.com/rejuvenation-olympics?via="
            + new string('a', length) + ")\n\nThe announcement";
        var payload = WebPushAnnouncementService.BuildPayload(new("jump", message, true, "", null), new(fixture.Env));
        Assert.True(Encoding.UTF8.GetByteCount(payload) <= WebPushTransport.MaxPayloadBytes);
        using var document = JsonDocument.Parse(payload);
        Assert.Equal("/rejuvenation-olympics", document.RootElement.GetProperty("url").GetString());
        Assert.Equal("The announcement", document.RootElement.GetProperty("body").GetString());
    }

    [Theory]
    [InlineData("truncated")]
    [InlineData("wrong event")]
    [InlineData("oversized")]
    public async Task DamagedPayloadDoesNotBlockTheNextAnnouncement(string problem)
    {
        using var fixture = SocialJobIntegrationTests.SocialJobFixture.Create();
        var clock = new Clock(DateTimeOffset.UtcNow);
        var store = new WebPushStore(fixture.Database);
        store.Subscribe(Subscription(), clock.GetUtcNow().AddMinutes(-1));
        var targets = new CustomEventDeliveryTargets(false, false, false, false, false, SendToWebPush: true);
        var damaged = fixture.Events.CreateCustomEvent("Broken", "", clock.GetUtcNow().UtcDateTime.AddMinutes(-1), deliveryTargets: targets);
        var invalid = problem switch
        {
            "truncated" => "{",
            "wrong event" => """{"id":"another","title":"Other event","body":"Not for this audience","url":"/events"}""",
            _ => new string('{', 4500)
        };
        store.Prepare(Assert.Single(store.Pending()), invalid, clock.GetUtcNow());
        var valid = fixture.Events.CreateCustomEvent("Other", "Another update", deliveryTargets: targets);
        var sent = 0;
        var service = new WebPushAnnouncementService(fixture.Events, store,
            Transport(Configured(), _ => { sent++; return new(HttpStatusCode.Created); }),
            new(fixture.Database), new(fixture.Env), NullLogger<WebPushAnnouncementService>.Instance,
            clock, fixture.Athletes, fixture.ThreadsEvents);

        await service.DispatchAsync();

        Assert.Empty(store.Pending());
        Assert.Equal(1, sent);
        Assert.Equal(0, store.Progress(damaged).Accepted);
        Assert.Equal((0, 1, 1), store.Progress(valid));
    }

    [Fact]
    public async Task OversizedFrozenNotificationCanBeDeliveredWithoutChangingItsAudienceOrTextSource()
    {
        using var fixture = SocialJobIntegrationTests.SocialJobFixture.Create();
        var store = new WebPushStore(fixture.Database);
        var clock = new Clock(DateTimeOffset.UtcNow);
        store.Subscribe(Subscription(), clock.GetUtcNow().AddMinutes(-1));
        var id = fixture.Events.CreateCustomEvent("Example", "Earlier release",
            deliveryTargets: new(false, false, false, false, false, SendToWebPush: true));
        var saved = JsonSerializer.Serialize(new
        {
            id, title = "Standings", body = string.Concat(Enumerable.Repeat("🇭🇺", 170)),
            url = "/events?event=" + id, image = (string?)null, icon = "/assets/favicon-192x192.png"
        });
        Assert.True(Encoding.UTF8.GetByteCount(saved) > WebPushTransport.MaxPayloadBytes);
        using var fitted = JsonDocument.Parse(WebPushAnnouncementService.FitPayload(saved));
        Assert.Equal("Standings", fitted.RootElement.GetProperty("title").GetString());
        Assert.StartsWith("🇭🇺", fitted.RootElement.GetProperty("body").GetString());
        Assert.Equal("/events?event=" + id, fitted.RootElement.GetProperty("url").GetString());
        store.Prepare(Assert.Single(store.Pending()), saved, clock.GetUtcNow());
        store.Subscribe(Subscription("https://fcm.googleapis.com/send/late"), clock.GetUtcNow().AddMinutes(1));
        var sent = 0;
        var service = new WebPushAnnouncementService(fixture.Events, store,
            Transport(Configured(), _ => { sent++; return new(HttpStatusCode.Created); }),
            new(fixture.Database), new(fixture.Env), NullLogger<WebPushAnnouncementService>.Instance,
            clock, fixture.Athletes, fixture.ThreadsEvents);

        await service.DispatchAsync();

        Assert.Equal(1, sent);
        Assert.Equal((0, 1, 1), store.Progress(id));
        Assert.Empty(store.Pending());
    }

    [Fact]
    public void Payload_RespectsGraphemesUtf8BudgetAndUsesVersionedIcon()
    {
        using var fixture = SocialJobIntegrationTests.SocialJobFixture.Create();
        var assetFolder = Path.Combine(fixture.Env.WebRootPath, "assets");
        Directory.CreateDirectory(assetFolder);
        File.WriteAllBytes(Path.Combine(assetFolder, "favicon-192x192.png"), [1, 2, 3]);
        var raw = "🏆" + new string('\u0301', 1600) + "\n\n" + string.Concat(Enumerable.Repeat("🏃🏽‍♀️", 500));
        var payload = WebPushAnnouncementService.BuildPayload(new("abc", raw, true, "", null), new(fixture.Env));
        Assert.True(Encoding.UTF8.GetByteCount(payload) <= WebPushTransport.MaxPayloadBytes);
        using var parsed = JsonDocument.Parse(payload);
        Assert.Equal("…", parsed.RootElement.GetProperty("title").GetString());
        Assert.Equal("/events?event=abc", parsed.RootElement.GetProperty("url").GetString());
        Assert.Contains("?v=", parsed.RootElement.GetProperty("icon").GetString());
        Assert.DoesNotContain("\ufffd", payload);
        // JSON escapes control characters; a text byte budget alone must not reject an otherwise valid notification.
        var escaped = new string('\u0001', 99) + "a" + new string('\u0301', 150)
            + "\n\n" + new string('\u0001', 199) + "b" + new string('\u0301', 500);
        var escapedPayload = WebPushAnnouncementService.BuildPayload(new("abc", escaped, true, "", null), new(fixture.Env));
        Assert.True(Encoding.UTF8.GetByteCount(escapedPayload) <= WebPushTransport.MaxPayloadBytes);
    }

    [Fact]
    public void AnnouncementLinksKeepAnIndividualAwardAndRespectWebsiteVisibility()
    {
        using var fixture = SocialJobIntegrationTests.SocialJobFixture.Create();
        string Destination(EventType type, bool visible)
        {
            using var payload = JsonDocument.Parse(WebPushAnnouncementService.BuildPayload(
                new("award:1&é", "slug[juno_vale] badge[Age reduction]", visible, "", null, type), new(fixture.Env)));
            return payload.RootElement.GetProperty("url").GetString()!;
        }
        Assert.Equal("/events?event=award%3A1%26%C3%A9", Destination(EventType.BadgeAward, true));
        Assert.Equal("/athlete/juno-vale", Destination(EventType.Joined, false));
        Assert.Equal("/contribute", Destination(EventType.DonationReceived, false));
        Assert.Equal("/events", Destination(EventType.CustomEvent, false));
    }

    [Fact]
    public void LinkedPagePayload_OpensTheLandingPageAndIncludesItsArtwork()
    {
        using var fixture = SocialJobIntegrationTests.SocialJobFixture.Create();
        var folder = Path.Combine(fixture.Env.WebRootPath, "assets", "social");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "rejuvenation-olympics.png"), [1, 2, 3]);
        const string raw = "[Coming from the Rejuvenation Olympics?](https://longevityworldcup.com/rejuvenation-olympics)\n\nRejuvenation Olympics is closing. Longevity World Cup is your chance to keep competing.";
        using var payload = JsonDocument.Parse(WebPushAnnouncementService.BuildPayload(new("campaign", raw, true, "", null), new(fixture.Env)));
        Assert.Equal("/rejuvenation-olympics", payload.RootElement.GetProperty("url").GetString());
        Assert.StartsWith("/assets/social/rejuvenation-olympics.png?v=", payload.RootElement.GetProperty("image").GetString());
        Assert.Equal("Rejuvenation Olympics is closing. Longevity World Cup is your chance to keep competing.", payload.RootElement.GetProperty("body").GetString());
    }

    [Theory]
    [InlineData(true, "/events?event=story")]
    [InlineData(false, "/events")]
    public void ExternalStoryPayload_UsesTheEventDestinationAndIncludesTheHeader(bool visible, string destination)
    {
        using var fixture = SocialJobIntegrationTests.SocialJobFixture.Create();
        var folder = Path.Combine(fixture.Env.WebRootPath, "assets", "social");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "crossfit-vs-hyrox.png"), [1, 2, 3]);
        const string raw = "CrossFit vs HYROX\n\nWhat can Longevity World Cup learn from their growth?\n\n[Read the story](https://nopara73.medium.com/crossfit-vs-hyrox-4d151061c611)";
        using var payload = JsonDocument.Parse(WebPushAnnouncementService.BuildPayload(new("story", raw, visible, "", null), new(fixture.Env)));
        Assert.Equal(destination, payload.RootElement.GetProperty("url").GetString());
        Assert.StartsWith("/assets/social/crossfit-vs-hyrox.png?v=", payload.RootElement.GetProperty("image").GetString());
        Assert.Equal("CrossFit vs HYROX", payload.RootElement.GetProperty("title").GetString());
    }

    internal static Config Configured()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var p = key.ExportParameters(true);
        return new() { WebPushVapidSubject = "mailto:testing@longevityworldcup.com", WebPushVapidPublicKey = WebPushTransport.Encode(WebPushTransport.PublicBytes(p)), WebPushVapidPrivateKey = WebPushTransport.Encode(p.D!) };
    }

    [Theory]
    [InlineData(EventType.NewRank, "slug[benjamin_garden] rank[6] prev[siim_land]")]
    [InlineData(EventType.NewRank, "slug[benjamin_garden] rank[3] prev[siim_land]")]
    [InlineData(EventType.PhenoAgeTop10Change, "slug[benjamin_garden] place[6] prevPlace[8] ageReduction[-20.4]")]
    public async Task AutomaticAnnouncements_BaselineHistoryThenDeliverRankAndDonationWithoutDuplicates(EventType type, string raw)
    {
        using var fixture = SocialJobIntegrationTests.SocialJobFixture.Create(seedLeaderboardAssets: true, seedMatureRoster: true);
        // This test owns its event history. Drain the startup rescan before
        // baselining it so unrelated roster milestones cannot arrive mid-test.
        fixture.Athletes.Dispose();
        var store = new WebPushStore(fixture.Database);
        var now = new Clock(DateTimeOffset.UtcNow);
        store.Subscribe(Subscription(), now.GetUtcNow().AddMinutes(-1));
        var old = fixture.InsertEvent(EventType.NewRank, "slug[benjamin_garden] rank[3]", now.GetUtcNow().UtcDateTime);
        var requests = 0;
        var succeeds = false;
        var transport = Transport(Configured(), _ => { requests++; return new(succeeds ? HttpStatusCode.Created : HttpStatusCode.ServiceUnavailable); });
        WebPushAnnouncementService Service() => new(fixture.Events, store, transport, new(fixture.Database), new(fixture.Env),
            NullLogger<WebPushAnnouncementService>.Instance, now, fixture.Athletes, fixture.ThreadsEvents);
        await Service().DispatchAsync();
        Assert.Equal(0, requests);

        if (type == EventType.NewRank)
        {
            Assert.True(EventHelpers.TryExtractRank(raw, out var publishedPlace));
            fixture.Athletes.UpdateAthletesJsonInPlace(athlete =>
            {
                if ((string?)athlete["AthleteSlug"] == "benjamin_garden") athlete["CurrentPlacement"] = publishedPlace;
            });
            fixture.InsertEvent(EventType.NewRank, "slug[benjamin_garden] rank[2]", now.GetUtcNow().UtcDateTime);
        }
        var rank = fixture.InsertEvent(type, raw, now.GetUtcNow().UtcDateTime);
        await Service().DispatchAsync();
        Assert.Equal(1, requests);
        Assert.Equal((1, 0, 1), store.Progress(rank));
        var prepared = Assert.Single(store.Pending());
        using (var payload = JsonDocument.Parse(prepared.Payload!))
        {
            Assert.Contains("Benjamin Garden", payload.RootElement.GetProperty("title").GetString());
            Assert.DoesNotContain("slug[", prepared.Payload);
            if (type == EventType.PhenoAgeTop10Change) Assert.Contains("Pheno Age", prepared.Payload);
            // A tap opens the highlight itself, above its board.
            Assert.Equal($"/events?event={rank}", payload.RootElement.GetProperty("url").GetString());
        }
        store.Subscribe(Subscription("https://fcm.googleapis.com/send/late"), now.GetUtcNow().AddSeconds(1));
        succeeds = true;
        now.Advance(TimeSpan.FromMinutes(3));
        await Service().DispatchAsync();
        Assert.Equal(2, requests);
        Assert.Equal((0, 1, 1), store.Progress(rank));
        await Service().DispatchAsync();
        Assert.Equal(2, requests);
        Assert.Equal((0, 0, 0), store.Progress(old));

        fixture.Events.CreateDonationReceivedEvents([("new-donation", now.GetUtcNow().UtcDateTime, 961973L)]);
        var donation = Assert.Single(fixture.Events.GetPendingXEvents(), e => e.Type == EventType.DonationReceived);
        await Service().DispatchAsync();
        Assert.Equal(4, requests); // Both current subscribers, only once each.
        Assert.Equal((0, 2, 2), store.Progress(donation.Id));
        await Service().DispatchAsync();
        Assert.Equal(4, requests);
        var payloadText = fixture.Database.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = "SELECT RecordJson FROM SocialDeliveries WHERE EventId = @id AND Platform = 'webpush';";
            cmd.Parameters.AddWithValue("@id", donation.Id);
            return (string)cmd.ExecuteScalar()!;
        });
        using var donationPayload = JsonDocument.Parse(payloadText);
        Assert.Contains("0.00961973 BTC", donationPayload.RootElement.GetProperty("title").GetString());
        Assert.Equal($"/events?event={donation.Id}", donationPayload.RootElement.GetProperty("url").GetString());
    }
    [Fact]
    public async Task PreparedPushStopsWhenTheAwardChangesHands()
    {
        using var fixture = SocialJobIntegrationTests.SocialJobFixture.Create(seedLeaderboardAssets: true);
        using var badges = new BadgeDataService(fixture.Athletes, fixture.Events, fixture.Database, NullLogger<BadgeDataService>.Instance);
        var store = new WebPushStore(fixture.Database);
        var clock = new Clock(DateTimeOffset.UtcNow);
        store.EnableAutomaticAnnouncements(clock.GetUtcNow());
        store.Subscribe(Subscription(), clock.GetUtcNow().AddMinutes(-1));
        var id = fixture.InsertEvent(EventType.BadgeAward,
            "slug[former_holder] badge[Pheno Age best improvement] cat[Global] val[] place[1]", clock.GetUtcNow().UtcDateTime);
        new SocialDeliveryStore(fixture.Database).Prepare(SocialDeliveryStore.WebPush, id,
            "prepared before the scoring correction", "former_holder", clock.GetUtcNow());
        var requests = 0;
        var service = new WebPushAnnouncementService(fixture.Events, store,
            Transport(Configured(), _ => { requests++; return new(HttpStatusCode.Created); }),
            new(fixture.Database), new(fixture.Env), NullLogger<WebPushAnnouncementService>.Instance,
            clock, fixture.Athletes, fixture.ThreadsEvents);

        await service.DispatchAsync();

        Assert.Equal(0, requests);
        Assert.Empty(store.Pending());
        fixture.Database.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = "SELECT LastErrorCode FROM SocialDeliveries WHERE EventId=@id AND Platform='webpush';";
            cmd.Parameters.AddWithValue("@id", id);
            Assert.Equal(nameof(SocialEventSkipReason.SupersededBadgeAward), cmd.ExecuteScalar());
        });
    }

    internal static WebPushSubscription Subscription(string endpoint = "https://fcm.googleapis.com/send/test")
    {
        using var key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        return new(endpoint, new(WebPushTransport.Encode(WebPushTransport.PublicBytes(key.ExportParameters(false))), WebPushTransport.Encode(RandomNumberGenerator.GetBytes(16))));
    }
    private static WebPushTransport Transport(Config config, Func<HttpRequestMessage, HttpResponseMessage>? handle = null) =>
        AsyncTransport(config, request => Task.FromResult(handle is null ? new HttpResponseMessage(HttpStatusCode.Created) : handle(request)));
    private static WebPushTransport AsyncTransport(Config config, Func<HttpRequestMessage, Task<HttpResponseMessage>> handle) =>
        new(config, new Factory(new(new Handler(handle))));
    private static byte[] D(string value) => WebPushTransport.Decode(value);
    private static long Count(DatabaseManager db, string table) => db.Run(sqlite => { using var cmd = sqlite.CreateCommand(); cmd.CommandText = "SELECT COUNT(*) FROM " + table; return (long)cmd.ExecuteScalar()!; });
    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handle) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => handle(request);
    }
    private sealed class Factory(HttpClient http) : IHttpClientFactory { public HttpClient CreateClient(string name) => http; }
    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan value) => _now += value;
    }
}
