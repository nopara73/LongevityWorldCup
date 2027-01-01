using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Microsoft.Data.Sqlite;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

public record EventItem(string Id, EventType Type, string Text, DateTime OccurredAtUtc, double Relevance, bool VisibleOnWebsite)
{
    internal string? RestorationsJson { get; init; }
    internal bool IsAthleteMedia { get; init; }
    internal string? MediaUrl => IsAthleteMedia ? CustomEventMarkup.GetSingleHyperlink(Text) : null;

    public JsonObject ToJson(AssetVersionProvider? assetVersions = null)
    {
        var json = new JsonObject
        {
            ["Id"] = Id,
            ["Type"] = (int)Type,
            ["Text"] = Text,
            ["OccurredAt"] = OccurredAtUtc.ToString("o"),
            ["Relevance"] = Relevance,
            ["VisibleOnWebsite"] = VisibleOnWebsite
        };
        if (RestorationsJson is not null)
            json["Restorations"] = JsonNode.Parse(RestorationsJson);
        if (MediaUrl is { } source)
            json["MediaUrl"] = source;
        if (Type == EventType.CustomEvent && Id == CompetitionRuling.MacLeod.Id.ToString("N"))
        {
            const string image = "/assets/content-images/macleod-amendment.png";
            json["Artwork"] = new JsonObject
            {
                ["ImageUrl"] = SitemapService.SiteBaseUrl + (assetVersions?.AppendVersion(image) ?? image),
                ["AltText"] = "Rule 05, the MacLeod Amendment. Competitors may reduce their own biological age. They may not reduce another competitor’s life expectancy.",
                ["LinkUrl"] = SitemapService.SiteBaseUrl + CompetitionRuling.Amendment
            };
        }
        else if (Type == EventType.CustomEvent && CustomEventArtwork.ForLinkedPage(Text) is { } artwork)
            json["Artwork"] = new JsonObject
            {
                ["ImageUrl"] = artwork.PublicUrl(assetVersions),
                ["AltText"] = artwork.AltText,
                ["LinkUrl"] = CustomEventMarkup.GetSingleHyperlink(Text)
            };
        return json;
    }
}

internal sealed record RankedSocialEvent(string Id, EventType Type, string Text, DateTime OccurredAtUtc,
    double Relevance, bool VisibleOnWebsite, SocialHeadline Headline);

public enum EventType
{
    General = 0,
    Joined = 1,
    NewRank = 2,
    DonationReceived = 3,
    AthleteCountMilestone = 4,
    BadgeAward = 5,
    CustomEvent = 6,
    SeasonFinalResult = 7,
    LongevitymaxxingChallengeResult = 8,
    BecamePro = 9,
    BiologicalAgeImproved = 10,
    CrowdAgeTop10Change = 11,
    AgeImprovementTop10Change = 12,
    TestResultAccepted = 13,
    PhenoAgeTop10Change = 14
}

public sealed record CustomEventDeliveryTargets(
    bool SendToWebpage,
    bool SendToSlack,
    bool SendToX,
    bool SendToThreads,
    bool SendToFacebook,
    bool SendToMastodon = false,
    bool SendToNostr = false,
    bool SendToReddit = false,
    bool SendToBluesky = false,
    bool SendToWebPush = false,
    bool SendToInstagram = false,
    bool SendToTelegram = false)
{
    public CustomEventStorageFlags ToStorageFlags() => new(
        VisibleOnWebsite: SendToWebpage ? 1 : 0,
        SlackProcessed: SendToSlack ? 0 : 1,
        XProcessed: SendToX ? 0 : 1,
        ThreadsProcessed: SendToThreads ? 0 : 1,
        FacebookProcessed: SendToFacebook ? 0 : 1);
}

public sealed record CustomEventStorageFlags(
    int VisibleOnWebsite,
    int SlackProcessed,
    int XProcessed,
    int ThreadsProcessed,
    int FacebookProcessed)
{
    public static CustomEventStorageFlags ForDefaultCustomEvent(
        bool visibleOnWebsite,
        bool xConfigured,
        bool threadsConfigured,
        bool facebookConfigured) => new(
            VisibleOnWebsite: visibleOnWebsite ? 1 : 0,
            SlackProcessed: 0,
            XProcessed: xConfigured ? 0 : 1,
            ThreadsProcessed: threadsConfigured ? 0 : 1,
            FacebookProcessed: facebookConfigured ? 0 : 1);
}

public sealed class NonRetryableCustomEventDispatchException : Exception
{
    public NonRetryableCustomEventDispatchException(string message) : base(message)
    {
    }

    public NonRetryableCustomEventDispatchException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

public sealed partial class EventDataService : BackgroundService
{
    private const double DefaultRelevanceJoined = 5d;
    private const double DefaultRelevanceNewRank = 10d;
    private const double DefaultRelevanceDonation = 9d;
    private const double DefaultRelevanceAthleteMilestone = 8d;
    private const double DefaultRelevanceBadgeAward = 8d;
    private const double DefaultRelevanceLongevitymaxxingChallengeResult = 9d;
    private const double DefaultRelevanceBecamePro = 9d;
    private const double DefaultRelevanceBiologicalAgeImproved = 9d;
    private const double DefaultRelevanceCrowdAgeTop10Change = 8d;
    private const double DefaultRelevanceAgeImprovementTop10Change = 10d;
    private const double DefaultRelevanceSeasonFinalResult = 2d;
    private const double DefaultRelevanceCustomEvent = 15d;
    private const int MaxCustomEventRetries = 3;
    private enum CustomEventOutcome { Retry = 0, Processed = 1, Held = 3 }
    private const int MinimumActiveAthleteSlugCountForEventCleanup = 10;
    private static readonly TimeSpan AmateurAgeReductionGraduationCleanupWindow = TimeSpan.FromHours(2);

    private readonly DatabaseManager _db;
    private readonly SlackEventService _slackEvents;
    private readonly XEventService _xEvents;
    private readonly ThreadsEventService _threadsEvents;
    private readonly FacebookEventService _facebookEvents;
    private readonly ILogger<EventDataService> _log;
    private readonly bool _dispatchConfigured;
    private volatile bool _enableEventDispatch;
    // SQLite holds the work. A single wakeup covers all changes since the
    // last scan, including changes made while a provider was responding.
    private readonly Channel<bool> _dispatchRequests = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { SingleReader = true });
    private readonly AthleteDataCorrections _corrections;
    private readonly AssetVersionProvider? _assetVersions;
    private readonly TimeProvider _clock;
    private long? _cachedPublicRevision;

    // An immediate attempt can be followed by a daily job on another thread.
    private readonly ConcurrentDictionary<(string Id, string Platform), int> _customEventRetryCount = new();

    internal sealed class PublicFeedSnapshot(JsonArray events, IReadOnlyList<EventItem> items,
        Dictionary<string, EventItem> highlights, DateTime? nextPublicationUtc = null)
    {
        public JsonArray Events { get; } = events;
        // Preserve the typed view of the same public snapshot for in-process readers.
        public IReadOnlyList<EventItem> Items { get; } = items;
        internal EventSyndication Syndication { get; } = new(items);
        public DateTime? NextPublicationUtc { get; } = nextPublicationUtc;
        public IReadOnlyDictionary<string, EventItem> Highlights { get; } = highlights;
        public IReadOnlyDictionary<string, string> SlugsById { get; } = highlights.ToDictionary(pair => pair.Value.Id, pair => pair.Key, StringComparer.Ordinal);
        private readonly Lazy<PublicJsonSnapshot> _json = new(() => new(events));
        internal PublicJsonSnapshot Json => _json.Value;
        public string ETag => Json.ETag;
    }

    private PublicFeedSnapshot _publicFeed = new([], [], []);
    internal PublicFeedSnapshot PublicFeed
    {
        get
        {
            var current = Volatile.Read(ref _publicFeed);
            if (current.NextPublicationUtc is not { } due || due > _clock.GetUtcNow().UtcDateTime) return current;
            // Time can publish an announcement without a database write.
            RefreshPublicEvents();
            return Volatile.Read(ref _publicFeed);
        }
    }
    public JsonArray Events => PublicFeed.Events;

    public EventDataService(IWebHostEnvironment env, SlackEventService slackEvents, XEventService xEvents, ThreadsEventService threadsEvents, FacebookEventService facebookEvents, DatabaseManager db, ILogger<EventDataService> log, IConfiguration configuration, AthleteDataCorrections? corrections = null, Config? config = null, AssetVersionProvider? assetVersions = null, TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        _assetVersions = assetVersions;
        _slackEvents = slackEvents;
        _xEvents = xEvents;
        _threadsEvents = threadsEvents;
        _facebookEvents = facebookEvents;
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _log = log;
        _dispatchConfigured = configuration.GetValue("EnableEventDispatch", !env.IsDevelopment());
        _corrections = corrections ?? new AthleteDataCorrections();

        var dataDir = EnvironmentHelpers.GetDataDir();
        Directory.CreateDirectory(dataDir);

        _db.Run(InitializeEventSchema);
        _db.Run(FormSubmission.Initialize);

        InitializeCrowdAgeAnnouncements();
        SocialDeliveryStore.InitializeChannel(_db, SocialDeliveryStore.Mastodon);
        SocialDeliveryStore.InitializeChannel(_db, SocialDeliveryStore.Nostr);
        SocialDeliveryStore.InitializeChannel(_db, SocialDeliveryStore.Bluesky);
        SocialDeliveryStore.InitializeChannel(_db, SocialDeliveryStore.WebPush);
        SocialDeliveryStore.InitializeChannel(_db, SocialDeliveryStore.Instagram);
        if (config?.Telegram is not null)
            SocialDeliveryStore.InitializeChannel(_db, SocialDeliveryStore.Telegram, baselineSelectedTargets: true);

        ReloadIntoCache();

        _db.DatabaseChanged += OnDatabaseChanged;
    }

    // Startup reconciliation can change the database. Do not claim or buffer a
    // pending result until missing athletes and disqualifications are resolved.
    internal void StartEventDispatch()
    {
        if (!_dispatchConfigured) return;
        _enableEventDispatch = true;
        RequestDispatch();
    }

    private void RequestDispatch()
    {
        if (_enableEventDispatch)
            _dispatchRequests.Writer.TryWrite(true);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_dispatchConfigured) return;

