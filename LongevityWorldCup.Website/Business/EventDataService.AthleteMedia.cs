using Microsoft.Data.Sqlite;

namespace LongevityWorldCup.Website.Business;

internal sealed record AthleteMediaStory(
    string Id, string Title, string Source, string Kind, string Format,
    Dictionary<string, string> Credits, DateOnly? Date = null, string[]? FormerIds = null)
{
    internal IEnumerable<string> Ids => (FormerIds ?? []).Prepend(Id);

    internal string Announcement()
    {
        // Titles and publisher names are plain text, even if they contain Event markup.
        static string Plain(string text) => text.ReplaceLineEndings(" ").Replace('[', '(').Replace(']', ')').Trim();

        var credits = new List<string> { Plain(Source) };
        foreach (var role in new[] { "by", "with", "about" })
        {
            var names = Credits.Where(pair => pair.Value == role).Select(pair => $"[mention]({pair.Key})");
            var mentions = string.Join(", ", names);
            if (mentions.Length > 0) credits.Add($"{role} {mentions}");
        }

        var label = Kind switch
        {
            "watch" when Format == "interview" => "Watch the interview",
            "watch" when Format == "panel" => "Watch the panel",
            "watch" => "Watch the video",
            "listen" => "Listen to the episode",
            "read" => "Read the story",
            _ => throw new InvalidDataException($"Unknown media kind for {Id}.")
        };
        var url = $"{SitemapService.SiteBaseUrl}/stories#story/{Uri.EscapeDataString(Id)}";
        return $"{Plain(Title)}\n\n{string.Join(" · ", credits)}\n[{label}]({url})";
    }
}

public sealed partial class EventDataService
{
    internal void PublishNextAthleteStory(IReadOnlyList<AthleteMediaStory> stories, IReadOnlySet<string> active,
        CustomEventDeliveryTargets targets)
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
            if (!InsertCustomEvent(sqlite, tx, Guid.NewGuid().ToString("N"), next.Announcement(), now.ToString("o"),
                    DefaultRelevanceCustomEvent, targets.ToStorageFlags(), targets))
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
