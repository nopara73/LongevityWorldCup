using Microsoft.Data.Sqlite;

namespace LongevityWorldCup.Website.Business;

public partial class AthleteDataService
{
    private static void InitializeAthleteSchema(SqliteConnection sqlite)
    {
        // Serialize the schema check and the upgrades across concurrent application starts.
        using var transaction = sqlite.BeginTransaction();
        using var command = sqlite.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS Athletes (
                Key TEXT PRIMARY KEY,
                AgeGuesses TEXT NOT NULL
            );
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
        transaction.Commit();

        void AddColumn(string name, string definition)
        {
            if (!columns.Add(name)) return;
            command.CommandText = $"ALTER TABLE Athletes ADD COLUMN {name} {definition};";
            command.ExecuteNonQuery();
        }
    }
}