        using var publication = _clock.CreateTimer(_ => RequestDispatch(), null,
            Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        try
        {
            await foreach (var _ in _dispatchRequests.Reader.ReadAllAsync(stoppingToken))
            {
                if (stoppingToken.IsCancellationRequested) return;
                try
                {
                    // An article can become public while SQLite is idle. Re-arm before
                    // contacting providers so even a slow send cannot lose the wakeup.
                    var delay = Timeout.InfiniteTimeSpan;
                    if (PublicFeed.NextPublicationUtc is { } due)
                    {
                        var remaining = due - _clock.GetUtcNow().UtcDateTime;
                        delay = TimeSpan.FromMilliseconds(Math.Clamp(remaining.TotalMilliseconds, 1, TimeSpan.FromDays(1).TotalMilliseconds));
                    }
                    publication.Change(delay, Timeout.InfiniteTimeSpan);
                    await DispatchPendingEventsAsync(stoppingToken);
                }
                catch (Exception ex)
                {
                    _log.LogError(ex, "Pending Event dispatch failed.");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    internal async Task DispatchPendingEventsAsync(CancellationToken stoppingToken = default)
    {
        ProcessPendingSlackEvents();
        await DispatchCustomEventsAsync("XProcessed", _xEvents.IsConfigured,
            (id, text, visible) => _xEvents.TrySendEventAsync(EventType.CustomEvent, text, id, visible), stoppingToken);
        await DispatchCustomEventsAsync("ThreadsProcessed", _threadsEvents.IsConfigured,
            (id, text, visible) => _threadsEvents.TrySendEventAsync(EventType.CustomEvent, text, id, visible), stoppingToken);
        await DispatchCustomEventsAsync("FacebookProcessed", _facebookEvents.IsConfigured,
            (id, text, visible) => _facebookEvents.TrySendEventAsync(EventType.CustomEvent, text, id, visible), stoppingToken);
    }

    private void OnDatabaseChanged()
    {
        try
        {
            RefreshPublicEvents();
            RequestDispatch();
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "EventDataService database change processing failed.");
        }
    }

    // Website announcements must be readable before they can be delivered.
    // Social-only messages and competition results have no article to wait for.
    private const string ArticleAvailable = "(VisibleOnWebsite = 0 OR OccurredAt <= @now)";
    private const string DeliverableCustomEvent = $"Type = @custom AND {ArticleAvailable}";
    internal const string DeliverableEvent = $"(Type <> @custom OR {ArticleAvailable})";

    private void BindPublicationCutoff(SqliteCommand cmd)
    {
        cmd.Parameters.AddWithValue("@custom", (int)EventType.CustomEvent);
        cmd.Parameters.AddWithValue("@now", _clock.GetUtcNow().UtcDateTime.ToString("o"));
    }

    private void ProcessPendingSlackEvents()
    {
        var freshCutoffUtc = _clock.GetUtcNow().UtcDateTime.AddDays(-7);

        var notify = _db.RunDurable(sqlite =>
        {
            var claimed = new List<(EventType Type, string RawText)>();
            using var tx = sqlite.BeginTransaction();

            using var selectCmd = sqlite.CreateCommand();
            selectCmd.Transaction = tx;
            selectCmd.CommandText =
                "SELECT Id, Type, Text, OccurredAt FROM Events " +
                $"WHERE SlackProcessed = 0 AND {DeliverableEvent} " +
                "ORDER BY OccurredAt ASC;";
            BindPublicationCutoff(selectCmd);

            using var r = selectCmd.ExecuteReader();
            var pending = new List<(string Id, int TypeInt, string Text, DateTime OccurredAtUtc)>();
            while (r.Read())
            {
                var occurredAtUtc = DateTime.Parse(r.GetString(3), null, DateTimeStyles.RoundtripKind);
                pending.Add((r.GetString(0), r.GetInt32(1), r.GetString(2), occurredAtUtc));
            }

            if (pending.Count > 0)
            {
                using var claimCmd = sqlite.CreateCommand();
                claimCmd.Transaction = tx;
                claimCmd.CommandText = "UPDATE Events SET SlackProcessed = 1 WHERE Id = @id AND SlackProcessed = 0;";
                var pId = claimCmd.Parameters.Add("@id", SqliteType.Text);

                foreach (var (id, typeInt, text, occurredAtUtc) in pending)
                {
                    pId.Value = id;
                    var affected = claimCmd.ExecuteNonQuery();
                    if (affected != 1) continue;

                    var type = Enum.IsDefined(typeof(EventType), typeInt) ? (EventType)typeInt : EventType.General;
                    if (ShouldSkipSlackNotification(type, occurredAtUtc, freshCutoffUtc, text))
                        continue;

                    claimed.Add((type, text));
                }
            }

            tx.Commit();
            return claimed;
        });

        foreach (var n in notify) FireAndForgetSlack(n.Type, n.RawText);
    }

    internal static bool ShouldSkipSlackNotification(EventType type, DateTime occurredAtUtc, DateTime freshCutoffUtc, string text = "") =>
        SocialEventSkipPolicy.ConversationSkipReason(type, text, EnsureUtc(occurredAtUtc), freshCutoffUtc) is not null;

    private async Task DispatchCustomEventsAsync(string processedColumn, bool isConfigured,
        Func<string, string, bool, Task<bool>> trySend, CancellationToken stoppingToken)
    {
        if (stoppingToken.IsCancellationRequested) return;
        if (!isConfigured)
        {
            MarkPendingCustomEventsProcessedWithoutSend(processedColumn);
            return;
        }

        foreach (var id in GetPendingCustomEventIds(processedColumn))
        {
            // Settle the in-flight claim on shutdown, but leave later posts pending.
            if (stoppingToken.IsCancellationRequested) return;
            if (ClaimCustomEvent(id, processedColumn) is not { } post) continue;
            var (rawText, visibleOnWebsite) = post;

            _log.LogInformation(
                "Immediate custom event dispatch started for platform column {ProcessedColumn}, event {EventId}, visibleOnWebsite {VisibleOnWebsite}, textLength {TextLength}",
                processedColumn,
                id,
                visibleOnWebsite,
                rawText?.Length ?? 0);

            var sent = false;
            var terminalFailure = false;
            try
            {
                sent = await trySend(id, rawText ?? "", visibleOnWebsite);
            }
            catch (NonRetryableCustomEventDispatchException ex)
            {
                _log.LogWarning(
                    ex,
                    "Immediate custom event send failed permanently for platform column {ProcessedColumn} and event {EventId}.",
                    processedColumn,
                    id);
                terminalFailure = true;
                sent = false;
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Immediate custom event send failed for platform column {ProcessedColumn} and event {EventId}.", processedColumn, id);
                sent = false;
            }

            _log.LogInformation(
                "Immediate custom event dispatch finished for platform column {ProcessedColumn}, event {EventId}, succeeded {Succeeded}",
                processedColumn,
                id,
                sent);

            if (sent)
                ResolveCustomEventClaim(processedColumn, id, CustomEventOutcome.Processed);
            else if (terminalFailure)
                ResolveCustomEventClaim(processedColumn, id, CustomEventOutcome.Held, SocialEventSkipReason.PermanentDeliveryFailure);
            else if (_customEventRetryCount.AddOrUpdate((id, processedColumn), 1, static (_, count) => count + 1) >= MaxCustomEventRetries)
                ResolveCustomEventClaim(processedColumn, id, CustomEventOutcome.Held, SocialEventSkipReason.DeliveryRetriesExhausted);
            else
                ResolveCustomEventClaim(processedColumn, id, CustomEventOutcome.Retry);
        }
    }

    private List<string> GetPendingCustomEventIds(string processedColumn) => _db.Run(sqlite =>
    {
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText = $"SELECT Id FROM Events WHERE {DeliverableCustomEvent} AND {processedColumn} = 0 ORDER BY OccurredAt, Id;";
        BindPublicationCutoff(cmd);
        var ids = new List<string>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            ids.Add(reader.GetString(0));
        return ids;
    });

    // Persist one claim before calling the provider. A crash must not return an
    // in-flight request to the queue, and later announcements stay pending.
    private (string Text, bool VisibleOnWebsite)? ClaimCustomEvent(string id, string processedColumn) =>
        _db.RunDurable<(string, bool)?>(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = $"""
                UPDATE Events SET {processedColumn} = 2
                WHERE Id = @id AND {DeliverableCustomEvent} AND {processedColumn} = 0
                RETURNING Text, VisibleOnWebsite;
                """;
            cmd.Parameters.AddWithValue("@id", id);
            BindPublicationCutoff(cmd);
            using var reader = cmd.ExecuteReader();
            return reader.Read() ? (reader.GetString(0), reader.GetInt32(1) != 0) : null;
        });

    public bool TryClaimPendingCustomEventForDispatch(string id, SocialPlatform platform) =>
        !string.IsNullOrWhiteSpace(id) && ClaimCustomEvent(id, GetProcessedColumn(platform)) is not null;

    public void FinalizeClaimedCustomEventForDispatch(string id, SocialPlatform platform, bool succeeded) =>
        ResolveCustomEventClaim(GetProcessedColumn(platform), id, succeeded ? CustomEventOutcome.Processed : CustomEventOutcome.Retry);

    public void MarkClaimedCustomEventSkippedForDispatch(string id, SocialPlatform platform, SocialEventSkipReason reason)
    {
        if (reason == SocialEventSkipReason.None)
            throw new ArgumentException("A skip reason is required.", nameof(reason));

        ResolveCustomEventClaim(GetProcessedColumn(platform), id, CustomEventOutcome.Processed, reason);
    }

    internal void HoldClaimedCustomEventForRepair(string id, SocialPlatform platform) =>
        ResolveCustomEventClaim(GetProcessedColumn(platform), id, CustomEventOutcome.Held, SocialEventSkipReason.PermanentDeliveryFailure);

    private void ResolveCustomEventClaim(string processedColumn, string id, CustomEventOutcome outcome, SocialEventSkipReason? reason = null)
    {
        var skipReasonColumn = GetSkipReasonColumn(processedColumn)
            ?? throw new ArgumentException("Unsupported platform column.", nameof(processedColumn));
        var changed = _db.RunDurable(sqlite =>
        {
            using var tx = sqlite.BeginTransaction();
            using var cmd = sqlite.CreateCommand();
            cmd.Transaction = tx;
            // Only resolve a live claim (2). Held deliveries stay out of the
            // queue until an operator resets that destination for repair.
            var setReason = outcome == CustomEventOutcome.Retry ? "" : $", {skipReasonColumn} = @reason";
            cmd.CommandText = $"UPDATE Events SET {processedColumn} = @state{setReason} WHERE Id = @id AND {processedColumn} = 2;";
            cmd.Parameters.AddWithValue("@state", (int)outcome);
            cmd.Parameters.AddWithValue("@id", id);
            if (outcome != CustomEventOutcome.Retry)
                cmd.Parameters.AddWithValue("@reason", (object?)reason?.ToString() ?? DBNull.Value);
            if (cmd.ExecuteNonQuery() == 0) return false;

            // Disabled targets can also be marked processed. Only a confirmed send covers a rank.
            if (processedColumn is "ThreadsProcessed" or "FacebookProcessed" && outcome == CustomEventOutcome.Processed && reason is null)
            {
                cmd.CommandText = """
                    INSERT OR REPLACE INTO SocialDeliveries (EventId, Platform, Status, UpdatedAtUtc)
                    VALUES (@id, @platform, 'sent', @now)
                    """;
                cmd.Parameters.AddWithValue("@platform", processedColumn == "ThreadsProcessed" ? "threads" : "facebook");
                cmd.Parameters.AddWithValue("@now", _clock.GetUtcNow().UtcDateTime.ToString("o"));
                cmd.ExecuteNonQuery();
            }
            tx.Commit();

            if (outcome != CustomEventOutcome.Retry)
                _customEventRetryCount.TryRemove((id, processedColumn), out _);
            return true;
        });

        if (changed && outcome == CustomEventOutcome.Held)
            _log.LogError("Custom event {EventId} delivery failed for {Platform}: {Reason}. Held for repair.", id, processedColumn, reason);
    }

    private void MarkPendingCustomEventsProcessedWithoutSend(string processedColumn)
    {
        _db.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            var skipReasonColumn = GetSkipReasonColumn(processedColumn);
            var skipReasonUpdate = skipReasonColumn is null ? "" : $", {skipReasonColumn} = @skipReason";
            cmd.CommandText = $"UPDATE Events SET {processedColumn} = 1{skipReasonUpdate} WHERE {DeliverableCustomEvent} AND {processedColumn} = 0;";
            BindPublicationCutoff(cmd);
            if (skipReasonColumn is not null)
                cmd.Parameters.AddWithValue("@skipReason", SocialEventSkipReason.PlatformNotConfigured.ToString());
            cmd.ExecuteNonQuery();
        });
    }

    private static string GetProcessedColumn(SocialPlatform platform)
    {
        return platform switch
        {
            SocialPlatform.X => "XProcessed",
            SocialPlatform.Threads => "ThreadsProcessed",
            SocialPlatform.Facebook => "FacebookProcessed",
            _ => throw new ArgumentOutOfRangeException(nameof(platform), platform, null)
        };
    }

