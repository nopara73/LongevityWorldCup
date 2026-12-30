using LongevityWorldCup.Website.Business;
using LongevityWorldCup.Website.Tools;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class FillerPostLogServiceTests
{
    private static readonly DateTime PostedAt = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void XImprovementBadgeAndRankShareThePublishedHighAndLatestScores()
    {
        using var fixture = new LogFixture("X");
        var log = (XFillerPostLogService)fixture.CreateLog();
        var athlete = RedemptionArcTests.Athlete("alice", RedemptionArcTests.Panel("2024-01-01", 0),
            RedemptionArcTests.Panel("2025-01-01", 2), RedemptionArcTests.Panel("2026-01-01", 1));
        var field = new PublicLeaderboardSnapshot(new System.Text.Json.Nodes.JsonArray(athlete), RedemptionArcTests.AsOf);
        var posts = new XScorePosts(field, log);
        RankedSocialEvent Event(EventType type, string text) =>
            new("id", type, text, PostedAt, 5, true, SocialHeadline.For(type, text));
        var badge = Event(EventType.BadgeAward, "slug[alice] badge[Pheno Age best improvement] cat[Global] val[] place[1]");
        var rank = Event(EventType.AgeImprovementTop10Change, "slug[alice] clock[pheno] place[1] improvement[-5] ageReduction[-10]");
        Assert.Contains("Highest Pheno age", posts.Record(badge));
        Assert.False(posts.AlreadyReported(badge));
        log.LogSubjectPost(PostedAt, new XRacePosts(field, log).EventToken(badge, []), "alice");
        Assert.True(posts.AlreadyReported(rank));
        Assert.True(posts.AlreadyReported(badge with { Id = "recalculated", Text = badge.Text + " prev[bob]" }));
        Assert.False(posts.AlreadyReported(badge with { Text = badge.Text.Replace("Pheno", "Bortz") }));
    }

    [Fact]
    public void XUsesOnlyTheLatestPublishedResultForEachLeagueAndDomain()
    {
        using var fixture = new LogFixture("X");
        var log = fixture.CreateLog();
        log.LogPost(PostedAt, FillerType.Top3Leaderboard, "league[mens] slugs[ben, jay, tom]");
        log.LogSubjectPost(PostedAt.AddDays(1), "event[a]|league[ultimate] slugs[jay, ben]|league[mens] slugs[jay, ben]", "jay");
        Assert.Equal("league[mens] slugs[jay, ben]", log.LastToken(FillerType.Top3Leaderboard, "league[mens]"));
        log.LogPost(PostedAt.AddDays(2), FillerType.DomainTop, "domain[liver] winner[jay]|domain[immune] winner[jay]", "jay");
        Assert.True(log.IsUnchangedFromLastForOption(FillerType.DomainTop, "domain[immune]", "domain[immune] winner[jay]"));
        log.LogPost(PostedAt.AddDays(10), FillerType.DomainTop, "domain[immune] winner[ben]", "ben");
        Assert.False(log.IsUnchangedFromLastForOption(FillerType.DomainTop, "domain[immune]", "domain[immune] winner[jay]"));
        Assert.True(log.IsUnchangedFromLastForOption(FillerType.DomainTop, "domain[liver]", "domain[liver] winner[jay]"));
    }

    [Fact]
    public void XInsightsCompareTheFindingWithTheLastPublishedSampleForThatTopic()
    {
        using var fixture = new LogFixture("X");
        var log = fixture.CreateLog();
        const FillerType type = FillerType.StatisticalInsight;
        log.LogPost(PostedAt, type, "clocks 8/21");
        log.LogPost(PostedAt.AddDays(22), type, "overlap 2/10");

        XInsight? Check(string topic, int count, int total) =>
            new XInsight(topic, count, total, "First post", "https://longevityworldcup.com", new XInsight.Differences([]))
                .ComparedWith(log.LastToken(type, topic));

        Assert.Equal("First post", Check("crowd", 3, 23)?.Caption);
        Assert.Null(Check("clocks", 11, 34));
        Assert.Null(Check("clocks", 16, 42));
        Assert.Null(Check("overlap", 4, 10));
        Assert.Contains("2 names", Check("overlap", 5, 10)!.Caption);
        log.LogPost(PostedAt.AddDays(44), type, "clocks 10/25");
        Assert.Null(Check("clocks", 49, 100));
        Assert.Contains("10 of 25", Check("clocks", 15, 30)!.Caption);
        Assert.Contains("9 of 30", Check("clocks", 9, 30)!.Caption);
    }

    [Theory]
    [InlineData("X")]
    [InlineData("Threads")]
    [InlineData("Facebook")]
    public void LegacyLogMigrationPreservesHistoryAndSupportsSubjectPosts(string platform)
    {
        using var fixture = new LogFixture(platform);
        fixture.Execute($"CREATE TABLE {fixture.TableName} (PostedAtUtc TEXT NOT NULL, Type INTEGER NOT NULL, Text TEXT NOT NULL);");
        fixture.InsertRaw(PostedAt.ToString("o"), FillerType.Donation, "donation-reminder[original]");

        var log = fixture.CreateLog();
        fixture.CreateLog(); // Reopening an already migrated log must also preserve its rows.
        Assert.True(log.IsUnchangedFromLastForOption(FillerType.Donation, "", "donation-reminder[original]"));
        Assert.Equal(1L, fixture.CountRows());

        log.LogSubjectPost(PostedAt, "event", " athlete ");
        Assert.Equal(2L, fixture.CountRows());
        Assert.True(log.IsSubjectOnCooldown("athlete", TimeSpan.FromDays(1), PostedAt));
    }

    [Theory]
    [InlineData("X")]
    [InlineData("Threads")]
    [InlineData("Facebook")]
    public void SubjectCooldownUsesLatestMatchingPostAndExpiresAtBoundary(string platform)
    {
        using var fixture = new LogFixture(platform);
        var log = fixture.CreateLog();
        log.LogSubjectPost(PostedAt, "ignored", " ");
        Assert.Equal(0L, fixture.CountRows());

        log.LogSubjectPost(PostedAt, "event", " athlete ");
        log.LogPost(PostedAt.AddDays(2), FillerType.Newcomers, "slugs[athlete]", " athlete ");
        log.LogSubjectPost(PostedAt.AddDays(10), "unrelated", "other");

        var cooldown = TimeSpan.FromDays(3);
        Assert.True(log.IsSubjectOnCooldown(" athlete ", cooldown, PostedAt.AddDays(5).AddTicks(-1)));
        Assert.False(log.IsSubjectOnCooldown("athlete", cooldown, PostedAt.AddDays(5)));
        Assert.False(log.IsSubjectOnCooldown("ATHLETE", cooldown, PostedAt.AddDays(2)));
        Assert.False(log.IsSubjectOnCooldown("athlete", TimeSpan.Zero, PostedAt.AddDays(2)));
        Assert.False(log.IsSubjectOnCooldown(" ", cooldown, PostedAt.AddDays(2)));
    }

    [Theory]
    [InlineData("X")]
    [InlineData("Threads")]
    [InlineData("Facebook")]
    public void HistoryComparisonFindsLatestMatchingOptionRatherThanLatestType(string platform)
    {
        using var fixture = new LogFixture(platform);
        var log = fixture.CreateLog();
        const string payload = "league[ultimate]";
        const string latest = "league[ultimate] slugs[new]";
        log.LogPost(PostedAt, FillerType.Top3Leaderboard, "league[ultimate] slugs[old]", null);
        log.LogPost(PostedAt.AddDays(1), FillerType.Top3Leaderboard, latest, null);
        log.LogPost(PostedAt.AddDays(2), FillerType.Top3Leaderboard, "league[amateur] slugs[other]", null);

        Assert.True(log.IsUnchangedFromLastForOption(FillerType.Top3Leaderboard, payload, latest));
        Assert.False(log.IsUnchangedFromLastForOption(FillerType.Top3Leaderboard, payload, "league[ultimate] slugs[old]"));
        Assert.False(log.IsUnchangedFromLastForOption(FillerType.Top3Leaderboard, payload, latest.ToUpperInvariant()));
        Assert.False(log.IsUnchangedFromLastForOption(FillerType.Top3Leaderboard, payload, " "));
    }

    [Theory]
    [InlineData("X", true)]
    [InlineData("Threads", false)]
    [InlineData("Facebook", false)]
    public void TokenMatchingRetainsPlatformCaseRules(string platform, bool matchesUppercase)
    {
        using var fixture = new LogFixture(platform);
        var log = fixture.CreateLog();
        const string token = "LEAGUE[ULTIMATE] slugs[new]";
        log.LogPost(PostedAt, FillerType.Top3Leaderboard, token, null);

        Assert.Equal(matchesUppercase, log.IsUnchangedFromLastForOption(FillerType.Top3Leaderboard, "league[ultimate]", token));
    }

    [Theory]
    [InlineData("X")]
    [InlineData("Threads")]
    [InlineData("Facebook")]
    public void RotationKeepsUnpostedOptionsStableAndIgnoresInvalidHistory(string platform)
    {
        using var fixture = new LogFixture(platform);
        var log = fixture.CreateLog();
        var initial = log.GetSuggestedFillersOrdered();
        var postedOption = initial[0];
        log.LogPost(PostedAt, postedOption.Type, postedOption.PayloadText + " slugs[new]", null);
        fixture.InsertRaw("not-a-date", FillerType.Ruleset, "ruleset[invalid-date]");
        fixture.InsertRaw(PostedAt.AddDays(1).ToString("o"), (FillerType)999, "unknown[type]");

        var ordered = log.GetSuggestedFillersOrdered();
        Assert.Equal(initial.Skip(1).Append(postedOption), ordered);
    }

    private sealed class LogFixture : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "lwc-social-log-" + Guid.NewGuid().ToString("N"));
        private readonly string _platform;
        private readonly DatabaseManager _database;

        public LogFixture(string platform)
        {
            _platform = platform;
            TableName = platform + "FillerPostLog";
            Directory.CreateDirectory(_root);
            _database = new DatabaseManager(dbPath: Path.Combine(_root, "test.db"));
        }

        public string TableName { get; }

        public FillerPostLogStore CreateLog() => _platform switch
        {
            "X" => new XFillerPostLogService(_database),
            "Threads" => new ThreadsFillerPostLogService(_database),
            "Facebook" => new FacebookFillerPostLogService(_database),
            _ => throw new InvalidOperationException(_platform)
        };

        public void Execute(string sql) => _database.Run(sqlite =>
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        });

        public void InsertRaw(string timestamp, FillerType type, string text) => _database.Run(sqlite =>
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = $"INSERT INTO {TableName} (PostedAtUtc, Type, Text) VALUES (@at, @type, @text);";
            command.Parameters.AddWithValue("@at", timestamp);
            command.Parameters.AddWithValue("@type", (int)type);
            command.Parameters.AddWithValue("@text", text);
            command.ExecuteNonQuery();
        });

        public long CountRows() => _database.Run(sqlite =>
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = $"SELECT COUNT(*) FROM {TableName};";
            return (long)command.ExecuteScalar()!;
        });

        public void Dispose()
        {
            _database.Dispose();
            Directory.Delete(_root, recursive: true);
        }
    }
}
