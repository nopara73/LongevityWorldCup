using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.Sqlite;

namespace LongevityWorldCup.Website.Business;

public sealed partial class SiteStatisticsService
{
    private const int DefaultDashboardLimit = 2500;
    private const int MaxDashboardLimit = 5000;
    private const string PageViewEventNamesSql = "'site_page_viewed','onboarding_entry_viewed','onboarding_page_viewed','challenge_page_viewed'";
    private const string SuccessActionEventNamesSql = "'calculator_result_generated','application_submit_succeeded','application_submit_accepted','challenge_signup_succeeded'";
    // A session is one first-touch snapshot. Only events without a session
    // can supply their own source or referrer.
    private const string EffectiveSourceSql = "CASE WHEN s.SessionHash IS NULL THEN e.Source ELSE s.FirstSource END";
    private const string EffectiveReferrerSql = "CASE WHEN s.SessionHash IS NULL THEN e.ReferrerDomain ELSE s.FirstReferrerDomain END";
    // With no campaign source or referrer, direct traffic needs no provider or
    // channel lookup. Keep all other labels subject to the attribution policy.
    private const string NoAttributionSql = "s.FirstUtmSource IS NULL AND " + EffectiveReferrerSql + " IS NULL";
    private const string ChannelSql = "CASE WHEN " + NoAttributionSql + " AND coalesce(" + EffectiveSourceSql + ", 'direct') = 'direct' " +
        "THEN 'direct' ELSE stats_channel(" + EffectiveSourceSql + ", " + EffectiveReferrerSql + ", s.FirstUtmSource) END";
    private const string ProviderSql = "CASE WHEN " + NoAttributionSql + " THEN NULL ELSE stats_ai_provider(" + EffectiveReferrerSql + ", s.FirstUtmSource) END";
    private const string SessionJoinSql = "LEFT JOIN SiteStatisticSessions s ON s.SessionHash = e.SessionHash";
    private const string SourceLabelSql = "CASE WHEN substr(Channel, 1, 3) = 'ai:' THEN 'ai' ELSE Channel END";
    private const string ReferrerLabelSql = "coalesce(nullif(Referrer, ''), " + SourceLabelSql + ")";
    private static readonly TimeSpan DefaultDashboardRange = TimeSpan.FromDays(30);
    private static readonly DateTimeOffset AllTimeDashboardStartUtc = DateTimeOffset.UnixEpoch;
    private readonly SemaphoreSlim _dashboardGate = new(1, 1);