    private static string? GetSkipReasonColumn(string processedColumn)
    {
        return processedColumn switch
        {
            "XProcessed" => "XSkipReason",
            "ThreadsProcessed" => "ThreadsSkipReason",
            "FacebookProcessed" => "FacebookSkipReason",
            _ => null
        };
    }

    internal IReadOnlyList<RankedSocialEvent> GetPendingXEvents(DateTime? fromUtc = null, DateTime? toUtc = null, int? limit = null) =>
        GetPendingSocialEvents("XProcessed", fromUtc, toUtc, limit);

    internal List<string> PublishedCustomPostsSince(SocialPlatform platform, DateTime sinceUtc) => _db.Run(sqlite =>
    {
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText = """
            SELECT e.Text FROM SocialDeliveries d JOIN Events e ON e.Id = d.EventId
            WHERE d.Platform = @platform AND d.Status = 'sent' AND e.Type = @custom AND d.UpdatedAtUtc >= @since
            """;
        cmd.Parameters.AddWithValue("@platform", platform.ToString().ToLowerInvariant());
        cmd.Parameters.AddWithValue("@custom", (int)EventType.CustomEvent);
        cmd.Parameters.AddWithValue("@since", EnsureUtc(sinceUtc).ToString("o"));
        using var reader = cmd.ExecuteReader();
        var posts = new List<string>();
        while (reader.Read()) posts.Add(reader.GetString(0));
        return posts;
    });

    // Manually announced results aren't in the daily job's own post log.
    internal HashSet<string> CoveredLeadersSince(SocialPlatform platform, DateTime sinceUtc) => _db.Run(sqlite =>
    {
        using var cmd = sqlite.CreateCommand();
        var coverage = platform switch
        {
            SocialPlatform.X => "XProcessed = 1 AND XSkipReason",
            SocialPlatform.Threads => "ThreadsProcessed = 1 AND ThreadsSkipReason",
            SocialPlatform.Facebook => "FacebookProcessed = 1 AND FacebookSkipReason",
            _ => "(SELECT LastErrorCode FROM SocialDeliveries WHERE EventId = Events.Id AND Platform = @platform AND Status = 'skipped')"
        };
        cmd.CommandText = $"""
            SELECT Text FROM Events WHERE Type = @rank AND OccurredAt >= @since
            AND {coverage} IN ('ManualAnnouncement', 'OwnerRequestedManualAnnouncement', @covered)
            """;
        cmd.Parameters.AddWithValue("@platform", platform.ToString().ToLowerInvariant());
        cmd.Parameters.AddWithValue("@rank", (int)EventType.NewRank);
        cmd.Parameters.AddWithValue("@since", EnsureUtc(sinceUtc).ToString("o"));
        cmd.Parameters.AddWithValue("@covered", platform == SocialPlatform.X
            ? nameof(SocialEventSkipReason.AlreadyCoveredOnX) : nameof(SocialEventSkipReason.AlreadyCovered));
        using var reader = cmd.ExecuteReader();
        var leaders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (reader.Read())
        {
            var text = reader.GetString(0);
            if (EventHelpers.TryExtractRank(text, out var rank) && rank == 1 && EventHelpers.TryExtractSlug(text, out var slug))
                leaders.Add(slug);
        }
        return leaders;
    });

    internal IReadOnlyList<RankedSocialEvent> GetPendingThreadsEvents(DateTime? fromUtc = null, DateTime? toUtc = null, int? limit = null) =>
        GetPendingSocialEvents("ThreadsProcessed", fromUtc, toUtc, limit);

    internal IReadOnlyList<RankedSocialEvent> GetPendingFacebookEvents(DateTime? fromUtc = null, DateTime? toUtc = null, int? limit = null) =>
        GetPendingSocialEvents("FacebookProcessed", fromUtc, toUtc, limit);

