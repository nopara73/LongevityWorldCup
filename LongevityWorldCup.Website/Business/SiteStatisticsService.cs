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
    private const int MaxRouteLength = 1024;
    private const int MaxCampaignTextLength = 96;
    private const int MaxMetadataJsonLength = 4096;
    private const int MaxQueuedEvents = 2000;
    private const int FlushBatchSize = 250;
    private static readonly TimeSpan FlushInterval = TimeSpan.FromSeconds(1);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    // Only events sent to our endpoint by site-statistics-tracking, bioage-rank-preview and proof-helpers.
    // Application and Challenge receipts sent to Google Analytics are recorded locally by the server.
    private static readonly HashSet<string> ClientEventNames = new(StringComparer.Ordinal)
    {
        "site_page_viewed", "homepage_highlight_viewed", "homepage_highlight_clicked",
        "event_viewed", "event_link_clicked", "athlete_profile_viewed", "league_viewed",
        "client_error_observed", "api_request_failed",

        "onboarding_entry_viewed", "onboarding_page_viewed", "onboarding_clock_selected",
        "onboarding_challenge_selected", "onboarding_biomarker_requirements_opened",
        "calculator_form_visible", "calculator_used", "calculator_started",
        "calculator_field_touched", "calculator_field_completed", "calculator_required_progress_changed",
        "calculator_all_required_fields_completed", "calculator_validation_failed",
        "calculator_result_generated", "calculator_continue_clicked",
        "rank_preview_requested", "rank_preview_rendered", "rank_preview_failed",

        "biomarker_handoff_stored", "biomarker_handoff_found", "payment_offer_stored",
        "proof_flow_opened", "proof_flow_missing_handoff", "profile_picture_started",
        "proof_upload_clicked", "proof_camera_clicked", "proof_files_selected", "proof_file_rejected",
        "application_started", "application_stage_reached", "application_submit_clicked",
        "application_review_opened", "application_review_context_found", "application_review_context_missing",
        "payment_status_checked", "payment_status_failed",

        "challenge_page_viewed", "challenge_public_state_loaded", "challenge_confirmation_link_opened",
        "challenge_participant_page_opened", "challenge_participant_state_loaded", "challenge_participant_state_failed",
        "challenge_stop_email_clicked", "challenge_signup_started", "challenge_username_completed",
        "challenge_email_validation_failed", "challenge_signup_validation_failed", "challenge_identity_selected",
        "challenge_athlete_search_started", "challenge_athlete_search_result_selected",
        "challenge_timezone_picker_opened", "challenge_timezone_searched", "challenge_timezone_selected",
        "challenge_signup_submitted", "challenge_practice_checkin_started", "challenge_scored_checkin_started"
    };
    private static readonly HashSet<string> InternalReferrerDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "longevityworldcup.com",
        "www.longevityworldcup.com"
    };
    private static readonly HashSet<string> SensitiveQueryKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "token", "confirm", "stop", "accessToken", "stopToken", "invoiceId", "checkoutLink",
        "email", "accountEmail", "name", "displayName"
    };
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
        // Check the browser's raw values before sanitization and first-touch attribution.
        // Flows come from flowFromPath and the explicit overrides in site-statistics-tracking.ts.
        if (request?.EventName is not { Length: <= MaxEventNameLength } name || !ClientEventNames.Contains(name) ||
            request.Flow is not (null or "site" or "onboarding" or "pheno" or "bortz" or "application" or "challenge") ||
            (name == "client_error_observed" && !IsBrowserError(request)))
            return Task.CompletedTask;

        return RecordEventAsync(request, context, actorId: null, ct);
    }

    // Match source() in site-statistics-tracking.ts. Campaign tags are separate and AI attribution is server-side.
    internal static bool IsBrowserSource(string? source) => source is
        null or "" or "direct" or "campaign" or "internal" or "email" or "search" or "social" or "referral";

    // Match the window error listener and reportedErrorNames in site-statistics-tracking.ts.
    // The listener sends a known exception name or "error", never a message or custom fields.
    private static bool IsBrowserError(SiteStatisticsEventRequest request) => request is
    {
        Component: "client", Outcome: "failed", Step: null, Metadata: null or { Count: 0 },
        ErrorCode: "error" or "Error" or "TypeError" or "RangeError" or "SyntaxError" or "ReferenceError" or
            "URIError" or "EvalError" or "AggregateError" or "AbortError" or "TimeoutError" or "NetworkError" or
            "InvalidStateError" or "SecurityError" or "NotAllowedError" or "NotSupportedError" or
            "QuotaExceededError" or "DataCloneError"
    };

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
                if (touch is not null && IsBrowserSource(touch.FirstSource))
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
                    FirstTouchCaptured = max(SiteStatisticSessions.FirstTouchCaptured, excluded.FirstTouchCaptured)
                WHERE excluded.FirstSeenAtUtc < SiteStatisticSessions.FirstSeenAtUtc
                   OR (SiteStatisticSessions.FirstTouchCaptured = 0 AND excluded.FirstTouchCaptured = 1);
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

            void UpdateSession(QueuedSiteStatisticEvent item)
            {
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
            }

            // Only earlier timestamps and the first explicit browser touch can
            // change a session. SQLite applies the same guard across batches.
            var written = new Dictionary<string, QueuedSiteStatisticEvent>(events.Count, StringComparer.Ordinal);
            foreach (var item in events)
            {
                ct.ThrowIfCancellationRequested();
                if (!written.TryGetValue(item.SessionHash, out var prior) ||
                    string.CompareOrdinal(item.OccurredAtUtc, prior.OccurredAtUtc) < 0 ||
                    (item.HasExplicitFirstTouch && !prior.HasExplicitFirstTouch))
                {
                    UpdateSession(item);
                    written[item.SessionHash] = item;
                }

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

    private static readonly HashSet<string> CampaignKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "campaign", "utm_source", "utm_medium", "utm_campaign", "utm_term", "utm_content"
    };

    // Keep only the first value for each campaign field. The landing URL can
    // also contain a full set of calculator values, none of which belong here.
    private static Dictionary<string, string?>? ReadCampaign(string route)
    {
        var landing = WithoutFragment(route);
        var queryStart = landing.IndexOf('?');
        if (queryStart < 0) return null;

        var keys = CampaignKeys.GetAlternateLookup<ReadOnlySpan<char>>();
        Dictionary<string, string?>? result = null;
        foreach (var pair in new QueryStringEnumerable(landing.AsMemory(queryStart + 1)))
        {
            if (!keys.TryGetValue(pair.DecodeName().Span, out var key)) continue;
            result ??= new();
            if (!result.ContainsKey(key))
                result.Add(key, SafeCampaignValue(pair.DecodeValue().ToString()));
        }
        return result;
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

        var parameters = ReadCampaign(landingRouteRaw);
        string? Campaign(string? value, string key) => SafeCampaignValue(value) ?? parameters?.GetValueOrDefault(key);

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

        var query = route.AsMemory(queryStart + 1);
        if (IsBioageCalculatorPath(path))
            return new RouteProjection(path, ResolveBioageEntryMode(query));

        // Store complete redacted labels only. Repeating a short key should not
        // expand one navigation into kilobytes of analytics or dashboard text.
        const string placeholder = "=redacted";
        StringBuilder? projection = null;
        foreach (var range in query.Span.Split('&'))
        {
            var part = query.Span[range].Trim();
            if (part.IsEmpty) continue;
            var equals = part.IndexOf('=');
            var key = Uri.UnescapeDataString(equals < 0 ? part : part[..equals]);
            var safeKey = SafeDisplayToken(key, 32);
            if (string.IsNullOrWhiteSpace(safeKey) || SensitiveQueryKeys.Contains(safeKey)) continue;

            projection ??= new StringBuilder(path);
            if (projection.Length + 1 + safeKey.Length + placeholder.Length > MaxRouteLength) break;
            projection.Append(projection.Length == path.Length ? '?' : '&').Append(safeKey).Append(placeholder);
        }
        return new RouteProjection(projection?.ToString() ?? path, null);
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

    private static string? ResolveBioageEntryMode(ReadOnlyMemory<char> query)
    {
        var prefillKeys = BioagePrefillQueryKeys.GetAlternateLookup<ReadOnlySpan<char>>();
        bool update = false, discount = false, prefilled = false;
        foreach (var pair in new QueryStringEnumerable(query))
        {
            var key = pair.DecodeName().Span;
            if (key.Equals("fake", StringComparison.OrdinalIgnoreCase))
            {
                if (IsSet(pair.DecodeValue().Span)) return "fake";
            }
            else if (key.Equals("update", StringComparison.OrdinalIgnoreCase))
                update |= IsSet(pair.DecodeValue().Span);
            else if (key.Equals("discount", StringComparison.OrdinalIgnoreCase) || key.Equals("freepass", StringComparison.OrdinalIgnoreCase))
                discount |= !pair.DecodeValue().Span.IsWhiteSpace();
            else
                prefilled |= prefillKeys.Contains(key);
        }
        return update ? "update" : discount ? "discount" : prefilled ? "prefilled" : null;

        static bool IsSet(ReadOnlySpan<char> value) =>
            !value.SequenceEqual("0") && !value.Equals("false", StringComparison.OrdinalIgnoreCase);
    }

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
        if (value.AsSpan().Trim().Length > MaxCampaignTextLength || LooksSensitiveValue(value)) return null;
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
        return AiReferralPolicy.Classify(referrerDomain, utmSource) is null
            ? NonAiSource(source, referrerDomain)
            : "ai";
    }

    private static string NonAiSource(string? source, string? referrerDomain)
    {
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

    private static string ReadString(SqliteDataReader reader, int ordinal)
        => reader.IsDBNull(ordinal) ? string.Empty : reader.GetString(ordinal);

    private static string? ReadNullableString(SqliteDataReader reader, int ordinal)
        => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static void Add(SqliteCommand cmd, string name, object? value)
        => cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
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
