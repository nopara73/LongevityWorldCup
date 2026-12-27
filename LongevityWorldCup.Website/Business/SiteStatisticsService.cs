using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Hosting;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

public sealed partial class SiteStatisticsService : IHostedService
{
    private const string StatsSessionHeaderName = "X-LWC-Stats-Session";
    private const int MaxEventNameLength = 96;
    private const int MaxSessionIdLength = 256;
    private const int MaxTextLength = 160;
    private const int MaxCampaignTextLength = 96;
    private const int MaxMetadataJsonLength = 4096;
    private const int DefaultDashboardLimit = 2500;
    private const int MaxDashboardLimit = 5000;
    private const int MaxQueuedEvents = 2000;
    private const int FlushBatchSize = 250;
    private const string PageViewEventNamesSql = "'site_page_viewed','onboarding_entry_viewed','onboarding_page_viewed','challenge_page_viewed'";
    private const string SuccessActionEventNamesSql = "'calculator_result_generated','application_submit_succeeded','application_submit_accepted','challenge_signup_succeeded'";
    private const string EffectiveReferrerSql = "CASE WHEN s.SessionHash IS NULL THEN e.ReferrerDomain ELSE s.FirstReferrerDomain END";
    private const string EffectiveSourceSql = "stats_source(coalesce(s.FirstSource, e.Source), " + EffectiveReferrerSql + ", s.FirstUtmSource)";
    private const string EffectiveAiProviderSql = "stats_ai_provider(" + EffectiveReferrerSql + ", s.FirstUtmSource)";
    private const string SourceFilterSql =
        "(@source = '' OR @source = CASE WHEN substr(@source, 1, 3) = 'ai:' " +
        "THEN 'ai:' || " + EffectiveAiProviderSql + " ELSE " + EffectiveSourceSql + " END)";
    private static readonly TimeSpan FlushInterval = TimeSpan.FromSeconds(1);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan DefaultDashboardRange = TimeSpan.FromDays(30);
    private static readonly DateTimeOffset AllTimeDashboardStartUtc = DateTimeOffset.UnixEpoch;
    private static readonly HashSet<string> InternalReferrerDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "longevityworldcup.com",
        "www.longevityworldcup.com"
    };
    private static readonly string[] SensitiveQueryKeys =
    [
        "token", "confirm", "stop", "accessToken", "stopToken", "invoiceId", "checkoutLink",
        "email", "accountEmail", "name", "displayName"
    ];
    private static readonly HashSet<string> BioageCalculatorPaths = new(StringComparer.OrdinalIgnoreCase)
    {
        "/pheno-age",
        "/bortz-age",
        "/onboarding/pheno-age.html",
        "/onboarding/bortz-age.html"
    };
    private static readonly HashSet<string> BioagePrefillQueryKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "Year", "Month", "Day", "Date",
        "AlbGL", "AlpUL", "CreatUmolL", "CrpMgL", "GluMmolL", "LymPc", "McvFL", "RdwPc",
        "Wbc1000cellsuL", "NeutrophilPc", "MonocytePc", "Rbc10e12L", "MchPg", "AltUL", "GgtUL",
        "UreaMmolL", "CystatinCMgL", "Hba1cMmolMol", "CholesterolMmolL", "ApoA1GL", "ShbgNmolL",
        "VitaminDNmolL"
    };
    private static readonly HashSet<string> SensitiveMetadataKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "email", "accountEmail", "name", "displayName", "accessToken", "stopToken", "token",
        "confirm", "stop", "invoiceId", "checkoutLink", "proof", "proofUrl", "proofFile",
        "proofThumbnail", "biomarkers", "biomarkerData", "dateOfBirth", "dob", "note",
        "privateNote", "rawValue", "value", "paymentId"
    };

    private readonly DatabaseManager _database;
    private readonly ILogger<SiteStatisticsService> _logger;
    private readonly ConcurrentQueue<QueuedSiteStatisticEvent> _queuedEvents = new();
    private readonly SemaphoreSlim _dashboardGate = new(1, 1);
    private readonly SemaphoreSlim _flushGate = new(1, 1);
    // Only the flush gate's owner accesses this batch. Keep it until SQLite commits.
    private readonly List<QueuedSiteStatisticEvent> _pendingWrite = new();
    private CancellationTokenSource? _backgroundCts;
    private Task? _backgroundTask;
    private int _queuedEventCount;
    private bool _initialized;

    public SiteStatisticsService(DatabaseManager database, ILogger<SiteStatisticsService> logger)
    {
        _database = database;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _backgroundCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _backgroundTask = Task.Run(() => FlushLoopAsync(_backgroundCts.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _backgroundCts?.Cancel();

        if (_backgroundTask is not null)
            await Task.WhenAny(_backgroundTask, Task.Delay(TimeSpan.FromSeconds(2), cancellationToken)).ConfigureAwait(false);

        try
        {
            await FlushQueuedEventsAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _logger.LogDebug("Site statistics flush reached the shutdown deadline.");
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Site statistics queued events were dropped during shutdown.");
        }
    }

    public Task RecordClientEventAsync(SiteStatisticsEventRequest? request, HttpContext context, CancellationToken ct = default)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.EventName)
            || SafeToken(request.EventName, MaxEventNameLength)?.ToLowerInvariant() is "application_submit_succeeded" or "application_submit_accepted")
            return Task.CompletedTask;

        return RecordEventAsync(request, context, actorId: null, ct);
    }

    public Task RecordServerEventAsync(
        string eventName,
        HttpContext? context = null,
        string? actorId = null,
        string? flow = null,
        string? route = null,
        string? component = null,
        string? step = null,
        string? outcome = null,
        string? errorCode = null,
        long? durationMs = null,
        string? sessionId = null,
        IReadOnlyDictionary<string, object?>? metadata = null,
        CancellationToken ct = default)
    {
        var request = new SiteStatisticsEventRequest
        {
            EventName = eventName,
            SessionId = RequestStatsSessionId(context) ?? SafeSessionId(sessionId),
            Flow = flow,
            Route = route,
            Component = component,
            Step = step,
            Outcome = outcome,
            ErrorCode = errorCode,
            DurationMs = durationMs,
            Metadata = metadata is null
                ? null
                : metadata.ToDictionary(kvp => kvp.Key, kvp => JsonSerializer.SerializeToElement(kvp.Value, JsonOptions), StringComparer.OrdinalIgnoreCase)
        };

        // Carry the same minimal first touch when a beacon is blocked, late, or lost.
        // This header is attribution evidence only; it never supplies the server event name/outcome.
        var touchHeader = context?.Request.Headers["X-LWC-Stats-First-Touch"].FirstOrDefault();
        if (touchHeader is { Length: > 0 and <= 8000 })
        {
            try
            {
                var touch = JsonSerializer.Deserialize<SiteStatisticsEventRequest>(Uri.UnescapeDataString(touchHeader), JsonOptions);
                if (touch is not null)
                {
                    request.LandingRoute = touch.LandingRoute;
                    request.FirstReferrerDomain = touch.FirstReferrerDomain;
                    request.FirstSource = touch.FirstSource;
                    request.FirstCampaign = touch.FirstCampaign;
                    request.FirstUtmSource = touch.FirstUtmSource;
                    request.FirstUtmMedium = touch.FirstUtmMedium;
                    request.FirstUtmCampaign = touch.FirstUtmCampaign;
                    request.FirstUtmTerm = touch.FirstUtmTerm;
                    request.FirstUtmContent = touch.FirstUtmContent;
                }
            }
            catch (Exception ex) when (ex is JsonException or UriFormatException) { }
        }

        return RecordEventAsync(request, context, actorId, ct);
    }

    public Task<SiteStatisticsDashboardResponse> GetDashboardAsync(SiteStatisticsDashboardQuery query, CancellationToken ct = default)
        => ReadDashboardAsync(sqlite =>
        {
            var now = DateTimeOffset.UtcNow;
            var from = ResolveFrom(query.Range, now);
            var previousFrom = IsAllTimeRange(query.Range) ? from : from - (now - from);
            var limit = Math.Clamp(query.Limit ?? DefaultDashboardLimit, 1, MaxDashboardLimit);

            var events = ReadDashboardEvents(sqlite, from, now, query, limit);
            var previousEvents = ReadDashboardEvents(sqlite, previousFrom, from, query, limit);
            var previousTotals = ReadTrafficTotals(sqlite, previousFrom, from, query);
            PrepareTrafficWindow(sqlite, from, now, query);
            var trafficSummary = ReadTrafficSummary(sqlite, previousTotals);
            var aiReferrals = ReadAiReferrals(sqlite, from, now);

            var filters = new SiteStatisticsDashboardFilters(
                Range: string.IsNullOrWhiteSpace(query.Range) ? "30d" : query.Range!,
                Flow: query.Flow,
                Device: query.Device,
                Source: query.Source,
                FromUtc: from.ToString("O", CultureInfo.InvariantCulture),
                ToUtc: now.ToString("O", CultureInfo.InvariantCulture),
                PreviousFromUtc: previousFrom.ToString("O", CultureInfo.InvariantCulture),
                PreviousToUtc: from.ToString("O", CultureInfo.InvariantCulture),
                Limit: limit);

            return new SiteStatisticsDashboardResponse(
                GeneratedAtUtc: now.ToString("O", CultureInfo.InvariantCulture),
                Filters: filters,
                TrafficSummary: trafficSummary,
                Events: events.Events,
                PreviousEvents: previousEvents.Events,
                EventsPage: events.Page,
                PreviousEventsPage: previousEvents.Page,
                AiReferrals: aiReferrals);
        }, ct);

    public Task<SiteStatisticsDashboardEventsPageResponse> GetDashboardEventsPageAsync(
        SiteStatisticsDashboardEventsPageQuery query,
        CancellationToken ct = default)
        => ReadDashboardAsync(sqlite =>
        {
            if (query.FromUtc is null || query.ToUtc is null)
                throw new ArgumentException("Both fromUtc and toUtc are required.", nameof(query));

            var from = query.FromUtc.Value.ToUniversalTime();
            var to = query.ToUtc.Value.ToUniversalTime();
            if (from < AllTimeDashboardStartUtc || from >= to)
                throw new ArgumentException("The dashboard event window is invalid.", nameof(query));

            var limit = Math.Clamp(query.Limit ?? DefaultDashboardLimit, 1, MaxDashboardLimit);
            var filters = new SiteStatisticsDashboardQuery
            {
                Flow = query.Flow,
                Device = query.Device,
                Source = query.Source
            };

            var page = ReadDashboardEvents(sqlite, from, to, filters, limit, query.Cursor);
            return new SiteStatisticsDashboardEventsPageResponse(page.Events, page.Page);
        }, ct);

    private async Task<T> ReadDashboardAsync<T>(Func<SqliteConnection, T> read, CancellationToken ct)
    {
        await _dashboardGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await EnsureInitializedAsync(ct).ConfigureAwait(false);
            await FlushQueuedEventsAsync(ct).ConfigureAwait(false);

            // A private WAL reader keeps every panel on the same committed snapshot
            // without holding the connection used for check-ins and submissions.
            var options = new SqliteConnectionStringBuilder
            {
                DataSource = _database.DbPath,
                Mode = SqliteOpenMode.ReadOnly,
                Cache = SqliteCacheMode.Private,
                Pooling = false
            };
            using var sqlite = new SqliteConnection(options.ToString());
            sqlite.Open();
            RegisterDashboardSources(sqlite);

            // Microsoft.Data.Sqlite executes queries synchronously. Stop even a long
            // aggregation when its requester disconnects, leaving other connections alone.
            if (ct.CanBeCanceled)
                SQLitePCL.raw.sqlite3_progress_handler(sqlite.Handle!, 10_000, _ => ct.IsCancellationRequested ? 1 : 0, null);

            using var snapshot = sqlite.BeginTransaction(deferred: true);
            var result = read(sqlite);
            snapshot.Commit();
            return result;
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == SQLitePCL.raw.SQLITE_INTERRUPT && ct.IsCancellationRequested)
        {
            throw new OperationCanceledException("Dashboard read cancelled.", ex, ct);
        }
        finally
        {
            _dashboardGate.Release();
        }
    }

    private static void RegisterDashboardSources(SqliteConnection sqlite)
    {
        // Keep repeated acquisition values local to this read and cap the number
        // of distinct keys supplied by clients.
        const int limit = 256;
        var sources = new Dictionary<(string?, string?, string?), string>();
        var providers = new Dictionary<(string?, string?), string?>();
        sqlite.CreateFunction<string?, string?, string?, string>("stats_source", (source, host, tag) =>
        {
            var key = (source, host, tag);
            if (sources.TryGetValue(key, out var value)) return value;
            value = NormalizeSource(source, host, tag);
            if (sources.Count < limit) sources.Add(key, value);
            return value;
        }, isDeterministic: true);
        sqlite.CreateFunction<string?, string?, string?>("stats_ai_provider", (host, tag) =>
        {
            var key = (host, tag);
            if (providers.TryGetValue(key, out var value)) return value;
            value = AiReferralPolicy.Classify(host, tag)?.Provider;
            if (providers.Count < limit) providers.Add(key, value);
            return value;
        }, isDeterministic: true);
    }

    private static DashboardEventPageResult ReadDashboardEvents(
        SqliteConnection sqlite,
        DateTimeOffset from,
        DateTimeOffset to,
        SiteStatisticsDashboardQuery query,
        int limit,
        string? cursor = null)
    {
        var before = GetDashboardPageBoundary(cursor, from, to, query);
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText =
            $$"""
            SELECT e.Id, e.OccurredAtUtc, e.SessionHash, e.ActorHash, e.EventName, e.Flow, e.Route, e.Component, e.Step, e.Outcome,
                   e.ErrorCode, e.DurationMs, e.DeviceClass, e.BrowserFamily, e.ReferrerDomain, e.Source, e.MetadataJson,
                   s.LandingRoute, s.FirstReferrerDomain, s.FirstSource, s.FirstCampaign, s.FirstUtmSource,
                   s.FirstUtmMedium, s.FirstUtmCampaign, s.FirstUtmTerm, s.FirstUtmContent, s.SessionHash
            FROM SiteStatisticEvents e
            LEFT JOIN SiteStatisticSessions s ON s.SessionHash = e.SessionHash
            WHERE e.OccurredAtUtc >= @from
              AND (e.OccurredAtUtc, e.Id) < (@beforeUtc, @beforeId)
              AND (@flow = '' OR e.Flow = @flow)
              AND (@device = '' OR e.DeviceClass = @device)
              AND {{SourceFilterSql}}
            ORDER BY e.OccurredAtUtc DESC, e.Id DESC
            LIMIT @fetchLimit;
            """;
        Add(cmd, "@from", from.ToString("O", CultureInfo.InvariantCulture));
        Add(cmd, "@beforeUtc", before.OccurredAtUtc);
        Add(cmd, "@beforeId", before.Id);
        Add(cmd, "@flow", NormalizeFilter(query.Flow));
        Add(cmd, "@device", NormalizeFilter(query.Device));
        Add(cmd, "@source", NormalizeFilter(query.Source));
        Add(cmd, "@fetchLimit", limit + 1);

        var events = new List<SiteStatisticsDashboardEvent>();
        string? nextCursor = null;
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var occurredAtUtc = ReadString(reader, 1);
            var referrerDomain = ReadNullableString(reader, 14);
            var hasSession = !reader.IsDBNull(26);
            var firstReferrerDomain = hasSession ? ReadNullableString(reader, 18) : referrerDomain;
            var firstUtmSource = ReadNullableString(reader, 21);
            var aiReferral = AiReferralPolicy.Classify(firstReferrerDomain, firstUtmSource);
            var routeProjection = BuildRouteProjection(ReadNullableString(reader, 6));
            var landingRouteProjection = BuildRouteProjection(ReadNullableString(reader, 17));
            var metadata = ReadMetadata(ReadNullableString(reader, 16));
            if (!string.IsNullOrWhiteSpace(routeProjection.EntryMode) && !metadata.ContainsKey("entryMode"))
            {
                metadata = new Dictionary<string, string>(metadata, StringComparer.OrdinalIgnoreCase)
                {
                    ["entryMode"] = routeProjection.EntryMode
                };
            }

            events.Add(new SiteStatisticsDashboardEvent(
                OccurredAtUtc: RoundToMinute(occurredAtUtc),
                SessionHash: ReadString(reader, 2),
                ActorHash: ReadNullableString(reader, 3),
                EventName: ReadString(reader, 4),
                Flow: ReadNullableString(reader, 5),
                Route: routeProjection.Route,
                Component: ReadNullableString(reader, 7),
                Step: ReadNullableString(reader, 8),
                Outcome: ReadNullableString(reader, 9),
                ErrorCode: ReadNullableString(reader, 10),
                DurationMs: reader.IsDBNull(11) ? null : reader.GetInt64(11),
                DeviceClass: ReadNullableString(reader, 12),
                BrowserFamily: ReadNullableString(reader, 13),
                ReferrerDomain: referrerDomain,
                Source: NormalizeSource(ReadNullableString(reader, 15), referrerDomain),
                LandingRoute: landingRouteProjection.Route,
                FirstReferrerDomain: firstReferrerDomain,
                FirstSource: NormalizeSource(ReadNullableString(reader, hasSession ? 19 : 15), firstReferrerDomain, firstUtmSource),
                FirstCampaign: ReadNullableString(reader, 20),
                FirstUtmSource: firstUtmSource,
                FirstUtmMedium: ReadNullableString(reader, 22),
                FirstUtmCampaign: ReadNullableString(reader, 23),
                FirstUtmTerm: ReadNullableString(reader, 24),
                FirstUtmContent: ReadNullableString(reader, 25),
                Metadata: metadata,
                AiProvider: aiReferral?.Provider,
                AiAttributionBasis: aiReferral?.Basis));

            if (events.Count == limit)
            {
                var position = new DashboardEventPosition(occurredAtUtc, ReadString(reader, 0));
                if (reader.Read()) nextCursor = EncodeDashboardEventCursor(position, from, to, query);
                break;
            }
        }

        return new DashboardEventPageResult(
            events, new SiteStatisticsDashboardEventPage(HasMore: nextCursor is not null, NextCursor: nextCursor));
    }

    private static SiteStatisticsTrafficSummary ReadTrafficSummary(SqliteConnection sqlite, SiteStatisticsTrafficTotals previousTotals)
    {
        var (totals, clean, quality) = ReadTrafficSessionStats(sqlite);
        return new SiteStatisticsTrafficSummary(
            Totals: totals,
            PreviousTotals: previousTotals,
            CleanTotals: clean,
            Quality: quality,
            Daily: ReadDailyTraffic(sqlite),
            TopPages: ReadTopPages(sqlite),
            Sources: ReadTrafficBreakdown(sqlite, "Source"),
            Referrers: ReadTrafficBreakdown(sqlite, "Referrer"),
            Devices: ReadTrafficBreakdown(sqlite, "Device"),
            Browsers: ReadTrafficBreakdown(sqlite, "Browser"),
            Outcomes: ReadTrafficOutcomes(sqlite));
    }

    // The connection lives for a single report. Filter and classify its current
    // window once, and keep raw metadata and actor identifiers out of the projection.
    private static void PrepareTrafficWindow(SqliteConnection sqlite, DateTimeOffset from, DateTimeOffset to,
        SiteStatisticsDashboardQuery query)
    {
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText = $$"""
            CREATE TEMP TABLE DashboardTraffic AS
            SELECT e.SessionHash, substr(e.OccurredAtUtc, 1, 10) AS Day, e.EventName, e.Route,
                   e.EventName IN ({{PageViewEventNamesSql}}) AS PageView,
                   e.EventName IN ({{SuccessActionEventNamesSql}}) AS SuccessAction,
                   CASE WHEN e.EventName = 'application_submit_succeeded' AND json_valid(e.MetadataJson)
                        THEN json_extract(e.MetadataJson, '$.submissionKind') END AS SubmissionKind,
                   {{EffectiveSourceSql}} AS Source,
                   {{EffectiveAiProviderSql}} AS AiProvider,
                   coalesce(nullif(s.FirstReferrerDomain, ''), nullif(e.ReferrerDomain, ''), 'direct') AS Referrer,
                   coalesce(nullif(e.DeviceClass, ''), 'unknown') AS Device,
                   coalesce(nullif(e.BrowserFamily, ''), 'unknown') AS Browser
            FROM SiteStatisticEvents e
            LEFT JOIN SiteStatisticSessions s ON s.SessionHash = e.SessionHash
            WHERE e.OccurredAtUtc >= @from
              AND e.OccurredAtUtc < @to
              AND (@flow = '' OR e.Flow = @flow)
              AND (@device = '' OR e.DeviceClass = @device)
              AND {{SourceFilterSql}};
            """;
        AddTrafficFilterParameters(cmd, from, to, query);
        cmd.ExecuteNonQuery();
    }

    private static SiteStatisticsTrafficOutcomes ReadTrafficOutcomes(SqliteConnection sqlite)
    {
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText = """
            SELECT COUNT(*), COUNT(DISTINCT SessionHash),
                   COUNT(*) FILTER (WHERE EventName = 'calculator_result_generated'),
                   COUNT(*) FILTER (WHERE EventName = 'challenge_signup_succeeded'),
                   COUNT(*) FILTER (WHERE SubmissionKind = 'full-application'),
                   COUNT(*) FILTER (WHERE SubmissionKind = 'result-upload'),
                   COUNT(*) FILTER (WHERE SubmissionKind = 'edit-request')
            FROM DashboardTraffic
            WHERE SuccessAction;
            """;

        using var reader = cmd.ExecuteReader();
        reader.Read();
        var actions = reader.GetInt64(0);
        var calculatorResults = reader.GetInt64(2);
        var signups = reader.GetInt64(3);
        var applications = reader.GetInt64(4);
        var uploads = reader.GetInt64(5);
        var edits = reader.GetInt64(6);
        return new SiteStatisticsTrafficOutcomes(
            Actions: actions,
            // A session can have outcomes on multiple UTC dates. Count it once for the whole window.
            Sessions: reader.GetInt64(1),
            CalculatorResults: calculatorResults,
            NewApplications: applications,
            ChallengeSignups: signups,
            ResultUploads: uploads,
            ProfileEdits: edits,
            UnknownSubmissions: actions - calculatorResults - signups - applications - uploads - edits);
    }

    private static SiteStatisticsTrafficTotals ReadTrafficTotals(
        SqliteConnection sqlite,
        DateTimeOffset from,
        DateTimeOffset to,
        SiteStatisticsDashboardQuery query)
    {
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText =
            $$"""
            SELECT COUNT(DISTINCT e.SessionHash) AS Sessions,
                   COALESCE(SUM(CASE WHEN e.EventName IN ({{PageViewEventNamesSql}}) THEN 1 ELSE 0 END), 0) AS PageViews,
                   COUNT(*) AS Events
            FROM SiteStatisticEvents e
            LEFT JOIN SiteStatisticSessions s ON s.SessionHash = e.SessionHash
            WHERE e.OccurredAtUtc >= @from
              AND e.OccurredAtUtc < @to
              AND (@flow = '' OR e.Flow = @flow)
              AND (@device = '' OR e.DeviceClass = @device)
              AND {{SourceFilterSql}};
            """;
        AddTrafficFilterParameters(cmd, from, to, query);

        using var reader = cmd.ExecuteReader();
        return reader.Read()
            ? new SiteStatisticsTrafficTotals(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2))
            : new SiteStatisticsTrafficTotals(0, 0, 0);
    }

    private static IReadOnlyList<SiteStatisticsTrafficDailyPoint> ReadDailyTraffic(SqliteConnection sqlite)
    {
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText = """
            SELECT Day, COUNT(DISTINCT SessionHash), SUM(PageView), COUNT(*),
                   COUNT(DISTINCT SessionHash) FILTER (WHERE SuccessAction), SUM(SuccessAction)
            FROM DashboardTraffic
            GROUP BY Day
            ORDER BY Day ASC;
            """;

        var points = new List<SiteStatisticsTrafficDailyPoint>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            points.Add(new SiteStatisticsTrafficDailyPoint(
                Day: ReadString(reader, 0),
                Sessions: reader.GetInt64(1),
                PageViews: reader.GetInt64(2),
                Events: reader.GetInt64(3),
                SuccessSessions: reader.GetInt64(4),
                SuccessActions: reader.GetInt64(5)));
        }

        return points;
    }

    private static IReadOnlyList<SiteStatisticsTrafficPage> ReadTopPages(SqliteConnection sqlite)
    {
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText = """
            SELECT Route, SessionHash, COUNT(*)
            FROM DashboardTraffic
            WHERE PageView
            GROUP BY Route, SessionHash;
            """;

        var pages = new Dictionary<string, MutableTrafficPage>(StringComparer.OrdinalIgnoreCase);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var route = BuildRouteProjection(ReadNullableString(reader, 0)).Route ?? "unknown";
            if (!pages.TryGetValue(route, out var page))
            {
                page = new MutableTrafficPage();
                pages[route] = page;
            }

            page.Sessions.Add(ReadString(reader, 1));
            page.PageViews += reader.GetInt64(2);
        }

        return pages
            .Select(kvp => new SiteStatisticsTrafficPage(kvp.Key, kvp.Value.Sessions.Count, kvp.Value.PageViews))
            .OrderByDescending(page => page.PageViews)
            .ThenByDescending(page => page.Sessions)
            .ThenBy(page => page.Route, StringComparer.OrdinalIgnoreCase)
            .Take(15)
            .ToList();
    }

    private static IReadOnlyList<SiteStatisticsTrafficBreakdown> ReadTrafficBreakdown(SqliteConnection sqlite, string column)
    {
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText = $"""
            SELECT {column} AS Label, COUNT(DISTINCT SessionHash) AS Sessions, SUM(PageView) AS PageViews, COUNT(*) AS Events
            FROM DashboardTraffic
            GROUP BY Label
            ORDER BY Sessions DESC, PageViews DESC, Events DESC, Label ASC
            LIMIT 12;
            """;

        var rows = new List<SiteStatisticsTrafficBreakdown>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new SiteStatisticsTrafficBreakdown(
                Label: ReadString(reader, 0),
                Sessions: reader.GetInt64(1),
                PageViews: reader.GetInt64(2),
                Events: reader.GetInt64(3)));
        }

        return rows;
    }

    private static (SiteStatisticsTrafficTotals Totals, SiteStatisticsTrafficTotals Clean, SiteStatisticsTrafficQuality Quality)
        ReadTrafficSessionStats(SqliteConnection sqlite)
    {
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText = """
            WITH route_totals AS (
                SELECT SessionHash, COUNT(*) AS Events, SUM(PageView) AS PageViews
                FROM DashboardTraffic
                GROUP BY SessionHash, coalesce(nullif(Route, ''), 'unknown')
            )
            SELECT SUM(Events), SUM(PageViews), MAX(PageViews)
            FROM route_totals
            GROUP BY SessionHash;
            """;

        long sessions = 0, events = 0, pageViews = 0, topSessionEvents = 0;
        long noisySessions = 0, noisyEvents = 0, noisyPageViews = 0;
        long repeatedSessions = 0, pageViewDominantSessions = 0;
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var count = reader.GetInt64(0);
            var views = reader.GetInt64(1);
            var repeated = reader.GetInt64(2) >= 20;
            var pageViewDominant = views >= 20 && views / (double)count >= 0.6;

            sessions++;
            events += count;
            pageViews += views;
            topSessionEvents = Math.Max(topSessionEvents, count);
            if (repeated) repeatedSessions++;
            if (pageViewDominant) pageViewDominantSessions++;
            if (repeated || pageViewDominant)
            {
                noisySessions++;
                noisyEvents += count;
                noisyPageViews += views;
            }
        }

        var totals = new SiteStatisticsTrafficTotals(sessions, pageViews, events);
        var clean = new SiteStatisticsTrafficTotals(sessions - noisySessions, pageViews - noisyPageViews, events - noisyEvents);
        var quality = new SiteStatisticsTrafficQuality(
            RawSessions: sessions,
            CleanSessions: clean.Sessions,
            NoisySessions: noisySessions,
            TopSessionEvents: topSessionEvents,
            TopSessionShare: events == 0 ? 0 : topSessionEvents / (double)events,
            RepeatedPageViewSessions: repeatedSessions,
            PageViewDominantSessions: pageViewDominantSessions,
            NoisyPageViews: noisyPageViews,
            NoisyPageViewShare: pageViews == 0 ? 0 : noisyPageViews / (double)pageViews);
        return (totals, clean, quality);
    }

    private async Task RecordEventAsync(SiteStatisticsEventRequest request, HttpContext? context, string? actorId, CancellationToken ct)
    {
        try
        {
            var queued = BuildQueuedEvent(request, context, actorId);
            if (queued is null)
                return;

            if (Interlocked.Increment(ref _queuedEventCount) > MaxQueuedEvents)
            {
                Interlocked.Decrement(ref _queuedEventCount);
                _logger.LogDebug("Site statistics event was dropped because the queue is full.");
                return;
            }

            _queuedEvents.Enqueue(queued);
            await Task.CompletedTask.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Site statistics event was dropped.");
        }
    }

    private QueuedSiteStatisticEvent? BuildQueuedEvent(SiteStatisticsEventRequest request, HttpContext? context, string? actorId)
    {
        var occurredAt = DateTimeOffset.UtcNow;
        var eventName = SafeDisplayToken(request.EventName, MaxEventNameLength);
        if (string.IsNullOrWhiteSpace(eventName))
            return null;

        var rawRoute = request.Route ?? ContextRoute(context) ?? string.Empty;
        var routeProjection = BuildRouteProjection(rawRoute);
        var route = routeProjection.Route;
        var metadata = SanitizeMetadata(request.Metadata);
        if (!string.IsNullOrWhiteSpace(routeProjection.EntryMode))
        {
            metadata["entryMode"] = routeProjection.EntryMode;
        }

        var metadataJson = metadata.Count == 0 ? null : JsonSerializer.Serialize(metadata, JsonOptions);
        if (metadataJson is { Length: > MaxMetadataJsonLength })
        {
            metadataJson = CompleteMetadataPrefix(metadataJson);
        }

        var referrerDomain = SafeDomain(request.ReferrerDomain) ?? SafeDomain(context?.Request.Headers.Referer.FirstOrDefault());
        var source = NormalizeSource(request.Source, referrerDomain);
        var sessionIdentifier = SafeSessionId(request.SessionId) ?? ClientIdentifier.From(context ?? new DefaultHttpContext());
        var sessionHash = BuildHash("S", sessionIdentifier);
        var firstTouch = BuildFirstTouch(request, rawRoute, route, referrerDomain, source);
        var hasExplicitFirstTouch = HasExplicitFirstTouch(request);

        return new QueuedSiteStatisticEvent(
            Id: Guid.NewGuid().ToString("N"),
            OccurredAtUtc: occurredAt.ToString("O", CultureInfo.InvariantCulture),
            SessionHash: sessionHash,
            ActorHash: string.IsNullOrWhiteSpace(actorId) ? null : BuildHash("A", actorId),
            EventName: eventName,
            Flow: SafeDisplayToken(request.Flow, MaxTextLength),
            Route: route,
            Component: SafeDisplayToken(request.Component, MaxTextLength),
            Step: SafeDisplayToken(request.Step, MaxTextLength),
            Outcome: SafeDisplayToken(request.Outcome, MaxTextLength),
            ErrorCode: SafeDisplayToken(request.ErrorCode, MaxTextLength),
            DurationMs: request.DurationMs is >= 0 and < 86_400_000 ? request.DurationMs.Value : null,
            DeviceClass: SafeDisplayToken(request.DeviceClass, MaxTextLength) ?? DetectDeviceClass(context),
            BrowserFamily: SafeDisplayToken(request.BrowserFamily, MaxTextLength) ?? DetectBrowserFamily(context),
            ReferrerDomain: referrerDomain,
            Source: source,
            LandingRoute: firstTouch.LandingRoute,
            FirstReferrerDomain: firstTouch.FirstReferrerDomain,
            FirstSource: firstTouch.FirstSource,
            FirstCampaign: firstTouch.FirstCampaign,
            FirstUtmSource: firstTouch.FirstUtmSource,
            FirstUtmMedium: firstTouch.FirstUtmMedium,
            FirstUtmCampaign: firstTouch.FirstUtmCampaign,
            FirstUtmTerm: firstTouch.FirstUtmTerm,
            FirstUtmContent: firstTouch.FirstUtmContent,
            HasExplicitFirstTouch: hasExplicitFirstTouch,
            MetadataJson: metadataJson);
    }

    private async Task FlushLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(FlushInterval, ct).ConfigureAwait(false);
                await FlushQueuedEventsAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Site statistics flush failed.");
            }
        }
    }

    private async Task FlushQueuedEventsAsync(CancellationToken ct)
    {
        // An empty queue can still have a dequeued batch awaiting commit.
        // Dashboard reads must wait for that writer before checking the queue.
        await _flushGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_pendingWrite.Count == 0 && Volatile.Read(ref _queuedEventCount) <= 0 && !HasMcpCalls)
                return;

            await EnsureInitializedAsync(ct).ConfigureAwait(false);
            await FlushMcpCallsAsync(ct).ConfigureAwait(false);
            while (true)
            {
                while (_pendingWrite.Count < FlushBatchSize && _queuedEvents.TryDequeue(out var item))
                {
                    Interlocked.Decrement(ref _queuedEventCount);
                    _pendingWrite.Add(item);
                }
                if (_pendingWrite.Count == 0) return;

                try
                {
                    await WriteQueuedEventsAsync(_pendingWrite, ct).ConfigureAwait(false);
                    _pendingWrite.Clear();
                }
                catch (SqliteException ex) when (IsRejectedEvent(ex))
                {
                    // The transaction rolled back. Isolate the rejected row and keep
                    // the remaining batch if SQLite becomes unavailable during recovery.
                    while (_pendingWrite.Count > 0)
                    {
                        try
                        {
                            await WriteQueuedEventsAsync([_pendingWrite[0]], ct).ConfigureAwait(false);
                        }
                        catch (SqliteException rowError) when (IsRejectedEvent(rowError))
                        {
                            _logger.LogWarning("SQLite rejected a site statistics event (code {ErrorCode}).", rowError.SqliteExtendedErrorCode);
                        }
                        _pendingWrite.RemoveAt(0);
                    }
                }
            }
        }
        finally
        {
            _flushGate.Release();
        }
    }

    // SQLITE_TOOBIG, SQLITE_CONSTRAINT and SQLITE_MISMATCH can arise from a single row.
    private static bool IsRejectedEvent(SqliteException error) => error.SqliteErrorCode is 18 or 19 or 20;

    private Task WriteQueuedEventsAsync(IReadOnlyList<QueuedSiteStatisticEvent> events, CancellationToken ct)
    {
        if (events.Count == 0)
            return Task.CompletedTask;

        return _database.RunAsync(sqlite =>
        {
            using var tx = sqlite.BeginTransaction();
            using var sessionCmd = sqlite.CreateCommand();
            sessionCmd.Transaction = tx;
            sessionCmd.CommandText =
                """
                INSERT INTO SiteStatisticSessions
                (SessionHash, FirstSeenAtUtc, LandingRoute, FirstReferrerDomain, FirstSource, FirstCampaign,
                 FirstUtmSource, FirstUtmMedium, FirstUtmCampaign, FirstUtmTerm, FirstUtmContent, FirstTouchCaptured)
                VALUES
                (@sessionHash, @firstSeen, @landingRoute, @firstReferrer, @firstSource, @firstCampaign,
                 @firstUtmSource, @firstUtmMedium, @firstUtmCampaign, @firstUtmTerm, @firstUtmContent, @hasExplicitFirstTouch)
                ON CONFLICT(SessionHash) DO UPDATE SET
                    FirstSeenAtUtc = min(SiteStatisticSessions.FirstSeenAtUtc, excluded.FirstSeenAtUtc),
                    LandingRoute = CASE WHEN SiteStatisticSessions.FirstTouchCaptured = 0 AND excluded.FirstTouchCaptured = 1 THEN excluded.LandingRoute ELSE SiteStatisticSessions.LandingRoute END,
                    FirstReferrerDomain = CASE WHEN SiteStatisticSessions.FirstTouchCaptured = 0 AND excluded.FirstTouchCaptured = 1 THEN excluded.FirstReferrerDomain ELSE SiteStatisticSessions.FirstReferrerDomain END,
                    FirstSource = CASE WHEN SiteStatisticSessions.FirstTouchCaptured = 0 AND excluded.FirstTouchCaptured = 1 THEN excluded.FirstSource ELSE SiteStatisticSessions.FirstSource END,
                    FirstCampaign = CASE WHEN SiteStatisticSessions.FirstTouchCaptured = 0 AND excluded.FirstTouchCaptured = 1 THEN excluded.FirstCampaign ELSE SiteStatisticSessions.FirstCampaign END,
                    FirstUtmSource = CASE WHEN SiteStatisticSessions.FirstTouchCaptured = 0 AND excluded.FirstTouchCaptured = 1 THEN excluded.FirstUtmSource ELSE SiteStatisticSessions.FirstUtmSource END,
                    FirstUtmMedium = CASE WHEN SiteStatisticSessions.FirstTouchCaptured = 0 AND excluded.FirstTouchCaptured = 1 THEN excluded.FirstUtmMedium ELSE SiteStatisticSessions.FirstUtmMedium END,
                    FirstUtmCampaign = CASE WHEN SiteStatisticSessions.FirstTouchCaptured = 0 AND excluded.FirstTouchCaptured = 1 THEN excluded.FirstUtmCampaign ELSE SiteStatisticSessions.FirstUtmCampaign END,
                    FirstUtmTerm = CASE WHEN SiteStatisticSessions.FirstTouchCaptured = 0 AND excluded.FirstTouchCaptured = 1 THEN excluded.FirstUtmTerm ELSE SiteStatisticSessions.FirstUtmTerm END,
                    FirstUtmContent = CASE WHEN SiteStatisticSessions.FirstTouchCaptured = 0 AND excluded.FirstTouchCaptured = 1 THEN excluded.FirstUtmContent ELSE SiteStatisticSessions.FirstUtmContent END,
                    FirstTouchCaptured = max(SiteStatisticSessions.FirstTouchCaptured, excluded.FirstTouchCaptured);
                """;
            var sessionHashParam = sessionCmd.Parameters.Add("@sessionHash", SqliteType.Text);
            var firstSeenParam = sessionCmd.Parameters.Add("@firstSeen", SqliteType.Text);
            var landingRouteParam = sessionCmd.Parameters.Add("@landingRoute", SqliteType.Text);
            var firstReferrerParam = sessionCmd.Parameters.Add("@firstReferrer", SqliteType.Text);
            var firstSourceParam = sessionCmd.Parameters.Add("@firstSource", SqliteType.Text);
            var firstCampaignParam = sessionCmd.Parameters.Add("@firstCampaign", SqliteType.Text);
            var firstUtmSourceParam = sessionCmd.Parameters.Add("@firstUtmSource", SqliteType.Text);
            var firstUtmMediumParam = sessionCmd.Parameters.Add("@firstUtmMedium", SqliteType.Text);
            var firstUtmCampaignParam = sessionCmd.Parameters.Add("@firstUtmCampaign", SqliteType.Text);
            var firstUtmTermParam = sessionCmd.Parameters.Add("@firstUtmTerm", SqliteType.Text);
            var firstUtmContentParam = sessionCmd.Parameters.Add("@firstUtmContent", SqliteType.Text);
            var hasExplicitFirstTouchParam = sessionCmd.Parameters.Add("@hasExplicitFirstTouch", SqliteType.Integer);

            using var cmd = sqlite.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText =
                """
                INSERT INTO SiteStatisticEvents
                (Id, OccurredAtUtc, SessionHash, ActorHash, EventName, Flow, Route, Component, Step, Outcome,
                 ErrorCode, DurationMs, DeviceClass, BrowserFamily, ReferrerDomain, Source, MetadataJson)
                SELECT @id, @occurred, @session, @actor, @eventName, @flow, @route, @component, @step, @outcome,
                       @errorCode, @duration, @device, @browser, @referrer, @source, @metadata
                WHERE @eventName NOT IN ('calculator_used', 'application_started') OR NOT EXISTS (
                    SELECT 1 FROM SiteStatisticEvents
                    WHERE SessionHash = @session AND EventName = @eventName
                      AND coalesce(Flow, '') = coalesce(@flow, '')
                );
                """;

            var id = cmd.Parameters.Add("@id", SqliteType.Text);
            var occurred = cmd.Parameters.Add("@occurred", SqliteType.Text);
            var session = cmd.Parameters.Add("@session", SqliteType.Text);
            var actor = cmd.Parameters.Add("@actor", SqliteType.Text);
            var eventName = cmd.Parameters.Add("@eventName", SqliteType.Text);
            var flow = cmd.Parameters.Add("@flow", SqliteType.Text);
            var route = cmd.Parameters.Add("@route", SqliteType.Text);
            var component = cmd.Parameters.Add("@component", SqliteType.Text);
            var step = cmd.Parameters.Add("@step", SqliteType.Text);
            var outcome = cmd.Parameters.Add("@outcome", SqliteType.Text);
            var errorCode = cmd.Parameters.Add("@errorCode", SqliteType.Text);
            var duration = cmd.Parameters.Add("@duration", SqliteType.Integer);
            var device = cmd.Parameters.Add("@device", SqliteType.Text);
            var browser = cmd.Parameters.Add("@browser", SqliteType.Text);
            var referrer = cmd.Parameters.Add("@referrer", SqliteType.Text);
            var source = cmd.Parameters.Add("@source", SqliteType.Text);
            var metadata = cmd.Parameters.Add("@metadata", SqliteType.Text);

            foreach (var item in events)
            {
                ct.ThrowIfCancellationRequested();
                sessionHashParam.Value = item.SessionHash;
                firstSeenParam.Value = item.OccurredAtUtc;
                landingRouteParam.Value = item.LandingRoute ?? (object)DBNull.Value;
                firstReferrerParam.Value = item.FirstReferrerDomain ?? (object)DBNull.Value;
                firstSourceParam.Value = item.FirstSource ?? (object)DBNull.Value;
                firstCampaignParam.Value = item.FirstCampaign ?? (object)DBNull.Value;
                firstUtmSourceParam.Value = item.FirstUtmSource ?? (object)DBNull.Value;
                firstUtmMediumParam.Value = item.FirstUtmMedium ?? (object)DBNull.Value;
                firstUtmCampaignParam.Value = item.FirstUtmCampaign ?? (object)DBNull.Value;
                firstUtmTermParam.Value = item.FirstUtmTerm ?? (object)DBNull.Value;
                firstUtmContentParam.Value = item.FirstUtmContent ?? (object)DBNull.Value;
                hasExplicitFirstTouchParam.Value = item.HasExplicitFirstTouch ? 1 : 0;
                sessionCmd.ExecuteNonQuery();

                id.Value = item.Id;
                occurred.Value = item.OccurredAtUtc;
                session.Value = item.SessionHash;
                actor.Value = item.ActorHash ?? (object)DBNull.Value;
                eventName.Value = item.EventName;
                flow.Value = item.Flow ?? (object)DBNull.Value;
                route.Value = item.Route ?? (object)DBNull.Value;
                component.Value = item.Component ?? (object)DBNull.Value;
                step.Value = item.Step ?? (object)DBNull.Value;
                outcome.Value = item.Outcome ?? (object)DBNull.Value;
                errorCode.Value = item.ErrorCode ?? (object)DBNull.Value;
                duration.Value = item.DurationMs ?? (object)DBNull.Value;
                device.Value = item.DeviceClass ?? (object)DBNull.Value;
                browser.Value = item.BrowserFamily ?? (object)DBNull.Value;
                referrer.Value = item.ReferrerDomain ?? (object)DBNull.Value;
                source.Value = item.Source ?? (object)DBNull.Value;
                metadata.Value = item.MetadataJson ?? (object)DBNull.Value;
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
            return Task.CompletedTask;
        }, ct);
    }

    private Task EnsureInitializedAsync(CancellationToken ct)
    {
        if (Volatile.Read(ref _initialized))
            return Task.CompletedTask;

        return _database.RunAsync(sqlite =>
        {
            if (!_initialized)
            {
                sqlite.CreateFunction<string?, string?, string?, string>("stats_source", NormalizeSource, isDeterministic: true);
                using var cmd = sqlite.CreateCommand();
                cmd.CommandText =
                    """
                    CREATE TABLE IF NOT EXISTS SiteStatisticEvents (
                        Id TEXT PRIMARY KEY,
                        OccurredAtUtc TEXT NOT NULL,
                        SessionHash TEXT NOT NULL,
                        ActorHash TEXT NULL,
                        EventName TEXT NOT NULL,
                        Flow TEXT NULL,
                        Route TEXT NULL,
                        Component TEXT NULL,
                        Step TEXT NULL,
                        Outcome TEXT NULL,
                        ErrorCode TEXT NULL,
                        DurationMs INTEGER NULL,
                        DeviceClass TEXT NULL,
                        BrowserFamily TEXT NULL,
                        ReferrerDomain TEXT NULL,
                        Source TEXT NULL,
                        MetadataJson TEXT NULL
                    );
                    CREATE INDEX IF NOT EXISTS IX_SiteStatisticEvents_OccurredAtUtc ON SiteStatisticEvents(OccurredAtUtc);
                    CREATE INDEX IF NOT EXISTS IX_SiteStatisticEvents_Flow ON SiteStatisticEvents(Flow);
                    CREATE INDEX IF NOT EXISTS IX_SiteStatisticEvents_EventName ON SiteStatisticEvents(EventName);
                    CREATE INDEX IF NOT EXISTS IX_SiteStatisticEvents_SessionHash ON SiteStatisticEvents(SessionHash);

                    CREATE TABLE IF NOT EXISTS SiteStatisticSessions (
                        SessionHash TEXT PRIMARY KEY,
                        FirstSeenAtUtc TEXT NOT NULL,
                        LandingRoute TEXT NULL,
                        FirstReferrerDomain TEXT NULL,
                        FirstSource TEXT NULL,
                        FirstCampaign TEXT NULL,
                        FirstUtmSource TEXT NULL,
                        FirstUtmMedium TEXT NULL,
                        FirstUtmCampaign TEXT NULL,
                        FirstUtmTerm TEXT NULL,
                        FirstUtmContent TEXT NULL,
                        FirstTouchCaptured INTEGER NOT NULL DEFAULT 1
                    );
                    CREATE TABLE IF NOT EXISTS SiteStatisticFeatures (Name TEXT PRIMARY KEY, EnabledAtUtc TEXT NOT NULL);
                    INSERT OR IGNORE INTO SiteStatisticFeatures VALUES ('ai-funnel-v1', @enabledAtUtc);
                    INSERT OR IGNORE INTO SiteStatisticFeatures VALUES ('mcp-tools-v1', @enabledAtUtc);
                    CREATE TABLE IF NOT EXISTS McpToolUsage (
                        DayUtc TEXT NOT NULL,
                        Tool TEXT NOT NULL,
                        Client TEXT NOT NULL,
                        Calls INTEGER NOT NULL,
                        PRIMARY KEY (DayUtc, Tool, Client)
                    ) WITHOUT ROWID;
                    CREATE INDEX IF NOT EXISTS IX_SiteStatisticSessions_FirstSeenAtUtc ON SiteStatisticSessions(FirstSeenAtUtc);
                    CREATE INDEX IF NOT EXISTS IX_SiteStatisticSessions_FirstSource ON SiteStatisticSessions(FirstSource);
                    """;
                Add(cmd, "@enabledAtUtc", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                cmd.ExecuteNonQuery();
                BackfillMissingSessions(sqlite);
                using var columns = sqlite.CreateCommand();
                columns.CommandText = "SELECT COUNT(*) FROM pragma_table_info('SiteStatisticSessions') WHERE name = 'FirstTouchCaptured';";
                if (Convert.ToInt64(columns.ExecuteScalar(), CultureInfo.InvariantCulture) == 0)
                {
                    using var migrate = sqlite.CreateCommand();
                    migrate.CommandText = "ALTER TABLE SiteStatisticSessions ADD COLUMN FirstTouchCaptured INTEGER NOT NULL DEFAULT 1;";
                    migrate.ExecuteNonQuery();
                }
                Volatile.Write(ref _initialized, true);
            }
            return Task.CompletedTask;
        }, ct);
    }

    private static void BackfillMissingSessions(SqliteConnection sqlite)
    {
        using var command = sqlite.CreateCommand();
        command.CommandText = "SELECT 1 FROM SiteStatisticSessions LIMIT 1";
        // On the initial migration, group the full history once. Subsequent starts can
        // read the session index and visit event rows only for sessions still missing.
        var firstEvents = command.ExecuteScalar() is null
            ? """
              FROM SiteStatisticEvents e
              JOIN (
                  SELECT SessionHash, MIN(OccurredAtUtc) AS FirstSeenAtUtc
                  FROM SiteStatisticEvents GROUP BY SessionHash
              ) starts ON starts.SessionHash = e.SessionHash AND starts.FirstSeenAtUtc = e.OccurredAtUtc
              """
            : """
              FROM (SELECT DISTINCT SessionHash FROM SiteStatisticEvents) history
              JOIN SiteStatisticEvents e ON e.rowid = (
                  SELECT first.rowid FROM SiteStatisticEvents first WHERE first.SessionHash = history.SessionHash
                  ORDER BY first.OccurredAtUtc, first.rowid LIMIT 1
              )
              WHERE NOT EXISTS (SELECT 1 FROM SiteStatisticSessions saved WHERE saved.SessionHash = history.SessionHash)
              """;
        command.CommandText = $"""
            INSERT OR IGNORE INTO SiteStatisticSessions (SessionHash, FirstSeenAtUtc, LandingRoute, FirstReferrerDomain, FirstSource)
            SELECT e.SessionHash, e.OccurredAtUtc, e.Route, e.ReferrerDomain, stats_source(e.Source, e.ReferrerDomain, NULL)
            {firstEvents};
            """;
        command.ExecuteNonQuery();
    }

    private static SessionFirstTouch BuildFirstTouch(
        SiteStatisticsEventRequest request,
        string rawRoute,
        string? sanitizedRoute,
        string? referrerDomain,
        string source)
    {
        var landingRouteRaw = string.IsNullOrWhiteSpace(request.LandingRoute) ? rawRoute : request.LandingRoute;
        var landingRoute = landingRouteRaw == rawRoute
            ? sanitizedRoute
            : BuildRouteProjection(landingRouteRaw).Route ?? sanitizedRoute;

        // A fragment is local to the browser, even if it resembles a campaign query.
        var landing = WithoutFragment(landingRouteRaw);
        var queryStart = landing.IndexOf('?');
        var parameters = queryStart < 0 ? null : QueryHelpers.ParseQuery(landing[(queryStart + 1)..]);
        string? Campaign(string? value, string key)
            => SafeCampaignValue(value)
               ?? (parameters is not null && parameters.TryGetValue(key, out var values)
                   ? SafeCampaignValue(values.FirstOrDefault())
                   : null);

        // An explicit browser first touch may have no referrer. The telemetry/API
        // request's Referer is our own page and must not become the acquisition source.
        var firstReferrerDomain = SafeDomain(request.FirstReferrerDomain)
            ?? (string.IsNullOrWhiteSpace(request.FirstSource) ? referrerDomain : null);
        var firstUtmSource = Campaign(request.FirstUtmSource, "utm_source");
        var firstUtmMedium = Campaign(request.FirstUtmMedium, "utm_medium");
        var firstUtmCampaign = Campaign(request.FirstUtmCampaign, "utm_campaign");
        var firstUtmTerm = Campaign(request.FirstUtmTerm, "utm_term");
        var firstUtmContent = Campaign(request.FirstUtmContent, "utm_content");
        var firstCampaign = Campaign(request.FirstCampaign, "campaign") ?? firstUtmCampaign;
        var hasCampaign = !string.IsNullOrWhiteSpace(firstCampaign)
            || !string.IsNullOrWhiteSpace(firstUtmSource)
            || !string.IsNullOrWhiteSpace(firstUtmMedium)
            || !string.IsNullOrWhiteSpace(firstUtmCampaign)
            || !string.IsNullOrWhiteSpace(firstUtmTerm)
            || !string.IsNullOrWhiteSpace(firstUtmContent);
        var firstSource = NormalizeSource(
            string.IsNullOrWhiteSpace(request.FirstSource) && hasCampaign && string.IsNullOrWhiteSpace(firstReferrerDomain)
                ? "campaign"
                : request.FirstSource ?? source,
            firstReferrerDomain, firstUtmSource);

        return new SessionFirstTouch(
            landingRoute,
            firstReferrerDomain,
            firstSource,
            firstCampaign,
            firstUtmSource,
            firstUtmMedium,
            firstUtmCampaign,
            firstUtmTerm,
            firstUtmContent);
    }

    private static bool HasExplicitFirstTouch(SiteStatisticsEventRequest request)
        => !string.IsNullOrWhiteSpace(request.LandingRoute) ||
           !string.IsNullOrWhiteSpace(request.FirstReferrerDomain) ||
           !string.IsNullOrWhiteSpace(request.FirstSource) ||
           !string.IsNullOrWhiteSpace(request.FirstCampaign) ||
           !string.IsNullOrWhiteSpace(request.FirstUtmSource) ||
           !string.IsNullOrWhiteSpace(request.FirstUtmMedium) ||
           !string.IsNullOrWhiteSpace(request.FirstUtmCampaign) ||
           !string.IsNullOrWhiteSpace(request.FirstUtmTerm) ||
           !string.IsNullOrWhiteSpace(request.FirstUtmContent);

    private static string? ContextRoute(HttpContext? context)
    {
        if (context is null)
            return null;

        return $"{context.Request.Path.Value}{context.Request.QueryString.Value}";
    }

    private static string WithoutFragment(string route)
    {
        var hash = route.IndexOf('#');
        return hash < 0 ? route : route[..hash];
    }

    private static RouteProjection BuildRouteProjection(string? route)
    {
        if (string.IsNullOrWhiteSpace(route))
            return new RouteProjection(null, null);

        route = WithoutFragment(route);
        var queryStart = route.IndexOf('?');
        var rawPath = queryStart < 0 ? route : route[..queryStart];
        if (Uri.TryCreate(route, UriKind.RelativeOrAbsolute, out var uri) && uri.IsAbsoluteUri)
            rawPath = uri.AbsolutePath;
        if (rawPath.Contains('@') || rawPath.Contains("%40", StringComparison.Ordinal))
            return new RouteProjection(null, null);
        var path = SafeToken(CanonicalizeBioagePath(rawPath), MaxTextLength);
        if (string.IsNullOrWhiteSpace(path))
            return new RouteProjection(null, null);

        if (queryStart < 0)
            return new RouteProjection(path, null);

        var query = route[(queryStart + 1)..];
        if (IsBioageCalculatorPath(path))
            return new RouteProjection(path, ResolveBioageEntryMode(query));

        var pairs = new List<string>();
        foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var equals = part.IndexOf('=');
            var key = Uri.UnescapeDataString(equals < 0 ? part : part[..equals]);
            var safeKey = SafeDisplayToken(key, 32);
            if (!string.IsNullOrWhiteSpace(safeKey) && !SensitiveQueryKeys.Contains(safeKey, StringComparer.OrdinalIgnoreCase))
                pairs.Add($"{safeKey}=redacted");
        }

        return new RouteProjection(pairs.Count == 0 ? path : $"{path}?{string.Join("&", pairs)}", null);
    }

    private static string CanonicalizeBioagePath(string path)
    {
        var normalized = path.TrimEnd('/');
        if (string.IsNullOrWhiteSpace(normalized))
            return "/";

        return normalized.ToLowerInvariant() switch
        {
            "/pheno-age" => "/pheno-age",
            "/bortz-age" => "/bortz-age",
            "/onboarding/pheno-age.html" => "/pheno-age",
            "/onboarding/bortz-age.html" => "/bortz-age",
            _ => path
        };
    }

    private static bool IsBioageCalculatorPath(string? path)
        => !string.IsNullOrWhiteSpace(path) && BioageCalculatorPaths.Contains(path);

    private static string? ResolveBioageEntryMode(string query)
    {
        try
        {
            var parsed = QueryHelpers.ParseQuery(query);
            if (IsQueryFlagSet(parsed, "fake"))
                return "fake";

            if (IsQueryFlagSet(parsed, "update"))
                return "update";

            if (HasQueryKey(parsed, "discount") || HasQueryKey(parsed, "freepass"))
                return "discount";

            return parsed.Keys.Any(key => BioagePrefillQueryKeys.Contains(key)) ? "prefilled" : null;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsQueryFlagSet(IReadOnlyDictionary<string, Microsoft.Extensions.Primitives.StringValues> parsed, string key)
    {
        if (!parsed.TryGetValue(key, out var values))
            return false;

        if (values.Count == 0)
            return true;

        return values.Any(value =>
            string.IsNullOrWhiteSpace(value) ||
            (!string.Equals(value, "0", StringComparison.OrdinalIgnoreCase) &&
             !string.Equals(value, "false", StringComparison.OrdinalIgnoreCase)));
    }

    private static bool HasQueryKey(IReadOnlyDictionary<string, Microsoft.Extensions.Primitives.StringValues> parsed, string key)
        => parsed.TryGetValue(key, out var values) && values.Any(value => !string.IsNullOrWhiteSpace(value));

    private static Dictionary<string, string> SanitizeMetadata(IReadOnlyDictionary<string, JsonElement>? metadata)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (metadata is null)
            return result;

        foreach (var (rawKey, rawValue) in metadata)
        {
            var key = SafeDisplayToken(rawKey, 64);
            if (string.IsNullOrWhiteSpace(key) || IsSensitiveMetadataKey(key))
                continue;

            var value = rawValue.ValueKind switch
            {
                JsonValueKind.String => rawValue.GetString(),
                JsonValueKind.Number => rawValue.TryGetInt64(out var l)
                    ? l.ToString(CultureInfo.InvariantCulture)
                    : rawValue.TryGetDouble(out var d) ? d.ToString("0.###", CultureInfo.InvariantCulture) : null,
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => null
            };

            value = SafeMetadataValue(value);
            if (!string.IsNullOrWhiteSpace(value))
                result[key] = value;
        }

        return result;
    }

    private static string? SafeMetadataValue(string? value)
    {
        if (LooksSensitiveValue(value))
            return null;

        value = SafeToken(value, MaxTextLength);
        if (string.IsNullOrWhiteSpace(value))
            return null;

        if (value.Contains('@') ||
            value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
            LooksSensitiveValue(value) ||
            value.Length > 120 && value.Count(static c => c is '-' or '_' or '.') < 3)
            return null;

        return value;
    }

    private static string CompleteMetadataPrefix(string json)
    {
        // Reserve the closing brace and keep only complete string properties, including their JSON escapes.
        var prefix = Encoding.UTF8.GetBytes(json[..(MaxMetadataJsonLength - 1)]);
        var reader = new Utf8JsonReader(prefix, isFinalBlock: false, state: default);
        var end = 1;
        while (reader.Read())
            if (reader.TokenType == JsonTokenType.String && reader.CurrentDepth == 1)
                end = (int)reader.BytesConsumed;
        return Encoding.UTF8.GetString(prefix, 0, end) + "}";
    }

    private static IReadOnlyDictionary<string, string> ReadMetadata(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new Dictionary<string, string>();

        try
        {
            // Earlier versions cut serialized metadata at the character limit, sometimes partway through a value.
            if (json.Length == MaxMetadataJsonLength && json[0] == '{' && json[^1] != '}')
                json = CompleteMetadataPrefix(json);
            var raw = JsonSerializer.Deserialize<Dictionary<string, string>>(json, JsonOptions)
                ?? new Dictionary<string, string>();
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (rawKey, rawValue) in raw)
            {
                var key = SafeDisplayToken(rawKey, 64);
                if (string.IsNullOrWhiteSpace(key) || IsSensitiveMetadataKey(key))
                    continue;

                var value = SafeMetadataValue(rawValue);
                if (!string.IsNullOrWhiteSpace(value))
                    result[key] = value;
            }

            return result;
        }
        catch
        {
            return new Dictionary<string, string>();
        }
    }

    private static bool IsSensitiveMetadataKey(string key)
        => SensitiveMetadataKeys.Contains(key) ||
           key.EndsWith("Email", StringComparison.OrdinalIgnoreCase) ||
           key.EndsWith("Token", StringComparison.OrdinalIgnoreCase) ||
           key.Contains("Invoice", StringComparison.OrdinalIgnoreCase) ||
           key.Contains("Checkout", StringComparison.OrdinalIgnoreCase) ||
           key.Contains("Biomarker", StringComparison.OrdinalIgnoreCase) ||
           key.Contains("Birth", StringComparison.OrdinalIgnoreCase) ||
           key.Contains("ProofUrl", StringComparison.OrdinalIgnoreCase);

    private static string? SafeDisplayToken(string? value, int maxLength)
    {
        // Filtering punctuation first can turn an email into an ordinary-looking label.
        if (LooksSensitiveValue(value)) return null;
        var token = SafeToken(value, maxLength);
        return token != value && LooksSensitiveValue(token) ? null : token;
    }

    private static string? RequestStatsSessionId(HttpContext? context)
        => SafeSessionId(context?.Request.Headers[StatsSessionHeaderName].FirstOrDefault());

    private static string? SafeSessionId(string? value)
        => SafeToken(value, MaxSessionIdLength);

    private static string? SafeCampaignValue(string? value)
    {
        if (LooksSensitiveValue(value)) return null;
        var token = SafeToken(value, MaxCampaignTextLength);
        return string.Equals(token, value?.Trim(), StringComparison.Ordinal) ? token : null;
    }

    private static bool LooksSensitiveValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var trimmed = value.Trim();
        var lower = trimmed.ToLowerInvariant();
        if (trimmed.Contains('@') || trimmed.Contains("%40", StringComparison.Ordinal) ||
            lower.StartsWith("http://", StringComparison.Ordinal) ||
            lower.StartsWith("https://", StringComparison.Ordinal) ||
            lower.StartsWith("data:", StringComparison.Ordinal) ||
            lower.Contains("secret", StringComparison.Ordinal) ||
            lower.Contains("bearer", StringComparison.Ordinal) ||
            lower.Contains("password", StringComparison.Ordinal) ||
            lower.Contains("access-token", StringComparison.Ordinal) ||
            lower.Contains("stop-token", StringComparison.Ordinal) ||
            lower.Contains("private-token", StringComparison.Ordinal) ||
            lower.Contains("invoice-", StringComparison.Ordinal) ||
            lower.Contains("tok_", StringComparison.Ordinal) ||
            lower.Contains("sk_", StringComparison.Ordinal))
            return true;

        if (lower.Contains("token", StringComparison.Ordinal) && trimmed.Length > 16)
            return true;

        if (trimmed.Length > 80 && trimmed.Count(static c => c == '.') >= 2)
            return true;

        return trimmed.Length >= 48 &&
               !trimmed.Any(char.IsWhiteSpace) &&
               trimmed.Any(char.IsLetter) &&
               trimmed.Any(char.IsDigit);
    }

    private static string? SafeToken(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var cleaned = value.Trim();
        if (cleaned.Length > maxLength)
            cleaned = cleaned[..maxLength];

        StringBuilder? filtered = null;
        for (var i = 0; i < cleaned.Length; i++)
        {
            var c = cleaned[i];
            if (char.IsLetterOrDigit(c) || c is '_' or '-' or '.' or '/' or ':' or ' ' or '$')
                filtered?.Append(c);
            else
                filtered ??= new StringBuilder(cleaned.Length).Append(cleaned, 0, i);
        }

        return (filtered?.ToString() ?? cleaned).Trim();
    }

    private static string BuildHash(string prefix, string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"site-stats-v1:{value}"));
        return $"{prefix}-{Convert.ToHexString(bytes, 0, 4)}";
    }

    private static string? SafeDomain(string? value)
        => Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == "android-app"
            ? AiReferralPolicy.NormalizeHost(uri.Host)
            : AiReferralPolicy.NormalizeHost(value);

    private static string NormalizeSource(string? source, string? referrerDomain, string? utmSource = null)
    {
        if (AiReferralPolicy.Classify(referrerDomain, utmSource) is not null) return "ai";
        // Client-supplied source labels alone do not establish AI attribution.
        var label = SafeDisplayToken(source, MaxTextLength);
        if (label?.StartsWith("ai", StringComparison.OrdinalIgnoreCase) == true) label = null;
        if (IsInternalReferrerDomain(referrerDomain))
            return "internal";

        if (IsEmailReferrerDomain(referrerDomain))
            return "email";

        return label
            ?? ClassifyExternalReferrer(referrerDomain)
            ?? "direct";
    }

    private static string? ClassifyExternalReferrer(string? referrerDomain)
    {
        if (string.IsNullOrWhiteSpace(referrerDomain))
            return null;

        var normalized = referrerDomain.Trim().ToLowerInvariant();
        if (IsEmailReferrerDomain(normalized))
            return "email";

        if (normalized.Contains("google", StringComparison.Ordinal) ||
            normalized.Contains("bing", StringComparison.Ordinal) ||
            normalized.Contains("duckduckgo", StringComparison.Ordinal) ||
            normalized.Contains("yahoo", StringComparison.Ordinal) ||
            normalized.Contains("brave", StringComparison.Ordinal) ||
            normalized.Contains("search", StringComparison.Ordinal))
        {
            return "search";
        }

        if (normalized.Contains("x.com", StringComparison.Ordinal) ||
            normalized.Contains("twitter", StringComparison.Ordinal) ||
            normalized.Contains("facebook", StringComparison.Ordinal) ||
            normalized.Contains("instagram", StringComparison.Ordinal) ||
            normalized.Contains("threads", StringComparison.Ordinal) ||
            normalized.Contains("youtube", StringComparison.Ordinal) ||
            normalized.Contains("linkedin", StringComparison.Ordinal) ||
            normalized.Contains("reddit", StringComparison.Ordinal) ||
            normalized.Contains("slack", StringComparison.Ordinal))
        {
            return "social";
        }

        return "referral";
    }

    private static bool IsEmailReferrerDomain(string? referrerDomain)
    {
        if (string.IsNullOrWhiteSpace(referrerDomain))
            return false;

        var normalized = referrerDomain.Trim().ToLowerInvariant();
        return string.Equals(normalized, "com.google.android.gm", StringComparison.Ordinal) ||
               normalized.StartsWith("mail.", StringComparison.Ordinal) ||
               normalized.Contains(".mail.", StringComparison.Ordinal) ||
               normalized.Contains("gmail", StringComparison.Ordinal) ||
               normalized.Contains("outlook", StringComparison.Ordinal) ||
               normalized.Contains("hotmail", StringComparison.Ordinal) ||
               normalized.Contains("protonmail", StringComparison.Ordinal) ||
               normalized.Contains("proton.me", StringComparison.Ordinal) ||
               normalized.Contains("fastmail", StringComparison.Ordinal) ||
               normalized.Contains("icloud", StringComparison.Ordinal) ||
               normalized.Contains("mail.yahoo", StringComparison.Ordinal) ||
               normalized.Contains("yahoomail", StringComparison.Ordinal);
    }

    private static bool IsInternalReferrerDomain(string? referrerDomain)
    {
        if (string.IsNullOrWhiteSpace(referrerDomain))
            return false;

        var normalized = referrerDomain.Trim().ToLowerInvariant();
        if (normalized.StartsWith("www.", StringComparison.Ordinal))
            normalized = normalized[4..];

        return InternalReferrerDomains.Contains(referrerDomain) || string.Equals(normalized, "longevityworldcup.com", StringComparison.Ordinal);
    }

    private static string? DetectDeviceClass(HttpContext? context)
    {
        var ua = context?.Request.Headers.UserAgent.ToString() ?? string.Empty;
        if (ua.Contains("Mobi", StringComparison.OrdinalIgnoreCase)) return "mobile";
        if (ua.Contains("Tablet", StringComparison.OrdinalIgnoreCase) || ua.Contains("iPad", StringComparison.OrdinalIgnoreCase)) return "tablet";
        return string.IsNullOrWhiteSpace(ua) ? "unknown" : "desktop";
    }

    private static string? DetectBrowserFamily(HttpContext? context)
    {
        var ua = context?.Request.Headers.UserAgent.ToString() ?? string.Empty;
        if (ua.Contains("Edg/", StringComparison.OrdinalIgnoreCase)) return "Edge";
        if (ua.Contains("Chrome/", StringComparison.OrdinalIgnoreCase)) return "Chrome";
        if (ua.Contains("Firefox/", StringComparison.OrdinalIgnoreCase)) return "Firefox";
        if (ua.Contains("Safari/", StringComparison.OrdinalIgnoreCase)) return "Safari";
        return string.IsNullOrWhiteSpace(ua) ? "unknown" : "other";
    }

    private static string EncodeDashboardEventCursor(
        DashboardEventPosition position,
        DateTimeOffset from,
        DateTimeOffset to,
        SiteStatisticsDashboardQuery query)
    {
        var cursor = new DashboardEventCursor(
            position.OccurredAtUtc,
            position.Id,
            from.ToString("O", CultureInfo.InvariantCulture),
            to.ToString("O", CultureInfo.InvariantCulture),
            NormalizeFilter(query.Flow),
            NormalizeFilter(query.Device),
            NormalizeFilter(query.Source));
        return WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(cursor, JsonOptions));
    }

    private static DashboardEventPosition GetDashboardPageBoundary(
        string? cursor,
        DateTimeOffset from,
        DateTimeOffset to,
        SiteStatisticsDashboardQuery query)
    {
        // No event ID sorts before the empty string, so this excludes the end instant.
        var end = new DashboardEventPosition(to.ToString("O", CultureInfo.InvariantCulture), string.Empty);
        if (string.IsNullOrWhiteSpace(cursor)) return end;

        try
        {
            var decoded = JsonSerializer.Deserialize<DashboardEventCursor>(
                WebEncoders.Base64UrlDecode(cursor),
                JsonOptions);
            if (decoded is null)
                throw new FormatException();

            if (!DateTimeOffset.TryParse(
                    decoded.OccurredAtUtc,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal,
                    out _) ||
                decoded.Id is not { Length: 32 } ||
                !decoded.Id.All(Uri.IsHexDigit) ||
                !string.Equals(decoded.FromUtc, from.ToString("O", CultureInfo.InvariantCulture), StringComparison.Ordinal) ||
                !string.Equals(decoded.ToUtc, end.OccurredAtUtc, StringComparison.Ordinal) ||
                !string.Equals(decoded.Flow, NormalizeFilter(query.Flow), StringComparison.Ordinal) ||
                !string.Equals(decoded.Device, NormalizeFilter(query.Device), StringComparison.Ordinal) ||
                !string.Equals(decoded.Source, NormalizeFilter(query.Source), StringComparison.Ordinal))
            {
                throw new FormatException();
            }

            return string.CompareOrdinal(decoded.OccurredAtUtc, end.OccurredAtUtc) < 0
                ? new DashboardEventPosition(decoded.OccurredAtUtc, decoded.Id) : end;
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or JsonException)
        {
            throw new ArgumentException("The dashboard event cursor is invalid.", nameof(cursor), ex);
        }
    }

    private static DateTimeOffset ResolveFrom(string? range, DateTimeOffset now)
        => (range ?? "30d").Trim().ToLowerInvariant() switch
        {
            "today" => new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero),
            "7d" => now.AddDays(-7),
            "90d" => now.AddDays(-90),
            "season" => new DateTimeOffset(now.Year, 1, 1, 0, 0, 0, TimeSpan.Zero),
            "alltime" or "all-time" => AllTimeDashboardStartUtc,
            "30d" or _ => now.Subtract(DefaultDashboardRange)
        };

    private static bool IsAllTimeRange(string? range)
        => string.Equals(range?.Trim(), "alltime", StringComparison.OrdinalIgnoreCase)
            || string.Equals(range?.Trim(), "all-time", StringComparison.OrdinalIgnoreCase);

    private static string NormalizeFilter(string? value)
        => string.IsNullOrWhiteSpace(value) || string.Equals(value, "all", StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : value.Trim();

    private static string RoundToMinute(string value)
        => DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dto)
            ? new DateTimeOffset(dto.Year, dto.Month, dto.Day, dto.Hour, dto.Minute, 0, TimeSpan.Zero).ToString("O", CultureInfo.InvariantCulture)
            : value;

    private static string ReadString(SqliteDataReader reader, int ordinal)
        => reader.IsDBNull(ordinal) ? string.Empty : reader.GetString(ordinal);

    private static string? ReadNullableString(SqliteDataReader reader, int ordinal)
        => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static void Add(SqliteCommand cmd, string name, object? value)
        => cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);

    private static void AddTrafficFilterParameters(
        SqliteCommand cmd,
        DateTimeOffset from,
        DateTimeOffset to,
        SiteStatisticsDashboardQuery query)
    {
        Add(cmd, "@from", from.ToString("O", CultureInfo.InvariantCulture));
        Add(cmd, "@to", to.ToString("O", CultureInfo.InvariantCulture));
        Add(cmd, "@flow", NormalizeFilter(query.Flow));
        Add(cmd, "@device", NormalizeFilter(query.Device));
        Add(cmd, "@source", NormalizeFilter(query.Source));
    }

    private sealed class MutableTrafficPage
    {
        public HashSet<string> Sessions { get; } = new(StringComparer.Ordinal);
        public long PageViews { get; set; }
    }

    private sealed record DashboardEventCursor(
        string OccurredAtUtc,
        string Id,
        string FromUtc,
        string ToUtc,
        string Flow,
        string Device,
        string Source);

    private sealed record DashboardEventPosition(string OccurredAtUtc, string Id);

    private sealed record DashboardEventPageResult(
        IReadOnlyList<SiteStatisticsDashboardEvent> Events,
        SiteStatisticsDashboardEventPage Page);
}

