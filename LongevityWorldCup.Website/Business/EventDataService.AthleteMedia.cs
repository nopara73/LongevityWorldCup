using System.Text.RegularExpressions;
using LongevityWorldCup.Website.Tools;
using Microsoft.Data.Sqlite;

namespace LongevityWorldCup.Website.Business;

internal sealed record AthleteMediaStory(
    string Id, string Title, string Source, string Kind, string Format,
    Dictionary<string, string> Credits, string Url, DateOnly? Date = null, string[]? FormerIds = null)
{
    internal IEnumerable<string> Ids => (FormerIds ?? []).Prepend(Id);

    internal static string SourceUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.UserInfo.Length > 0 || url.Any(char.IsWhiteSpace) ||
            (uri.Host is "longevityworldcup.com" or "www.longevityworldcup.com" &&
             uri.AbsolutePath.TrimEnd('/').Equals("/stories", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Athlete media needs a direct HTTPS source URL.");
        // Literal parentheses delimit links in Event markup. Preserve existing escapes and query strings.
        return url.Replace("(", "%28").Replace(")", "%29");
    }

    internal string Announcement(Func<string, string>? displayName = null)
    {
        // Titles and publisher names are plain text, even if they contain Event markup.
        static string Plain(string text) => text.ReplaceLineEndings(" ").Replace('[', '(').Replace(']', ')').Trim();

        static string Names(List<string> names) => names.Count == 1 ? names[0]
            : string.Join(", ", names.SkipLast(1)) + " and " + names[^1];

        // Preserve the original Podcast Event wording. Only "with" credits are guests.
        if (Source == "Immortal Combat" && (Kind == "listen" || Kind == "watch" && Format is "interview" or "panel" or "podcast")
            && Credits.ContainsValue("with"))
        {
            List<string> Mentions(string role) => Credits.Where(c => c.Value == role)
                .Select(c => $"[mention]({c.Key})").ToList();

            var guests = Mentions("with");
            var feature = EventFeedText.PodcastFeature(Names(guests), guests.Count > 1);
            if (Mentions("about") is { Count: > 0 } subjects) feature += $" about {Names(subjects)}";
            if (Mentions("by") is { Count: > 0 } creators) feature += $" by {Names(creators)}";
            return $"{feature}\n\n[{Plain(Title)} · {Plain(Source)}]({SourceUrl(Url)})";
        }

        // Only the first line is visible on a collapsed Event. Keep real mentions
        // there so the board, feeds and social accounts all resolve the same credits.
        var headline = Plain(Title);
        var people = new List<string>();
        var authors = new List<string>();
        foreach (var (slug, role) in Credits)
        {
            var mention = $"[mention]({slug})";
            var name = displayName?.Invoke(slug) ?? AthleteSlug.ToDisplayName(slug);
            var match = Regex.Match(headline, $@"(?<!\w){Regex.Escape(name)}(?!\w)",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (match.Success)
                headline = headline[..match.Index] + mention + headline[(match.Index + match.Length)..];
            else
                (role == "by" ? authors : people).Add(mention);
        }
        if (people.Count > 0) headline = $"{Names(people)} — {headline}";
        if (authors.Count > 0) headline += $" by {Names(authors)}";

        var label = Kind switch
        {
            "watch" when Format == "interview" => "Watch the interview",
            "watch" when Format == "panel" => "Watch the panel",
            "watch" => "Watch the video",
            "listen" => "Listen to the episode",
            "read" => "Read the story",
            _ => throw new InvalidDataException($"Unknown media kind for {Id}.")
        };
        return $"{headline}\n\n{Plain(Source)}\n[{label}]({SourceUrl(Url)})";
    }
}

public sealed partial class EventDataService
{
    // Roster publication runs before dispatch. Keep the original Event, timestamp,
    // permalink and delivery receipts when a headline, credit or link is corrected.
    internal void SyncAthleteMediaAnnouncements(IEnumerable<AthleteMediaStory> stories, Func<string, string> displayName)
    {
        var catalog = new Dictionary<string, AthleteMediaStory>(StringComparer.Ordinal);
        foreach (var story in stories)
            foreach (var id in story.Ids) catalog[id] = story;
        if (catalog.Count == 0) return;

        var changed = _db.Run(sqlite =>
        {
            using var tx = sqlite.BeginTransaction();
            using var command = sqlite.CreateCommand();
            command.Transaction = tx;
            command.CommandText = "SELECT Id, MediaStoryId, Text FROM Events WHERE Type=@type AND MediaStoryId IS NOT NULL;";
            command.Parameters.AddWithValue("@type", (int)EventType.CustomEvent);
            var corrections = new List<(string Id, string Text)>();
            using (var rows = command.ExecuteReader())
            {
                while (rows.Read())
                {
                    if (!catalog.TryGetValue(rows.GetString(1), out var story)) continue;
                    var text = story.Announcement(displayName);
                    if (text != rows.GetString(2)) corrections.Add((rows.GetString(0), text));
                }
            }
            command.CommandText = "UPDATE Events SET Text=@text WHERE Id=@id;";
            var key = command.Parameters.Add("@id", SqliteType.Text);
            var value = command.Parameters.Add("@text", SqliteType.Text);
            foreach (var (id, text) in corrections)
            {
                key.Value = id;
                value.Value = text;
                command.ExecuteNonQuery();
            }
            tx.Commit();
            return corrections.Count;
        });
        if (changed > 0) RefreshPublicEvents();
    }

    internal void PublishNextAthleteStory(IReadOnlyList<AthleteMediaStory> stories, IReadOnlySet<string> active,
        CustomEventDeliveryTargets targets, Func<string, string>? displayName = null)
    {
        if (!_dispatchConfigured || stories.Count == 0) return;

        var published = _db.RunDurable<string?>(sqlite =>
        {
            using var tx = sqlite.BeginTransaction(deferred: false);
            var now = _clock.GetUtcNow().UtcDateTime;
            var today = DateOnly.FromDateTime(now);
            var pending = new Dictionary<string, DateTime>(StringComparer.Ordinal);
            var handled = new HashSet<string>(StringComparer.Ordinal);
            var publishedCount = 0;
            DateTime? lastPublished = null;
            using var command = sqlite.CreateCommand();
            command.Transaction = tx;
            command.CommandText = "SELECT StoryId, QueuedAtUtc, PublishedAtUtc FROM AthleteMediaAnnouncements;";
            using (var reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    var id = reader.GetString(0);
                    if (reader.IsDBNull(1)) handled.Add(id);
                    else pending.Add(id, reader.GetDateTimeOffset(1).UtcDateTime);
                    if (reader.IsDBNull(2)) continue;
                    var publishedAt = reader.GetDateTimeOffset(2).UtcDateTime;
                    if (lastPublished is null || publishedAt > lastPublished) lastPublished = publishedAt;
                    publishedCount++;
                }
            }

            // The first catalog is history. Keep only identity and timing here so
            // edits take effect while waiting and a withdrawn story cannot go out.
            var baseline = pending.Count == 0 && handled.Count == 0;
            command.CommandText = """
                INSERT INTO AthleteMediaAnnouncements (StoryId, QueuedAtUtc, PublishedAtUtc)
                VALUES (@id, @queued, @published)
                ON CONFLICT(StoryId) DO UPDATE SET QueuedAtUtc=NULL, PublishedAtUtc=excluded.PublishedAtUtc
                WHERE AthleteMediaAnnouncements.QueuedAtUtc IS NOT NULL;
                """;
            var key = command.Parameters.Add("@id", SqliteType.Text);
            var queued = command.Parameters.Add("@queued", SqliteType.Text);
            var publication = command.Parameters.Add("@published", SqliteType.Text);
            void Save(string id, DateTime? queuedAt = null, DateTime? publishedAt = null)
            {
                key.Value = id;
                queued.Value = (object?)queuedAt?.ToString("o") ?? DBNull.Value;
                publication.Value = (object?)publishedAt?.ToString("o") ?? DBNull.Value;
                command.ExecuteNonQuery();
            }

            var candidates = new List<(AthleteMediaStory Story, DateTime QueuedAt)>();
            foreach (var story in stories)
            {
                if (baseline || story.Ids.Any(handled.Contains))
                {
                    foreach (var id in story.Ids)
                        if (handled.Add(id)) Save(id);
                    continue;
                }
                if (story.Date > today || story.Credits.Count == 0 || !active.IsSupersetOf(story.Credits.Keys)) continue;
                var queuedAt = story.Ids.Select(id => pending.GetValueOrDefault(id, now)).Min();
                if (!pending.ContainsKey(story.Id)) Save(story.Id, queuedAt);
                candidates.Add((story, queuedAt));
            }

            // Charge the interval at actual publication, never at an overdue
            // scheduled time. A restart after downtime releases at most one story.
            if (candidates.Count == 0 || lastPublished?.AddDays(1) > now)
            {
                tx.Commit();
                return null;
            }

            // Give recent releases priority, reserving every third turn for the
            // oldest batch so steady weekly imports cannot starve older work.
            var preferRecent = publishedCount % 3 != 2;
            var next = candidates.OrderByDescending(c => preferRecent && c.Story.Date >= today.AddDays(-6))
                .ThenBy(c => c.QueuedAt).ThenByDescending(c => c.Story.Date)
                .ThenBy(c => c.Story.Id, StringComparer.Ordinal).First().Story;
            if (!InsertCustomEvent(sqlite, tx, Guid.NewGuid().ToString("N"), next.Announcement(displayName), now.ToString("o"),
                    DefaultRelevanceCustomEvent, targets.ToStorageFlags(), targets, next.Id))
                throw new InvalidOperationException($"Could not publish media story {next.Id}.");
            foreach (var id in next.Ids) Save(id, publishedAt: id == next.Id ? now : null);
            tx.Commit();
            return next.Id;
        });

        if (published is null) return;
        _log.LogInformation("Published the Athlete media Event for {StoryId}.", published);
        RefreshPublicEvents();
        RequestDispatch();
    }
}