    private IReadOnlyList<RankedSocialEvent> GetPendingSocialEvents(string processedColumn, DateTime? fromUtc, DateTime? toUtc, int? limit)
    {
        var list = _db.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = "SELECT Id, Type, Text, OccurredAt, Relevance, VisibleOnWebsite FROM Events " +
                $"WHERE {processedColumn} = 0 AND {DeliverableEvent}";
            BindPublicationCutoff(cmd);
            if (fromUtc.HasValue)
            {
                cmd.CommandText += " AND OccurredAt >= @from";
                cmd.Parameters.AddWithValue("@from", EnsureUtc(fromUtc.Value).ToString("o"));
            }
            if (toUtc.HasValue)
            {
                cmd.CommandText += " AND OccurredAt <= @to";
                cmd.Parameters.AddWithValue("@to", EnsureUtc(toUtc.Value).ToString("o"));
            }

            var result = new List<(string Id, EventType Type, string Text, DateTime OccurredAtUtc, double Relevance, bool VisibleOnWebsite)>();
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var typeInt = r.GetInt32(1);
                var type = Enum.IsDefined(typeof(EventType), typeInt) ? (EventType)typeInt : EventType.General;
                var occurred = DateTime.Parse(r.GetString(3), null, System.Globalization.DateTimeStyles.RoundtripKind);
                result.Add((r.GetString(0), type, r.GetString(2), occurred, r.GetDouble(4), r.GetInt32(5) != 0));
            }
            return result;
        });
        var ordered = list.Select(e => new RankedSocialEvent(e.Id, e.Type, e.Text, e.OccurredAtUtc, e.Relevance,
                e.VisibleOnWebsite, SocialHeadline.For(e.Type, e.Text)))
            .OrderBy(e => e.Headline.Priority)
            .ThenByDescending(e => e.OccurredAtUtc)
            .ThenBy(e => e.Id, StringComparer.Ordinal);
        return (limit is >= 0 ? ordered.Take(limit.Value) : ordered).ToList();
    }

    public void MarkEventsXProcessed(IEnumerable<string> ids)
    {
        MarkEventsProcessed(ids, "XProcessed", "XSkipReason");
    }

    public void MarkEventsXSkipped(IEnumerable<(string Id, SocialEventSkipReason Reason)> skipped)
    {
        MarkEventsSkipped(skipped, "XProcessed", "XSkipReason");
    }

    private void MarkEventsProcessed(IEnumerable<string> ids, string processedColumn, string skipReasonColumn)
    {
        var idList = ids.ToList();
        if (idList.Count == 0) return;

        _db.RunDurable(sqlite =>
        {
            using var tx = sqlite.BeginTransaction();
            using var cmd = sqlite.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = $"UPDATE Events SET {processedColumn} = 1, {skipReasonColumn} = NULL WHERE Id = @id AND {processedColumn} = 0";
            var pId = cmd.Parameters.Add("@id", SqliteType.Text);
            foreach (var id in idList)
            {
                pId.Value = id;
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        });
    }

    private void MarkEventsSkipped(IEnumerable<(string Id, SocialEventSkipReason Reason)> skipped, string processedColumn, string skipReasonColumn)
    {
        var rows = skipped
            .Where(x => !string.IsNullOrWhiteSpace(x.Id) && x.Reason != SocialEventSkipReason.None)
            .ToList();
        if (rows.Count == 0) return;

        _db.Run(sqlite =>
        {
            using var tx = sqlite.BeginTransaction();
            using var cmd = sqlite.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = $"UPDATE Events SET {processedColumn} = 1, {skipReasonColumn} = @reason WHERE Id = @id AND {processedColumn} = 0";
            var pId = cmd.Parameters.Add("@id", SqliteType.Text);
            var pReason = cmd.Parameters.Add("@reason", SqliteType.Text);
            foreach (var (id, reason) in rows)
            {
                pId.Value = id;
                pReason.Value = reason.ToString();
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        });
    }

    public void MarkEventsThreadsProcessed(IEnumerable<string> ids)
    {
        MarkEventsProcessed(ids, "ThreadsProcessed", "ThreadsSkipReason");
    }

    public void MarkEventsThreadsSkipped(IEnumerable<(string Id, SocialEventSkipReason Reason)> skipped)
    {
        MarkEventsSkipped(skipped, "ThreadsProcessed", "ThreadsSkipReason");
    }

    public void MarkEventsFacebookProcessed(IEnumerable<string> ids)
    {
        MarkEventsProcessed(ids, "FacebookProcessed", "FacebookSkipReason");
    }

    public void MarkEventsFacebookSkipped(IEnumerable<(string Id, SocialEventSkipReason Reason)> skipped)
    {
        MarkEventsSkipped(skipped, "FacebookProcessed", "FacebookSkipReason");
    }

    public void SetAthletesForX(IReadOnlyList<AthleteForX> items)
        => SetSocialDirectory(new(items));

    internal void SetSocialDirectory(SocialAthleteDirectory directory, IReadOnlyDictionary<string, PhenoStatsCalculator.Result>? scores = null)
    {
        _xEvents.SetDirectory(directory);
        _threadsEvents.SetDirectory(directory);
        _facebookEvents.SetDirectory(directory);
        _slackEvents.SetDirectory(directory, scores);
    }

    public void SetAthleteBio(IReadOnlyList<(string Slug, double? ChronologicalAge, double? LowestPhenoAge, double? LowestBortzAge)> items)
    {
        _slackEvents.SetAthleteBio(items);
    }

    // The result signatures and standings which decide whether an Event is due
    // must commit with the Event. Only publish the feed after the transaction succeeds.
    internal void WriteCompetitionEvents(Action<SqliteConnection, SqliteTransaction> write)
    {
        _db.Run(sqlite =>
        {
            using var tx = sqlite.BeginTransaction();
            write(sqlite, tx);
            tx.Commit();
        });
        RefreshPublicEvents();
    }

    public void CreateNewRankEvents(
        IEnumerable<(string AthleteSlug, DateTime OccurredAtUtc, int Rank, string? ReplacedSlug)> items,
        bool skipIfExists = false,
        double defaultRelevance = DefaultRelevanceNewRank,
        IReadOnlyDictionary<string, int?>? previousRanks = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        WriteCompetitionEvents((sqlite, tx) =>
            InsertNewRankEvents(sqlite, tx, items, previousRanks, skipIfExists, defaultRelevance));
    }

    internal static void InsertNewRankEvents(SqliteConnection sqlite, SqliteTransaction tx,
        IEnumerable<(string AthleteSlug, DateTime OccurredAtUtc, int Rank, string? ReplacedSlug)> items,
        IReadOnlyDictionary<string, int?>? previousRanks, bool skipIfExists = true, double defaultRelevance = DefaultRelevanceNewRank)
    {
        using var insert = sqlite.CreateCommand();
        insert.Transaction = tx;
        // The previous placement enriches the same Event. Older rows omit it.
        insert.CommandText = """
            INSERT INTO Events (Id, Type, Text, OccurredAt, Relevance)
            SELECT @id, @type, @text, @at, @relevance
            WHERE @skip = 0 OR NOT EXISTS (
                SELECT 1 FROM Events WHERE Type = @type AND OccurredAt = @at
                    AND (Text = @base OR instr(Text, @base || ' prevPlace[') = 1)
            );
            """;
        insert.Parameters.AddWithValue("@type", (int)EventType.NewRank);
        insert.Parameters.AddWithValue("@relevance", defaultRelevance);
        insert.Parameters.AddWithValue("@skip", skipIfExists);
        var id = insert.Parameters.Add("@id", SqliteType.Text);
        var text = insert.Parameters.Add("@text", SqliteType.Text);
        var identity = insert.Parameters.Add("@base", SqliteType.Text);
        var at = insert.Parameters.Add("@at", SqliteType.Text);
        foreach (var (slug, occurredAtUtc, rank, replacedSlug) in items)
        {
            if (string.IsNullOrWhiteSpace(slug) || rank < 1) continue;
            var message = $"slug[{slug}] rank[{rank}]";
            if (!string.IsNullOrWhiteSpace(replacedSlug)) message += $" prev[{replacedSlug}]";
            id.Value = Guid.NewGuid().ToString("N");
            at.Value = EnsureUtc(occurredAtUtc).ToString("o");
            identity.Value = message;
            text.Value = previousRanks is not null && previousRanks.TryGetValue(slug, out var previousRank) && previousRank > rank
                ? $"{message} prevPlace[{previousRank}]" : message;
            insert.ExecuteNonQuery();
        }
    }

    public void CreateBecameProEvents(
        IEnumerable<(string AthleteSlug, DateTime OccurredAtUtc)> items,
        bool skipIfExists = true,
        double defaultRelevance = DefaultRelevanceBecamePro)
    {
        ArgumentNullException.ThrowIfNull(items);
        WriteCompetitionEvents((sqlite, tx) => InsertBecameProEvents(sqlite, tx, items, skipIfExists, defaultRelevance));
    }

    internal static void InsertBecameProEvents(SqliteConnection sqlite, SqliteTransaction tx,
        IEnumerable<(string AthleteSlug, DateTime OccurredAtUtc)> items,
        bool skipIfExists = true, double defaultRelevance = DefaultRelevanceBecamePro) =>
        InsertProgressEvents(sqlite, tx, EventType.BecamePro, items
            .Where(item => !string.IsNullOrWhiteSpace(item.AthleteSlug))
            .Select(item => (item.OccurredAtUtc, $"slug[{item.AthleteSlug}]")), skipIfExists, defaultRelevance);

    private static void InsertProgressEvents(SqliteConnection sqlite, SqliteTransaction tx, EventType type,
        IEnumerable<(DateTime OccurredAtUtc, string Text)> items, bool skipIfExists, double relevance)
    {
        using var insert = PrepareProgressInsert(sqlite, tx, type, skipIfExists, relevance);
        foreach (var (occurredAtUtc, message) in items)
            InsertProgressEvent(insert, occurredAtUtc, message);
    }

    private static SqliteCommand PrepareProgressInsert(SqliteConnection sqlite, SqliteTransaction tx,
        EventType type, bool skipIfExists, double relevance)
    {
        // Upgrades and personal bests are website-only. Badges and improvement
        // league changes remain eligible for the usual social delivery jobs.
        var websiteOnly = type is EventType.BecamePro or EventType.BiologicalAgeImproved;
        var insert = sqlite.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = """
            INSERT INTO Events (Id, Type, Text, OccurredAt, Relevance, SlackProcessed, XProcessed, ThreadsProcessed, FacebookProcessed)
            SELECT @id, @type, @text, @at, @relevance, @websiteOnly, @websiteOnly, @websiteOnly, @websiteOnly
            WHERE @skip = 0 OR NOT EXISTS (SELECT 1 FROM Events WHERE Type = @type AND Text = @text);
            """;
        insert.Parameters.AddWithValue("@type", (int)type);
        insert.Parameters.AddWithValue("@relevance", relevance);
        insert.Parameters.AddWithValue("@websiteOnly", websiteOnly);
        insert.Parameters.AddWithValue("@skip", skipIfExists);
        insert.Parameters.Add("@id", SqliteType.Text);
        insert.Parameters.Add("@text", SqliteType.Text);
        insert.Parameters.Add("@at", SqliteType.Text);
        return insert;
    }

    private static string? InsertProgressEvent(SqliteCommand insert, DateTime occurredAtUtc, string message)
    {
        var id = Guid.NewGuid().ToString("N");
        insert.Parameters["@id"].Value = id;
        insert.Parameters["@at"].Value = EnsureUtc(occurredAtUtc).ToString("o");
        insert.Parameters["@text"].Value = message;
        return insert.ExecuteNonQuery() == 1 ? id : null;
    }

    public int SyncAcceptedResultEvents(JsonArray athletes, DateTime acceptedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(athletes);
        if (athletes.Count == 0)
            return 0;

        // Published results are identified by athlete and test date, not mutable
        // biomarker values or array positions. Partial panels also represent tests.
        var results = new HashSet<(string Slug, string Date)>();
        foreach (var athlete in athletes.OfType<JsonObject>())
        {
            var slug = NormalizeAthleteSlugForEventCleanup(athlete["AthleteSlug"]?.GetValue<string>());
            if (string.IsNullOrWhiteSpace(slug) || athlete["Biomarkers"] is not JsonArray biomarkers)
                continue;

            foreach (var result in biomarkers.OfType<JsonObject>())
            {
                if (result["Date"] is not JsonValue dateValue ||
                    !dateValue.TryGetValue<string>(out var dateText) ||
                    !DateOnly.TryParse(dateText, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ||
                    !result.Any(field => field.Key != "Date" && field.Value is JsonValue value &&
                        value.TryGetValue<double>(out var number) && double.IsFinite(number)))
                    continue;

                results.Add((slug, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
            }
        }

        var correctedDates = _corrections.CorrectedResultDates(athletes);
        var created = _db.Run(sqlite =>
        {
            using var tx = sqlite.BeginTransaction();
            using var schema = sqlite.CreateCommand();
            schema.Transaction = tx;
            schema.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name='AcceptedAthleteResults';";
            var baseline = schema.ExecuteScalar() is null;
            schema.CommandText =
                """
                CREATE TABLE IF NOT EXISTS AcceptedAthleteResults (
                    AthleteSlug TEXT NOT NULL,
                    ResultDate TEXT NOT NULL,
                    PRIMARY KEY (AthleteSlug, ResultDate)
                );
                """;
            schema.ExecuteNonQuery();

            using var remember = sqlite.CreateCommand();
            remember.Transaction = tx;
            remember.CommandText =
                """
                INSERT INTO AcceptedAthleteResults (AthleteSlug, ResultDate) VALUES (@slug, @date)
                ON CONFLICT (AthleteSlug, ResultDate) DO NOTHING;
                """;
            var pSlug = remember.Parameters.Add("@slug", SqliteType.Text);
            var pDate = remember.Parameters.Add("@date", SqliteType.Text);

            using var insert = sqlite.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText =
                """
                INSERT INTO Events (Id, Type, Text, OccurredAt, Relevance, SlackProcessed, XProcessed, ThreadsProcessed, FacebookProcessed)
                VALUES (@id, @type, @text, @occurredAt, 5, 1, 1, 1, 1)
                ON CONFLICT (Id) DO NOTHING;
                """;
            var pId = insert.Parameters.Add("@id", SqliteType.Text);
            var pText = insert.Parameters.Add("@text", SqliteType.Text);
            insert.Parameters.AddWithValue("@type", (int)EventType.TestResultAccepted);
            insert.Parameters.AddWithValue("@occurredAt", EnsureUtc(acceptedAtUtc).ToString("o"));

            var count = 0;
            foreach (var (slug, date) in results.OrderBy(result => result.Slug, StringComparer.Ordinal).ThenBy(result => result.Date, StringComparer.Ordinal))
            {
                pSlug.Value = slug;
                pDate.Value = date;
                if (remember.ExecuteNonQuery() == 0 || baseline || correctedDates.Contains((slug, date)))
                    continue;

                pId.Value = $"accepted-result:{slug}:{date}";
                pText.Value = $"slug[{slug}] date[{date}]";
                count += insert.ExecuteNonQuery();
            }

            // Creating the ledger and seeding history is one transaction. A failed
            // first load cannot leave an empty ledger that floods profiles on retry.
            // Later loads remember results and create their Events atomically too.
            tx.Commit();
            return count;
        });

        if (created > 0)
            ReloadIntoCache();
        return created;
    }

    public void CreateBiologicalAgeImprovementEvents(
        IEnumerable<(string AthleteSlug, DateTime OccurredAtUtc, string Clock, double PreviousAge, double NewAge)> items,
        bool skipIfExists = true,
        double defaultRelevance = DefaultRelevanceBiologicalAgeImproved)
    {
        ArgumentNullException.ThrowIfNull(items);
        WriteCompetitionEvents((sqlite, tx) =>
            InsertBiologicalAgeImprovementEvents(sqlite, tx, items, skipIfExists, defaultRelevance));
    }

    internal static void InsertBiologicalAgeImprovementEvents(SqliteConnection sqlite, SqliteTransaction tx,
        IEnumerable<(string AthleteSlug, DateTime OccurredAtUtc, string Clock, double PreviousAge, double NewAge)> items,
        bool skipIfExists = true,
        double defaultRelevance = DefaultRelevanceBiologicalAgeImproved)
    {
        InsertProgressEvents(sqlite, tx, EventType.BiologicalAgeImproved, Rows(), skipIfExists, defaultRelevance);

        IEnumerable<(DateTime, string)> Rows()
        {
            foreach (var (slug, occurredAtUtc, clock, previousAge, newAge) in items)
            {
                if (string.IsNullOrWhiteSpace(slug)) continue;
                var normalizedClock = NormalizeImprovementClock(clock);
                if (normalizedClock is null) continue;
                if (!double.IsFinite(previousAge) || !double.IsFinite(newAge)) continue;
                if (newAge >= previousAge) continue;

                var previousText = previousAge.ToString("0.##", CultureInfo.InvariantCulture);
                var newText = newAge.ToString("0.##", CultureInfo.InvariantCulture);
                var text = $"slug[{slug}] clock[{normalizedClock}] from[{previousText}] to[{newText}]";
                yield return (occurredAtUtc, text);
            }
        }
    }

    public int ReconcileBiologicalAgeImprovementEventDates(
        IEnumerable<(string AthleteSlug, string Clock, double NewAge, DateTime ResultDateUtc)> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var updated = 0;
        WriteCompetitionEvents((sqlite, tx) => updated = ReconcileBiologicalAgeImprovementEventDates(sqlite, tx, items));
        LogBiologicalAgeDateCorrections(updated);
        return updated;
    }

    internal void LogBiologicalAgeDateCorrections(int updated)
    {
        if (updated > 0)
            _log.LogInformation("Corrected {EventCount} biological-age improvement Event date(s) to their result dates.", updated);
    }

    internal static int ReconcileBiologicalAgeImprovementEventDates(SqliteConnection sqlite, SqliteTransaction tx,
        IEnumerable<(string AthleteSlug, string Clock, double NewAge, DateTime ResultDateUtc)> items)
    {
        var resultDates = items
            .Select(item => (
                Slug: NormalizeAthleteSlugForEventCleanup(item.AthleteSlug),
                Clock: NormalizeImprovementClock(item.Clock),
                NewAge: item.NewAge,
                NewAgeText: item.NewAge.ToString("0.##", CultureInfo.InvariantCulture),
                ResultDateUtc: EnsureUtc(item.ResultDateUtc).Date))
            .Where(item => !string.IsNullOrWhiteSpace(item.Slug) && item.Clock is not null && double.IsFinite(item.NewAge))
            .GroupBy(item => $"{item.Slug}|{item.Clock}|{item.NewAgeText}", StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Last().ResultDateUtc, StringComparer.OrdinalIgnoreCase);

        if (resultDates.Count == 0)
            return 0;

        var corrections = new List<(string Id, DateTime ResultDateUtc)>();
        using (var select = sqlite.CreateCommand())
        {
            select.Transaction = tx;
            select.CommandText = "SELECT Id, Text, OccurredAt FROM Events WHERE Type=@type;";
            select.Parameters.AddWithValue("@type", (int)EventType.BiologicalAgeImproved);

            using var reader = select.ExecuteReader();
            while (reader.Read())
            {
                var text = reader.GetString(1);
                if (!EventHelpers.TryExtractSlug(text, out var slug) ||
                    !EventHelpers.TryExtractBiologicalAgeImprovement(text, out var clock, out _, out var newAge))
                    continue;

                var key =
                    $"{NormalizeAthleteSlugForEventCleanup(slug)}|{NormalizeImprovementClock(clock)}|" +
                    newAge.ToString("0.##", CultureInfo.InvariantCulture);
                if (!resultDates.TryGetValue(key, out var resultDateUtc))
                    continue;

                var occurredAtUtc = EnsureUtc(DateTime.Parse(reader.GetString(2), null, DateTimeStyles.RoundtripKind));
                if (occurredAtUtc.Date != resultDateUtc.Date)
                    corrections.Add((reader.GetString(0), resultDateUtc));
            }
        }

        if (corrections.Count == 0)
            return 0;

        using var update = sqlite.CreateCommand();
        update.Transaction = tx;
        update.CommandText = "UPDATE Events SET OccurredAt=@occurredAt WHERE Id=@id;";
        var pOccurredAt = update.Parameters.Add("@occurredAt", SqliteType.Text);
        var pId = update.Parameters.Add("@id", SqliteType.Text);

        var count = 0;
        foreach (var (id, resultDateUtc) in corrections)
        {
            pOccurredAt.Value = EnsureUtc(resultDateUtc).ToString("o");
            pId.Value = id;
            count += update.ExecuteNonQuery();
        }
        return count;
    }

    public void CreateAgeImprovementTop10ChangeEvents(
        IEnumerable<(string AthleteSlug, DateTime OccurredAtUtc, string Clock, int Place, int? PreviousPlace, string? PreviousSlug, double Improvement, double AgeReduction)> items,
        bool skipIfExists = true,
        double defaultRelevance = DefaultRelevanceAgeImprovementTop10Change)
    {
        ArgumentNullException.ThrowIfNull(items);
        WriteCompetitionEvents((sqlite, tx) =>
            InsertAgeImprovementTop10ChangeEvents(sqlite, tx, items, skipIfExists, defaultRelevance));
    }

    internal static void InsertAgeImprovementTop10ChangeEvents(SqliteConnection sqlite, SqliteTransaction tx,
        IEnumerable<(string AthleteSlug, DateTime OccurredAtUtc, string Clock, int Place, int? PreviousPlace, string? PreviousSlug, double Improvement, double AgeReduction)> items,
        bool skipIfExists = true,
        double defaultRelevance = DefaultRelevanceAgeImprovementTop10Change)
    {
        InsertProgressEvents(sqlite, tx, EventType.AgeImprovementTop10Change, Rows(), skipIfExists, defaultRelevance);

        IEnumerable<(DateTime, string)> Rows()
        {
            foreach (var (slug, occurredAtUtc, rawClock, place, previousPlace, previousSlug, improvement, ageReduction) in items)
            {
                if (string.IsNullOrWhiteSpace(slug)) continue;
                var clock = NormalizeImprovementClock(rawClock);
                if (clock is null) continue;
                if (place is < 1 or > 10) continue;
                if (previousPlace is < 1 or > 10) continue;
                if (!double.IsFinite(improvement)) continue;
                if (!double.IsFinite(ageReduction)) continue;

                var parts = new List<string>
                {
                    $"slug[{NormalizeEventToken(slug)}]",
                    $"clock[{clock}]",
                    $"place[{place.ToString(CultureInfo.InvariantCulture)}]"
                };

                if (previousPlace.HasValue)
                    parts.Add($"prevPlace[{previousPlace.Value.ToString(CultureInfo.InvariantCulture)}]");
                if (!string.IsNullOrWhiteSpace(previousSlug))
                    parts.Add($"prev[{NormalizeEventToken(previousSlug)}]");

                parts.Add($"improvement[{improvement.ToString("0.##", CultureInfo.InvariantCulture)}]");
                parts.Add($"ageReduction[{ageReduction.ToString("0.##", CultureInfo.InvariantCulture)}]");

                var text = string.Join(" ", parts);
                yield return (occurredAtUtc, text);
            }
        }
    }

    public void CreateJoinedEventsForAthletes(
        IEnumerable<(string AthleteSlug, DateTime JoinedAtUtc, int? CurrentRank, string? ReplacedSlug)> athletes,
        bool skipIfExists = true,
        double defaultRelevance = DefaultRelevanceJoined)
    {
        ArgumentNullException.ThrowIfNull(athletes);
        WriteCompetitionEvents((sqlite, tx) => InsertJoinedEvents(sqlite, tx, athletes, skipIfExists, defaultRelevance));
    }

    internal static void InsertJoinedEvents(SqliteConnection sqlite, SqliteTransaction transaction,
        IEnumerable<(string AthleteSlug, DateTime JoinedAtUtc, int? CurrentRank, string? ReplacedSlug)> athletes,
        bool skipIfExists = true, double defaultRelevance = DefaultRelevanceJoined)
    {
        using var insert = sqlite.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = """
            INSERT INTO Events (Id, Type, Text, OccurredAt, Relevance)
            SELECT @id, @type, @text, @occurredAt, @relevance
            WHERE @skipIfExists = 0 OR NOT EXISTS (
                SELECT 1 FROM Events WHERE Type=@type AND Text=@text AND OccurredAt=@occurredAt
            );
            """;
        insert.Parameters.AddWithValue("@skipIfExists", skipIfExists);
        var id = insert.Parameters.Add("@id", SqliteType.Text);
        var type = insert.Parameters.Add("@type", SqliteType.Integer);
        var text = insert.Parameters.Add("@text", SqliteType.Text);
        var occurredAt = insert.Parameters.Add("@occurredAt", SqliteType.Text);
        var relevance = insert.Parameters.Add("@relevance", SqliteType.Real);

        foreach (var (slug, joinedAtUtc, currentRank, replacedSlug) in athletes)
        {
            if (string.IsNullOrWhiteSpace(slug)) continue;
            occurredAt.Value = EnsureUtc(joinedAtUtc).ToString("o");
            Insert(EventType.Joined, $"slug[{slug}]", defaultRelevance);
            if (currentRank is not int rank || rank < 1) continue;

            var rankText = $"slug[{slug}] rank[{rank}]";
            if (!string.IsNullOrWhiteSpace(replacedSlug)) rankText += $" prev[{replacedSlug}]";
            Insert(EventType.NewRank, rankText, DefaultRelevanceNewRank);
        }

        void Insert(EventType eventType, string eventText, double eventRelevance)
        {
            id.Value = Guid.NewGuid().ToString("N");
            type.Value = (int)eventType;
            text.Value = eventText;
            relevance.Value = eventRelevance;
            insert.ExecuteNonQuery();
        }
    }

    public int CreateDonationReceivedEvents(
        IEnumerable<(string TxId, DateTime OccurredAtUtc, long AmountSatoshis)> items,
        bool skipIfExists = true,
        double defaultRelevance = DefaultRelevanceDonation)
    {
        ArgumentNullException.ThrowIfNull(items);
        var created = _db.Run(sqlite =>
        {
            using var tx = sqlite.BeginTransaction();
            using var exists = sqlite.CreateCommand();
            exists.Transaction = tx;
            exists.CommandText = $"""
                SELECT 1 FROM Events WHERE Type = {(int)EventType.DonationReceived} AND {DonationKey} = @key LIMIT 1;
                """;
            var key = exists.Parameters.Add("@key", SqliteType.Text);

            using var insert = sqlite.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO Events (Id, Type, Text, OccurredAt, Relevance) VALUES (@id, @type, @text, @occ, @rel);
                """;
            insert.Parameters.AddWithValue("@type", (int)EventType.DonationReceived);
            insert.Parameters.AddWithValue("@rel", defaultRelevance);
            var eventId = insert.Parameters.Add("@id", SqliteType.Text);
            var text = insert.Parameters.Add("@text", SqliteType.Text);
            var occurred = insert.Parameters.Add("@occ", SqliteType.Text);
            var count = 0;
            foreach (var (txId, occurredAtUtc, amount) in items)
            {
                if (string.IsNullOrWhiteSpace(txId) || amount <= 0) continue;
                key.Value = $"tx[{txId}]";
                if (skipIfExists && exists.ExecuteScalar() is not null) continue;

                eventId.Value = Guid.NewGuid().ToString("N");
                text.Value = FormattableString.Invariant($"{key.Value} sats[{amount}]");
                occurred.Value = EnsureUtc(occurredAtUtc).ToString("o");
                count += insert.ExecuteNonQuery();
            }
            tx.Commit();
            return count;
        });

        if (created > 0) ReloadIntoCache();
        return created;
    }

    public void CreateAthleteCountMilestoneEvents(
        IEnumerable<(int Count, DateTime OccurredAtUtc)> items,
        bool skipIfExists = true,
        double defaultRelevance = DefaultRelevanceAthleteMilestone)
    {
        if (items is null) throw new ArgumentNullException(nameof(items));

        int created = 0;

        _db.Run(sqlite =>
        {
            using var tx = sqlite.BeginTransaction();

            using var existsCmd = sqlite.CreateCommand();
            existsCmd.Transaction = tx;
            existsCmd.CommandText = "SELECT 1 FROM Events WHERE Type=@t AND Text=@txt LIMIT 1;";
            var exType = existsCmd.Parameters.Add("@t", SqliteType.Integer);
            var exText = existsCmd.Parameters.Add("@txt", SqliteType.Text);

            using var insertCmd = sqlite.CreateCommand();
            insertCmd.Transaction = tx;
            insertCmd.CommandText =
                "INSERT INTO Events (Id, Type, Text, OccurredAt, Relevance) VALUES (@id, @type, @text, @occ, @rel);";
            var pId = insertCmd.Parameters.Add("@id", SqliteType.Text);
            var pTyp = insertCmd.Parameters.Add("@type", SqliteType.Integer);
            var pTxt = insertCmd.Parameters.Add("@text", SqliteType.Text);
            var pOcc = insertCmd.Parameters.Add("@occ", SqliteType.Text);
            var pRel = insertCmd.Parameters.Add("@rel", SqliteType.Real);

            foreach (var (count, occurredAtUtc) in items)
            {
                if (count <= 0) continue;

                var occurredAt = EnsureUtc(occurredAtUtc).ToString("o");
                var text = $"athletes[{count}]";

                var shouldInsert = true;
                if (skipIfExists)
                {
                    exType.Value = (int)EventType.AthleteCountMilestone;
                    exText.Value = text;
                    shouldInsert = existsCmd.ExecuteScalar() == null;
                }

                if (!shouldInsert) continue;

                pId.Value = Guid.NewGuid().ToString("N");
                pTyp.Value = (int)EventType.AthleteCountMilestone;
                pTxt.Value = text;
                pOcc.Value = occurredAt;
                pRel.Value = defaultRelevance;

                insertCmd.ExecuteNonQuery();
                created++;
            }

            tx.Commit();
        });

        if (created > 0)
        {
            ReloadIntoCache();
        }
    }

    public bool HasAnySeasonFinalResults(int seasonId)
    {
        var pat = $"%season[{seasonId}]%";

        return _db.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = "SELECT 1 FROM Events WHERE Type=@t AND Text LIKE @pat LIMIT 1;";
            cmd.Parameters.AddWithValue("@t", (int)EventType.SeasonFinalResult);
            cmd.Parameters.AddWithValue("@pat", pat);
            return cmd.ExecuteScalar() != null;
        });
    }

    public void UpsertLongevitymaxxingChallengeResults(
        IEnumerable<LongevitymaxxingChallengeResultEventRow> rows,
        double defaultRelevance = DefaultRelevanceLongevitymaxxingChallengeResult)
    {
        if (rows is null) throw new ArgumentNullException(nameof(rows));

        var rowList = rows.ToList();
        if (rowList.Count == 0) return;

        var changed = 0;

        _db.Run(sqlite =>
        {
            using var tx = sqlite.BeginTransaction();
            using var upsertCmd = sqlite.CreateCommand();
            upsertCmd.Transaction = tx;
            upsertCmd.CommandText =
                """
                INSERT INTO Events (Id, Type, Text, OccurredAt, Relevance, VisibleOnWebsite, SlackProcessed, XProcessed, ThreadsProcessed, FacebookProcessed)
                VALUES (@id, @type, @text, @occ, @rel, 1, 1, 1, 1, 1)
                ON CONFLICT(Id) DO UPDATE SET
                    Text = excluded.Text,
                    OccurredAt = excluded.OccurredAt,
                    Relevance = excluded.Relevance,
                    VisibleOnWebsite = 1,
                    SlackProcessed = 1,
                    XProcessed = 1,
                    ThreadsProcessed = 1,
                    FacebookProcessed = 1
                WHERE Events.Text <> excluded.Text
                   OR Events.OccurredAt <> excluded.OccurredAt
                   OR Events.Relevance <> excluded.Relevance
                   OR Events.VisibleOnWebsite <> 1
                   OR Events.SlackProcessed <> 1
                   OR Events.XProcessed <> 1
                   OR Events.ThreadsProcessed <> 1
                   OR Events.FacebookProcessed <> 1;
                """;
            var pId = upsertCmd.Parameters.Add("@id", SqliteType.Text);
            var pType = upsertCmd.Parameters.Add("@type", SqliteType.Integer);
            var pText = upsertCmd.Parameters.Add("@text", SqliteType.Text);
            var pOcc = upsertCmd.Parameters.Add("@occ", SqliteType.Text);
            var pRel = upsertCmd.Parameters.Add("@rel", SqliteType.Real);

            foreach (var row in rowList)
            {
                if (string.IsNullOrWhiteSpace(row.ParticipantId)) continue;
                if (row.Placement < 1) continue;
                if (row.DurationDays < 1) continue;

                var text = BuildLongevitymaxxingChallengeResultText(row);
                if (string.IsNullOrWhiteSpace(text)) continue;

                pId.Value = $"longevitymaxxing-result-{NormalizeEventToken(row.ParticipantId)}";
                pType.Value = (int)EventType.LongevitymaxxingChallengeResult;
                pText.Value = text;
                pOcc.Value = EnsureUtc(row.OccurredAtUtc).ToString("o");
                pRel.Value = defaultRelevance;
                changed += upsertCmd.ExecuteNonQuery();
            }

            tx.Commit();
        });

        if (changed > 0)
        {
            ReloadIntoCache();
        }
    }

    public bool HasCustomEventWithTitle(string titleRaw) =>
        !string.IsNullOrWhiteSpace(titleRaw) && _db.Run(sqlite => HasCustomEventWithTitle(sqlite, null, titleRaw));

    private static bool HasCustomEventWithTitle(SqliteConnection sqlite, SqliteTransaction? tx, string titleRaw)
    {
        using var cmd = sqlite.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT 1 FROM Events WHERE Type=@t AND (Text LIKE @patLf OR Text LIKE @patCrLf) LIMIT 1;";
        cmd.Parameters.AddWithValue("@t", (int)EventType.CustomEvent);
        cmd.Parameters.AddWithValue("@patLf", titleRaw + "\n\n%");
        cmd.Parameters.AddWithValue("@patCrLf", titleRaw + "\r\n\r\n%");
        return cmd.ExecuteScalar() != null;
    }

    public void UpsertSeasonFinalResults(
        int seasonId,
        DateTime closesAtUtc,
        IReadOnlyList<SeasonFinalResultRow> rows,
        double defaultRelevance = DefaultRelevanceSeasonFinalResult)
    {
        ArgumentNullException.ThrowIfNull(rows);
        WriteCompetitionEvents((sqlite, tx) =>
            InsertSeasonFinalResults(sqlite, tx, seasonId, closesAtUtc, rows, defaultRelevance));
    }

    internal void PublishSeasonFinalResults(int seasonId, DateTime closesAtUtc, IReadOnlyList<SeasonFinalResultRow> rows,
        string title, string content, DateTime announcedAtUtc)
    {
        // Readers should never see the season placements without the conclusion.
        // An older instance may already have committed either half.
        WriteCompetitionEvents((sqlite, tx) =>
        {
            InsertSeasonFinalResults(sqlite, tx, seasonId, closesAtUtc, rows, DefaultRelevanceSeasonFinalResult);
            if (HasCustomEventWithTitle(sqlite, tx, title)) return;

            var targets = new CustomEventDeliveryTargets(SendToWebpage: true, SendToSlack: false,
                SendToX: false, SendToThreads: false, SendToFacebook: false);
            if (!InsertCustomEvent(sqlite, tx, Guid.NewGuid().ToString("N"), title + "\n\n" + content,
                    EnsureUtc(announcedAtUtc).ToString("o"), DefaultRelevanceCustomEvent, targets.ToStorageFlags(), targets))
                throw new InvalidOperationException("Could not publish the season conclusion.");
        });
    }

    private static void InsertSeasonFinalResults(SqliteConnection sqlite, SqliteTransaction tx, int seasonId,
        DateTime closesAtUtc, IReadOnlyList<SeasonFinalResultRow> rows, double defaultRelevance)
    {
        using var insertCmd = sqlite.CreateCommand();
        insertCmd.Transaction = tx;
        insertCmd.CommandText = """
            INSERT INTO Events (Id, Type, Text, OccurredAt, Relevance, SlackProcessed, XProcessed, ThreadsProcessed, FacebookProcessed)
            SELECT @id, @type, @text, @occ, @rel, 1, 1, 1, 1
            WHERE NOT EXISTS (SELECT 1 FROM Events WHERE Type=@type AND Text=@text AND OccurredAt=@occ);
            """;
        insertCmd.Parameters.AddWithValue("@type", (int)EventType.SeasonFinalResult);
        insertCmd.Parameters.AddWithValue("@occ", EnsureUtc(closesAtUtc).ToString("o"));
        insertCmd.Parameters.AddWithValue("@rel", defaultRelevance);
        var pId = insertCmd.Parameters.Add("@id", SqliteType.Text);
        var pText = insertCmd.Parameters.Add("@text", SqliteType.Text);
        foreach (var row in rows)
        {
            if (string.IsNullOrWhiteSpace(row.AthleteSlug) || row.Place < 1) continue;
            var ageDiffText = row.AgeDiff.ToString("0.00", CultureInfo.InvariantCulture);
            pId.Value = Guid.NewGuid().ToString("N");
            pText.Value = $"slug[{row.AthleteSlug}] season[{seasonId}] place[{row.Place}] clock[{row.ClockId}] ageDiff[{ageDiffText}]";
            insertCmd.ExecuteNonQuery();
        }
    }

    public string CreateCustomEvent(
        string titleRaw,
        string contentRaw,
        DateTime? occurredAtUtc = null,
        double relevance = DefaultRelevanceCustomEvent,
        bool visibleOnWebsite = true,
        CustomEventDeliveryTargets? deliveryTargets = null,
        Guid? submissionId = null,
        Guid? permanentEventId = null)
    {
        if (string.IsNullOrWhiteSpace(titleRaw)) throw new ArgumentNullException(nameof(titleRaw));
        contentRaw ??= "";

        var combinedRaw = titleRaw + "\n\n" + contentRaw;
        var submission = FormSubmission.Create("custom-event", submissionId, new { titleRaw, contentRaw, deliveryTargets });
        var occurredAt = EnsureUtc(occurredAtUtc ?? _clock.GetUtcNow().UtcDateTime).ToString("o");
        var eventId = (permanentEventId ?? Guid.NewGuid()).ToString("N");
        var storageFlags = deliveryTargets?.ToStorageFlags()
            ?? CustomEventStorageFlags.ForDefaultCustomEvent(
                visibleOnWebsite,
                _xEvents.IsConfigured,
                _threadsEvents.IsConfigured,
                _facebookEvents.IsConfigured);

        var created = _db.Run(sqlite =>
        {
            using var tx = sqlite.BeginTransaction(deferred: false);
            if (submission?.Read(sqlite, tx) is string existingId)
            {
                eventId = existingId;
                return false;
            }

            if (!InsertCustomEvent(sqlite, tx, eventId, combinedRaw, occurredAt, relevance, storageFlags, deliveryTargets))
                return false;

            submission?.Complete(sqlite, tx, eventId);
            tx.Commit();
            return true;
        });

        if (created)
        {
            ReloadIntoCache();
            RequestDispatch();
        }

        return eventId;
    }

    private static bool InsertCustomEvent(SqliteConnection sqlite, SqliteTransaction tx, string eventId,
        string combinedRaw, string occurredAt, double relevance, CustomEventStorageFlags storageFlags,
        CustomEventDeliveryTargets? deliveryTargets, string? mediaStoryId = null)
    {
        using var insertCmd = sqlite.CreateCommand();
        insertCmd.Transaction = tx;
        insertCmd.CommandText =
            """
            INSERT INTO Events (Id, Type, Text, OccurredAt, Relevance, VisibleOnWebsite, SlackProcessed, XProcessed, ThreadsProcessed, FacebookProcessed, MediaStoryId)
            VALUES (@id, @type, @text, @occ, @rel, @visibleOnWebsite, @slackProcessed, @xProcessed, @threadsProcessed, @facebookProcessed, @mediaStoryId)
            ON CONFLICT(Id) DO NOTHING;
            """;
        insertCmd.Parameters.AddWithValue("@id", eventId);
        insertCmd.Parameters.AddWithValue("@type", (int)EventType.CustomEvent);
        insertCmd.Parameters.AddWithValue("@text", combinedRaw);
        insertCmd.Parameters.AddWithValue("@mediaStoryId", (object?)mediaStoryId ?? DBNull.Value);
        insertCmd.Parameters.AddWithValue("@occ", occurredAt);
        insertCmd.Parameters.AddWithValue("@rel", relevance);
        insertCmd.Parameters.AddWithValue("@visibleOnWebsite", storageFlags.VisibleOnWebsite);
        insertCmd.Parameters.AddWithValue("@slackProcessed", storageFlags.SlackProcessed);
        insertCmd.Parameters.AddWithValue("@xProcessed", storageFlags.XProcessed);
        insertCmd.Parameters.AddWithValue("@threadsProcessed", storageFlags.ThreadsProcessed);
        insertCmd.Parameters.AddWithValue("@facebookProcessed", storageFlags.FacebookProcessed);

        if (insertCmd.ExecuteNonQuery() == 0) return false;

        SocialDeliveryStore.SelectCustomEventTarget(sqlite, tx, eventId,
            deliveryTargets?.SendToMastodon ?? true, SocialDeliveryStore.Mastodon);
        SocialDeliveryStore.SelectCustomEventTarget(sqlite, tx, eventId,
            deliveryTargets?.SendToNostr ?? true, SocialDeliveryStore.Nostr);
        SocialDeliveryStore.SelectCustomEventTarget(sqlite, tx, eventId,
            deliveryTargets?.SendToReddit ?? true, SocialDeliveryStore.Reddit);
        SocialDeliveryStore.SelectCustomEventTarget(sqlite, tx, eventId,
            deliveryTargets?.SendToBluesky ?? true, SocialDeliveryStore.Bluesky);
        SocialDeliveryStore.SelectCustomEventTarget(sqlite, tx, eventId,
            deliveryTargets?.SendToWebPush ?? false, SocialDeliveryStore.WebPush);
        SocialDeliveryStore.SelectCustomEventTarget(sqlite, tx, eventId,
            deliveryTargets?.SendToInstagram ?? true, SocialDeliveryStore.Instagram);
        SocialDeliveryStore.SelectCustomEventTarget(sqlite, tx, eventId,
            deliveryTargets?.SendToTelegram == true, SocialDeliveryStore.Telegram);
        return true;
    }

    internal IReadOnlyDictionary<string, DateTime> GetPublicResultAnnouncements(
        string athleteSlug, IEnumerable<string> testDates, DateTime throughUtc)
    {
        var dates = testDates.Distinct(StringComparer.Ordinal).ToArray();
        if (dates.Length == 0) return new Dictionary<string, DateTime>();
        return _db.Run(sqlite =>
        {
            using var command = sqlite.CreateCommand();
            // Each date on this profile looks up one Event by primary key.
            command.CommandText = """
                SELECT dates.value, e.OccurredAt
                FROM json_each(@dates) AS dates CROSS JOIN Events AS e
                WHERE e.Id = @prefix || dates.value AND e.Type = @type
                  AND e.VisibleOnWebsite = 1 AND e.OccurredAt <= @through;
                """;
            command.Parameters.AddWithValue("@dates", JsonSerializer.Serialize(dates));
            command.Parameters.AddWithValue("@prefix", $"accepted-result:{athleteSlug}:");
            command.Parameters.AddWithValue("@type", (int)EventType.TestResultAccepted);
            command.Parameters.AddWithValue("@through", EnsureUtc(throughUtc).ToString("O", CultureInfo.InvariantCulture));
            var announced = new Dictionary<string, DateTime>(StringComparer.Ordinal);
            using var reader = command.ExecuteReader();
            while (reader.Read())
                announced.Add(reader.GetString(0), DateTime.Parse(reader.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind));
            return announced;
        });
    }

    private const string SelectEventRows =
        "SELECT Id, Type, Text, OccurredAt, Relevance, VisibleOnWebsite, Restorations, MediaStoryId FROM Events";

    internal EventSyndication GetSyndication()
    {
        // A poll can arrive before the file watcher notices an external correction.
        RefreshPublicEvents();
        return PublicFeed.Syndication;
    }

    public IReadOnlyList<EventItem> GetEvents(
        EventType? type = null,
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        bool? visibleOnWebsite = null,
        int? limit = null,
        int offset = 0,
        bool newestFirst = true)
    {
        var filters = new List<string>();
        var parameters = new List<SqliteParameter>();

        if (type.HasValue)
        {
            filters.Add("Type = @type");
            parameters.Add(new SqliteParameter("@type", (int)type.Value));
        }

        if (fromUtc.HasValue)
        {
            filters.Add("OccurredAt >= @from");
            parameters.Add(new SqliteParameter("@from", EnsureUtc(fromUtc.Value).ToString("o")));
        }

        if (toUtc.HasValue)
        {
            filters.Add("OccurredAt <= @to");
            parameters.Add(new SqliteParameter("@to", EnsureUtc(toUtc.Value).ToString("o")));
        }

        if (visibleOnWebsite.HasValue)
        {
            filters.Add("VisibleOnWebsite = @visibleOnWebsite");
            parameters.Add(new SqliteParameter("@visibleOnWebsite", visibleOnWebsite.Value ? 1 : 0));
        }

        var sql =
            SelectEventRows +
            (filters.Count > 0 ? " WHERE " + string.Join(" AND ", filters) : "") +
            $" ORDER BY OccurredAt {(newestFirst ? "DESC" : "ASC")}, CASE " +
            $"WHEN Type = {(int)EventType.Joined} THEN 0 " +
            $"WHEN Type = {(int)EventType.BecamePro} THEN 1 " +
            $"WHEN Type = {(int)EventType.BiologicalAgeImproved} THEN 2 " +
            $"WHEN Type = {(int)EventType.CrowdAgeTop10Change} THEN 3 " +
            $"WHEN Type = {(int)EventType.AgeImprovementTop10Change} THEN 4 " +
            $"WHEN Type = {(int)EventType.PhenoAgeTop10Change} THEN 4 " +
            $"WHEN Type = {(int)EventType.NewRank} THEN 5 " +
            $"WHEN Type = {(int)EventType.SeasonFinalResult} THEN 6 " +
            $"WHEN Type = {(int)EventType.LongevitymaxxingChallengeResult} THEN 7 " +
            $"WHEN Type = {(int)EventType.BadgeAward} THEN 8 " +
            $"ELSE 9 END ASC" +
            (limit.HasValue ? " LIMIT @limit OFFSET @offset" : "");

        return _db.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = sql;
            foreach (var p in parameters) cmd.Parameters.Add(p);
            if (limit.HasValue)
            {
                cmd.Parameters.AddWithValue("@limit", limit.Value);
                cmd.Parameters.AddWithValue("@offset", Math.Max(0, offset));
            }

            return ReadEventRows(cmd);
        });
    }

    private static List<EventItem> ReadEventRows(SqliteCommand command)
    {
        var events = new List<EventItem>();
        using var reader = command.ExecuteReader();
        while (reader.Read()) events.Add(Map(reader));
        return events;
    }

    // Older releases recorded this reason only when a channel still had an
    // empty skip reason. An explicit decision always wins over delivery history.
    internal const string HiddenForMissingAthleteSql = """
        (VisibleOnWebsite = 0 AND COALESCE(HiddenForMissingAthlete,
            XSkipReason = 'MissingAthlete' OR ThreadsSkipReason = 'MissingAthlete' OR FacebookSkipReason = 'MissingAthlete', 0))
        """;

    public int CleanupEventsForMissingAthletes(IReadOnlySet<string> activeAthleteSlugs,
        IReadOnlySet<string>? archivedSlugs = null)
    {
        ArgumentNullException.ThrowIfNull(activeAthleteSlugs);

        var knownSlugs = activeAthleteSlugs
            .Select(NormalizeAthleteSlugForEventCleanup)
            .Where(slug => !string.IsNullOrWhiteSpace(slug))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (knownSlugs.Count < MinimumActiveAthleteSlugCountForEventCleanup)
        {
            _log.LogWarning(
                "Skipped missing-athlete Event cleanup because only {AthleteCount} active athlete slug(s) were loaded.",
                knownSlugs.Count);
            return 0;
        }

        var archived = archivedSlugs?.Select(NormalizeAthleteSlugForEventCleanup).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (archived is not null) knownSlugs.UnionWith(archived);
        var (removed, restored) = _db.Run(sqlite =>
        {
            var archivedIds = new List<string>();
            var changes = new List<(string Id, bool Visible)>();
            var hiddenCount = 0;
            var restoredCount = 0;

            using var tx = sqlite.BeginTransaction();
            using (var select = sqlite.CreateCommand())
            {
                select.Transaction = tx;
                select.CommandText = $"""
                    SELECT Id, Type, Text, VisibleOnWebsite, {HiddenForMissingAthleteSql}, HiddenForMissingAthlete IS NULL
                    FROM Events;
                    """;
                var references = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                using var reader = select.ExecuteReader();
                while (reader.Read())
                {
                    if (!IsAthleteCentricEventType((EventType)reader.GetInt32(1))) continue;
                    references.Clear();
                    var subject = CollectAthleteReferences(reader.GetString(2), references);
                    if (references.Count == 0) continue;

                    // Keep the original result and its links readable. Only retire unsent announcements
                    // about the disqualified athlete, not a competitor who previously overtook them.
                    if (subject.Length > 0 && archived?.Contains(subject) == true)
                        archivedIds.Add(reader.GetString(0));

                    var isVisible = reader.GetBoolean(3);
                    var hiddenForMissingAthlete = reader.GetBoolean(4);
                    if (!isVisible && !hiddenForMissingAthlete) continue;

                    var shouldShow = knownSlugs.IsSupersetOf(references);
                    // Retire pending retries on legacy hidden rows too, even if
                    // this is the first startup since the athlete returned.
                    var legacyHidden = hiddenForMissingAthlete && reader.GetBoolean(5);
                    if (isVisible == shouldShow && !legacyHidden) continue;
                    changes.Add((reader.GetString(0), shouldShow));
                    if (isVisible) hiddenCount++;
                    else if (shouldShow) restoredCount++;
                }
            }

            var now = _clock.GetUtcNow();
            foreach (var id in archivedIds)
                SocialDeliveryStore.SuppressUnsentEvent(sqlite, tx, id, "Disqualified", now);

            using var update = sqlite.CreateCommand();
            update.Transaction = tx;
            update.CommandText = """
                UPDATE Events SET VisibleOnWebsite = @visible, HiddenForMissingAthlete = 1 - @visible WHERE Id = @id;
                """;
            var eventId = update.Parameters.Add("@id", SqliteType.Text);
            var visible = update.Parameters.Add("@visible", SqliteType.Integer);
            foreach (var change in changes)
            {
                eventId.Value = change.Id;
                visible.Value = change.Visible;
                update.ExecuteNonQuery();
                SocialDeliveryStore.SuppressUnsentEvent(sqlite, tx, change.Id, "MissingAthlete", now);
            }

            tx.Commit();
            return (hiddenCount, restoredCount);
        });

        if (removed > 0 || restored > 0)
        {
            _log.LogInformation(
                "Reconciled athlete Event visibility: hid {HiddenEventCount} with missing references and restored {RestoredEventCount} whose athletes returned.",
                removed,
                restored);
            ReloadIntoCache();
        }

        return removed;
    }

    public int CleanupAmateurAgeReductionGraduationLinks(IReadOnlySet<string> currentProSlugs)
    {
        ArgumentNullException.ThrowIfNull(currentProSlugs);

        var normalizedProSlugs = currentProSlugs
            .Select(NormalizeAthleteSlugForEventCleanup)
            .Where(slug => !string.IsNullOrWhiteSpace(slug))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (normalizedProSlugs.Count == 0)
            return 0;

        var updated = _db.Run(sqlite =>
        {
            var updates = new List<(string Id, string Text)>();
            var graduationTimes = new Dictionary<string, List<DateTime>>(StringComparer.OrdinalIgnoreCase);

            using (var selectGraduations = sqlite.CreateCommand())
            {
                selectGraduations.CommandText = "SELECT Text, OccurredAt FROM Events WHERE Type=@type;";
                selectGraduations.Parameters.AddWithValue("@type", (int)EventType.BecamePro);

                using var reader = selectGraduations.ExecuteReader();
                while (reader.Read())
                {
                    var text = reader.GetString(0);
                    if (!EventHelpers.TryExtractSlug(text, out var slug))
                        continue;

                    var normalizedSlug = NormalizeAthleteSlugForEventCleanup(slug);
                    if (!normalizedProSlugs.Contains(normalizedSlug))
                        continue;

                    var occurredAtUtc = EnsureUtc(DateTime.Parse(reader.GetString(1), null, DateTimeStyles.RoundtripKind));
                    if (!graduationTimes.TryGetValue(normalizedSlug, out var times))
                    {
                        times = new List<DateTime>();
                        graduationTimes[normalizedSlug] = times;
                    }

                    times.Add(occurredAtUtc);
                }
            }

            if (graduationTimes.Count == 0)
                return 0;

            using (var select = sqlite.CreateCommand())
            {
                select.CommandText = "SELECT Id, Text, OccurredAt FROM Events WHERE Type=@type AND Text LIKE '%prev%';";
                select.Parameters.AddWithValue("@type", (int)EventType.BadgeAward);

                using var reader = select.ExecuteReader();
                while (reader.Read())
                {
                    var id = reader.GetString(0);
                    var text = reader.GetString(1);
                    if (!IsAmateurAgeReductionBadgeEvent(text))
                        continue;

                    var occurredAtUtc = EnsureUtc(DateTime.Parse(reader.GetString(2), null, DateTimeStyles.RoundtripKind));
                    var cleaned = RemoveGraduatedAmateurReplacementLinks(text, occurredAtUtc, graduationTimes);
                    if (!string.Equals(cleaned, text, StringComparison.Ordinal))
                        updates.Add((id, cleaned));
                }
            }

            if (updates.Count == 0)
                return 0;

            using var tx = sqlite.BeginTransaction();
            using var update = sqlite.CreateCommand();
            update.Transaction = tx;
            update.CommandText = "UPDATE Events SET Text=@text WHERE Id=@id;";
            var pText = update.Parameters.Add("@text", SqliteType.Text);
            var pId = update.Parameters.Add("@id", SqliteType.Text);

            var count = 0;
            foreach (var (id, text) in updates)
            {
                pText.Value = text;
                pId.Value = id;
                count += update.ExecuteNonQuery();
            }

            tx.Commit();
            return count;
        });

        if (updated > 0)
        {
            _log.LogInformation("Cleaned {EventCount} Amateur age-reduction graduation Event replacement link(s).", updated);
            ReloadIntoCache();
        }

        return updated;
    }

    // Store the per-profile history on the single website ruling, in the same transaction
    // as the awards. Never turn an administrative change into a competitive social event.
    internal static void StoreRestorations(SqliteConnection sqlite, SqliteTransaction tx,
        Guid rulingId, CompetitionRuling.Restoration[] restorations)
    {
        using var command = sqlite.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "UPDATE Events SET Restorations=@results WHERE Id=@id AND Type=@type AND Restorations IS NULL";
        command.Parameters.AddWithValue("@id", rulingId.ToString("N"));
        command.Parameters.AddWithValue("@type", (int)EventType.CustomEvent);
        command.Parameters.AddWithValue("@results", JsonSerializer.Serialize(restorations));
        command.ExecuteNonQuery();
    }

    public void ReloadIntoCache() => RefreshPublicEvents(force: true);

    internal void RefreshPublicEvents(bool force = false)
    {
        // Keep publication in the read's gate so an older refresh cannot replace a newer snapshot.
        _db.Run(sqlite =>
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = "SELECT Revision FROM PublicEventFeedRevision WHERE Id = 1;";
            var revision = (long)command.ExecuteScalar()!;
            var now = _clock.GetUtcNow().UtcDateTime;
            if (!force && _cachedPublicRevision == revision &&
                (_publicFeed.NextPublicationUtc is not { } due || due > now)) return;
            var items = GetEvents(visibleOnWebsite: true);
            var nextPublication = items.Where(e => e.Type == EventType.CustomEvent && e.OccurredAtUtc > now)
                .Min(e => (DateTime?)e.OccurredAtUtc);
            if (nextPublication.HasValue)
                items = items.Where(e => e.Type != EventType.CustomEvent || e.OccurredAtUtc <= now).ToArray();
            var slugs = HighlightPermalinks.GetOrAssign(sqlite, items);
            var highlights = new Dictionary<string, EventItem>(StringComparer.OrdinalIgnoreCase);
            var arr = new JsonArray();
            foreach (var e in items)
            {
                var json = e.ToJson(_assetVersions);
                if (e.Type == EventType.CustomEvent && slugs.TryGetValue(e.Id, out var slug))
                {
                    json["ArticlePath"] = HighlightArticle.PathFor(slug);
                    highlights.Add(slug, e);
                }
                arr.Add(json);
            }
            Volatile.Write(ref _publicFeed, new PublicFeedSnapshot(arr, items, highlights, nextPublication));
            _cachedPublicRevision = revision;
        });
    }

    private static EventItem Map(SqliteDataReader r)
    {
        var id = r.GetString(0);
        var typeInt = r.GetInt32(1);
        var text = r.GetString(2);
        var occurred = DateTime.Parse(r.GetString(3), null, System.Globalization.DateTimeStyles.RoundtripKind);
        var relevance = r.GetDouble(4);
        var visibleOnWebsite = r.GetInt32(5) != 0;

        var type = Enum.IsDefined(typeof(EventType), typeInt) ? (EventType)typeInt : EventType.General;
        return new EventItem(id, type, text, occurred, relevance, visibleOnWebsite)
        {
            RestorationsJson = r.IsDBNull(6) ? null : r.GetString(6),
            IsAthleteMedia = !r.IsDBNull(7)
        };
    }

    internal static bool IsAthleteCentricEventType(EventType type) =>
        type is EventType.Joined
            or EventType.NewRank
            or EventType.BadgeAward
            or EventType.SeasonFinalResult
            or EventType.LongevitymaxxingChallengeResult
            or EventType.BecamePro
            or EventType.BiologicalAgeImproved
            or EventType.CrowdAgeTop10Change
            or EventType.AgeImprovementTop10Change
            or EventType.PhenoAgeTop10Change
            or EventType.TestResultAccepted;

    internal static IReadOnlyList<string> ExtractReferencedAthleteSlugs(string text)
    {
        var slugs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CollectAthleteReferences(text, slugs);
        return slugs.ToList();
    }

    private static string CollectAthleteReferences(string text, HashSet<string> slugs)
    {
        EventHelpers.TryExtractSlug(text, out var slug);
        var subject = NormalizeAthleteSlugForEventCleanup(slug);
        if (subject.Length != 0) slugs.Add(subject);

        if (EventHelpers.TryExtractPrev(text, out var prev))
            AddNormalizedSlug(slugs, prev);

        if (EventHelpers.TryExtractPrevs(text, out var prevs))
        {
            foreach (var previousSlug in prevs)
                AddNormalizedSlug(slugs, previousSlug);
        }

        return subject;
    }

    internal static string NormalizeAthleteSlugForEventCleanup(string? slug) =>
        string.IsNullOrWhiteSpace(slug)
            ? string.Empty
            : slug.Trim().Replace('-', '_');

    private static void AddNormalizedSlug(HashSet<string> slugs, string slug)
    {
        var normalized = NormalizeAthleteSlugForEventCleanup(slug);
        if (!string.IsNullOrWhiteSpace(normalized))
            slugs.Add(normalized);
    }

    private static bool IsAmateurAgeReductionBadgeEvent(string text)
    {
        if (!EventHelpers.TryExtractBadgeLabel(text, out var label))
            return false;

        if (!string.Equals(EventHelpers.NormalizeBadgeLabel(label), "Age reduction", StringComparison.OrdinalIgnoreCase))
            return false;

        if (!EventHelpers.TryExtractCategory(text, out var category) ||
            !string.Equals(category, "Amateur", StringComparison.OrdinalIgnoreCase))
            return false;

        if (!EventHelpers.TryExtractValue(text, out var value))
            return true;

        return string.IsNullOrWhiteSpace(value) ||
               string.Equals(value, "Amateur", StringComparison.OrdinalIgnoreCase);
    }

    private static string RemoveGraduatedAmateurReplacementLinks(
        string text,
        DateTime occurredAtUtc,
        IReadOnlyDictionary<string, List<DateTime>> graduationTimes)
    {
        var result = text;

        if (EventHelpers.TryExtractPrev(text, out var prev) &&
            IsNearProGraduation(prev, occurredAtUtc, graduationTimes))
        {
            result = Regex.Replace(result, @"\s*\bprev\[[^\]]*\]", "", RegexOptions.CultureInvariant);
        }

        if (EventHelpers.TryExtractPrevs(text, out var prevs))
        {
            var remaining = prevs
                .Where(slug => !IsNearProGraduation(slug, occurredAtUtc, graduationTimes))
                .ToList();

            if (remaining.Count != prevs.Length)
            {
                result = remaining.Count == 0
                    ? Regex.Replace(result, @"\s*\bprevs\[[^\]]*\]", "", RegexOptions.CultureInvariant)
                    : Regex.Replace(result, @"\bprevs\[[^\]]*\]", _ => $"prevs[{string.Join(",", remaining)}]", RegexOptions.CultureInvariant);
            }
        }

        return result.Trim();
    }

    private static bool IsNearProGraduation(
        string slug,
        DateTime occurredAtUtc,
        IReadOnlyDictionary<string, List<DateTime>> graduationTimes)
    {
        var normalizedSlug = NormalizeAthleteSlugForEventCleanup(slug);
        if (!graduationTimes.TryGetValue(normalizedSlug, out var times))
            return false;

        var occurred = EnsureUtc(occurredAtUtc);
        return times.Any(t => (EnsureUtc(t) - occurred).Duration() <= AmateurAgeReductionGraduationCleanupWindow);
    }

    private static string BuildLongevitymaxxingChallengeResultText(LongevitymaxxingChallengeResultEventRow row)
    {
        var displayName = NormalizeEventToken(row.DisplayName);
        if (string.IsNullOrWhiteSpace(displayName))
            displayName = "Participant";

        var parts = new List<string>
        {
            "challenge[longevitymaxxing]",
            $"pid[{NormalizeEventToken(row.ParticipantId)}]",
            $"name[{displayName}]",
            $"place[{row.Placement}]",
            $"checkedIn[{Math.Max(0, row.CheckedInDays)}]",
            $"points[{Math.Max(0, row.TotalPoints)}]",
            $"days[{row.DurationDays}]"
        };

        if (!string.IsNullOrWhiteSpace(row.AthleteSlug))
            parts.Add($"slug[{NormalizeEventToken(row.AthleteSlug)}]");

        if (row.Completed)
            parts.Add("completed[1]");

        return string.Join(" ", parts);
    }

    private static string NormalizeEventToken(string? value)
    {
        var normalized = (value ?? "")
            .Replace('[', '(')
            .Replace(']', ')')
            .ReplaceLineEndings(" ")
            .Trim();

        return string.Join(" ", normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private static DateTime EnsureUtc(DateTime dt) =>
        dt.Kind == DateTimeKind.Utc ? dt : DateTime.SpecifyKind(dt, DateTimeKind.Utc);

    private static string? NormalizeImprovementClock(string? clock)
    {
        if (string.Equals(clock, "pheno", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(clock, "phenoage", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(clock, "pheno age", StringComparison.OrdinalIgnoreCase))
            return "pheno";

        if (string.Equals(clock, "bortz", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(clock, "bortzage", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(clock, "bortz age", StringComparison.OrdinalIgnoreCase))
            return "bortz";

        return null;
    }

    private void FireAndForgetSlack(EventType type, string rawText)
    {
        if (type == EventType.NewRank)
        {
            if (!EventHelpers.TryExtractRank(rawText, out var rank) || rank > 10) return;
            _ = _slackEvents.BufferAsync(type, rawText);
            return;
        }

        if (type == EventType.CustomEvent)
        {
            if (!EventHelpers.TryExtractCustomEventTitle(rawText, out var title))
                return;

            if (string.Equals(title, "Test", StringComparison.Ordinal))
                return;

            _ = _slackEvents.SendImmediateAsync(type, rawText);
            return;
        }

        if (type == EventType.DonationReceived || type == EventType.AthleteCountMilestone)
        {
            _ = _slackEvents.SendImmediateAsync(type, rawText);
            return;
        }

        if (type == EventType.CrowdAgeTop10Change)
        {
            _ = _slackEvents.BufferAsync(type, rawText);
            return;
        }

        if (type is EventType.AgeImprovementTop10Change or EventType.PhenoAgeTop10Change)
        {
            _ = _slackEvents.BufferAsync(type, rawText);
            return;
        }

        if (type == EventType.BadgeAward)
        {
            if (!EventHelpers.TryExtractBadgeLabel(rawText, out var label)) return;

            var norm = EventHelpers.NormalizeBadgeLabel(label);

            if (string.Equals(norm, "Podcast", StringComparison.OrdinalIgnoreCase))
            {
                _ = _slackEvents.BufferAsync(type, rawText);
                return;
            }

            if (!EventHelpers.TryExtractPlace(rawText, out var place) || place != 1) return;

            if (string.Equals(norm, "Age reduction", StringComparison.OrdinalIgnoreCase))
            {
                _ = _slackEvents.BufferAsync(type, rawText);
                return;
            }

            if (string.Equals(norm, "Chronological age – oldest", StringComparison.OrdinalIgnoreCase)
                || string.Equals(norm, "Chronological age – youngest", StringComparison.OrdinalIgnoreCase)
                || string.Equals(norm, "Pheno Age – lowest", StringComparison.OrdinalIgnoreCase)
                || string.Equals(norm, "Bortz Age – lowest", StringComparison.OrdinalIgnoreCase))
            {
                _ = _slackEvents.BufferAsync(type, rawText);
                return;
            }

            return;
        }
    }

    public override void Dispose()
    {
        _db.DatabaseChanged -= OnDatabaseChanged;
        base.Dispose();
    }
}
