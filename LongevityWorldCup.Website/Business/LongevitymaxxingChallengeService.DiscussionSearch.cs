using System.Globalization;
using Microsoft.Data.Sqlite;

namespace LongevityWorldCup.Website.Business;

public sealed partial class LongevitymaxxingChallengeService
{
    private sealed record SearchOpening(LongevitymaxxingDiscussionThreadKey Key, string Name, string? Text,
        string? Remarks, int ReplyCount, DateTimeOffset LastActivity, bool NeedsAdvice, bool Announcement = false);

    // The viewer has already been confirmed. Restrict the candidate openings before
    // loading notes or counting replies. Notification visibility is still checked below.
    private sealed record DiscussionSearchScope(string Filter, string? Viewer)
    {
        public string OpeningCondition(SqliteCommand command, bool systemPost)
        {
            if (Filter is "mine" or "unread")
                Add(command, "@viewer", Viewer);

            return (Filter, systemPost) switch
            {
                ("mine", false) => """
                    AND (o.ParticipantId = @viewer OR (o.ParticipantId, o.ChallengeDay) IN (
                        SELECT PostParticipantId, PostChallengeDay FROM LongevitymaxxingDiscussionReplies
                        WHERE AuthorParticipantId = @viewer AND AdviceDeleted = 0))
                    """,
                ("mine", true) => """
                    AND ((post.Kind <> 'announcement' AND post.ParticipantId = @viewer) OR post.Id IN (
                        SELECT PostId FROM LongevitymaxxingDiscussionSystemPostReplies WHERE AuthorParticipantId = @viewer))
                    """,
                ("unread", false) => """
                    AND (o.ParticipantId, o.ChallengeDay) IN (
                        SELECT PostParticipantId, PostChallengeDay FROM LongevitymaxxingDiscussionNotifications
                        WHERE RecipientParticipantId = @viewer AND ReadRevision IS NULL)
                    """,
                ("unread", true) => """
                    AND post.Id IN (
                        SELECT PostId FROM LongevitymaxxingDiscussionSystemPostNotifications
                        WHERE RecipientParticipantId = @viewer AND ReadRevision IS NULL)
                    """,
                ("advice", false) => "AND " + NeedsAdviceSql,
                _ => ""
            };
        }
    }

    private readonly record struct SearchMatch(SearchOpening Post, string? Body, string? ReplyId = null,
        string? Author = null, bool Remarks = false);

    // Share the feed's visibility rules and published stories. Only the discussion
    // selected by the reader needs its images, reply pages and read context.
    private IEnumerable<SearchOpening> ReadSearchOpenings(DiscussionSearchScope search, bool includeNotes)
    {
        foreach (var row in ReadDiscussionPostRows(search.Viewer is null, includeStories: true, includeNotes: includeNotes, search: search))
            yield return new SearchOpening(
                new(row.ParticipantId, row.ChallengeDay), PublicDisplayName(row.DisplayName),
                row.AdviceStory == "" ? "Advice request withdrawn." : row.AdviceStory ?? row.Note,
                row.AdviceStory is null ? null : row.Note,
                row.ReplyCount, row.LastActivityAtUtc, row.NeedsAdvice);

        if (search.Filter == "advice") yield break;
        foreach (var row in ReadSystemPostRows(search: search))
            yield return new SearchOpening(
                new(row.ParticipantId, 0, row.Id), row.Announcement?.Title ?? PublicDisplayName(row.DisplayName),
                row.Announcement?.Content ?? "Joined the Longevitymaxxing Challenge.", null,
                row.ReplyCount, row.LastActivityAtUtc, false, row.Kind == "announcement");
    }

    private static SqliteCommand CreateSearchReplyQuery(SqliteConnection sqlite, string? unreadBy)
    {
        var command = sqlite.CreateCommand();
        if (unreadBy is not null) Add(command, "@viewer", unreadBy);
        string OnlyUnread(string table) => unreadBy is not null
            ? $"AND r.Id IN (SELECT SourceReplyId FROM {table} WHERE RecipientParticipantId = @viewer AND ReadRevision IS NULL)"
            : "";

        // Each thread needs its newest matching reply. Walk the two post
        // indexes backwards instead of sorting every reply body together.
        command.CommandText = $"""
            SELECT r.PostParticipantId, r.PostChallengeDay, NULL, r.Id, p.DisplayName, r.Body
            FROM LongevitymaxxingDiscussionReplies r
            JOIN LongevitymaxxingParticipants p ON p.Id = r.AuthorParticipantId
            WHERE p.ConfirmedAtUtc IS NOT NULL AND r.AdviceDeleted = 0
              {OnlyUnread("LongevitymaxxingDiscussionNotifications")}
            ORDER BY r.PostParticipantId DESC, r.PostChallengeDay DESC, r.CreatedAtUtc DESC, r.Id DESC;

            SELECT s.ParticipantId, 0, r.PostId, r.Id, p.DisplayName, r.Body
            FROM LongevitymaxxingDiscussionSystemPostReplies r
            JOIN LongevitymaxxingDiscussionSystemPosts s ON s.Id = r.PostId
            JOIN LongevitymaxxingParticipants p ON p.Id = r.AuthorParticipantId
            WHERE p.ConfirmedAtUtc IS NOT NULL
              {OnlyUnread("LongevitymaxxingDiscussionSystemPostNotifications")}
            ORDER BY r.PostId DESC, r.CreatedAtUtc DESC, r.Id DESC;
            """;
        return command;
    }

