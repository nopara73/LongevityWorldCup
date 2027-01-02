using System.Globalization;
using System.Text.Json;
using LongevityWorldCup.Website.Business;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class SiteStatisticsServiceTests
{
    [Fact]
    public async Task RestartBackfillsOnlyMissingSessionsFromTheirEarliestEvent()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "LongevityWorldCup.Tests", $"{Guid.NewGuid():N}.db");
        await using var cleanup = new TempDatabaseCleanup(dbPath);
        using var database = new DatabaseManager(dbPath: dbPath);
        Task Restart() => new SiteStatisticsService(database, NullLogger<SiteStatisticsService>.Instance)
            .GetDashboardAsync(new SiteStatisticsDashboardQuery());
        await Restart();
        var first = DateTimeOffset.UtcNow.AddHours(-2);
        InsertDashboardEvent(database, first, "captured", "page_view", "general", route: "/captured");
        await Restart();
        database.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = """
                CREATE TRIGGER reject_session_reinsert BEFORE INSERT ON SiteStatisticSessions
                WHEN EXISTS (SELECT 1 FROM SiteStatisticSessions WHERE SessionHash = NEW.SessionHash)
                BEGIN SELECT RAISE(ABORT, 'Session was already captured'); END;
                """;
            cmd.ExecuteNonQuery();
        });
        InsertDashboardEvent(database, first.AddHours(1), "missing", "page_view", "general", route: "/later");
        InsertDashboardEvent(database, first, "missing", "page_view", "general", route: "/earliest");
        InsertDashboardEvent(database, first, "missing", "page_view", "general", route: "/same-time");
        await Restart();
        await Restart();

        var routes = database.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = "SELECT LandingRoute FROM SiteStatisticSessions ORDER BY SessionHash";
            using var reader = cmd.ExecuteReader();
            var result = new List<string>();
            while (reader.Read()) result.Add(reader.GetString(0));
            return result;
        });
        Assert.Equal(["/captured", "/earliest"], routes);
    }

    [Fact]
    public async Task FailedAnalyticsWritesRetainValidEventsAcrossRecovery()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "LongevityWorldCup.Tests", $"{Guid.NewGuid():N}.db");
        await using var cleanup = new TempDatabaseCleanup(dbPath);
        using var database = new DatabaseManager(dbPath: dbPath);
        var service = new SiteStatisticsService(database, NullLogger<SiteStatisticsService>.Instance);
        var query = new SiteStatisticsDashboardQuery();
        await service.GetDashboardAsync(query);

        void Execute(string sql) => database.Run(connection =>
        {
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        });
        Execute("PRAGMA query_only=ON");
        await service.RecordServerEventAsync("retained_event", sessionId: "first");
        var error = await Assert.ThrowsAsync<SqliteException>(() => service.GetDashboardAsync(query));
        Assert.Equal(8, error.SqliteErrorCode);
        service.CountMcpCall("get_standings", "LWC-Test/1");
        await Assert.ThrowsAsync<SqliteException>(() => service.GetDashboardAsync(query));
        Execute("PRAGMA query_only=OFF");
        service.CountMcpCall("get_standings", "LWC-Test/1");
        var recovered = await service.GetDashboardAsync(query);
        Assert.Equal(2, recovered.AiReferrals.McpUsage.Totals.Checks);
        Assert.Equal("retained_event", Assert.Single(recovered.Events).EventName);

        Execute("""
            CREATE TRIGGER reject_one_event BEFORE INSERT ON SiteStatisticEvents
            WHEN NEW.EventName = 'rejected_event' BEGIN SELECT RAISE(ABORT, 'fixture rejection'); END;
            """);
        await service.RecordServerEventAsync("before_event", sessionId: "before");
        await service.RecordServerEventAsync("rejected_event", sessionId: "rejected");
        await service.RecordServerEventAsync("after_event", sessionId: "after");
        var events = (await service.GetDashboardAsync(query)).Events;
        Assert.Equal(new[] { "after_event", "before_event", "retained_event" }, events.Select(e => e.EventName).Order());
    }

    [Fact]
    public async Task DashboardReadsCommittedEventsWhileAWriteIsInProgress()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "LongevityWorldCup.Tests", $"{Guid.NewGuid():N}.db");
        await using var cleanup = new TempDatabaseCleanup(dbPath);
        using var database = new DatabaseManager(dbPath: dbPath);
        var service = new SiteStatisticsService(database, NullLogger<SiteStatisticsService>.Instance);
        var query = new SiteStatisticsDashboardQuery();
        await service.GetDashboardAsync(query);

        var now = DateTimeOffset.UtcNow.AddMinutes(-1);
        InsertDashboardEvent(database, now, "first", "committed", "site");
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writer = database.RunAsync(async sqlite =>
        {
            using var transaction = sqlite.BeginTransaction();
            InsertDashboardEvent(database, now, "second", "pending", "site");
            await release.Task;
            transaction.Commit();
        });

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var dashboard = await service.GetDashboardAsync(query, timeout.Token);
            Assert.Equal("committed", Assert.Single(dashboard.Events).EventName);
            Assert.Equal(1, dashboard.TrafficSummary.Totals.Events);
            var page = await service.GetDashboardEventsPageAsync(new()
            {
                FromUtc = now.AddMinutes(-1),
                ToUtc = now.AddMinutes(1)
            }, timeout.Token);
            Assert.Equal("committed", Assert.Single(page.Events).EventName);
        }
        finally
        {
            release.SetResult();
            await writer;
        }

        var updated = await service.GetDashboardAsync(query);
        Assert.Equal(2, updated.TrafficSummary.Totals.Events);
        Assert.Contains(updated.Events, e => e.EventName == "pending");
    }

    [Fact]
    public async Task CancelledDashboardRead_PreservesUncommittedEventsForTheNextFlush()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "LongevityWorldCup.Tests", $"{Guid.NewGuid():N}.db");
        await using var cleanup = new TempDatabaseCleanup(dbPath);
        using var database = new DatabaseManager(dbPath: dbPath);
        var service = new SiteStatisticsService(database, NullLogger<SiteStatisticsService>.Instance);
        var query = new SiteStatisticsDashboardQuery();
        await service.GetDashboardAsync(query);
        await service.RecordServerEventAsync("first_event", sessionId: "cancelled-flush");

        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writer = database.RunAsync(_ => release.Task);
        try
        {
            using var cancel = new CancellationTokenSource();
            var interrupted = service.GetDashboardAsync(query, cancel.Token);
            Assert.False(interrupted.IsCompleted);
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => interrupted);
        }
        finally
        {
            release.SetResult();
            await writer;
        }

        await service.RecordServerEventAsync("second_event", sessionId: "cancelled-flush");
        for (var read = 0; read < 2; read++)
        {
            var dashboard = await service.GetDashboardAsync(query);
            Assert.Equal(["first_event", "second_event"], dashboard.Events.Select(e => e.EventName).Order());
        }
    }

    [Fact]
    public async Task AnalyticsShutdownHonorsTheDeadlineWhileWaitingForTheFirstWrite()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "LongevityWorldCup.Tests", $"{Guid.NewGuid():N}.db");
        await using var cleanup = new TempDatabaseCleanup(dbPath);
        using var database = new DatabaseManager(dbPath: dbPath);
        var service = new SiteStatisticsService(database, NullLogger<SiteStatisticsService>.Instance);
        await service.StartAsync(default);
        await service.RecordServerEventAsync("pending_event", sessionId: "shutdown");

        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var owner = database.RunAsync(_ => release.Task);
        using var deadline = new CancellationTokenSource();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopping = Task.Run(() =>
        {
            var result = service.StopAsync(deadline.Token);
            started.SetResult();
            return result;
        });
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
            deadline.Cancel();
            await stopping.WaitAsync(TimeSpan.FromSeconds(2));
        }
        finally
        {
            deadline.Cancel();
            release.SetResult();
            await owner;
            await stopping;
        }
        Assert.Equal("pending_event", Assert.Single((await service.GetDashboardAsync(new())).Events).EventName);
    }

    [Theory]
    [InlineData("direct", false)]
    [InlineData("direct", true)]
    [InlineData("campaign", false)]
    [InlineData("campaign", true)]
    public async Task Dashboard_PreservesReferrerlessAcquisitionAcrossClientAndServerRequests(
        string firstSource, bool serverArrivesFirst)
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "LongevityWorldCup.Tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        await using var cleanup = new TempDatabaseCleanup(dbPath);
        using var database = new DatabaseManager(dbPath: dbPath);
        var service = new SiteStatisticsService(database, NullLogger<SiteStatisticsService>.Instance);
        var serverContext = new DefaultHttpContext();
        serverContext.Request.Headers["X-LWC-Stats-Session"] = "referrerless-acquisition";
        serverContext.Request.Headers.Referer = "https://www.longevityworldcup.com/apply";
        var clientContext = new DefaultHttpContext();
        clientContext.Request.Headers.Referer = "https://www.longevityworldcup.com/join";

        Task RecordSubmission() => service.RecordServerEventAsync(
            "application_submit_succeeded", serverContext, flow: "application", outcome: "succeeded");
        if (serverArrivesFirst) await RecordSubmission();
        await service.RecordClientEventAsync(new SiteStatisticsEventRequest
        {
            EventName = "onboarding_entry_viewed",
            SessionId = "referrerless-acquisition",
            Route = "/join",
            LandingRoute = "/join",
            FirstSource = firstSource,
            FirstReferrerDomain = "",
            FirstUtmCampaign = firstSource == "campaign" ? "outreach" : null
        }, clientContext);
        if (!serverArrivesFirst) await RecordSubmission();

        var dashboard = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "7d" });
        Assert.Equal(2, dashboard.Events.Count);
        Assert.Single(dashboard.Events.Select(ev => ev.SessionHash).Distinct());
        var referrer = Assert.Single(dashboard.TrafficSummary.Referrers);
        Assert.Equal(firstSource, referrer.Label);
        Assert.Equal(1, referrer.Sessions);
        Assert.Equal(2, referrer.Events);
        Assert.All(dashboard.Events, ev =>
        {
            Assert.Equal(firstSource, ev.FirstSource);
            Assert.Null(ev.FirstReferrerDomain);
            Assert.Equal("/join", ev.LandingRoute);
        });
    }

    [Fact]
    public async Task Dashboard_PreservesCompleteMetadataFieldsAtTheSizeLimitIncludingOlderRows()
    {
        var path = Path.Combine(Path.GetTempPath(), "LongevityWorldCup.Tests", $"{Guid.NewGuid():N}.db");
        await using var cleanup = new TempDatabaseCleanup(path);
        using var database = new DatabaseManager(dbPath: path);
        var service = new SiteStatisticsService(database, NullLogger<SiteStatisticsService>.Instance);
        var value = string.Concat(Enumerable.Repeat("測試", 32));
        var fields = Enumerable.Range(0, 16).ToDictionary(i => $"section{i}", _ => value);
        await service.RecordClientEventAsync(new SiteStatisticsEventRequest
        {
            EventName = "site_page_viewed",
            Metadata = fields.ToDictionary(pair => pair.Key, pair => JsonSerializer.SerializeToElement(pair.Value))
        }, new DefaultHttpContext());

        var query = new SiteStatisticsDashboardQuery();
        var current = Assert.Single((await service.GetDashboardAsync(query)).Events).Metadata;
        Assert.InRange(current.Count, 1, fields.Count - 1);
        Assert.Equal(fields.Take(current.Count).ToArray(), current.ToArray());
        database.Run(sqlite =>
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = "SELECT MetadataJson FROM SiteStatisticEvents";
            var stored = Assert.IsType<string>(command.ExecuteScalar());
            Assert.InRange(stored.Length, 2, 4096);
            using var parsed = JsonDocument.Parse(stored);
            Assert.Equal(current.Count, parsed.RootElement.EnumerateObject().Count());

            command.CommandText = "UPDATE SiteStatisticEvents SET MetadataJson = @legacy";
            command.Parameters.AddWithValue("@legacy", JsonSerializer.Serialize(fields)[..4096]);
            command.ExecuteNonQuery();
        });
        var legacy = Assert.Single((await service.GetDashboardAsync(query)).Events).Metadata;
        Assert.Equal(current.ToArray(), legacy.ToArray());
    }

    [Fact]
    public async Task AnalyticsDiscardsPrivateLabelsAndUrlFragmentsBeforeStoringEventsOrFirstTouch()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "LongevityWorldCup.Tests", $"{Guid.NewGuid():N}.db");
        await using var cleanup = new TempDatabaseCleanup(dbPath);
        using var database = new DatabaseManager(dbPath: dbPath);
        var service = new SiteStatisticsService(database, NullLogger<SiteStatisticsService>.Instance);
        const string address = "privacyprobe@example.test";
        var context = new DefaultHttpContext();
        await service.RecordClientEventAsync(new SiteStatisticsEventRequest
        {
            EventName = address, SessionId = "invalid-name"
        }, context);
        await service.RecordClientEventAsync(new SiteStatisticsEventRequest
        {
            EventName = "site_page_viewed",
            SessionId = "private-fields",
            Route = "/athlete#privacyprobe?utm_source=privacyprobe",
            LandingRoute = "/join?campaign=spring&privacyprobe@example.test=1#more&utm_medium=privacyprobe",
            Source = address,
            Component = address,
            Step = address,
            ErrorCode = address,
            Metadata = new Dictionary<string, JsonElement>
            {
                [address] = JsonSerializer.SerializeToElement("included"),
                ["bucket"] = JsonSerializer.SerializeToElement("public")
            }
        }, context);

        var dashboard = await service.GetDashboardAsync(new());
        var ev = Assert.Single(dashboard.Events);
        Assert.Equal("/athlete", ev.Route);
        Assert.Equal("/join?campaign=redacted", ev.LandingRoute);
        Assert.Equal("spring", ev.FirstCampaign);
        Assert.Null(ev.FirstUtmMedium);
        Assert.Equal("public", Assert.Single(ev.Metadata).Value);
        Assert.DoesNotContain("privacyprobe", JsonSerializer.Serialize(dashboard), StringComparison.OrdinalIgnoreCase);

        database.Run(sqlite =>
        {
            foreach (var table in new[] { "SiteStatisticEvents", "SiteStatisticSessions" })
            {
                using var cmd = sqlite.CreateCommand();
                cmd.CommandText = $"SELECT * FROM {table}";
                using var reader = cmd.ExecuteReader();
                Assert.True(reader.Read());
                for (var i = 0; i < reader.FieldCount; i++)
                    Assert.DoesNotContain("privacyprobe", reader.GetValue(i).ToString()!, StringComparison.OrdinalIgnoreCase);
                Assert.False(reader.Read());
            }
        });
    }

    [Fact]
    public async Task RecordClientEventAsync_RedactsSensitiveValuesFromDashboardProjection()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "LongevityWorldCup.Tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        await using var cleanup = new TempDatabaseCleanup(dbPath);
        using var database = new DatabaseManager(dbPath: dbPath);
        var service = new SiteStatisticsService(database, NullLogger<SiteStatisticsService>.Instance);
        var context = new DefaultHttpContext();
        context.Request.Path = "/longevitymaxxing";
        context.Request.QueryString = new QueryString("?token=secret-access-token");
        context.Request.Headers.UserAgent = "Mozilla/5.0 Chrome/125";
        context.Request.Headers.Referer = "https://example.test/source-page";

        var request = new SiteStatisticsEventRequest
        {
            EventName = "challenge_signup_submitted",
            SessionId = "raw-session-id",
            Flow = "challenge",
            Route = "/longevitymaxxing?token=secret-access-token&confirm=secret-confirm&campaign=abc",
            Component = "signup",
            Step = "submit",
            Outcome = "submitted",
            ErrorCode = "private-token-error",
            DeviceClass = "desktop",
            BrowserFamily = "Chrome",
            Source = "social",
            Metadata = new Dictionary<string, JsonElement>
            {
                ["email"] = JsonSerializer.SerializeToElement("athlete@example.test"),
                ["accessToken"] = JsonSerializer.SerializeToElement("private-token"),
                ["invoiceId"] = JsonSerializer.SerializeToElement("invoice-123"),
                ["safeEcho"] = JsonSerializer.SerializeToElement("fallback@example.test"),
                ["resultBucket"] = JsonSerializer.SerializeToElement("30_39"),
                ["identityMode"] = JsonSerializer.SerializeToElement("participant")
            }
        };

        await service.RecordClientEventAsync(request, context);

        var dashboard = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "30d" });
        var json = JsonSerializer.Serialize(dashboard);
        var ev = Assert.Single(dashboard.Events);

        Assert.StartsWith("S-", ev.SessionHash);
        Assert.DoesNotContain("raw-session-id", json);
        Assert.DoesNotContain("secret-access-token", json);
        Assert.DoesNotContain("secret-confirm", json);
        Assert.DoesNotContain("athlete@example.test", json);
        Assert.DoesNotContain("fallback@example.test", json);
        Assert.DoesNotContain("private-token", json);
        Assert.DoesNotContain("invoice-123", json);
        Assert.Null(ev.ErrorCode);
        Assert.False(ev.Metadata.ContainsKey("safeEcho"));
        Assert.Equal("/longevitymaxxing?campaign=redacted", ev.Route);
        Assert.Equal("30_39", ev.Metadata["resultBucket"]);
        Assert.Equal("participant", ev.Metadata["identityMode"]);
    }

    internal static SiteStatisticsEventRequest BrowserPageView(string sessionId) => new()
    {
        EventName = "site_page_viewed", SessionId = sessionId, Flow = "site", Route = "/",
        Component = "site", Outcome = "viewed", DurationMs = 0, DeviceClass = "desktop",
        BrowserFamily = "Firefox", Source = "direct", LandingRoute = "/", FirstSource = "direct"
    };

    [Fact]
    public async Task EventEndpoint_ValidatesBrowserPayloadsBeforeRecordingEventsOrSessions()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateClient();
        var statistics = factory.Services.GetRequiredService<SiteStatisticsService>();
        async Task Post(object payload)
        {
            using var response = await client.PostAsJsonAsync("/api/site-statistics/event", payload);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        string?[] rejected =
        [
            null, "", " LeOp_probe", "invented", "calculator_invented", "site_page_viewed_extra",
            "SITE_PAGE_VIEWED", " site_page_viewed", "site_page_viewed!", "site_page_viewed".PadRight(100, '!'),
            "application_submit_accepted", "application_submit_succeeded", "application_submit_failed",
            "proof_processing_succeeded", "proof_processing_failed", "payment_unavailable", "checkout_redirect_started",
            "challenge_signup_succeeded", "challenge_signup_failed", "challenge_checkin_failed",
            "challenge_practice_checkin_submitted", "challenge_scored_checkin_submitted",
            "challenge_practice_checkin_failed", "challenge_scored_checkin_failed"
        ];
        var view = new
        {
            eventName = (string?)"site_page_viewed", sessionId = "browser", flow = "site", route = "/",
            component = (string?)"site", outcome = (string?)"viewed", source = "direct", firstSource = "campaign",
            durationMs = (long?)0, deviceClass = "mobile", browserFamily = "other",
            landingRoute = (string?)"/pheno-age?update=1", firstUtmSource = "newsletter",
            step = (string?)null, errorCode = (string?)null, metadata = (object?)null
        };
        foreach (var name in rejected)
            await Post(view with { eventName = name });
        foreach (var flow in new[] { "invented", "site!", " site", "SITE", "" })
            await Post(new { eventName = "calculator_used", sessionId = "rejected", flow });
        var calculator = view with
        {
            eventName = "calculator_used", flow = "pheno", route = "/pheno-age",
            component = "calculator", outcome = "started"
        };
        var application = calculator with { eventName = "application_started", flow = "application", route = "/apply", component = "application" };
        var touched = calculator with { eventName = "calculator_field_touched", step = "glucose", outcome = "touched" };
        // A scripted request can copy every field of an otherwise valid browser beacon.
        foreach (var agent in new[] { "curl/8.12.0", "Wget/1.21", "python-requests/2.32", "Go-http-client/1.1" })
        {
            client.DefaultRequestHeaders.UserAgent.ParseAdd(agent);
            await Post(view with { sessionId = "script", browserFamily = "Chrome", durationMs = 321 });
            await Post(calculator with { sessionId = "script" });
            client.DefaultRequestHeaders.UserAgent.Clear();
        }
        foreach (var invalid in new[]
        {
            touched with { route = "/", outcome = "ok", step = "field", metadata = new { canary = true } },
            touched with { route = "/" }, touched with { flow = "bortz" }, touched with { outcome = "ok" },
            touched with { step = null }, touched with { metadata = new { completionSource = "initial" } },
            touched with { durationMs = null }, touched with { errorCode = "error" },
            touched with { eventName = "calculator_field_completed", outcome = "completed", metadata = new { completionSource = "invented" } },
            view with { eventName = "league_viewed", metadata = new { league = "crowd", extra = "unexpected" } },
            view with { eventName = "league_viewed", metadata = new { league = new { nested = true } } },
            view with { eventName = "application_review_context_missing", metadata = new { paymentState = "failed" } },
            calculator with { component = "pheno", step = "result", outcome = "seen", metadata = new { probe = true } },
            calculator with { metadata = new { extra = true } }, calculator with { flow = "bortz" },
            calculator with { route = "/apply" }, calculator with { step = "result" },
            application with { component = "calculator" }, application with { outcome = "seen" },
            application with { metadata = new { extra = true } }, application with { route = "/review" },
            view with { component = null, outcome = null }, view with { component = "custom" },
            view with { outcome = "custom" }, view with { flow = "application" }, view with { route = "invented" },
            view with { route = "/invented" }, view with { route = "/athlete/invented-profile-000" },
            view with { route = "/league/unknown" }, view with { route = "/flag/unknown-000" },
            view with { route = "/highlights/unknown-000" }, view with { route = "/?invented=1" },
            view with { landingRoute = "/invented" }, view with { landingRoute = null },
            view with { durationMs = null }, view with { durationMs = -1 }, view with { browserFamily = "invented" },
            view with { eventName = "calculator_used", route = "/invented" },
            view with { sessionId = "" }, view with { sessionId = "   " }, view with { sessionId = new string('a', 65) },
            view with { step = "extra" }, view with { errorCode = "error" },
            view with { metadata = new { extra = true } }, view with { source = "invented" },
            view with { firstSource = "invented" }, view with { eventName = "calculator_used", source = "ai" }
        })
            await Post(invalid);

        var error = view with
        {
            eventName = "client_error_observed", flow = "bortz", component = "client", outcome = "failed", errorCode = "TypeError"
        };
        foreach (var invalid in new[]
        {
            error with { component = "custom" }, error with { outcome = "custom" }, error with { step = "extra" },
            error with { errorCode = "TypeError: private message" }, error with { metadata = new { extra = true } }
        })
            await Post(invalid);

        // A dashboard read flushes the queue. Even a session without an event would affect attribution.
        Assert.Empty((await statistics.GetDashboardAsync(new())).Events);
        factory.Services.GetRequiredService<DatabaseManager>().Run(sqlite =>
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = "SELECT (SELECT COUNT(*) FROM SiteStatisticEvents) + (SELECT COUNT(*) FROM SiteStatisticSessions)";
            Assert.Equal(0L, command.ExecuteScalar());
        });

        (string Name, string? Flow)[] accepted =
        [
            ("onboarding_entry_viewed", "onboarding"),
            ("calculator_result_generated", "pheno"), ("rank_preview_failed", "bortz"),
            ("proof_file_rejected", "application"), ("payment_status_failed", "application"),
            ("challenge_signup_submitted", "challenge"), ("challenge_practice_checkin_started", "challenge"),
            ("challenge_scored_checkin_started", "challenge"), ("challenge_participant_state_failed", "challenge"),
            ("api_request_failed", null)
        ];
        await Post(view);
        foreach (var (name, flow) in accepted)
            await Post(name == "calculator_result_generated"
                ? calculator with { eventName = name, outcome = "succeeded", metadata = new { ageReductionBucket = "0_to_5" } }
                : view with { eventName = name, flow = flow ?? "site" });
        foreach (var code in new[] { "TypeError", "error" })
            await Post(error with { errorCode = code });
        var context = new DefaultHttpContext();
        context.Request.Headers["X-LWC-Stats-First-Touch"] = """{"firstSource":"invented","landingRoute":"/forged"}""";
        await statistics.RecordServerEventAsync("challenge_signup_succeeded", context, sessionId: "server");

        var dashboard = await statistics.GetDashboardAsync(new());
        var signup = Assert.Single(dashboard.Events, e => e.EventName == "challenge_signup_succeeded");
        Assert.NotEqual("invented", signup.FirstSource);
        Assert.NotEqual("/forged", signup.LandingRoute);
        Assert.Equal(new[] { "TypeError", "error" }.Order(),
            dashboard.Events.Where(e => e.EventName == "client_error_observed").Select(e => e.ErrorCode).Order());
        Assert.Equal("newsletter", Assert.Single(dashboard.Events, e => e.EventName == "site_page_viewed").FirstUtmSource);
        Assert.Equal(accepted.Select(e => e.Name).Append("site_page_viewed").Append("challenge_signup_succeeded").Order(),
            dashboard.Events.Where(e => e.EventName != "client_error_observed").Select(e => e.EventName).Order());
        Assert.Equal(1, dashboard.TrafficSummary.Outcomes.ChallengeSignups);

        await Post(calculator with { route = "/pheno-age?update=1" });
        await Post(calculator with { flow = "bortz", route = "/onboarding/bortz-age.html" });
        await Post(touched);
        await Post(touched with { eventName = "calculator_field_completed", outcome = "completed", metadata = new { completionSource = "initial" } });
        await Post(application with { route = "/onboarding/convergence.html" });
        var starts = (await statistics.GetDashboardAsync(new())).Events;
        Assert.Equal(2, starts.Count(e => e.EventName == "calculator_used"));
        Assert.Equal("glucose", Assert.Single(starts, e => e.EventName == "calculator_field_touched").Step);
        Assert.Equal("initial", Assert.Single(starts, e => e.EventName == "calculator_field_completed").Metadata["completionSource"]);
        Assert.Single(starts, e => e.EventName == "application_started");

        var board = factory.Services.GetRequiredService<AthleteDataService>().GetPublicLeaderboard();
        string[] paths = [board.Athletes.First().Row.AthletePath, board.FlagRoutes.Values.First().Path,
            "/league/crowd", "/event-board/event-board.html", ""];
        foreach (var path in paths)
            await Post(view with { route = path, landingRoute = path });
        Assert.Equal(paths.Length + 1, (await statistics.GetDashboardAsync(new())).Events.Count(e => e.EventName == "site_page_viewed"));
    }

    [Fact]
    public async Task OnlyOperatorsCanReadIndividualEventsOrUseDesignerPreviews()
    {
        var clock = new ScheduledTimeProvider(DateTimeOffset.UtcNow);
        await using var factory = new TestWebApplicationFactory(b =>
            b.ConfigureTestServices(s => s.AddSingleton<TimeProvider>(clock)));
        using var client = factory.CreateClient(new()
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false, HandleCookies = true
        });
        var config = factory.Services.GetRequiredService<Website.Config>();
        config.CustomEventDesignerSecretHash = Website.Tools.SecretHashVerifier.CreateHash("test-operator");
        const string dashboard = "/api/site-statistics/dashboard";
        const string session = "/api/internal-tools/session";
        using var recorded = await client.PostAsJsonAsync("/api/site-statistics/event", BrowserPageView("sample"));
        Assert.Equal(HttpStatusCode.NoContent, recorded.StatusCode);
        using var summary = await client.GetAsync(dashboard + "?includeEvents=true&limit=5000");
        Assert.True(summary.Headers.CacheControl?.NoStore);
        var data = await summary.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(data.GetProperty("canViewEvents").GetBoolean());
        Assert.Equal(1, data.GetProperty("trafficSummary").GetProperty("totals").GetProperty("events").GetInt32());
        foreach (var name in new[] { "events", "previousEvents", "eventsPage", "previousEventsPage" })
            Assert.False(data.TryGetProperty(name, out _));
        Assert.DoesNotContain("sessionHash", data.GetRawText());
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(dashboard + "/events")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/custom-event-preview/link")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/custom-event-preview/image", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/internal/custom-event-designer.html")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync(session, new { secret = "wrong" })).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsJsonAsync(session, new { secret = "test-operator" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(dashboard)).StatusCode);
        clock.Advance(TimeSpan.FromSeconds(5));
        using var login = await client.PostAsJsonAsync(session, new { secret = "test-operator" });
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        var cookie = Assert.Single(login.Headers.GetValues("Set-Cookie")).ToLowerInvariant();
        Assert.Contains("secure", cookie);
        Assert.Contains("httponly", cookie);
        Assert.Contains("samesite=strict", cookie);

        // A valid HTTPS session or a direct publishing secret must not unlock the onion site.
        using var onion = factory.CreateClient(new()
        {
            BaseAddress = new Uri("https://example.onion"), AllowAutoRedirect = false, HandleCookies = false
        });
        onion.DefaultRequestHeaders.Add("Cookie", login.Headers.GetValues("Set-Cookie").Single().Split(';')[0]);
        Assert.Equal(HttpStatusCode.OK, (await onion.GetAsync("/health")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await onion.GetAsync("/internal/site-statistics.html")).StatusCode);
        var onionSummary = await onion.GetFromJsonAsync<JsonElement>(dashboard + "?includeEvents=true");
        Assert.True(onionSummary.TryGetProperty("trafficSummary", out _));
        Assert.False(onionSummary.GetProperty("canSignIn").GetBoolean());
        Assert.False(onionSummary.GetProperty("canViewEvents").GetBoolean());
        Assert.False(onionSummary.TryGetProperty("events", out _));
        Assert.Equal(HttpStatusCode.Forbidden, (await onion.PostAsJsonAsync(session, new { secret = "test-operator" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await onion.DeleteAsync(session)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await onion.GetAsync(dashboard + "/EVENTS/")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await onion.GetAsync("/internal/custom-event-designer.html")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await onion.GetAsync("/api/custom-event-preview/link")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await onion.PostAsJsonAsync("/api/custom-event-preview/image", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await onion.PostAsJsonAsync("/api/custom-events", new { secret = "test-operator" })).StatusCode);

        client.DefaultRequestHeaders.Add("CF-IPCountry", "T1");
        var torSummary = await client.GetFromJsonAsync<JsonElement>(dashboard);
        Assert.False(torSummary.GetProperty("canSignIn").GetBoolean());
        Assert.False(torSummary.TryGetProperty("events", out _));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(session, new { secret = "test-operator" })).StatusCode);
        client.DefaultRequestHeaders.Remove("CF-IPCountry");
        using var full = await client.GetAsync(dashboard);
        Assert.True(full.Headers.CacheControl?.NoStore);
        var details = await full.Content.ReadFromJsonAsync<SiteStatisticsDashboardResponse>();
        Assert.Single(details!.Events);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(dashboard + "/events")).StatusCode);
        using var logout = await client.DeleteAsync(session);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(dashboard + "/events")).StatusCode);
        using var anotherTypo = await client.PostAsJsonAsync(session, new { secret = "wrong" });
        Assert.Equal(TimeSpan.FromSeconds(5), anotherTypo.Headers.RetryAfter?.Delta);
    }

    [Fact]
    public async Task DashboardEndpoint_ReturnsOnlyRedactedEvents()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateOperatorClient();

        // Exercise redaction of older records with fields the public endpoint now rejects.
        var statistics = factory.Services.GetRequiredService<SiteStatisticsService>();
        await statistics.RecordClientEventAsync(new SiteStatisticsEventRequest
        {
            EventName = "application_review_context_missing",
            SessionId = "browser-session",
            Flow = "application",
            Route = "/review?invoiceId=secret-invoice&token=secret-token",
            Component = "application_review",
            Outcome = "missing",
            Metadata = new Dictionary<string, JsonElement>
            {
                ["accountEmail"] = JsonSerializer.SerializeToElement("applicant@example.test"),
                ["paymentState"] = JsonSerializer.SerializeToElement("failed")
            }
        }, new DefaultHttpContext());

        var dashboard = await client.GetFromJsonAsync<SiteStatisticsDashboardResponse>("/api/site-statistics/dashboard?range=30d");
        Assert.NotNull(dashboard);
        var json = JsonSerializer.Serialize(dashboard);

        Assert.Contains("application_review_context_missing", json);
        Assert.DoesNotContain("browser-session", json);
        Assert.DoesNotContain("secret-invoice", json);
        Assert.DoesNotContain("secret-token", json);
        Assert.DoesNotContain("applicant@example.test", json);
        Assert.Contains("paymentState", json);
    }

    [Fact]
    public async Task GetDashboardAsync_TrafficSummaryAggregatesBeyondRawEventLimit()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "LongevityWorldCup.Tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        await using var cleanup = new TempDatabaseCleanup(dbPath);
        using var database = new DatabaseManager(dbPath: dbPath);
        var service = new SiteStatisticsService(database, NullLogger<SiteStatisticsService>.Instance);

        await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "7d" });
        var current = DateTimeOffset.UtcNow.AddMinutes(-5);
        InsertDashboardEvents(
            database,
            current,
            count: 5005,
            eventName: "site_page_viewed",
            flow: "site",
            route: "/",
            source: "direct",
            device: "desktop",
            browser: "Chrome",
            sessionPrefix: "S-BULK-DIRECT");
        InsertDashboardEvents(
            database,
            current,
            count: 1,
            eventName: "site_page_viewed",
            flow: "site",
            route: "/leaderboard",
            source: "search",
            referrerDomain: "www.google.com",
            device: "mobile",
            browser: "Firefox",
            sessionPrefix: "S-BULK-SEARCH");
        InsertDashboardEvent(
            database,
            DateTimeOffset.UtcNow.AddDays(-8),
            "S-PREVIOUS-TRAFFIC",
            "site_page_viewed",
            "site",
            route: "/previous");

        var dashboard = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "7d", Limit = 1 });

        Assert.Single(dashboard.Events);
        Assert.True(dashboard.EventsPage.HasMore);
        Assert.NotNull(dashboard.EventsPage.NextCursor);
        Assert.False(dashboard.PreviousEventsPage.HasMore);
        Assert.Equal(5006, dashboard.TrafficSummary.Totals.Events);
        Assert.Equal(5006, dashboard.TrafficSummary.Totals.PageViews);
        Assert.Equal(5006, dashboard.TrafficSummary.Totals.Sessions);
        Assert.Equal(1, dashboard.TrafficSummary.PreviousTotals.Events);
        Assert.Equal(1, dashboard.TrafficSummary.PreviousTotals.PageViews);
        Assert.Equal(1, dashboard.TrafficSummary.PreviousTotals.Sessions);
        Assert.Equal(5006, dashboard.TrafficSummary.Daily.Sum(point => point.Events));
        Assert.Contains(dashboard.TrafficSummary.TopPages, page => page.Route == "/" && page.PageViews == 5005 && page.Sessions == 5005);
        Assert.Contains(dashboard.TrafficSummary.Sources, row => row.Label == "direct" && row.Events == 5005 && row.PageViews == 5005);
        Assert.Contains(dashboard.TrafficSummary.Sources, row => row.Label == "search" && row.Events == 1 && row.PageViews == 1);
        Assert.Contains(dashboard.TrafficSummary.Referrers, row => row.Label == "www.google.com" && row.Events == 1);
        Assert.Contains(dashboard.TrafficSummary.Devices, row => row.Label == "desktop" && row.Events == 5005);
        Assert.Contains(dashboard.TrafficSummary.Devices, row => row.Label == "mobile" && row.Events == 1);
        Assert.Contains(dashboard.TrafficSummary.Browsers, row => row.Label == "Chrome" && row.Events == 5005);
        Assert.Contains(dashboard.TrafficSummary.Browsers, row => row.Label == "Firefox" && row.Events == 1);

        var searchOnly = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "7d", Source = "search", Limit = 1 });

        Assert.Single(searchOnly.Events);
        Assert.Equal(1, searchOnly.TrafficSummary.Totals.Events);
        Assert.Equal(1, searchOnly.TrafficSummary.Totals.PageViews);
        var page = Assert.Single(searchOnly.TrafficSummary.TopPages);
        Assert.Equal("/leaderboard", page.Route);
        var source = Assert.Single(searchOnly.TrafficSummary.Sources);
        Assert.Equal("search", source.Label);
        var referrer = Assert.Single(searchOnly.TrafficSummary.Referrers);
        Assert.Equal("www.google.com", referrer.Label);

        var stableTo = DateTimeOffset.Parse(dashboard.Filters.ToUtc, CultureInfo.InvariantCulture);
        InsertDashboardEvent(
            database,
            stableTo.AddMilliseconds(1),
            "S-AFTER-SNAPSHOT",
            "site_page_viewed",
            "site",
            route: "/after-snapshot");

        var continuation = await service.GetDashboardEventsPageAsync(new SiteStatisticsDashboardEventsPageQuery
        {
            FromUtc = DateTimeOffset.Parse(dashboard.Filters.FromUtc, CultureInfo.InvariantCulture),
            ToUtc = stableTo,
            Flow = dashboard.Filters.Flow,
            Device = dashboard.Filters.Device,
            Source = dashboard.Filters.Source,
            Limit = 5000,
            Cursor = dashboard.EventsPage.NextCursor
        });
        Assert.Equal(5000, continuation.Events.Count);
        Assert.True(continuation.Page.HasMore);
        Assert.NotNull(continuation.Page.NextCursor);

        var finalPage = await service.GetDashboardEventsPageAsync(new SiteStatisticsDashboardEventsPageQuery
        {
            FromUtc = DateTimeOffset.Parse(dashboard.Filters.FromUtc, CultureInfo.InvariantCulture),
            ToUtc = stableTo,
            Flow = dashboard.Filters.Flow,
            Device = dashboard.Filters.Device,
            Source = dashboard.Filters.Source,
            Limit = 5000,
            Cursor = continuation.Page.NextCursor
        });
        Assert.Equal(5, finalPage.Events.Count);
        Assert.False(finalPage.Page.HasMore);
        Assert.Null(finalPage.Page.NextCursor);
        var completeWindow = dashboard.Events.Concat(continuation.Events).Concat(finalPage.Events).ToList();
        Assert.Equal(5006, completeWindow.Count);
        Assert.Equal(5006, completeWindow.Select(ev => ev.SessionHash).Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(completeWindow, ev => ev.SessionHash == "S-AFTER-SNAPSHOT");

        await Assert.ThrowsAsync<ArgumentException>(() => service.GetDashboardEventsPageAsync(new SiteStatisticsDashboardEventsPageQuery
        {
            FromUtc = DateTimeOffset.Parse(dashboard.Filters.FromUtc, CultureInfo.InvariantCulture),
            ToUtc = stableTo,
            Flow = dashboard.Filters.Flow,
            Device = dashboard.Filters.Device,
            Source = "search",
            Limit = 5000,
            Cursor = dashboard.EventsPage.NextCursor
        }));
    }

    [Fact]
    public async Task DashboardEventsEndpoint_PagesStableWindowsAndRejectsInvalidRequests()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateOperatorClient();
        foreach (var sessionId in new[] { "endpoint-page-a", "endpoint-page-b" })
        {
            using var response = await client.PostAsJsonAsync("/api/site-statistics/event", BrowserPageView(sessionId));
            response.EnsureSuccessStatusCode();
        }

        var dashboard = await client.GetFromJsonAsync<SiteStatisticsDashboardResponse>(
            "/api/site-statistics/dashboard?range=7d&limit=1");
        Assert.NotNull(dashboard);
        Assert.True(dashboard.EventsPage.HasMore);
        Assert.NotNull(dashboard.EventsPage.NextCursor);

        var continuationUrl =
            $"/api/site-statistics/dashboard/events?fromUtc={Uri.EscapeDataString(dashboard.Filters.FromUtc)}" +
            $"&toUtc={Uri.EscapeDataString(dashboard.Filters.ToUtc)}" +
            $"&flow={Uri.EscapeDataString(dashboard.Filters.Flow ?? "all")}" +
            $"&device={Uri.EscapeDataString(dashboard.Filters.Device ?? "all")}" +
            $"&source={Uri.EscapeDataString(dashboard.Filters.Source ?? "all")}" +
            $"&limit=1&cursor={Uri.EscapeDataString(dashboard.EventsPage.NextCursor)}";
        var continuation = await client.GetFromJsonAsync<SiteStatisticsDashboardEventsPageResponse>(continuationUrl);
        Assert.NotNull(continuation);
        Assert.Single(continuation.Events);
        Assert.False(continuation.Page.HasMore);

        var now = DateTimeOffset.UtcNow;

        using var missingWindow = await client.GetAsync("/api/site-statistics/dashboard/events?cursor=invalid");
        Assert.Equal(HttpStatusCode.BadRequest, missingWindow.StatusCode);

        var invalidCursorUrl = $"/api/site-statistics/dashboard/events?fromUtc={Uri.EscapeDataString(now.AddDays(-1).ToString("O"))}&toUtc={Uri.EscapeDataString(now.ToString("O"))}&cursor=invalid";
        using var invalidCursor = await client.GetAsync(invalidCursorUrl);
        Assert.Equal(HttpStatusCode.BadRequest, invalidCursor.StatusCode);
    }

    [Fact]
    public async Task GetDashboardAsync_AllTimeRangeIncludesHistoricalEventsWithoutPreviousWindow()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "LongevityWorldCup.Tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        await using var cleanup = new TempDatabaseCleanup(dbPath);
        using var database = new DatabaseManager(dbPath: dbPath);
        var service = new SiteStatisticsService(database, NullLogger<SiteStatisticsService>.Instance);

        await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "30d" });
        InsertDashboardEvent(database, DateTimeOffset.UtcNow.AddDays(-120), "S-OLD", "site_page_viewed", "site", route: "/old");
        InsertDashboardEvent(database, DateTimeOffset.UtcNow.AddDays(-1), "S-RECENT", "site_page_viewed", "site", route: "/recent");

        var recent = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "30d", Limit = 10 });
        var allTime = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "alltime", Limit = 10 });

        Assert.Single(recent.Events);
        Assert.Equal(1, recent.TrafficSummary.Totals.Events);
        Assert.Equal(2, allTime.Events.Count);
        Assert.Equal(2, allTime.TrafficSummary.Totals.Events);
        Assert.Empty(allTime.PreviousEvents);
        Assert.Equal(0, allTime.TrafficSummary.PreviousTotals.Events);
        Assert.Contains(allTime.TrafficSummary.TopPages, page => page.Route == "/old");
        Assert.Equal("alltime", allTime.Filters.Range);
        Assert.Equal(allTime.Filters.PreviousFromUtc, allTime.Filters.PreviousToUtc);
    }

    [Fact]
    public async Task GetDashboardAsync_TrafficSummarySeparatesCleanAndNoisyTraffic()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "LongevityWorldCup.Tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        await using var cleanup = new TempDatabaseCleanup(dbPath);
        using var database = new DatabaseManager(dbPath: dbPath);
        var service = new SiteStatisticsService(database, NullLogger<SiteStatisticsService>.Instance);

        await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "7d" });
        var current = DateTimeOffset.UtcNow.AddMinutes(-5);
        InsertDashboardEvents(
            database,
            current,
            count: 2,
            eventName: "site_page_viewed",
            flow: "site",
            route: "/",
            sessionPrefix: "S-CLEAN");
        InsertDashboardEvents(
            database,
            current,
            count: 30,
            eventName: "site_page_viewed",
            flow: "site",
            route: "/join",
            sessionPrefix: "S-NOISY",
            sharedSessionId: "S-NOISY-REFRESH");

        var dashboard = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "7d" });

        Assert.Equal(3, dashboard.TrafficSummary.Totals.Sessions);
        Assert.Equal(32, dashboard.TrafficSummary.Totals.PageViews);
        Assert.Equal(32, dashboard.TrafficSummary.Totals.Events);
        Assert.Equal(2, dashboard.TrafficSummary.CleanTotals.Sessions);
        Assert.Equal(2, dashboard.TrafficSummary.CleanTotals.PageViews);
        Assert.Equal(2, dashboard.TrafficSummary.CleanTotals.Events);
        Assert.Equal(3, dashboard.TrafficSummary.Quality.RawSessions);
        Assert.Equal(2, dashboard.TrafficSummary.Quality.CleanSessions);
        Assert.Equal(1, dashboard.TrafficSummary.Quality.NoisySessions);
        Assert.Equal(30, dashboard.TrafficSummary.Quality.TopSessionEvents);
        Assert.Equal(30d / 32d, dashboard.TrafficSummary.Quality.TopSessionShare, precision: 6);
        Assert.Equal(1, dashboard.TrafficSummary.Quality.RepeatedPageViewSessions);
        Assert.Equal(1, dashboard.TrafficSummary.Quality.PageViewDominantSessions);
        Assert.Equal(30, dashboard.TrafficSummary.Quality.NoisyPageViews);
        Assert.Equal(30d / 32d, dashboard.TrafficSummary.Quality.NoisyPageViewShare, precision: 6);
    }

    [Fact]
    public async Task GetDashboardAsync_DailyTrafficAggregatesSuccessActions()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "LongevityWorldCup.Tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        await using var cleanup = new TempDatabaseCleanup(dbPath);
        using var database = new DatabaseManager(dbPath: dbPath);
        var service = new SiteStatisticsService(database, NullLogger<SiteStatisticsService>.Instance);

        await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "7d" });
        var current = DateTimeOffset.UtcNow.AddMinutes(-5);
        InsertDashboardEvent(database, current, "S-SUCCESS-CALC", "calculator_result_generated", "pheno");
        InsertDashboardEvent(database, current, "S-SUCCESS-APPLICATION", "application_submit_succeeded", "application");
        InsertDashboardEvent(database, current, "S-SUCCESS-CHALLENGE", "challenge_signup_succeeded", "challenge");
        InsertDashboardEvent(database, current, "S-FAILED", "application_submit_failed", "application");
        InsertDashboardEvent(database, current, "S-VIEW", "site_page_viewed", "site", route: "/");

        var dashboard = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "7d", Limit = 1 });
        var point = Assert.Single(dashboard.TrafficSummary.Daily);

        Assert.Equal(5, point.Events);
        Assert.Equal(5, point.Sessions);
        Assert.Equal(3, point.SuccessActions);
        Assert.Equal(3, point.SuccessSessions);
    }

    [Fact]
    public async Task GetDashboardAsync_OutcomesSeparateSubmissionKindsAndDeduplicateSessionsAcrossDays()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "LongevityWorldCup.Tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        await using var cleanup = new TempDatabaseCleanup(dbPath);
        using var database = new DatabaseManager(dbPath: dbPath);
        var service = new SiteStatisticsService(database, NullLogger<SiteStatisticsService>.Instance);
        await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "7d" });
        var yesterday = new DateTimeOffset(DateTime.UtcNow.Date.AddDays(-1).AddHours(12), TimeSpan.Zero);

        InsertDashboardEvent(database, yesterday.AddDays(-1), "S-RETURNING", "calculator_result_generated", "pheno", source: "search");
        InsertDashboardEvent(database, yesterday, "S-RETURNING", "calculator_result_generated", "pheno", source: "search");
        InsertDashboardEvent(database, yesterday, "S-RETURNING", "application_submit_succeeded", "application", source: "search",
            metadataJson: """{"submissionKind":"full-application"}""");
        InsertDashboardEvent(database, yesterday, "S-UPLOAD", "application_submit_succeeded", "application",
            metadataJson: """{"submissionKind":"result-upload"}""");
        InsertDashboardEvent(database, yesterday, "S-EDIT", "application_submit_succeeded", "application",
            metadataJson: """{"submissionKind":"edit-request"}""");
        InsertDashboardEvent(database, yesterday, "S-UNKNOWN", "application_submit_succeeded", "application");
        InsertDashboardEvent(database, yesterday, "S-LEGACY", "application_submit_accepted", "application");
        InsertDashboardEvent(database, yesterday, "S-MALFORMED", "application_submit_succeeded", "application", metadataJson: "{invalid");
        InsertDashboardEvent(database, yesterday, "S-CHALLENGE", "challenge_signup_succeeded", "challenge");
        InsertDashboardEvent(database, yesterday, "S-FAILED", "application_submit_failed", "application");
        InsertDashboardEvent(database, yesterday, "S-VIEW", "site_page_viewed", "site", route: "/");
        InsertDashboardEvent(database, yesterday.AddDays(-10), "S-OLD", "calculator_result_generated", "pheno");

        var dashboard = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "7d", Limit = 1 });
        var outcomes = dashboard.TrafficSummary.Outcomes;
        Assert.Single(dashboard.Events);
        Assert.True(dashboard.EventsPage.HasMore);
        Assert.Equal(9, outcomes.Actions);
        Assert.Equal(7, outcomes.Sessions);
        Assert.Equal(8, dashboard.TrafficSummary.Daily.Sum(point => point.SuccessSessions));
        Assert.Equal(2, outcomes.CalculatorResults);
        Assert.Equal(1, outcomes.NewApplications);
        Assert.Equal(1, outcomes.ChallengeSignups);
        Assert.Equal(1, outcomes.ResultUploads);
        Assert.Equal(1, outcomes.ProfileEdits);
        Assert.Equal(3, outcomes.UnknownSubmissions);

        var filtered = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery
        {
            Range = "7d", Flow = "pheno", Device = "desktop", Source = "search", Limit = 1
        });
        Assert.Equal(2, filtered.TrafficSummary.Outcomes.Actions);
        Assert.Equal(1, filtered.TrafficSummary.Outcomes.Sessions);
        Assert.Equal(2, filtered.TrafficSummary.Outcomes.CalculatorResults);
        Assert.Equal(0, filtered.TrafficSummary.Outcomes.NewApplications);
        var noMatches = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "7d", Device = "mobile" });
        Assert.Equal(0, noMatches.TrafficSummary.Outcomes.Actions);
        Assert.Equal(0, noMatches.TrafficSummary.Outcomes.Sessions);
    }

    [Fact]
    public async Task GetDashboardAsync_ReturnsPreviousEquivalentPeriodForTrendDetection()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "LongevityWorldCup.Tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        await using var cleanup = new TempDatabaseCleanup(dbPath);
        using var database = new DatabaseManager(dbPath: dbPath);
        var service = new SiteStatisticsService(database, NullLogger<SiteStatisticsService>.Instance);

        await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "7d" });
        InsertDashboardEvent(database, DateTimeOffset.UtcNow.AddDays(-8), "S-PREV", "calculator_validation_failed", "pheno");

        var context = new DefaultHttpContext();
        await service.RecordClientEventAsync(new SiteStatisticsEventRequest
        {
            EventName = "calculator_started",
            SessionId = "current-session",
            Flow = "pheno",
            Route = "/pheno-age",
            Component = "calculator",
            Outcome = "started"
        }, context);

        var dashboard = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "7d" });

        Assert.Single(dashboard.Events);
        var previous = Assert.Single(dashboard.PreviousEvents);
        Assert.Equal("calculator_validation_failed", previous.EventName);
        Assert.Equal("S-PREV", previous.SessionHash);
        Assert.NotEqual(dashboard.Filters.FromUtc, dashboard.Filters.PreviousFromUtc);
        Assert.Equal(dashboard.Filters.FromUtc, dashboard.Filters.PreviousToUtc);
    }

    [Fact]
    public async Task Dashboard_ClassifiesSameDomainReferrersAsInternal()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "LongevityWorldCup.Tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        await using var cleanup = new TempDatabaseCleanup(dbPath);
        using var database = new DatabaseManager(dbPath: dbPath);
        var service = new SiteStatisticsService(database, NullLogger<SiteStatisticsService>.Instance);

        await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "7d" });
        InsertDashboardEvent(
            database,
            DateTimeOffset.UtcNow.AddMinutes(-5),
            "S-OLD",
            "site_page_viewed",
            "site",
            source: "referral",
            referrerDomain: "longevityworldcup.com");

        var context = new DefaultHttpContext();
        context.Request.Headers.Referer = "https://www.longevityworldcup.com/join";
        await service.RecordClientEventAsync(new SiteStatisticsEventRequest
        {
            EventName = "site_page_viewed",
            SessionId = "same-domain-referrer",
            Flow = "site",
            Route = "/pheno-age",
            Source = "referral",
            ReferrerDomain = "www.longevityworldcup.com"
        }, context);

        var dashboard = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "7d" });
        Assert.Equal(2, dashboard.Events.Count);
        Assert.All(dashboard.Events, ev => Assert.Equal("internal", ev.Source));

        var internalOnly = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "7d", Source = "internal" });
        Assert.Equal(2, internalOnly.Events.Count);

        var referralOnly = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "7d", Source = "referral" });
        Assert.Empty(referralOnly.Events);
    }

    [Fact]
    public async Task Dashboard_UsesSessionFirstTouchForAcquisitionSource()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "LongevityWorldCup.Tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        await using var cleanup = new TempDatabaseCleanup(dbPath);
        using var database = new DatabaseManager(dbPath: dbPath);
        var service = new SiteStatisticsService(database, NullLogger<SiteStatisticsService>.Instance);
        var context = new DefaultHttpContext();

        await service.RecordClientEventAsync(new SiteStatisticsEventRequest
        {
            EventName = "onboarding_entry_viewed",
            SessionId = "acquisition-session",
            Flow = "onboarding",
            Route = "/join?utm_source=google&utm_medium=cpc&utm_campaign=summer2026&campaign=summer-launch&token=private-token",
            ReferrerDomain = "www.google.com",
            Source = "search"
        }, context);

        await service.RecordClientEventAsync(new SiteStatisticsEventRequest
        {
            EventName = "calculator_started",
            SessionId = "acquisition-session",
            Flow = "pheno",
            Route = "/pheno-age",
            ReferrerDomain = "longevityworldcup.com",
            Source = "internal"
        }, context);

        var dashboard = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "30d" });
        Assert.Equal(2, dashboard.Events.Count);
        Assert.All(dashboard.Events, ev =>
        {
            Assert.Equal("search", ev.FirstSource);
            Assert.Equal("www.google.com", ev.FirstReferrerDomain);
            Assert.Equal("google", ev.FirstUtmSource);
            Assert.Equal("cpc", ev.FirstUtmMedium);
            Assert.Equal("summer2026", ev.FirstUtmCampaign);
            Assert.Equal("summer-launch", ev.FirstCampaign);
            Assert.Equal("/join?utm_source=redacted&utm_medium=redacted&utm_campaign=redacted&campaign=redacted", ev.LandingRoute);
        });

        var internalEvent = Assert.Single(dashboard.Events, ev => ev.EventName == "calculator_started");
        Assert.Equal("internal", internalEvent.Source);
        Assert.Equal("search", internalEvent.FirstSource);

        var searchOnly = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "30d", Source = "search" });
        Assert.Equal(2, searchOnly.Events.Count);

        var internalOnly = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "30d", Source = "internal" });
        Assert.Empty(internalOnly.Events);

        // A legacy session may have a first referrer but no source label.
        database.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = "UPDATE SiteStatisticSessions SET FirstSource = NULL";
            cmd.ExecuteNonQuery();
        });
        var legacy = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "30d", Source = "search" });
        Assert.Equal(2, legacy.Events.Count);
        Assert.Equal("search", Assert.Single(legacy.TrafficSummary.Sources).Label);

        var json = JsonSerializer.Serialize(dashboard);
        Assert.DoesNotContain("private-token", json);
    }

    [Fact]
    public async Task Dashboard_AllowsExplicitFirstTouchToCorrectServerFallback()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "LongevityWorldCup.Tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        await using var cleanup = new TempDatabaseCleanup(dbPath);
        using var database = new DatabaseManager(dbPath: dbPath);
        var service = new SiteStatisticsService(database, NullLogger<SiteStatisticsService>.Instance);
        var serverContext = new DefaultHttpContext();
        serverContext.Request.Headers["X-LWC-Stats-Session"] = "race-session";
        serverContext.Request.Headers.Referer = "https://www.longevityworldcup.com/join";
        serverContext.Request.Path = "/api/application/application";

        await service.RecordServerEventAsync(
            "application_submit_accepted",
            serverContext,
            flow: "application",
            route: "/api/application/application",
            component: "application",
            outcome: "accepted");

        await service.RecordClientEventAsync(new SiteStatisticsEventRequest
        {
            EventName = "site_page_viewed",
            SessionId = "race-session",
            Flow = "onboarding",
            Route = "/join?utm_source=google&utm_medium=cpc&utm_campaign=summer2026&campaign=summer-launch",
            ReferrerDomain = "www.google.com",
            Source = "search",
            LandingRoute = "/join?utm_source=google&utm_medium=cpc&utm_campaign=summer2026&campaign=summer-launch",
            FirstReferrerDomain = "www.google.com",
            FirstSource = "search",
            FirstCampaign = "summer-launch",
            FirstUtmSource = "google",
            FirstUtmMedium = "cpc",
            FirstUtmCampaign = "summer2026"
        }, new DefaultHttpContext());

        var dashboard = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "30d" });
        Assert.Equal(2, dashboard.Events.Count);
        Assert.All(dashboard.Events, ev =>
        {
            Assert.Equal("search", ev.FirstSource);
            Assert.Equal("www.google.com", ev.FirstReferrerDomain);
            Assert.Equal("google", ev.FirstUtmSource);
            Assert.Equal("cpc", ev.FirstUtmMedium);
            Assert.Equal("summer2026", ev.FirstUtmCampaign);
            Assert.Equal("summer-launch", ev.FirstCampaign);
            Assert.Equal("/join?utm_source=redacted&utm_medium=redacted&utm_campaign=redacted&campaign=redacted", ev.LandingRoute);
        });

        var serverEvent = Assert.Single(dashboard.Events, ev => ev.EventName == "application_submit_accepted");
        Assert.Equal("internal", serverEvent.Source);
        Assert.Equal("search", serverEvent.FirstSource);

        var searchOnly = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "30d", Source = "search" });
        Assert.Equal(2, searchOnly.Events.Count);

        var internalOnly = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "30d", Source = "internal" });
        Assert.Empty(internalOnly.Events);
    }

    [Fact]
    public async Task Dashboard_AllowsExplicitDirectFirstTouchToClearServerReferrerFallback()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "LongevityWorldCup.Tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        await using var cleanup = new TempDatabaseCleanup(dbPath);
        using var database = new DatabaseManager(dbPath: dbPath);
        var service = new SiteStatisticsService(database, NullLogger<SiteStatisticsService>.Instance);
        var serverContext = new DefaultHttpContext();
        serverContext.Request.Headers["X-LWC-Stats-Session"] = "direct-race-session";
        serverContext.Request.Headers.Referer = "https://www.longevityworldcup.com/join";
        serverContext.Request.Path = "/api/application/application";

        await service.RecordServerEventAsync(
            "application_submit_accepted",
            serverContext,
            flow: "application",
            route: "/api/application/application",
            component: "application",
            outcome: "accepted");

        await service.RecordClientEventAsync(new SiteStatisticsEventRequest
        {
            EventName = "site_page_viewed",
            SessionId = "direct-race-session",
            Flow = "onboarding",
            Route = "/join",
            Source = "direct",
            LandingRoute = "/join",
            FirstSource = "direct"
        }, new DefaultHttpContext());

        var dashboard = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "30d" });
        Assert.Equal(2, dashboard.Events.Count);
        Assert.All(dashboard.Events, ev =>
        {
            Assert.Equal("direct", ev.FirstSource);
            Assert.Null(ev.FirstReferrerDomain);
            Assert.Equal("/join", ev.LandingRoute);
        });

        var serverEvent = Assert.Single(dashboard.Events, ev => ev.EventName == "application_submit_accepted");
        Assert.Equal("internal", serverEvent.Source);
        Assert.Equal("direct", serverEvent.FirstSource);

        var directOnly = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "30d", Source = "direct" });
        Assert.Equal(2, directOnly.Events.Count);

        var internalOnly = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "30d", Source = "internal" });
        Assert.Empty(internalOnly.Events);
    }

    [Fact]
    public async Task Dashboard_ClassifiesCampaignTaggedDirectLandingAsCampaign()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "LongevityWorldCup.Tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        await using var cleanup = new TempDatabaseCleanup(dbPath);
        using var database = new DatabaseManager(dbPath: dbPath);
        var service = new SiteStatisticsService(database, NullLogger<SiteStatisticsService>.Instance);
        var context = new DefaultHttpContext();

        await service.RecordClientEventAsync(new SiteStatisticsEventRequest
        {
            EventName = "onboarding_entry_viewed",
            SessionId = "campaign-direct-session",
            Flow = "onboarding",
            Route = "/join?" + string.Concat(Enumerable.Repeat("filter=unused&", 100))
                + "utm_source=newsletter&utm_medium=email&utm_campaign=challenge_launch&UTM_SOURCE=ignored"
        }, context);

        var dashboard = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "30d" });
        var ev = Assert.Single(dashboard.Events);

        Assert.InRange(ev.Route!.Length, 1, 1024);
        Assert.EndsWith("=redacted", ev.Route);
        Assert.Equal(ev.Route, ev.LandingRoute);
        Assert.Equal("campaign", ev.FirstSource);
        Assert.Equal("newsletter", ev.FirstUtmSource);
        Assert.Equal("email", ev.FirstUtmMedium);
        Assert.Equal("challenge_launch", ev.FirstUtmCampaign);
        Assert.Equal("challenge_launch", ev.FirstCampaign);

        var campaignOnly = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "30d", Source = "campaign" });
        Assert.Single(campaignOnly.Events);
    }

    [Fact]
    public async Task Dashboard_ClassifiesGmailAppReferrerAsEmail()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "LongevityWorldCup.Tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        await using var cleanup = new TempDatabaseCleanup(dbPath);
        using var database = new DatabaseManager(dbPath: dbPath);
        var service = new SiteStatisticsService(database, NullLogger<SiteStatisticsService>.Instance);

        await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "7d" });
        InsertDashboardEvent(
            database,
            DateTimeOffset.UtcNow.AddMinutes(-5),
            "S-GMAIL-LEGACY",
            "site_page_viewed",
            "site",
            source: "search",
            referrerDomain: "com.google.android.gm");

        var context = new DefaultHttpContext();
        await service.RecordClientEventAsync(new SiteStatisticsEventRequest
        {
            EventName = "onboarding_entry_viewed",
            SessionId = "gmail-app-session",
            Flow = "onboarding",
            Route = "/join",
            Source = "search",
            ReferrerDomain = "com.google.android.gm"
        }, context);

        var dashboard = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "7d" });

        Assert.Equal(2, dashboard.Events.Count);
        Assert.All(dashboard.Events, ev => Assert.Equal("email", ev.Source));
        var recordedEvent = Assert.Single(dashboard.Events, ev => ev.EventName == "onboarding_entry_viewed");
        Assert.Equal("email", recordedEvent.FirstSource);
        Assert.Equal("com.google.android.gm", recordedEvent.FirstReferrerDomain);

        var emailOnly = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "7d", Source = "email" });
        Assert.Equal(2, emailOnly.Events.Count);

        var searchOnly = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "7d", Source = "search" });
        Assert.Empty(searchOnly.Events);
    }

    [Fact]
    public async Task RecordServerEventAsync_UsesStatsSessionHeaderToMatchClientSession()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "LongevityWorldCup.Tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        await using var cleanup = new TempDatabaseCleanup(dbPath);
        using var database = new DatabaseManager(dbPath: dbPath);
        var service = new SiteStatisticsService(database, NullLogger<SiteStatisticsService>.Instance);
        var context = new DefaultHttpContext();
        context.Request.Headers["X-LWC-Stats-Session"] = "browser-session";

        await service.RecordClientEventAsync(new SiteStatisticsEventRequest
        {
            EventName = "challenge_page_viewed",
            SessionId = "browser-session",
            Flow = "challenge",
            Route = "/longevitymaxxing",
            Component = "challenge",
            Outcome = "viewed"
        }, new DefaultHttpContext());

        await service.RecordServerEventAsync(
            "challenge_signup_succeeded",
            context,
            actorId: "participant-1",
            flow: "challenge",
            route: "/longevitymaxxing",
            component: "signup",
            step: "submit",
            outcome: "succeeded",
            sessionId: "challenge:participant-1");

        var dashboard = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "30d", Flow = "challenge" });

        Assert.Equal(2, dashboard.Events.Count);
        Assert.Single(dashboard.Events.Select(ev => ev.SessionHash).Distinct());
    }

    [Fact]
    public async Task RecordServerEventAsync_UsesExplicitSessionIdWithoutHttpContext()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "LongevityWorldCup.Tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        await using var cleanup = new TempDatabaseCleanup(dbPath);
        using var database = new DatabaseManager(dbPath: dbPath);
        var service = new SiteStatisticsService(database, NullLogger<SiteStatisticsService>.Instance);

        await service.RecordServerEventAsync(
            "challenge_signup_succeeded",
            actorId: "participant-1",
            flow: "challenge",
            route: "/longevitymaxxing",
            component: "signup",
            step: "submit",
            outcome: "succeeded",
            sessionId: "challenge:participant-1");
        await service.RecordServerEventAsync(
            "challenge_signup_succeeded",
            actorId: "participant-2",
            flow: "challenge",
            route: "/longevitymaxxing",
            component: "signup",
            step: "submit",
            outcome: "succeeded",
            sessionId: "challenge:participant-2");

        var dashboard = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "30d", Flow = "challenge" });

        Assert.Equal(2, dashboard.Events.Count);
        Assert.Equal(2, dashboard.Events.Select(ev => ev.SessionHash).Distinct().Count());
        Assert.Equal(2, dashboard.Events.Select(ev => ev.ActorHash).Distinct().Count());
    }

    [Theory]
    [InlineData(
        "/pheno-age?Year=1980&Month=5&Day=20&Date=2026-06-01&AlbGL=44&CreatUmolL=80&GluMmolL=5.2",
        "/pheno-age",
        "prefilled")]
    [InlineData(
        "/pheno-age?update=1&Year=1980&Month=5&Day=20&AlbGL=44",
        "/pheno-age",
        "update")]
    [InlineData(
        "/bortz-age?discount=MIGHTYKLAUS&Year=1980&Wbc1000cellsuL=6.5",
        "/bortz-age",
        "discount")]
    [InlineData(
        "/bortz-age?fake=false&update=1&Year=1980&Wbc1000cellsuL=6.5&FAKE=1",
        "/bortz-age",
        "fake")]
    [InlineData(
        "/onboarding/pheno-age.html?freepass=perfect&Year=1980&AlbGL=44",
        "/pheno-age",
        "discount")]
    public async Task Dashboard_CanonicalizesBioageCalculatorRoutesAndStoresEntryMode(
        string route,
        string expectedRoute,
        string expectedEntryMode)
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "LongevityWorldCup.Tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        await using var cleanup = new TempDatabaseCleanup(dbPath);
        using var database = new DatabaseManager(dbPath: dbPath);
        var service = new SiteStatisticsService(database, NullLogger<SiteStatisticsService>.Instance);
        var context = new DefaultHttpContext();

        await service.RecordClientEventAsync(new SiteStatisticsEventRequest
        {
            EventName = "calculator_started",
            SessionId = Guid.NewGuid().ToString("N"),
            Flow = expectedRoute.Contains("bortz", StringComparison.OrdinalIgnoreCase) ? "bortz" : "pheno",
            Route = route,
            Component = "calculator"
        }, context);

        var dashboard = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "30d" });
        var ev = Assert.Single(dashboard.Events);

        Assert.Equal(expectedRoute, ev.Route);
        Assert.Equal(expectedRoute, ev.LandingRoute);
        Assert.Single(ev.Metadata);
        Assert.Equal(expectedEntryMode, ev.Metadata["entryMode"]);
    }

    [Fact]
    public async Task Dashboard_CanonicalizesLegacyRedactedBioageRoutesOnRead()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), "LongevityWorldCup.Tests", $"{Guid.NewGuid():N}.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        await using var cleanup = new TempDatabaseCleanup(dbPath);
        using var database = new DatabaseManager(dbPath: dbPath);
        var service = new SiteStatisticsService(database, NullLogger<SiteStatisticsService>.Instance);

        await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "7d" });
        InsertDashboardEvent(
            database,
            DateTimeOffset.UtcNow.AddMinutes(-5),
            "1",
            "calculator_started",
            "pheno",
            route: "/pheno-age?update=redacted&Year=redacted&Month=redacted&Day=redacted&AlbGL=redacted&CreatUmolL=redacted");

        // The two legacy URLs belong to one visit. Its old identifier "1" must
        // stay distinct from the first row in the session table.
        var seen = DateTimeOffset.UtcNow.AddMinutes(-4);
        InsertDashboardEvent(database, seen, "1", "site_page_viewed", "pheno", route: "/onboarding/pheno-age.html?Year=redacted");
        InsertDashboardEvent(database, seen, "1", "site_page_viewed", "pheno", route: "/pheno-age");
        await service.RecordClientEventAsync(new SiteStatisticsEventRequest
        {
            EventName = "site_page_viewed",
            SessionId = "new-visit",
            Flow = "pheno",
            Route = "/pheno-age"
        }, new DefaultHttpContext());

        var dashboard = await service.GetDashboardAsync(new SiteStatisticsDashboardQuery { Range = "7d" });
        var ev = Assert.Single(dashboard.Events, e => e.EventName == "calculator_started");
        var page = Assert.Single(dashboard.TrafficSummary.TopPages);
        Assert.Equal("/pheno-age", page.Route);
        Assert.Equal(3, page.PageViews);
        Assert.Equal(2, page.Sessions);
        Assert.Equal(2, dashboard.TrafficSummary.Totals.Sessions);
        var json = JsonSerializer.Serialize(dashboard);

        Assert.Equal("/pheno-age", ev.Route);
        Assert.Equal("update", ev.Metadata["entryMode"]);
        Assert.DoesNotContain("update=redacted", json);
        Assert.DoesNotContain("Year=redacted", json);
        Assert.DoesNotContain("AlbGL=redacted", json);
    }

    private static void InsertDashboardEvent(
        DatabaseManager database,
        DateTimeOffset occurredAtUtc,
        string sessionHash,
        string eventName,
        string flow,
        string source = "direct",
        string? referrerDomain = null,
        string route = "/pheno-age",
        string? metadataJson = null)
    {
        database.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText =
                """
                INSERT INTO SiteStatisticEvents
                (Id, OccurredAtUtc, SessionHash, EventName, Flow, Route, Component, Step, Outcome,
                 ErrorCode, DurationMs, DeviceClass, BrowserFamily, ReferrerDomain, Source, MetadataJson)
                VALUES
                (@id, @occurred, @session, @eventName, @flow, @route, @component, @step, @outcome,
                 NULL, NULL, @device, @browser, @referrer, @source, @metadata);
                """;
            cmd.Parameters.AddWithValue("@id", Guid.NewGuid().ToString("N"));
            cmd.Parameters.AddWithValue("@occurred", occurredAtUtc.ToString("O"));
            cmd.Parameters.AddWithValue("@session", sessionHash);
            cmd.Parameters.AddWithValue("@eventName", eventName);
            cmd.Parameters.AddWithValue("@flow", flow);
            cmd.Parameters.AddWithValue("@route", route);
            cmd.Parameters.AddWithValue("@component", "calculator");
            cmd.Parameters.AddWithValue("@step", "glucose");
            cmd.Parameters.AddWithValue("@outcome", "failed");
            cmd.Parameters.AddWithValue("@device", "desktop");
            cmd.Parameters.AddWithValue("@browser", "Chrome");
            cmd.Parameters.AddWithValue("@source", source);
            cmd.Parameters.AddWithValue("@referrer", referrerDomain ?? (object)DBNull.Value);
            cmd.Parameters.AddWithValue("@metadata", metadataJson ?? (object)DBNull.Value);
            cmd.ExecuteNonQuery();
        });
    }

    private static void InsertDashboardEvents(
        DatabaseManager database,
        DateTimeOffset occurredAtUtc,
        int count,
        string eventName,
        string flow,
        string route,
        string source = "direct",
        string? referrerDomain = null,
        string device = "desktop",
        string browser = "Chrome",
        string sessionPrefix = "S-BULK",
        string? sharedSessionId = null)
    {
        database.Run(sqlite =>
        {
            using var tx = sqlite.BeginTransaction();
            using var cmd = sqlite.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText =
                """
                INSERT INTO SiteStatisticEvents
                (Id, OccurredAtUtc, SessionHash, EventName, Flow, Route, Component, Step, Outcome,
                 ErrorCode, DurationMs, DeviceClass, BrowserFamily, ReferrerDomain, Source, MetadataJson)
                VALUES
                (@id, @occurred, @session, @eventName, @flow, @route, @component, @step, @outcome,
                 NULL, NULL, @device, @browser, @referrer, @source, NULL);
                """;
            var id = cmd.Parameters.Add("@id", SqliteType.Text);
            var occurred = cmd.Parameters.Add("@occurred", SqliteType.Text);
            var session = cmd.Parameters.Add("@session", SqliteType.Text);
            var eventNameParam = cmd.Parameters.Add("@eventName", SqliteType.Text);
            var flowParam = cmd.Parameters.Add("@flow", SqliteType.Text);
            var routeParam = cmd.Parameters.Add("@route", SqliteType.Text);
            var component = cmd.Parameters.Add("@component", SqliteType.Text);
            var step = cmd.Parameters.Add("@step", SqliteType.Text);
            var outcome = cmd.Parameters.Add("@outcome", SqliteType.Text);
            var deviceParam = cmd.Parameters.Add("@device", SqliteType.Text);
            var browserParam = cmd.Parameters.Add("@browser", SqliteType.Text);
            var referrer = cmd.Parameters.Add("@referrer", SqliteType.Text);
            var sourceParam = cmd.Parameters.Add("@source", SqliteType.Text);

            eventNameParam.Value = eventName;
            flowParam.Value = flow;
            routeParam.Value = route;
            component.Value = "site";
            step.Value = "view";
            outcome.Value = "viewed";
            deviceParam.Value = device;
            browserParam.Value = browser;
            referrer.Value = referrerDomain ?? (object)DBNull.Value;
            sourceParam.Value = source;

            for (var i = 0; i < count; i++)
            {
                id.Value = Guid.NewGuid().ToString("N");
                occurred.Value = occurredAtUtc.AddMilliseconds(i).ToString("O");
                session.Value = sharedSessionId ?? $"{sessionPrefix}-{i}";
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
        });
    }

    private sealed class TempDatabaseCleanup(string path) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            try
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                {
                    foreach (var file in Directory.GetFiles(dir, Path.GetFileName(path) + "*"))
                    {
                        File.Delete(file);
                    }
                }
            }
            catch
            {
            }

            return ValueTask.CompletedTask;
        }
    }
}
