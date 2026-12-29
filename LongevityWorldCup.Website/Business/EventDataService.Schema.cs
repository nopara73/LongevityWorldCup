using Microsoft.Data.Sqlite;

namespace LongevityWorldCup.Website.Business;

public sealed partial class EventDataService
{
    // The leading tx[...] identifies a donation even when a provider later reports a different sum.
    private const string DonationKey = "substr(Text, 1, instr(Text, ']')) COLLATE NOCASE";

    internal static void InitializeEventSchema(SqliteConnection sqlite)
    {
        using var transaction = sqlite.BeginTransaction();
        using var command = sqlite.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS Events (
                Id TEXT PRIMARY KEY,
                Type INTEGER NOT NULL,
                Text TEXT NOT NULL,
                OccurredAt TEXT NOT NULL,
                Relevance REAL NOT NULL DEFAULT 5,
                VisibleOnWebsite INTEGER NOT NULL DEFAULT 1,
                SlackProcessed INTEGER NOT NULL DEFAULT 0,
                XProcessed INTEGER NOT NULL DEFAULT 0,
                ThreadsProcessed INTEGER NOT NULL DEFAULT 0,
                FacebookProcessed INTEGER NOT NULL DEFAULT 0,
                XSkipReason TEXT,
                ThreadsSkipReason TEXT,
                FacebookSkipReason TEXT
            );
            """;
        command.ExecuteNonQuery();

        command.CommandText = "SELECT name FROM pragma_table_info('Events');";
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var reader = command.ExecuteReader())
            while (reader.Read()) columns.Add(reader.GetString(0));

        // New channels start after the existing history. Preserve pending deliveries on existing channels.
        var historical = new List<string>();
        foreach (var column in new[] { "SlackProcessed", "XProcessed", "ThreadsProcessed", "FacebookProcessed" })
            if (AddColumn(column, "INTEGER NOT NULL DEFAULT 0")) historical.Add(column + " = 1");
        if (historical.Count > 0)
        {
            command.CommandText = $"UPDATE Events SET {string.Join(", ", historical)};";
            command.ExecuteNonQuery();
        }
        AddColumn("VisibleOnWebsite", "INTEGER NOT NULL DEFAULT 1");
        // Null is an older Event whose visibility reason was stored only in channel history.
        AddColumn("HiddenForMissingAthlete", "INTEGER");
        AddColumn("Restorations", "TEXT");
        foreach (var column in new[] { "XSkipReason", "ThreadsSkipReason", "FacebookSkipReason" })
            AddColumn(column, "TEXT");

        command.CommandText = $"""
            CREATE INDEX IF NOT EXISTS IX_Events_OccurredAt ON Events(OccurredAt);
            CREATE INDEX IF NOT EXISTS IX_Events_Type_OccurredAt ON Events(Type, OccurredAt);
            CREATE INDEX IF NOT EXISTS IX_Events_Relevance ON Events(Relevance);
            CREATE INDEX IF NOT EXISTS IX_Events_DonationKey ON Events({DonationKey})
                WHERE Type = {(int)EventType.DonationReceived};
            CREATE TABLE IF NOT EXISTS HighlightPermalinks (
                EventId TEXT PRIMARY KEY NOT NULL, Slug TEXT NOT NULL UNIQUE
            );
            CREATE TABLE IF NOT EXISTS AthleteMediaAnnouncements (
                StoryId TEXT PRIMARY KEY NOT NULL,
                QueuedAtUtc TEXT,
                PublishedAtUtc TEXT
            );
            CREATE TABLE IF NOT EXISTS PublicEventFeedRevision (
                Id INTEGER PRIMARY KEY CHECK (Id = 1), Revision INTEGER NOT NULL
            );
            INSERT OR IGNORE INTO PublicEventFeedRevision VALUES (1, 0);
            CREATE TRIGGER IF NOT EXISTS TR_PublicEvents_Insert AFTER INSERT ON Events BEGIN
                UPDATE PublicEventFeedRevision SET Revision = Revision + 1 WHERE Id = 1;
            END;
            CREATE TRIGGER IF NOT EXISTS TR_PublicEvents_Delete AFTER DELETE ON Events BEGIN
                UPDATE PublicEventFeedRevision SET Revision = Revision + 1 WHERE Id = 1;
            END;
            CREATE TRIGGER IF NOT EXISTS TR_PublicEvents_Update
            AFTER UPDATE OF Id, Type, Text, OccurredAt, Relevance, VisibleOnWebsite ON Events BEGIN
                UPDATE PublicEventFeedRevision SET Revision = Revision + 1 WHERE Id = 1;
            END;
            CREATE TRIGGER IF NOT EXISTS TR_PublicEvents_Restorations AFTER UPDATE OF Restorations ON Events BEGIN
                UPDATE PublicEventFeedRevision SET Revision = Revision + 1 WHERE Id = 1;
            END;
            """;
        command.ExecuteNonQuery();
        if (AddColumn("MediaStoryId", "TEXT"))
        {
            // The old job wrote the same UTC instant on the Event and the publication.
            // Also match its exact story link so a manual announcement stays untouched.
            command.CommandText = """
                UPDATE Events AS e SET MediaStoryId = a.StoryId
                FROM AthleteMediaAnnouncements AS a
                WHERE e.Type = @custom AND e.OccurredAt = a.PublishedAtUtc
                  AND instr(e.Text, '](https://longevityworldcup.com/stories#story/' || a.StoryId || ')') > 0;
                """;
            command.Parameters.AddWithValue("@custom", (int)EventType.CustomEvent);
            command.ExecuteNonQuery();
        }
        transaction.Commit();

        bool AddColumn(string name, string definition)
        {
            if (!columns.Add(name)) return false;
            command.CommandText = $"ALTER TABLE Events ADD COLUMN {name} {definition};";
            command.ExecuteNonQuery();
            return true;
        }
    }
}
