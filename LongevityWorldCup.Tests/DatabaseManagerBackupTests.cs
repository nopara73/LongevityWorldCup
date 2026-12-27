using LongevityWorldCup.Website.Business;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class DatabaseManagerBackupTests
{
    [Fact]
    public void OpeningForRecoveryCannotInitializeANewDatabase()
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "missing.db");
        Assert.Throws<SqliteException>(() =>
        {
            using var database = new DatabaseManager(dbPath: path, createIfMissing: false);
        });
        Assert.False(File.Exists(path));

        using (var live = new DatabaseManager(dbPath: path))
            live.Run(connection =>
            {
                using var cmd = connection.CreateCommand();
                cmd.CommandText = "CREATE TABLE Results(Id INTEGER)";
                cmd.ExecuteNonQuery();
            });

        using var recovery = new DatabaseManager(dbPath: path, createIfMissing: false);
        Assert.True(File.Exists(recovery.BackupDatabase(Path.Combine(temp.Path, "backups"))));
    }

    [Fact]
    public void BackupDatabase_CreatesDistinctFilesForRepeatedBackups()
    {
        using var temp = new TempDirectory();
        using var database = new DatabaseManager(dbPath: Path.Combine(temp.Path, "test.db"));

        database.Run(sqlite =>
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = "CREATE TABLE Sample (Id INTEGER PRIMARY KEY, Name TEXT NOT NULL); INSERT INTO Sample (Name) VALUES ('Alice');";
            command.ExecuteNonQuery();
        });

        var backupDir = Path.Combine(temp.Path, "backups");

        var firstBackup = database.BackupDatabase(backupDir);
        var secondBackup = database.BackupDatabase(backupDir);

        Assert.NotEqual(firstBackup, secondBackup);
        Assert.True(File.Exists(firstBackup));
        Assert.True(File.Exists(secondBackup));
        Assert.Equal(2, Directory.GetFiles(backupDir, "*.db", SearchOption.TopDirectoryOnly).Length);
    }

    [Fact]
    public void BackupDatabase_RetentionOnlyDeletesManagedBackupFiles()
    {
        using var temp = new TempDirectory();
        using var database = new DatabaseManager(dbPath: Path.Combine(temp.Path, "test.db"));
        var backupDir = Path.Combine(temp.Path, "backups");
        Directory.CreateDirectory(backupDir);
        var unrelatedDatabase = Path.Combine(backupDir, "manual-snapshot.db");
        File.WriteAllText(unrelatedDatabase, "not managed by DatabaseManager");
        var manualCopy = Path.Combine(backupDir, "LongevityWC_before-import.db");
        File.WriteAllText(manualCopy, "operator copy");
        var legacyBackup = Path.Combine(backupDir, "LongevityWC_20250501_123000.db");
        File.WriteAllText(legacyBackup, "earlier timestamp-only filename");

        database.BackupDatabase(backupDir, maxBackupFiles: 1);
        var latest = database.BackupDatabase(backupDir, maxBackupFiles: 1);

        Assert.True(File.Exists(unrelatedDatabase));
        Assert.Equal("operator copy", File.ReadAllText(manualCopy));
        Assert.False(File.Exists(legacyBackup));
        Assert.Equal([latest, manualCopy, unrelatedDatabase], Directory.GetFiles(backupDir).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void BackupDatabase_IncludesCommittedWalChangesWhileAnOlderReaderIsOpen()
    {
        using var temp = new TempDirectory();
        var path = Path.Combine(temp.Path, "live.db");
        using var database = new DatabaseManager(dbPath: path, busyTimeoutMs: 50);
        database.Run(sqlite => Scalar(sqlite, "CREATE TABLE Sample (Value INTEGER); INSERT INTO Sample VALUES (1);"));
        using var reader = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        reader.Open();
        using var transaction = reader.BeginTransaction(deferred: true);
        Assert.Equal(1L, Scalar(reader, "SELECT Value FROM Sample;", transaction));
        database.Run(sqlite => Scalar(sqlite, "UPDATE Sample SET Value = 2;"));

        var backup = database.BackupDatabase(Path.Combine(temp.Path, "backups"));
        using var restored = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = backup, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        restored.Open();
        Assert.Equal(2L, Scalar(restored, "SELECT Value FROM Sample;"));
        Assert.Equal("ok", Scalar(restored, "PRAGMA integrity_check;"));
        Assert.Equal(1L, Scalar(reader, "SELECT Value FROM Sample;", transaction));

        static object? Scalar(SqliteConnection connection, string sql, SqliteTransaction? transaction = null)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = sql;
            return command.ExecuteScalar();
        }
    }

    private sealed class TempDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"lwc-db-backup-{Guid.NewGuid():N}");

        public TempDirectory()
        {
            Directory.CreateDirectory(Path);
        }

        public void Dispose()
        {
            if (Directory.Exists(Path))
                Directory.Delete(Path, recursive: true);
        }
    }
}
