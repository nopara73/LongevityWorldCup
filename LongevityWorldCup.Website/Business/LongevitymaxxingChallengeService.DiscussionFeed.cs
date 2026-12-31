namespace LongevityWorldCup.Website.Business;

public sealed partial class LongevitymaxxingChallengeService
{
    private const int DiscussionFeedPageSize = 10;
    private static readonly IComparer<LongevitymaxxingDiscussionFeedCursor> DiscussionFeedOrder =
        Comparer<LongevitymaxxingDiscussionFeedCursor>.Create(CompareDiscussionFeedPositions);

    public LongevitymaxxingDiscussionFeedPage GetDiscussionFeed(
        LongevitymaxxingDiscussionFeedRequest request, DateTimeOffset? nowUtc = null)
    {
        var now = EnsureUtc(nowUtc ?? DateTimeOffset.UtcNow);
        var before = request.Before;
        if (before is not null &&
            (before.RankedAtUnixMs < 0 || before.RankedAtUnixMs > now.AddMinutes(5).ToUnixTimeMilliseconds() ||
             before.ActivityAtUnixMs < 0 || before.ActivityAtUnixMs > DateTimeOffset.MaxValue.ToUnixTimeMilliseconds() ||
             !double.IsFinite(before.Score) || before.ChallengeDay < 0 || before.RankingRevision < 0 ||
             before.ReadSnapshotRevision < 0 || before.LatestRelevantAtUnixMs < 0 ||
             !Guid.TryParse(before.ParticipantId, out _) ||
             (before.SystemPostId is not null && !Guid.TryParse(before.SystemPostId, out _))))
            throw new InvalidOperationException("That discussion feed cursor is invalid.");

        return _db.Run(sqlite =>
        {
            var viewer = string.IsNullOrWhiteSpace(request.AccessToken) ? null : RequireParticipantId(sqlite, request.AccessToken);
            return BuildDiscussionFeedWindow(viewer, now, DiscussionFeedPageSize, before);
        });
    }

    // An authenticated state contains two differently ordered windows. Share their
    // source rows and visible details only within this database read.
    private sealed record DiscussionFeedRows(
        IReadOnlyList<DiscussionThreadRow> Notes,
        IReadOnlyList<SystemDiscussionPostRow> Posts)
    {
        public Dictionary<LongevitymaxxingDiscussionThreadKey, LongevitymaxxingDiscussionThread> Loaded { get; } = [];
    }

    private DiscussionFeedRows ReadDiscussionFeedRows(bool publicOnly)
        => new(ReadDiscussionPostRows(publicOnly), ReadSystemPostRows());

    private readonly record struct RankedOpening(
        LongevitymaxxingDiscussionFeedCursor Position,
        DiscussionThreadRow? Note = null,
        SystemDiscussionPostRow? Post = null)
    {
        public LongevitymaxxingDiscussionThreadKey Key => new(Position.ParticipantId, Position.ChallengeDay, Position.SystemPostId);
    }

