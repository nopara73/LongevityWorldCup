using Microsoft.AspNetCore.WebUtilities;

namespace LongevityWorldCup.Website.Business;

// A receipt is written only after X returns the post ID. No private captions or
// athlete identifiers go into the campaign code.
public sealed class XPostHistory
{
    private readonly DatabaseManager _db;
    private readonly TimeProvider _clock;

    public XPostHistory(DatabaseManager db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
        _db.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS XPosts (
                    TweetId TEXT PRIMARY KEY, PostedUtc INTEGER NOT NULL,
                    Kind TEXT NOT NULL, Variant TEXT, EventId TEXT, LinkCode TEXT,
                    NextReadUtc INTEGER, Attempts INTEGER NOT NULL DEFAULT 0,
                    MeasuredUtc INTEGER, Impressions INTEGER, UrlClicks INTEGER,
                    ProfileClicks INTEGER, Likes INTEGER, Replies INTEGER, Reposts INTEGER,
                    OwnerReposted INTEGER
                );
                CREATE INDEX IF NOT EXISTS IX_XPosts_NextRead ON XPosts(NextReadUtc);
                CREATE INDEX IF NOT EXISTS IX_XPosts_Kind ON XPosts(Kind, PostedUtc);
                """;
            cmd.ExecuteNonQuery();
        });
    }

    internal static (string Text, string? Code) TagLink(string text, string kind, string? variant)
    {
        // Only the destination appended on a separate line by the composer.
        var offset = text.LastIndexOf('\n') + 1;
        var link = text[offset..];
        if (link.Any(char.IsWhiteSpace) || !Uri.TryCreate(link, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || uri.Host is not ("longevityworldcup.com" or "www.longevityworldcup.com") ||
            !uri.IsDefaultPort || uri.UserInfo.Length > 0 ||
            QueryHelpers.ParseQuery(uri.Query).Keys.Any(k => k.StartsWith("utm_", StringComparison.OrdinalIgnoreCase)))
            return (text, null);

        var code = (variant is null ? "" : variant + "-") + Guid.NewGuid().ToString("N")[..12];
        var url = QueryHelpers.AddQueryString(link, new Dictionary<string, string?>
        {
            ["utm_source"] = "x", ["utm_medium"] = "social",
            ["utm_campaign"] = kind.ToLowerInvariant(), ["utm_content"] = code
        });
        return (text[..offset] + url, code);
    }

    internal void Record(string id, string kind, string? variant, string? eventId, string? code)
    {
        var now = _clock.GetUtcNow();
        _db.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = """
                INSERT INTO XPosts (TweetId, PostedUtc, Kind, Variant, EventId, LinkCode, NextReadUtc)
                VALUES ($id, $now, $kind, $variant, $event, $code, $due)
                ON CONFLICT(TweetId) DO NOTHING;
                """;
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$now", now.ToUnixTimeSeconds());
            cmd.Parameters.AddWithValue("$kind", kind);
            cmd.Parameters.AddWithValue("$variant", (object?)variant ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$event", (object?)eventId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$code", (object?)code ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$due", now.AddDays(7).ToUnixTimeSeconds());
            cmd.ExecuteNonQuery();
        });
    }

    internal bool IsMediaStory(string id) => _db.Run(sqlite =>
    {
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText = "SELECT MediaStoryId FROM Events WHERE Id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        return cmd.ExecuteScalar() is string;
    });

    internal List<string> PublishedCustomPostsSince(DateTime sinceUtc) => _db.Run(sqlite =>
    {
        using var cmd = sqlite.CreateCommand();
        cmd.CommandText = """
            SELECT e.Text FROM XPosts x JOIN Events e ON x.EventId = e.Id
            WHERE x.Kind = 'CustomEvent' AND x.PostedUtc >= $since
            """;
        cmd.Parameters.AddWithValue("$since", new DateTimeOffset(DateTime.SpecifyKind(sinceUtc, DateTimeKind.Utc)).ToUnixTimeSeconds());
        using var reader = cmd.ExecuteReader();
        var posts = new List<string>();
        while (reader.Read()) posts.Add(reader.GetString(0));
        return posts;
    });

    internal async Task MeasureDueAsync(XApiClient x, ILogger logger, CancellationToken cancellationToken)
    {
        var now = _clock.GetUtcNow();
        var due = _db.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = """
                SELECT TweetId FROM XPosts WHERE NextReadUtc <= $now AND PostedUtc > $cutoff
                ORDER BY NextReadUtc LIMIT 5
                """;
            cmd.Parameters.AddWithValue("$now", now.ToUnixTimeSeconds());
            cmd.Parameters.AddWithValue("$cutoff", now.AddDays(-30).ToUnixTimeSeconds());
            var ids = new List<string>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) ids.Add(reader.GetString(0));
            return ids;
        });

        foreach (var id in due)
        {
            XPostMetrics? metrics = null;
            try
            {
                metrics = await x.ReadMetricsAsync(id, cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Could not read X metrics for {Id}", id);
            }

            // Three attempts at most. Missing owner-only fields are unknown, never zero.
            _db.Run(sqlite =>
            {
                using var cmd = sqlite.CreateCommand();
                cmd.CommandText = """
                    UPDATE XPosts SET Attempts = Attempts + 1,
                        NextReadUtc = CASE WHEN Attempts < 2 AND $measured IS NULL THEN $retry END,
                        MeasuredUtc = $measured, Impressions = $impressions, UrlClicks = $clicks,
                        ProfileClicks = $profile, Likes = $likes, Replies = $replies, Reposts = $reposts, OwnerReposted = $owner
                    WHERE TweetId = $id AND MeasuredUtc IS NULL
                    """;
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$retry", now.AddHours(12).ToUnixTimeSeconds());
                cmd.Parameters.AddWithValue("$measured", metrics is null ? DBNull.Value : now.ToUnixTimeSeconds());
                cmd.Parameters.AddWithValue("$impressions", (object?)metrics?.Impressions ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$clicks", (object?)metrics?.UrlClicks ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$profile", (object?)metrics?.ProfileClicks ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$likes", (object?)metrics?.Likes ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$replies", (object?)metrics?.Replies ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$owner", (object?)metrics?.OwnerReposted ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$reposts", (object?)metrics?.Reposts ?? DBNull.Value);
                cmd.ExecuteNonQuery();
            });
        }
    }
}

internal sealed record XPostMetrics(long? Impressions, long? UrlClicks, long? ProfileClicks, long? Likes, long? Replies, long? Reposts, bool? OwnerReposted);