internal sealed record SessionFirstTouch(
    string? LandingRoute,
    string? FirstReferrerDomain,
    string FirstSource,
    string? FirstCampaign,
    string? FirstUtmSource,
    string? FirstUtmMedium,
    string? FirstUtmCampaign,
    string? FirstUtmTerm,
    string? FirstUtmContent);

internal sealed record RouteProjection(string? Route, string? EntryMode);

internal sealed record QueuedSiteStatisticEvent(
    string Id,
    string OccurredAtUtc,
    string SessionHash,
    string? ActorHash,
    string EventName,
    string? Flow,
    string? Route,
    string? Component,
    string? Step,
    string? Outcome,
    string? ErrorCode,
    long? DurationMs,
    string? DeviceClass,
    string? BrowserFamily,
    string? ReferrerDomain,
    string? Source,
    string? LandingRoute,
    string? FirstReferrerDomain,
    string? FirstSource,
    string? FirstCampaign,
    string? FirstUtmSource,
    string? FirstUtmMedium,
    string? FirstUtmCampaign,
    string? FirstUtmTerm,
    string? FirstUtmContent,
    bool HasExplicitFirstTouch,
    string? MetadataJson);

public sealed class SiteStatisticsEventRequest
{
    public string? EventName { get; set; }
    public string? SessionId { get; set; }
    public string? Flow { get; set; }
    public string? Route { get; set; }
    public string? Component { get; set; }
    public string? Step { get; set; }
    public string? Outcome { get; set; }
    public string? ErrorCode { get; set; }
    public long? DurationMs { get; set; }
    public string? DeviceClass { get; set; }
    public string? BrowserFamily { get; set; }
    public string? ReferrerDomain { get; set; }
    public string? Source { get; set; }
    public string? LandingRoute { get; set; }
    public string? FirstReferrerDomain { get; set; }
    public string? FirstSource { get; set; }
    public string? FirstCampaign { get; set; }
    public string? FirstUtmSource { get; set; }
    public string? FirstUtmMedium { get; set; }
    public string? FirstUtmCampaign { get; set; }
    public string? FirstUtmTerm { get; set; }
    public string? FirstUtmContent { get; set; }
    public Dictionary<string, JsonElement>? Metadata { get; set; }
}

