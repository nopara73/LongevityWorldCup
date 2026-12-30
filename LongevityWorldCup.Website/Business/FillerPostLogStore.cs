using System.Globalization;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

// Each platform owns its table and keeps its historical token matching rules.
public abstract class FillerPostLogStore
{
    private protected DatabaseManager Database { get; }
    private protected string TableName { get; }
    internal SocialPlatform Platform { get; }

    private protected FillerPostLogStore(DatabaseManager db, string tableName, SocialPlatform platform)
    {
        Database = db ?? throw new ArgumentNullException(nameof(db));
        TableName = tableName;
        Platform = platform;
        EnsureCreated();
    }

    private void EnsureCreated()
    {
        Database.Run(sqlite =>
        {
            using var transaction = sqlite.BeginTransaction();
            using var cmd = sqlite.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = $"""
                CREATE TABLE IF NOT EXISTS {TableName} (
                    PostedAtUtc TEXT NOT NULL,
                    Type       INTEGER NOT NULL,
                    Text       TEXT NOT NULL,
                    SubjectSlug TEXT NULL
                );
                """;
            cmd.ExecuteNonQuery();
            cmd.CommandText = $"SELECT 1 FROM pragma_table_info('{TableName}') WHERE name = 'SubjectSlug' COLLATE NOCASE;";
            if (cmd.ExecuteScalar() is null)
            {
                cmd.CommandText = $"ALTER TABLE {TableName} ADD COLUMN SubjectSlug TEXT NULL;";
                cmd.ExecuteNonQuery();
            }

            cmd.CommandText = $"CREATE INDEX IF NOT EXISTS IX_{TableName}_Type_PostedAtUtc ON {TableName}(Type, PostedAtUtc);";
            cmd.ExecuteNonQuery();
            cmd.CommandText = $"CREATE INDEX IF NOT EXISTS IX_{TableName}_SubjectSlug_PostedAtUtc ON {TableName}(SubjectSlug, PostedAtUtc);";
            cmd.ExecuteNonQuery();
            transaction.Commit();
        });
    }

    public void LogPost(DateTime postedAtUtc, FillerType type, string text, string? subjectSlug = null) =>
        Insert(postedAtUtc, (int)type, text, subjectSlug);

    public void LogSubjectPost(DateTime postedAtUtc, string sourceText, string? subjectSlug)
    {
        if (!string.IsNullOrWhiteSpace(subjectSlug))
            Insert(postedAtUtc, -1, sourceText, subjectSlug);
    }

    public bool IsSubjectOnCooldown(string subjectSlug, TimeSpan cooldown, DateTime? nowUtc = null) =>
        FillerPostLogSchedule.IsSubjectOnCooldown(Database, TableName, subjectSlug, cooldown, nowUtc);

    public bool IsOnCooldownForType(FillerType type, TimeSpan cooldown, DateTime? nowUtc = null) =>
        FillerPostLogSchedule.IsOnCooldownForType(Database, TableName, type, cooldown, nowUtc);

    public bool IsOnRandomizedCooldownForType(FillerType type, int minDays, int maxDays, DateTime? nowUtc = null) =>
        FillerPostLogSchedule.IsOnRandomizedCooldownForType(Database, TableName, type, minDays, maxDays, nowUtc);

    private void Insert(DateTime postedAtUtc, int type, string text, string? subjectSlug)
    {
        var infoToken = text ?? "";
        Database.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = $"INSERT INTO {TableName} (PostedAtUtc, Type, Text, SubjectSlug) VALUES (@at, @type, @text, @subjectSlug)";
            cmd.Parameters.AddWithValue("@at", postedAtUtc.ToString("o"));
            cmd.Parameters.AddWithValue("@type", type);
            cmd.Parameters.AddWithValue("@text", infoToken);
            cmd.Parameters.AddWithValue("@subjectSlug", string.IsNullOrWhiteSpace(subjectSlug) ? DBNull.Value : subjectSlug.Trim());
            cmd.ExecuteNonQuery();
        });
    }

    public bool IsUnchangedFromLastForOption(FillerType type, string payloadText, string infoToken)
        => !string.IsNullOrWhiteSpace(infoToken) && LastToken(type, payloadText) == infoToken;

    internal string? LastToken(FillerType type, string payloadText)
    {
        var matches = FillerPostOptions.TokenMatcher(Platform, type, payloadText ?? "");
        // An X announcement can cover several leagues, or several scores in one post.
        var includeEvents = Platform == SocialPlatform.X && type == FillerType.Top3Leaderboard;
        return Database.Run(sqlite =>
        {
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = $"""
                SELECT Text FROM {TableName}
                WHERE Type = @type OR Type = @other
                ORDER BY PostedAtUtc DESC, rowid DESC
                """;
            cmd.Parameters.AddWithValue("@type", (int)type);
            cmd.Parameters.AddWithValue("@other", includeEvents ? -1 : (int)type);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var text = reader.IsDBNull(0) ? "" : reader.GetString(0);
                if (Platform == SocialPlatform.X && text.Contains('|'))
                {
                    foreach (var part in text.Split('|'))
                        if (matches(part)) return part;
                }
                else if (matches(text)) return text;
            }
            return null;
        });
    }

    public IReadOnlyList<(FillerType Type, string PayloadText)> GetSuggestedFillersOrdered()
    {
        var options = FillerPostOptions.Create();
        var matches = options.Select(o => FillerPostOptions.TokenMatcher(Platform, o.Type, o.Text)).ToArray();
        var last = Database.Run(sqlite =>
        {
            // Subject-only rows have type -1. Read newest first using the
            // existing index, but compare parsed dates for older log formats.
            var posted = new DateTime[options.Count];
            using var cmd = sqlite.CreateCommand();
            cmd.CommandText = $"""
                SELECT Type, Text, PostedAtUtc FROM {TableName}
                WHERE Type >= 0
                ORDER BY Type DESC, PostedAtUtc DESC
                """;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                if (!DateTime.TryParse(reader.GetString(2), null, DateTimeStyles.RoundtripKind, out var at)) continue;
                var type = (FillerType)reader.GetInt32(0);
                var text = reader.IsDBNull(1) ? "" : reader.GetString(1);
                for (var i = 0; i < options.Count; i++)
                    if (options[i].Type == type && at > posted[i] && matches[i](text))
                        posted[i] = at;
            }
            return posted;
        });

        // OrderBy preserves the configured order for unposted options and ties.
        return Enumerable.Range(0, options.Count).OrderBy(i => last[i]).Select(i => options[i]).ToList();
    }
}