    private LongevitymaxxingDiscussionFeedPage BuildDiscussionFeedWindow(string? viewer, DateTimeOffset now,
        int limit, LongevitymaxxingDiscussionFeedCursor? before = null, DiscussionFeedRows? sharedRows = null)
        => _db.Run(sqlite => {
            var versions = DiscussionVersions(sqlite);
            if (before is not null && (before.RankingRevision is null || before.ReadSnapshotRevision is null))
                throw new LongevitymaxxingDiscussionFeedChangedException();
            if (before?.RankingRevision is { } expected && expected != versions.Ranking)
                throw new LongevitymaxxingDiscussionFeedChangedException();
            if (before?.ReadSnapshotRevision > versions.Activity)
                throw new InvalidOperationException("That discussion feed cursor is invalid.");
            var snapshot = before?.ReadSnapshotRevision ?? versions.Activity;
            var rankedAt = DateTimeOffset.FromUnixTimeMilliseconds(before?.RankedAtUnixMs ?? now.ToUnixTimeMilliseconds());
            var unread = viewer is null ? null
                : ReadDiscussionNotifications(sqlite, viewer, snapshot == versions.Activity ? null : snapshot);
            var rows = sharedRows ?? ReadDiscussionFeedRows(publicOnly: viewer is null);
            var notes = rows.Notes
                .Where(row => viewer is not null || row.IsPublic)
                .Select(row => new RankedOpening(DiscussionFeedPosition(
                    rankedAt, row.ReplyCount, row.LastActivityAtUtc, row.ChallengeDay, row.ParticipantId, needsAdvice: row.NeedsAdvice,
                    personalUnreadAt: PersonalUnreadAt(unread, row.ParticipantId, row.ChallengeDay)), Note: row));
            var posts = rows.Posts.Select(row => new RankedOpening(DiscussionFeedPosition(
                rankedAt, row.ReplyCount, row.LastActivityAtUtc, 0, row.ParticipantId, row.Id,
                personalUnreadAt: PersonalUnreadAt(unread, row.ParticipantId, 0, row.Id)), Post: row));

            // Rank both kinds of opening before loading any photos, replies or advice.
            var ranked = notes.Concat(posts)
                .Where(item => before is null || CompareDiscussionFeedPositions(item.Position, before) > 0)
                .OrderBy(item => item.Position, DiscussionFeedOrder)
                .Take(limit + 1)
                .ToList();
            var page = ranked.Take(limit).ToList();
            var missing = page.Where(item => !rows.Loaded.ContainsKey(item.Key)).ToList();
            if (missing.Count > 0)
            {
                var loaded = LoadDiscussionThreads(sqlite,
                    missing.Select(item => item.Note).OfType<DiscussionThreadRow>().ToList(),
                    missing.Select(item => item.Post).OfType<SystemDiscussionPostRow>().ToList());
                foreach (var thread in loaded)
                    rows.Loaded.Add(ThreadKey(thread), thread);
            }

            var threads = page.Select(item => rows.Loaded[item.Key]).ToList();
            var next = ranked.Count > limit
                ? page[^1].Position with { RankingRevision = versions.Ranking, ReadSnapshotRevision = snapshot }
                : null;
            return new LongevitymaxxingDiscussionFeedPage(threads, next)
            { ReadContext = unread is null ? null : DescribeUnread(threads, unread, versions.Activity) };
        });

    private static LongevitymaxxingDiscussionFeedSnapshot DiscussionSnapshot(LongevitymaxxingDiscussionFeedPage page)
        => new(page.Threads.Select(ThreadKey).ToList(), page.NextCursor);

    private static long? PersonalUnreadAt(
        IReadOnlyDictionary<LongevitymaxxingDiscussionThreadKey, ThreadUnreadActivity>? unread,
        string participant, int day, string? systemPost = null)
        => unread is { Count: > 0 } ? unread.GetValueOrDefault(new(participant, day, systemPost))?.UnreadAtSnapshot : null;

    private static LongevitymaxxingDiscussionFeedCursor DiscussionFeedPosition(
        DateTimeOffset rankedAt, int replyCount, DateTimeOffset activityAt, int day, string participantId,
        string? systemPostId = null, bool needsAdvice = false, long? personalUnreadAt = null)
    {
        rankedAt = DateTimeOffset.FromUnixTimeMilliseconds(rankedAt.ToUnixTimeMilliseconds());
        var activityMs = activityAt.ToUnixTimeMilliseconds();
        var score = CalculateDiscussionHotScore(replyCount, DateTimeOffset.FromUnixTimeMilliseconds(activityMs), rankedAt);
        return new(rankedAt.ToUnixTimeMilliseconds(), Math.Floor(score * 1e9 + 0.5) / 1e9, activityMs, day, participantId,
            systemPostId, needsAdvice, HasPersonalUnread: personalUnreadAt.HasValue, LatestRelevantAtUnixMs: personalUnreadAt ?? 0);
    }

    private static int CompareDiscussionFeedPositions(LongevitymaxxingDiscussionFeedCursor left, LongevitymaxxingDiscussionFeedCursor right)
    {
        var order = right.HasPersonalUnread.CompareTo(left.HasPersonalUnread);
        if (order != 0) return order;
        if (left.HasPersonalUnread && right.HasPersonalUnread) {
            order = right.LatestRelevantAtUnixMs.CompareTo(left.LatestRelevantAtUnixMs);
            if (order != 0) return order;
        }
        order = right.NeedsAdvice.CompareTo(left.NeedsAdvice);
        if (order != 0) return order;
        order = right.Score.CompareTo(left.Score);
        if (order != 0) return order;
        order = right.ActivityAtUnixMs.CompareTo(left.ActivityAtUnixMs);
        if (order != 0) return order;
        order = right.ChallengeDay.CompareTo(left.ChallengeDay);
        if (order != 0) return order;
        order = string.Compare(left.ParticipantId, right.ParticipantId, StringComparison.Ordinal);
        return order != 0 ? order : string.Compare(left.SystemPostId, right.SystemPostId, StringComparison.Ordinal);
    }
}

public sealed class LongevitymaxxingDiscussionFeedChangedException() : InvalidOperationException("The discussion feed has changed.");