public sealed class SiteStatisticsDashboardQuery
{
    public string? Range { get; set; }
    public string? Flow { get; set; }
    public string? Device { get; set; }
    public string? Source { get; set; }
    public int? Limit { get; set; }
}

public sealed class SiteStatisticsDashboardEventsPageQuery
{
    public DateTimeOffset? FromUtc { get; set; }
    public DateTimeOffset? ToUtc { get; set; }
    public string? Flow { get; set; }
    public string? Device { get; set; }
    public string? Source { get; set; }
    public int? Limit { get; set; }
    public string? Cursor { get; set; }
}

public sealed record SiteStatisticsDashboardResponse(
    string GeneratedAtUtc,
    SiteStatisticsDashboardFilters Filters,
    SiteStatisticsTrafficSummary TrafficSummary,
    IReadOnlyList<SiteStatisticsDashboardEvent> Events,
    IReadOnlyList<SiteStatisticsDashboardEvent> PreviousEvents,
    SiteStatisticsDashboardEventPage EventsPage,
    SiteStatisticsDashboardEventPage PreviousEventsPage,
    SiteStatisticsAiReport AiReferrals);

public sealed record SiteStatisticsDashboardEventsPageResponse(
    IReadOnlyList<SiteStatisticsDashboardEvent> Events,
    SiteStatisticsDashboardEventPage Page);