    // Rows arrive in revision order. A null source means the opening itself is unread.
    private static Dictionary<LongevitymaxxingDiscussionThreadKey, string?> FirstUnreadSources(
        SqliteConnection sqlite, string viewer)
    {
        var sources = new Dictionary<LongevitymaxxingDiscussionThreadKey, string?>();
        using var command = CreateDiscussionNotificationQuery(sqlite, viewer);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var key = NotificationThread(reader);
            if (sources.ContainsKey(key)) continue;
            sources.Add(key, reader.IsDBNull(4) ? null : reader.GetString(4));
        }
        return sources;
    }

    public LongevitymaxxingDiscussionSearchPage SearchDiscussion(LongevitymaxxingDiscussionSearchRequest request)
    {
        if (request.Filter is not ("all" or "mine" or "unread" or "advice") || request.Offset < 0 || request.Query?.Length > 100)
            throw new InvalidOperationException("Invalid discussion search.");
        var terms = (request.Query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return _db.Run(sqlite =>
        {
            var viewer = string.IsNullOrWhiteSpace(request.AccessToken) ? null : RequireParticipantId(sqlite, request.AccessToken);
            if (viewer is null && request.Filter is "mine" or "unread") throw new UnauthorizedAccessException("Sign in to view your discussions.");
            var unread = viewer is null ? [] : FirstUnreadSources(sqlite, viewer);

            if (request.Filter == "unread" && unread.Count == 0) return new LongevitymaxxingDiscussionSearchPage([], 0);
            var search = new DiscussionSearchScope(request.Filter, viewer);

            var matches = new List<SearchMatch>();
            var pending = new Dictionary<LongevitymaxxingDiscussionThreadKey, SearchOpening>();
            bool showUnread = request.Filter == "unread" && terms.Length == 0;
            foreach (var post in ReadSearchOpenings(search, includeNotes: terms.Length > 0))
            {
                if (request.Filter == "unread" && !unread.ContainsKey(post.Key)) continue;
                if (showUnread && unread[post.Key] is not null)
                    pending.Add(post.Key, post);
                else if (Matches(post.Name, post.Text ?? ""))
                    matches.Add(new(post, post.Text));
                else if (post.Remarks is not null && Matches(post.Name, post.Remarks))
                    matches.Add(new(post, post.Remarks, Remarks: true));
                else if (post.ReplyCount > 0)
                    pending.Add(post.Key, post);
            }

            if (pending.Count > 0)
            {
                using var command = CreateSearchReplyQuery(sqlite, showUnread ? viewer : null);
                using var reader = command.ExecuteReader();
                do
                {
                    while (pending.Count > 0 && reader.Read())
                    {
                        var key = new LongevitymaxxingDiscussionThreadKey(reader.GetString(0), reader.GetInt32(1),
                            reader.IsDBNull(2) ? null : reader.GetString(2));
                        if (!pending.TryGetValue(key, out var post)) continue;
                        if (showUnread && unread[key] != reader.GetString(3)) continue;
                        var name = PublicDisplayName(reader.GetString(4));
                        var body = reader.GetString(5);
                        if (!showUnread && !Matches(post.Name + " " + name, body)) continue;
                        matches.Add(new(post, body, reader.GetString(3), name));
                        pending.Remove(key);
                    }
                } while (pending.Count > 0 && reader.NextResult());

                if (showUnread)
                    foreach (var post in pending.Values)
                        matches.Add(new(post, post.Text));
            }

            // Filtering by itself only needs the note for the selected excerpts.
            using var note = sqlite.CreateCommand();
            note.CommandText = "SELECT Note FROM LongevitymaxxingCheckIns WHERE ParticipantId = @id AND ChallengeDay = @day;";
            var participant = note.Parameters.Add("@id", SqliteType.Text);
            var day = note.Parameters.Add("@day", SqliteType.Integer);
            string ReadNote(LongevitymaxxingDiscussionThreadKey key)
            {
                participant.Value = key.ParticipantId;
                day.Value = key.ChallengeDay;
                return note.ExecuteScalar() as string ?? "";
            }

            var hits = matches.OrderByDescending(hit => hit.Post.LastActivity)
                .ThenBy(hit => hit.Post.Key.ParticipantId, StringComparer.Ordinal)
                .ThenByDescending(hit => hit.Post.Key.ChallengeDay)
                .ThenBy(hit => hit.Post.Key.SystemPostId, StringComparer.Ordinal)
                .Skip(request.Offset).Take(20)
                .Select(hit => new LongevitymaxxingDiscussionSearchHit(
                    hit.Post.Key, hit.Post.Name, Excerpt(hit.Body ?? ReadNote(hit.Post.Key)), hit.ReplyId, hit.Author,
                    hit.Post.ReplyCount,
                    hit.Post.LastActivity, hit.Post.NeedsAdvice, unread.ContainsKey(hit.Post.Key), hit.Remarks, hit.Post.Announcement))
                .ToList();
            return new LongevitymaxxingDiscussionSearchPage(hits, matches.Count);
        });

        static int Find(string text, ReadOnlySpan<char> term) => CultureInfo.InvariantCulture.CompareInfo.IndexOf(
            text, term, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);
        bool Matches(string names, string text)
        {
            foreach (var term in terms)
            {
                var name = term.Length > 1 && term[0] == '@' ? term.AsSpan(1) : term.AsSpan();
                if (Find(names, name) < 0 && Find(text, term) < 0) return false;
            }
            return true;
        }

        string Excerpt(string text)
        {
            const int limit = 170;
            if (text.Length <= limit) return text;
            var match = terms.Select(term => Find(text, term)).Where(position => position >= 0).DefaultIfEmpty(0).Min();
            var start = Math.Clamp(match - 36, 0, text.Length - limit);
            var end = start + limit;
            if (start > 0 && char.IsLowSurrogate(text[start])) start--;
            if (end < text.Length && char.IsLowSurrogate(text[end])) end++;
            return (start > 0 ? "…" : "") + text[start..end] + (end < text.Length ? "…" : "");
        }
    }
}
