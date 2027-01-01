using Microsoft.Data.Sqlite;

namespace LongevityWorldCup.Website.Business;

public partial class AthleteDataService
{
    private static void InitializeAthleteSchema(SqliteConnection sqlite)
    {
        // The first roster reads Badge ownership before the award and season
        // services start. Create their tables in the same schema transaction.
        using var transaction = sqlite.BeginTransaction();
        using var command = sqlite.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS Athletes (
                Key TEXT PRIMARY KEY,
                AgeGuesses TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS CrowdAgeBallots (Ballot TEXT PRIMARY KEY);
            CREATE TABLE IF NOT EXISTS CrowdAgeIgnoredSources (
                Source TEXT PRIMARY KEY, Reason TEXT NOT NULL, SinceUtc INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS CrowdAgeRecentVotes (
                VoteId TEXT PRIMARY KEY, Source TEXT NOT NULL, AtUtc INTEGER NOT NULL,
                Slug TEXT NOT NULL, ImageId TEXT NOT NULL, Guess INTEGER, Receipt TEXT
            );
            CREATE INDEX IF NOT EXISTS IX_CrowdAgeRecentVotes_AtUtc ON CrowdAgeRecentVotes(AtUtc);
            CREATE TABLE IF NOT EXISTS BadgeAwards (
                BadgeLabel TEXT NOT NULL,
                LeagueCategory TEXT NOT NULL,
                LeagueValue TEXT,
                Place INTEGER,
                AthleteSlug TEXT NOT NULL,
                DefinitionHash TEXT,
                UpdatedAt TEXT NOT NULL,
                PRIMARY KEY (BadgeLabel, LeagueCategory, LeagueValue, Place, AthleteSlug)
            );
            CREATE TABLE IF NOT EXISTS AthleteCorrectionBaselines (
                AthleteSlug TEXT NOT NULL,
                CorrectedSignature TEXT NOT NULL,
                BadgeBaselinePending INTEGER NOT NULL DEFAULT 1,
                PRIMARY KEY (AthleteSlug, CorrectedSignature)
            );
            CREATE TABLE IF NOT EXISTS SeasonFinalResults (
                SeasonId INTEGER NOT NULL,
                ClockId TEXT NOT NULL,
                AthleteSlug TEXT NOT NULL,
                Place INTEGER NOT NULL,
                AgeDiff REAL NOT NULL,
                SeasonClosesAtUtc TEXT NOT NULL,
                FinalizedAtUtc TEXT NOT NULL,
                PRIMARY KEY (SeasonId, ClockId, AthleteSlug)
            );
            CREATE INDEX IF NOT EXISTS IX_SeasonFinalResults_Season_Clock_Place
                ON SeasonFinalResults(SeasonId, ClockId, Place);
            CREATE TABLE IF NOT EXISTS ProvisionalSeasonStandings (
                SeasonId INTEGER PRIMARY KEY,
                ClosesAtUtc TEXT NOT NULL,
                Standings TEXT NOT NULL
            );
            """;
        command.ExecuteNonQuery();

        command.CommandText = "SELECT name FROM pragma_table_info('Athletes');";
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var reader = command.ExecuteReader())
            while (reader.Read()) columns.Add(reader.GetString(0));

        AddColumn("JoinedAt", "TEXT");
        AddColumn("Placements", "TEXT NOT NULL DEFAULT '[]'");
        AddColumn("CurrentPlacement", "INTEGER");
        AddColumn("LastAgeDiff", "REAL");
        AddColumn(TestSigColumn, "TEXT");
        AddColumn(HadBortzColumn, "INTEGER");
        AddColumn(LastLowestPhenoAgeColumn, "REAL");
        AddColumn(LastLowestBortzAgeColumn, "REAL");
        AddColumn(LastLowestPhenoAgeDateColumn, "TEXT");
        AddColumn(LastLowestBortzAgeDateColumn, "TEXT");
        AddColumn(CrowdAgeProfileImageIdColumn, "TEXT");
        AddColumn(CrowdAgeTop10PlacementColumn, "INTEGER");
        AddColumn(PhenoImprovementTop10PlacementColumn, "INTEGER");
        AddColumn(BortzImprovementTop10PlacementColumn, "INTEGER");

        // Historical athletes may have no surviving join Event. Only new registrations opt in.
        AddColumn("JoinEventPending", "INTEGER NOT NULL DEFAULT 0");

        // A statistics write shares the same WAL as a competition update.
        // Advance the counter in the writer's transaction, on any connection.
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS RosterRevision (
                Id INTEGER PRIMARY KEY CHECK (Id = 1), Revision INTEGER NOT NULL
            );
            INSERT OR IGNORE INTO RosterRevision VALUES (1, 0);
            """;
        command.ExecuteNonQuery();

        // Changes to the rank comparison baselines alone need no public refresh.
        foreach (var table in new[] { "Athletes", "BadgeAwards", "AthleteCorrectionBaselines", "SeasonFinalResults" })
        {
            var update = table == "Athletes" ? "UPDATE OF Key, JoinedAt, AgeGuesses, Placements" : "UPDATE";
            command.CommandText = $"""
                CREATE TRIGGER IF NOT EXISTS TR_Roster_{table}_Insert AFTER INSERT ON {table} BEGIN
                    UPDATE RosterRevision SET Revision = Revision + 1 WHERE Id = 1;
                END;
                CREATE TRIGGER IF NOT EXISTS TR_Roster_{table}_Delete AFTER DELETE ON {table} BEGIN
                    UPDATE RosterRevision SET Revision = Revision + 1 WHERE Id = 1;
                END;
                CREATE TRIGGER IF NOT EXISTS TR_Roster_{table}_Update AFTER {update} ON {table} BEGIN
                    UPDATE RosterRevision SET Revision = Revision + 1 WHERE Id = 1;
                END;
                """;
            command.ExecuteNonQuery();
        }
        transaction.Commit();

        void AddColumn(string name, string definition)
        {
            if (!columns.Add(name)) return;
            command.CommandText = $"ALTER TABLE Athletes ADD COLUMN {name} {definition};";
            command.ExecuteNonQuery();
        }
    }
}