public sealed record SiteStatisticsDashboardEventPage(
    bool HasMore,
    string? NextCursor);

public sealed record SiteStatisticsDashboardFilters(
    string Range,
    string? Flow,
    string? Device,
    string? Source,
    string FromUtc,
    string ToUtc,
    string PreviousFromUtc,
    string PreviousToUtc,
    int Limit);

public sealed record SiteStatisticsDashboardEvent(
    string OccurredAtUtc,
    string SessionHash,
    string? ActorHash,
    string EventName,
    string? Flow,
    string? Route,
    string? Component,
    string? Step,
    string? Outcome,
    string? ErrorCode,
    long? DurationMs,
    string? DeviceClass,
    string? BrowserFamily,
    string? ReferrerDomain,
    string? Source,
    string? LandingRoute,
    string? FirstReferrerDomain,
    string? FirstSource,
    string? FirstCampaign,
    string? FirstUtmSource,
    string? FirstUtmMedium,
    string? FirstUtmCampaign,
    string? FirstUtmTerm,
    string? FirstUtmContent,
    IReadOnlyDictionary<string, string> Metadata,
    string? AiProvider = null,
    string? AiAttributionBasis = null);

public sealed record SiteStatisticsTrafficSummary(
    SiteStatisticsTrafficTotals Totals,
    SiteStatisticsTrafficTotals PreviousTotals,
    SiteStatisticsTrafficTotals CleanTotals,
    SiteStatisticsTrafficQuality Quality,
    IReadOnlyList<SiteStatisticsTrafficDailyPoint> Daily,
    IReadOnlyList<SiteStatisticsTrafficPage> TopPages,
    IReadOnlyList<SiteStatisticsTrafficBreakdown> Sources,
    IReadOnlyList<SiteStatisticsTrafficBreakdown> Referrers,
    IReadOnlyList<SiteStatisticsTrafficBreakdown> Devices,
    IReadOnlyList<SiteStatisticsTrafficBreakdown> Browsers,
    SiteStatisticsTrafficOutcomes Outcomes);

public sealed record SiteStatisticsTrafficOutcomes(
    long Actions,
    long Sessions,
    long CalculatorResults,
    long NewApplications,
    long ChallengeSignups,
    long ResultUploads,
    long ProfileEdits,
    long UnknownSubmissions);

public sealed record SiteStatisticsTrafficTotals(
    long Sessions,
    long PageViews,
    long Events);

public sealed record SiteStatisticsTrafficQuality(
    long RawSessions,
    long CleanSessions,
    long NoisySessions,
    long TopSessionEvents,
    double TopSessionShare,
    long RepeatedPageViewSessions,
    long PageViewDominantSessions,
    long NoisyPageViews,
    double NoisyPageViewShare);

public sealed record SiteStatisticsTrafficDailyPoint(
    string Day,
    long Sessions,
    long PageViews,
    long Events,
    long SuccessSessions,
    long SuccessActions);

public sealed record SiteStatisticsTrafficPage(
    string Route,
    long Sessions,
    long PageViews);

public sealed record SiteStatisticsTrafficBreakdown(
    string Label,
    long Sessions,
    long PageViews,
    long Events);
