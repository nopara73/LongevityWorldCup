using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business.IndexNow;

public sealed class IndexNowContentSnapshot(
    LeaderboardFactsService facts,
    EventDataService events,
    LongevitymaxxingChallengeService challenge,
    IndexNowPageContent pages,
    TimeProvider? timeProvider = null)
{
    public const string SiteBaseUrl = SitemapService.SiteBaseUrl;
    private static readonly string[] ProfileFields =
    [
        "Name", "DisplayName", "DateOfBirth", "Division", "Generation", "ExclusiveLeague", "Flag",
        "Why", "PersonalLink", "StoryCount", "ProfileImageId", "Biomarkers", "Badges", "Placements", "IndexNowProofHash"
    ];
    private static readonly string[] ProfileRankPaths =
        ["/league/bortz", "/league/pheno", "/league/improvement", "/league/bortz-improvement", "/league/crowd"];

    // IndexNow coalesces minor changes. Page freshness tracks all public
    // changes. Keep one completed scan for each policy, including its inputs.
    private sealed record CompletedScan(
        LeaderboardFactsService.FactsSnapshot Roster, EventDataService.PublicFeedSnapshot Feed,
        int PublishedEvents, string ChallengeHash,
        IReadOnlyDictionary<string, string> Proofs, IReadOnlyDictionary<string, string> Pages,
        IReadOnlyDictionary<string, string> Result);

    private CompletedScan? _freshness;
    private CompletedScan? _notifications;

    private static bool SameHashes(IReadOnlyDictionary<string, string> first, IReadOnlyDictionary<string, string> second) =>
        first.Count == second.Count && first.All(pair => second.TryGetValue(pair.Key, out var hash) && pair.Value == hash);

    public IReadOnlyDictionary<string, string> Build(CancellationToken cancellationToken, bool trackEveryPublicChange = false)
    {
        var now = (timeProvider ?? TimeProvider.System).GetUtcNow();
        var (capture, documents) = facts.CaptureCatalog(now.UtcDateTime, cancellationToken);
        var snapshot = capture.Athletes;
        var leaderboard = capture.Leaderboard;
        var archives = capture.ArchivesByPath;
        var proofHashes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var athlete in snapshot.OfType<JsonObject>().Concat(archives.Values))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var slug = athlete["AthleteSlug"]!.GetValue<string>();
            proofHashes[slug] = pages.HashProofs(athlete["Proofs"]?.AsArray() ?? []);
        }
        // An external write can precede the watcher. Use one published feed for
        // both the article routes and the Events that appear on profile pages.
        events.RefreshPublicEvents();
        var feed = events.PublicFeed;
        var articles = feed.Highlights.Where(pair => pair.Value.OccurredAtUtc <= now.UtcDateTime).ToArray();
        var paths = SitemapService.StaticRoutes.Select(route => route.Path)
            .Concat(articles.Select(pair => HighlightArticle.PathFor(pair.Key)))
            .Concat(SitemapService.PublicLeaguePaths)
            .Concat(FlagRouteCatalog.BuildRoutes(leaderboard.Rows.Select(row => row.Flag)
                .Concat(archives.Values.Select(profile => profile["Flag"]?.GetValue<string>()))).Select(flag => flag.Path))
            .Concat(leaderboard.Rows.Select(row => row.AthletePath))
            .Concat(archives.Keys);
        var pageHashes = pages.Build(paths, cancellationToken);
        var challengeHash = ChallengeFingerprint(challenge.GetPublicState(now));
        // Time can make an existing result eligible without a database write.
        // For an immutable feed this count identifies the entire eligible set.
        var published = feed.Items.Count(item => item.OccurredAtUtc <= now.UtcDateTime);
        ref var slot = ref (trackEveryPublicChange ? ref _freshness : ref _notifications);
        cancellationToken.ThrowIfCancellationRequested();
        var previous = Volatile.Read(ref slot);
        if (previous is not null && ReferenceEquals(previous.Roster, capture) && ReferenceEquals(previous.Feed, feed)
            && previous.PublishedEvents == published && previous.ChallengeHash == challengeHash
            && SameHashes(previous.Pages, pageHashes) && SameHashes(previous.Proofs, proofHashes))
            return previous.Result;

        var result = Build(snapshot, leaderboard, feed.Items, pageHashes, challengeHash, now.UtcDateTime,
            trackEveryPublicChange, capture.Stats, proofHashes, cancellationToken).ToDictionary();
        foreach (var (path, profile) in archives)
        {
            if (!pageHashes.TryGetValue(path, out var page)) continue;
            var url = SiteBaseUrl + new PathString(path).ToUriComponent();
            if (IsCanonicalUrl(url))
                result[url] = Fingerprint(new { Page = page, Ruling = profile["Disqualification"],
                    Profile = ProfileFields.ToDictionary(field => field, field => field == "IndexNowProofHash"
                        ? JsonValue.Create(proofHashes[profile["AthleteSlug"]!.GetValue<string>()]) : profile[field]) });
        }
        // Match the rendered article, including linked names, against this scan's roster.
        if (articles.Length > 0)
        {
            var profiles = snapshot.OfType<JsonObject>().Concat(archives.Values)
                .ToDictionary(p => p["AthleteSlug"]!.GetValue<string>(), StringComparer.Ordinal);
            foreach (var (slug, item) in articles)
            {
                var article = HighlightCatalog.Create(slug, item, key => profiles.GetValueOrDefault(key));
                var url = SiteBaseUrl + article.Path;
                if (result.TryGetValue(url, out var page))
                    result[url] = Fingerprint(new { Page = page, Html = HighlightArticleHtml.Render(article) });
            }
        }
        // Machine documents include all advertised views and use exact content validators.
        // Their dependencies are broader than the Ultimate-only HTML leaderboard.
        foreach (var (path, document) in documents)
            result[SiteBaseUrl + path] = IndexNowPageContent.Hash(document.Markdown);
        cancellationToken.ThrowIfCancellationRequested();
        var completed = new CompletedScan(capture, feed, published, challengeHash, proofHashes, pageHashes, result.AsReadOnly());
        Volatile.Write(ref slot, completed);
        return completed.Result;
    }

    // A discussion cursor includes the current time and a decaying score. Only the
    // visible order and the presence of another page matter to readers and crawlers.
    internal static string ChallengeFingerprint(LongevitymaxxingPublicState state) => ContentHash.Sha256Json(new
    {
        State = state with { DiscussionSnapshot = null },
        ThreadOrder = state.DiscussionSnapshot?.Keys,
        HasMore = state.DiscussionSnapshot?.NextCursor is not null
    });

    internal static IReadOnlyDictionary<string, string> Build(JsonArray athletes, LeaderboardSnapshot leaderboard,
        IReadOnlyList<EventItem> events, IReadOnlyDictionary<string, string> pageHashes, string? challengeHash, DateTime asOf,
        bool trackEveryPublicChange = false, IReadOnlyDictionary<string, PhenoStatsCalculator.Result>? stats = null,
        IReadOnlyDictionary<string, string>? proofHashes = null, CancellationToken cancellationToken = default)
    {
        var source = athletes.OfType<JsonObject>().ToDictionary(a => a["AthleteSlug"]!.GetValue<string>(), StringComparer.Ordinal);
        stats ??= PhenoStatsCalculator.BuildAll(athletes, asOf.Date);
        var hasProfiles = pageHashes.Keys.Any(path => path.StartsWith("/athlete/", StringComparison.Ordinal));
        var hasSharedEvents = pageHashes.ContainsKey("/") || pageHashes.ContainsKey("/events");
        var rowsByPath = new Dictionary<string, LeaderboardSnapshotRow>(StringComparer.Ordinal);
        var rowsBySlug = new Dictionary<string, LeaderboardSnapshotRow>(StringComparer.Ordinal);
        foreach (var row in leaderboard.Rows)
        {
            if (hasProfiles) rowsByPath.TryAdd(row.AthletePath, row);
            if (hasSharedEvents) rowsBySlug.TryAdd(row.Slug, row);
        }
        var rankedViews = hasProfiles
            ? ProfileRankPaths.ToDictionary(path => path, path =>
            {
                var rows = LeaderboardViewCatalog.SelectRows(path, leaderboard.Rows, stats);
                var ranks = new Dictionary<string, int>(rows.Count, StringComparer.Ordinal);
                for (var i = 0; i < rows.Count; i++) ranks.Add(rows[i].Slug, i + 1);
                return (Rows: rows, Ranks: ranks);
            }) : [];
        var flagMembers = pageHashes.Count > 1 && pageHashes.Keys.Where(path => path.StartsWith("/flag/", StringComparison.Ordinal)).Skip(1).Any()
            ? leaderboard.Rows.ToLookup(row => FlagRouteCatalog.TryCreate(row.Flag, out var flag) ? flag.Path : null, StringComparer.Ordinal)
            : null;
        var publicEvents = hasProfiles || hasSharedEvents
            ? events.Where(e => e.VisibleOnWebsite && e.OccurredAtUtc <= asOf)
            .OrderBy(e => e.Id, StringComparer.Ordinal)
            .Select(e => (Event: e, Slugs: EventDataService.ExtractReferencedAthleteSlugs(e.Text))).ToArray() : [];
        var eventsByAthlete = (hasProfiles ? publicEvents : [])
            .SelectMany(item => item.Slugs, (item, slug) => (Slug: slug, item.Event))
            .ToLookup(reference => reference.Slug, reference => reference.Event, StringComparer.Ordinal);
        var sharedEvents = hasSharedEvents
            ? publicEvents.Where(item => IsSharedEvent(item.Event, leaderboard.Rows, homepage: false))
            .Select(item => new
            {
                item.Event,
                Athletes = item.Slugs.Order(StringComparer.Ordinal).Select(slug =>
                {
                    var row = rowsBySlug.GetValueOrDefault(slug);
                    return new { Slug = slug, row?.DisplayName, row?.Rank, Image = source.GetValueOrDefault(slug)?["ProfileImageId"]?.GetValue<string>() };
                }).ToArray()
            }).ToArray() : [];
        var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
        var canonicalBytes = new ArrayBufferWriter<byte>();

        foreach (var (path, pageHash) in pageHashes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            object? content = null;
            if (path.StartsWith("/athlete/", StringComparison.Ordinal))
            {
                if (!rowsByPath.TryGetValue(path, out var row) || !source.TryGetValue(row.Slug, out var athlete)) continue;
                var profile = ProfileFields.ToDictionary(field => field, field =>
                    field is "Biomarkers" or "Badges" && athlete[field] is JsonArray array
                        ? array.OrderBy(node => CanonicalSortKey(node, canonicalBytes), StringComparer.Ordinal).ToArray()
                        : (object?)athlete[field]);
                if (proofHashes is not null) profile["IndexNowProofHash"] = proofHashes[row.Slug];
                profile["MediaContact"] = row.MediaContact;
                // Proof versions use file timestamps. Names/presence are public profile content;
                // these storage URLs never enter the notification URL list.
                profile["Proofs"] = (athlete["Proofs"]?.AsArray() ?? [])
                    .Select(proof => proof?.GetValue<string>().Split('?')[0]).ToArray();
                content = new { profile, row.Rank, row.Track, Score = Rounded(row.EffectiveAgeReductionYears),
                    OtherRanks = rankedViews.ToDictionary(view => view.Key, view => view.Value.Ranks.GetValueOrDefault(row.Slug)),
                    Age = stats[row.Slug].ChronoAge is { } age ? (int)age : (int?)null,
                    CrowdAge = Rounded(stats[row.Slug].CrowdAge),
                    CrowdCount = CrowdCountBucket(stats[row.Slug].CrowdCount),
                    PublicFacts = trackEveryPublicChange ? PublicFacts(stats[row.Slug]) : null,
                    Events = eventsByAthlete[row.Slug].ToArray() };
            }
            else if (path == "/" || path == "/leaderboard" || path.StartsWith("/league/", StringComparison.Ordinal) || path.StartsWith("/flag/", StringComparison.Ordinal) || path == "/ai/leaderboard.md")
            {
                var rows = RowsForPage(path).Select(row => new
                {
                    row.Slug, row.DisplayName, row.Track, row.Division, row.Generation, row.Flag, row.ExclusiveLeague,
                    row.MediaContact, Image = source.GetValueOrDefault(row.Slug)?["ProfileImageId"]?.GetValue<string>(),
                    Metric = Metric(path, row, stats[row.Slug]),
                    PublicFacts = trackEveryPublicChange ? PublicFacts(stats[row.Slug]) : null,
                    CrowdCount = path == "/league/crowd" ? CrowdCountBucket(stats[row.Slug].CrowdCount) : (int?)null
                }).ToArray();
                content = new { Rows = rows, Events = path == "/" ? sharedEvents.Where(e => IsSharedEvent(e.Event, leaderboard.Rows, homepage: true)).ToArray() : null };
            }
            else if (path == "/ai/athlete-names.md")
                content = leaderboard.Rows.Select(row => new { row.Slug, row.DisplayName }).ToArray();
            else if (path == "/events")
                content = sharedEvents;
            else if (path == "/longevitymaxxing")
                content = challengeHash;

            var url = SiteBaseUrl + new PathString(path).ToUriComponent();
            if (IsCanonicalUrl(url)) hashes[url] = Fingerprint(new { Page = pageHash, Content = content }, canonicalBytes);
        }
        return hashes;

        IEnumerable<LeaderboardSnapshotRow> RowsForPage(string path)
        {
            if (rankedViews.TryGetValue(path, out var view)) return view.Rows;
            if (flagMembers is not null && path.StartsWith("/flag/", StringComparison.Ordinal)) return flagMembers[path];
            return LeaderboardViewCatalog.SelectRows(path, leaderboard.Rows, stats);
        }
    }

    // The source is a closed catalog, never URLs supplied by a request, event text, or athlete link.
    // This syntax guard also permits previously eligible athlete/flag URLs after their removal.
    internal static bool IsCanonicalUrl(string url)
    {
        if (!IsCanonicalHostUrl(url)) return false;
        var uri = new Uri(url);
        var path = Uri.UnescapeDataString(uri.AbsolutePath);
        if (SitemapService.StaticRoutes.Any(route => route.Path == path) || SitemapService.PublicLeaguePaths.Contains(path))
            return true;
        var segments = path.Split('/');
        return segments.Length == 3 && segments[1] is "athlete" or "flag" or "highlights" && segments[2].Length > 0 &&
            segments[2].Split('-').All(segment => segment.Length > 0 && segment.All(c => char.IsLetterOrDigit(c) && !char.IsUpper(c))) &&
            SiteBaseUrl + new PathString(path).ToUriComponent() == url;
    }

    internal static bool IsCanonicalHostUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && url.StartsWith(SiteBaseUrl + "/", StringComparison.Ordinal) &&
        uri.Query.Length == 0 && uri.Fragment.Length == 0 && uri.AbsoluteUri == url;

    // Match the shared event board's profile-only and main-feed filters. This is a
    // content dependency projection; it never changes Event visibility or dispatch.
    private static bool IsSharedEvent(EventItem item, IReadOnlyList<LeaderboardSnapshotRow> rows, bool homepage)
    {
        if (item.Type is EventType.TestResultAccepted or EventType.SeasonFinalResult) return false;
        if (item.Type == EventType.NewRank)
        {
            if (EventHelpers.TryExtractRank(item.Text, out var rank)) return rank <= 10;
            return EventHelpers.TryExtractSlug(item.Text, out var slug) && rows.Any(row => row.Slug == slug && row.Rank <= 10);
        }
        if (item.Type == EventType.LongevitymaxxingChallengeResult && homepage)
            return EventHelpers.TryExtractPlace(item.Text, out var challengePlace) && challengePlace is >= 1 and <= 3;
        if (item.Type != EventType.BadgeAward) return true;
        if (!EventHelpers.TryExtractBadgeLabel(item.Text, out var label)) return false;
        label = System.Text.RegularExpressions.Regex.Replace(label.Replace('–', '-').Replace('—', '-'), @"\s+", " ").Trim().ToLowerInvariant();
        if (label is "podcast" or "pregnancy") return true;
        if (!EventHelpers.TryExtractPlace(item.Text, out var place) || place is < 1 or > 3) return false;
        if (label == "age reduction")
            return EventHelpers.TryExtractCategory(item.Text, out var category) &&
                category.ToLowerInvariant() is "global" or "generation" or "division" or "exclusive" or "amateur";
        if (label is "chronological age - oldest" or "chronological age - youngest" or "phenoage - lowest" or
            "bortz age - lowest" or "phenoage best improvement" or "bortz age best improvement") return true;
        return !homepage && (label is "pheno pace of aging" or "bortz pace of aging" || label.StartsWith("best domain -", StringComparison.Ordinal));
    }

    private static double? Metric(string path, LeaderboardSnapshotRow row, PhenoStatsCalculator.Result stats) => Rounded(path switch
    {
        "/league/pheno" => stats.AgeReduction,
        "/league/improvement" => stats.PhenoAgeImprovementFromWorst,
        "/league/bortz-improvement" => stats.BortzAgeImprovementFromWorst,
        "/league/crowd" => stats.CrowdAge, // Excludes daily passage of time; real guesses change this median.
        _ => row.EffectiveAgeReductionYears
    });

    private static double? Rounded(double? value) => value.HasValue && double.IsFinite(value.Value) ? Math.Round(value.Value, 2) : null;
    // Freshness tracks public facts even when the notification policy deliberately
    // coalesces small changes, such as an additional guess within a count bucket.
    private static object PublicFacts(PhenoStatsCalculator.Result stats) => new
    {
        PhenoAge = stats.LowestPhenoAgeDateUtc.HasValue ? Finite(stats.LowestPhenoAge) : null,
        BortzAge = stats.BortzSubmissionCount > 0 ? Finite(stats.LowestBortzAge) : null,
        stats.LowestPhenoAgeDateUtc, stats.LowestBortzAgeDateUtc,
        AgeReduction = Finite(stats.AgeReduction), BortzAgeReduction = Finite(stats.BortzAgeReduction),
        PhenoImprovement = Finite(stats.PhenoAgeImprovementFromWorst), BortzImprovement = Finite(stats.BortzAgeImprovementFromWorst),
        stats.SubmissionCount, stats.BortzSubmissionCount,
        CrowdAge = Finite(stats.CrowdAge), CrowdAgeReduction = Rounded(stats.CrowdAge - stats.ChronoAge), stats.CrowdCount
    };
    private static double? Finite(double? value) => value.HasValue && double.IsFinite(value.Value) ? value : null;
    private static int CrowdCountBucket(int count) => count < 20 ? count : count < 100 ? count / 5 * 5 : count < 1000 ? count / 10 * 10 : count / 100 * 100;
    internal static string Fingerprint(object? content) => Fingerprint(content, new ArrayBufferWriter<byte>());

    private static string Fingerprint(object? content, ArrayBufferWriter<byte> buffer) =>
        Convert.ToHexStringLower(SHA256.HashData(CanonicalJson(JsonSerializer.SerializeToElement(content), buffer)));

    private static string? CanonicalSortKey(JsonNode? node, ArrayBufferWriter<byte> buffer) =>
        node is null ? null : Encoding.UTF8.GetString(CanonicalJson(JsonSerializer.SerializeToElement(node), buffer));

    private static ReadOnlySpan<byte> CanonicalJson(JsonElement node, ArrayBufferWriter<byte> buffer)
    {
        buffer.ResetWrittenCount();
        using (var writer = new Utf8JsonWriter(buffer))
            WriteCanonical(writer, node);
        return buffer.WrittenSpan;
    }

    private static void WriteCanonical(Utf8JsonWriter writer, JsonElement node)
    {
        switch (node.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                WriteMembers(writer, node);
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in node.EnumerateArray()) WriteCanonical(writer, item);
                writer.WriteEndArray();
                break;
            default:
                node.WriteTo(writer);
                break;
        }
    }

    private readonly record struct Member(string Name, JsonElement Value, int Index);

    // A changed leaderboard includes thousands of small JSON objects. Reuse a
    // sort buffer for each recursion level, without retaining any JSON documents.
    private static void WriteMembers(Utf8JsonWriter writer, JsonElement node)
    {
        var count = node.GetPropertyCount();
        var members = ArrayPool<Member>.Shared.Rent(count);
        try
        {
            var i = 0;
            foreach (var property in node.EnumerateObject())
            {
                members[i] = new(property.Name, property.Value, i);
                i++;
            }
            members.AsSpan(0, count).Sort(static (left, right) =>
            {
                var order = string.CompareOrdinal(left.Name, right.Name);
                // Duplicate names keep input order, as in a stable sort.
                return order != 0 ? order : left.Index.CompareTo(right.Index);
            });
            foreach (var member in members.AsSpan(0, count))
            {
                writer.WritePropertyName(member.Name);
                WriteCanonical(writer, member.Value);
            }
        }
        finally
        {
            ArrayPool<Member>.Shared.Return(members, clearArray: true);
        }
    }
}
