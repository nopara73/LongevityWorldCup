using System.Globalization;
using Microsoft.Data.Sqlite;

namespace LongevityWorldCup.Website.Business;

public sealed partial class LongevitymaxxingChallengeService
{
    private sealed record SearchOpening(LongevitymaxxingDiscussionThreadKey Key, string Name, string? Text,
        string? Remarks, int ReplyCount, DateTimeOffset LastActivity, bool NeedsAdvice, bool Announcement = false);

    public LongevitymaxxingDiscussionSearchPage SearchDiscussion(LongevitymaxxingDiscussionSearchRequest request)
    {
        if (request.Filter is not ("all" or "mine" or "unread" or "advice") || request.Offset < 0 || request.Query?.Length > 100)
            throw new InvalidOperationException("Invalid discussion search.");
        var terms = (request.Query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return _db.Run(sqlite =>
        {
            var viewer = string.IsNullOrWhiteSpace(request.AccessToken) ? null : RequireParticipantId(sqlite, request.AccessToken);
            if (viewer is null && request.Filter is "mine" or "unread") throw new UnauthorizedAccessException("Sign in to view your discussions.");
            var unread = viewer is null ? [] : ReadDiscussionNotifications(sqlite, viewer)
                .GroupBy(ThreadKey).ToDictionary(group => group.Key, group => group.First().ReplyId);

            // Use the same eligibility, public cutoff, identities and published stories as the feed.
            // Only the selected conversation will need its full images, reply pages and read context.
            var openings = ReadDiscussionPostRows(viewer is null, includeStories: true, includeNotes: terms.Length > 0)
                .Select(row => new SearchOpening(
                    new(row.ParticipantId, row.ChallengeDay), PublicDisplayName(row.DisplayName),
                    row.AdviceStory == "" ? "Advice request withdrawn." : row.AdviceStory ?? row.Note,
                    row.AdviceStory is null ? null : row.Note,
                    row.ReplyCount, row.LastActivityAtUtc, row.NeedsAdvice))
                .Concat(ReadSystemPostRows().Select(row => new SearchOpening(
                    new(row.ParticipantId, 0, row.Id), row.Announcement?.Title ?? PublicDisplayName(row.DisplayName),
                    row.Announcement?.Content ?? "Joined the Longevitymaxxing Challenge.", null,
                    row.ReplyCount, row.LastActivityAtUtc, false, row.Kind == "announcement")))
                .Where(post => request.Filter != "advice" || post.NeedsAdvice)
                .Where(post => request.Filter != "unread" || unread.ContainsKey(post.Key))
                .ToDictionary(post => post.Key);

            var joined = new HashSet<LongevitymaxxingDiscussionThreadKey>();
            var replies = new Dictionary<LongevitymaxxingDiscussionThreadKey, (string Id, string Name, string Body)>();
            if (openings.Count > 0 && (terms.Length > 0 || request.Filter is "mine" or "unread"))
            {
                using var command = sqlite.CreateCommand();
                command.CommandText = """
                    SELECT r.PostParticipantId, r.PostChallengeDay, NULL, r.Id AS ReplyId, r.AuthorParticipantId,
                           p.DisplayName, r.Body, r.CreatedAtUtc AS Posted
                    FROM LongevitymaxxingDiscussionReplies r
                    JOIN LongevitymaxxingParticipants p ON p.Id = r.AuthorParticipantId
                    WHERE p.ConfirmedAtUtc IS NOT NULL AND r.AdviceDeleted = 0
                    UNION ALL
                    SELECT s.ParticipantId, 0, s.Id, r.Id, r.AuthorParticipantId, p.DisplayName, r.Body, r.CreatedAtUtc
                    FROM LongevitymaxxingDiscussionSystemPostReplies r
                    JOIN LongevitymaxxingDiscussionSystemPosts s ON s.Id = r.PostId
                    JOIN LongevitymaxxingParticipants p ON p.Id = r.AuthorParticipantId
                    WHERE p.ConfirmedAtUtc IS NOT NULL
                    ORDER BY Posted DESC, ReplyId DESC;
                    """;
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    var key = new LongevitymaxxingDiscussionThreadKey(reader.GetString(0), reader.GetInt32(1),
                        reader.IsDBNull(2) ? null : reader.GetString(2));
                    if (!openings.TryGetValue(key, out var post)) continue;
                    if (reader.GetString(4) == viewer) joined.Add(key);
                    if (replies.ContainsKey(key)) continue;
                    var id = reader.GetString(3);
                    if (terms.Length == 0 && (request.Filter != "unread" || unread[key] != id)) continue;
                    var name = PublicDisplayName(reader.GetString(5));
                    var body = reader.GetString(6);
                    if (Matches(post.Name + " " + name, body)) replies[key] = (id, name, body);
                }
            }

            var matches = new List<(SearchOpening Post, string? Body, string? ReplyId, string? Author, bool Remarks)>();
            foreach (var post in openings.Values)
            {
                if (request.Filter == "mine" && (post.Announcement || post.Key.ParticipantId != viewer) && !joined.Contains(post.Key)) continue;
                bool opening = Matches(post.Name, post.Text ?? "");
                bool remarks = !opening && post.Remarks is not null && Matches(post.Name, post.Remarks);
                var body = remarks ? post.Remarks! : post.Text;
                string? replyId = null, replyAuthor = null;
                if ((!opening && !remarks) || (terms.Length == 0 && request.Filter == "unread"))
                {
                    if (replies.TryGetValue(post.Key, out var reply)) (replyId, replyAuthor, body) = reply;
                    else if (!opening) continue;
                }
                matches.Add((post, body, replyId, replyAuthor, remarks));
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