    public Task<SiteStatisticsDashboardResponse> GetDashboardAsync(SiteStatisticsDashboardQuery query,
        CancellationToken ct = default, bool includeEvents = true)
        => ReadDashboardAsync(sqlite =>
        {
            var now = DateTimeOffset.UtcNow;
            var from = ResolveFrom(query.Range, now);
            var previousFrom = IsAllTimeRange(query.Range) ? from : from - (now - from);
            var limit = Math.Clamp(query.Limit ?? DefaultDashboardLimit, 1, MaxDashboardLimit);

            var previousTotals = previousFrom == from
                ? new SiteStatisticsTrafficTotals(0, 0, 0)
                : ReadTrafficTotals(sqlite, previousFrom, from, query);
            PrepareTrafficWindow(sqlite, from, now, query);
            var trafficSummary = ReadTrafficSummary(sqlite, previousTotals);
            var aiReferrals = ReadAiReferrals(sqlite, from, now);

            // Totals and events share the same snapshot and filters. Avoid
            // scanning an entire window again to construct an empty first page.
            var events = !includeEvents || trafficSummary.Totals.Events == 0
                ? DashboardEventPageResult.Empty
                : ReadDashboardEvents(sqlite, from, now, query, limit);
            var previousEvents = !includeEvents || previousTotals.Events == 0
                ? DashboardEventPageResult.Empty
                : ReadDashboardEvents(sqlite, previousFrom, from, query, limit);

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
                AiReferrals: aiReferrals,
                CanViewEvents: includeEvents);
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
        string? Provider(string? host, string? tag)
        {
            var key = (host, tag);
            if (providers.TryGetValue(key, out var value)) return value;
            value = AiReferralPolicy.Classify(host, tag)?.Provider;
            if (providers.Count < limit) providers.Add(key, value);
            return value;
        }

        sqlite.CreateFunction<string?, string?, string?>("stats_ai_provider", Provider, isDeterministic: true);
        sqlite.CreateFunction<string?, string?, string?, string>("stats_channel", (source, host, tag) =>
        {
            var key = (source, host, tag);
            if (sources.TryGetValue(key, out var value)) return value;
            value = Provider(host, tag) is { } provider
                ? "ai:" + provider
                : NonAiSource(source, host);
            if (sources.Count < limit) sources.Add(key, value);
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
            {{SessionJoinSql}}
            WHERE e.OccurredAtUtc >= @from
              AND (e.OccurredAtUtc, e.Id) < (@beforeUtc, @beforeId)
              {{TrafficFilters(cmd, query)}}
            ORDER BY e.OccurredAtUtc DESC, e.Id DESC
            LIMIT @fetchLimit;
            """;
        Add(cmd, "@from", from.ToString("O", CultureInfo.InvariantCulture));
        Add(cmd, "@beforeUtc", before.OccurredAtUtc);
        Add(cmd, "@beforeId", before.Id);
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
                FirstSource: aiReferral is null ? NonAiSource(ReadNullableString(reader, hasSession ? 19 : 15), firstReferrerDomain) : "ai",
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
            Sources: ReadTrafficBreakdown(sqlite, SourceLabelSql),
            Referrers: ReadTrafficBreakdown(sqlite, ReferrerLabelSql),
            Devices: ReadTrafficBreakdown(sqlite, "Device"),
            Browsers: ReadTrafficBreakdown(sqlite, "Browser"),
            Outcomes: ReadTrafficOutcomes(sqlite));
    }

    // The connection lives for a single report. Filter and classify its current
    // window once, and keep raw metadata and actor identifiers out of the projection.
    // A session rowid is unique inside this snapshot. Legacy events can lack a
    // matching session, so keep their keys distinct from numeric rowids.
    private static void PrepareTrafficWindow(SqliteConnection sqlite, DateTimeOffset from, DateTimeOffset to,
        SiteStatisticsDashboardQuery query)
    {
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText = $$"""
            CREATE TEMP TABLE DashboardTraffic AS
            SELECT coalesce(s.rowid, 'legacy:' || e.SessionHash) AS SessionKey,
                   substr(e.OccurredAtUtc, 1, 10) AS Day, e.EventName, e.Route,
                   e.EventName IN ({{PageViewEventNamesSql}}) AS PageView,
                   e.EventName IN ({{SuccessActionEventNamesSql}}) AS SuccessAction,
                   CASE WHEN e.EventName = 'application_submit_succeeded' AND json_valid(e.MetadataJson)
                        THEN json_extract(e.MetadataJson, '$.submissionKind') END AS SubmissionKind,
                   {{ChannelSql}} AS Channel,
                   {{EffectiveReferrerSql}} AS Referrer,
                   coalesce(nullif(e.DeviceClass, ''), 'unknown') AS Device,
                   coalesce(nullif(e.BrowserFamily, ''), 'unknown') AS Browser
            FROM SiteStatisticEvents e
            {{SessionJoinSql}}
            WHERE e.OccurredAtUtc >= @from
              AND e.OccurredAtUtc < @to
              {{TrafficFilters(cmd, query, allTime: from == AllTimeDashboardStartUtc)}};
            """;
        AddTrafficWindow(cmd, from, to);
        cmd.ExecuteNonQuery();
    }

    private static SiteStatisticsTrafficOutcomes ReadTrafficOutcomes(SqliteConnection sqlite)
    {
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText = """
            SELECT COUNT(*), COUNT(DISTINCT SessionKey),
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
            {{(NormalizeFilter(query.Source).Length == 0 ? "" : SessionJoinSql)}}
            WHERE e.OccurredAtUtc >= @from
              AND e.OccurredAtUtc < @to
              {{TrafficFilters(cmd, query)}};
            """;
        AddTrafficWindow(cmd, from, to);

        using var reader = cmd.ExecuteReader();
        return reader.Read()
            ? new SiteStatisticsTrafficTotals(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2))
            : new SiteStatisticsTrafficTotals(0, 0, 0);
    }

    private static IReadOnlyList<SiteStatisticsTrafficDailyPoint> ReadDailyTraffic(SqliteConnection sqlite)
    {
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText = """
            SELECT Day, COUNT(DISTINCT SessionKey), SUM(PageView), COUNT(*),
                   COUNT(DISTINCT SessionKey) FILTER (WHERE SuccessAction), SUM(SuccessAction)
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
        // Older routes can still contain calculator queries and aliases. Count a
        // session once across all variants of the same public page.
        var pageIds = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        sqlite.CreateFunction<string?, int>("stats_page_id", route =>
        {
            var key = BuildRouteProjection(route).Route ?? "unknown";
            if (!pageIds.TryGetValue(key, out var id))
            {
                id = pageIds.Count;
                pageIds.Add(key, id);
            }
            return id;
        });

        using var cmd = sqlite.CreateCommand();
        cmd.CommandText = """
            WITH routes AS MATERIALIZED (
                SELECT Route, stats_page_id(Route) AS PageId
                FROM DashboardTraffic
                WHERE PageView
                GROUP BY Route
            )
            SELECT MIN(coalesce(e.Route, '')), COUNT(DISTINCT e.SessionKey), COUNT(*)
            FROM DashboardTraffic e
            JOIN routes r ON r.Route IS e.Route
            WHERE e.PageView
            GROUP BY r.PageId;
            """;

        var pages = new List<SiteStatisticsTrafficPage>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var route = BuildRouteProjection(ReadString(reader, 0)).Route ?? "unknown";
            pages.Add(new SiteStatisticsTrafficPage(route, reader.GetInt64(1), reader.GetInt64(2)));
        }

        return pages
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
            SELECT {column} AS Label, COUNT(DISTINCT SessionKey) AS Sessions, SUM(PageView) AS PageViews, COUNT(*) AS Events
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
                SELECT SessionKey, COUNT(*) AS Events, SUM(PageView) AS PageViews
                FROM DashboardTraffic
                GROUP BY SessionKey, coalesce(nullif(Route, ''), 'unknown')
            )
            SELECT SUM(Events), SUM(PageViews), MAX(PageViews)
            FROM route_totals
            GROUP BY SessionKey;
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

    // Only fixed expressions go into the SQL. All filter values are bound separately.
    private static string TrafficFilters(SqliteCommand cmd, SiteStatisticsDashboardQuery query, bool allTime = false)
    {
        var conditions = "";
        var flow = NormalizeFilter(query.Flow);
        if (flow.Length != 0)
        {
            // SQLite's unary + keeps bounded and paged reads on the time index.
            // Only the all-time aggregation benefits from scanning an entire flow.
            conditions += allTime ? " AND e.Flow = @flow" : " AND +e.Flow = @flow";
            Add(cmd, "@flow", flow);
        }
        var device = NormalizeFilter(query.Device);
        if (device.Length != 0)
        {
            conditions += " AND e.DeviceClass = @device";
            Add(cmd, "@device", device);
        }

        var source = NormalizeFilter(query.Source);
        if (source.Length == 0) return conditions;
        if (source == "ai") return conditions + " AND " + ProviderSql + " IS NOT NULL";
        if (source.StartsWith("ai:", StringComparison.Ordinal))
        {
            Add(cmd, "@provider", source[3..]);
            return conditions + " AND " + ProviderSql + " = @provider";
        }

        Add(cmd, "@source", source);
        return conditions + " AND " + ChannelSql + " = @source";
    }

    private static void AddTrafficWindow(SqliteCommand cmd, DateTimeOffset from, DateTimeOffset to)
    {
        Add(cmd, "@from", from.ToString("O", CultureInfo.InvariantCulture));
        Add(cmd, "@to", to.ToString("O", CultureInfo.InvariantCulture));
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
        SiteStatisticsDashboardEventPage Page)
    {
        public static DashboardEventPageResult Empty { get; } = new([], new(false, null));
    }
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
    SiteStatisticsAiReport AiReferrals,
    bool CanViewEvents = true);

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
