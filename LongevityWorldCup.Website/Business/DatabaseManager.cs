using Microsoft.Data.Sqlite;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

public sealed class DatabaseManager : IDisposable
{
    private readonly SqliteConnection _sqlite;
    private readonly SemaphoreSlim _gate = new(1, 1);
    // Nested calls share the connection only for the lifetime of their outer call.
    // A continuation can inherit its execution context and resume after it ends.
    private sealed class Operation
    {
        public volatile bool Finished;
    }

    private readonly AsyncLocal<Operation?> _operation = new();

    private readonly int _maxRetries;
    private readonly int _initialBackoffMs;
    private readonly int _maxBackoffMs;

    private readonly DatabaseFileWatcher _watcher;

    public string DbPath { get; }

    public event Action? DatabaseChanged
    {
        add => _watcher.DatabaseChanged += value;
        remove => _watcher.DatabaseChanged -= value;
    }

    public DatabaseManager(
        int busyTimeoutMs = 15000,
        int defaultTimeoutSeconds = 15,
        int maxRetries = 50,
        int initialBackoffMs = 50,
        int maxBackoffMs = 500,
        int watchPollIntervalMs = 1000,
        string? dbPath = null,
        ILogger<DatabaseManager>? logger = null,
        bool createIfMissing = true)
    {
        DbPath = string.IsNullOrWhiteSpace(dbPath)
            ? Path.Combine(EnvironmentHelpers.GetDataDir(), "LongevityWorldCup.db")
            : Path.GetFullPath(dbPath);

        _maxRetries = maxRetries;
        _initialBackoffMs = initialBackoffMs;
        _maxBackoffMs = maxBackoffMs;

        var dbDirectory = Path.GetDirectoryName(DbPath);
        if (createIfMissing && !string.IsNullOrWhiteSpace(dbDirectory))
        {
            Directory.CreateDirectory(dbDirectory);
        }

        var csb = new SqliteConnectionStringBuilder
        {
            DataSource = DbPath,
            Mode = createIfMissing ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Shared,
            DefaultTimeout = defaultTimeoutSeconds,
            Pooling = false
        };

        _sqlite = new SqliteConnection(csb.ToString());
        _sqlite.Open();

        ApplyPragmas(busyTimeoutMs);

        _watcher = new DatabaseFileWatcher(DbPath, TimeSpan.FromMilliseconds(watchPollIntervalMs), logger);
    }

    public T Run<T>(Func<SqliteConnection, T> work)
    {
        var outer = _operation.Value is not { Finished: false };
        if (outer)
        {
            _gate.Wait();
            _operation.Value = new();
        }
        try
        {
            return ExecuteWithRetry(() => work(_sqlite));
        }
        finally
        {
            if (outer) Exit();
        }
    }

    public void Run(Action<SqliteConnection> work) => Run(sqlite =>
    {
        work(sqlite);
        return 0;
    });

    // NORMAL WAL commits can disappear on power loss. Persist checkout and
    // dispatch state before contacting another system, then restore the shared policy.
    internal T RunDurable<T>(Func<SqliteConnection, T> work) => Run(db =>
    {
        using var pragma = db.CreateCommand();
        pragma.CommandText = "PRAGMA synchronous;";
        var previous = Convert.ToInt32(pragma.ExecuteScalar());
        if (previous >= 2) return work(db); // Already FULL or EXTRA.
        pragma.CommandText = "PRAGMA synchronous=FULL;";
        pragma.ExecuteNonQuery();
        try { return work(db); }
        finally
        {
            pragma.CommandText = $"PRAGMA synchronous={previous};";
            pragma.ExecuteNonQuery();
        }
    });

    internal void RunDurable(Action<SqliteConnection> work) => RunDurable(db =>
    {
        work(db);
        return 0;
    });

    public async Task<T> RunAsync<T>(Func<SqliteConnection, Task<T>> work, CancellationToken ct = default)
    {
        var outer = _operation.Value is not { Finished: false };
        if (outer)
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            // Assign here. An AsyncLocal set inside an awaited helper would
            // disappear on return, so the callback would wait on its own gate.
            _operation.Value = new();
        }
        try
        {
            return await ExecuteWithRetryAsync(() => work(_sqlite), ct).ConfigureAwait(false);
        }
        finally
        {
            if (outer) Exit();
        }
    }

    public Task RunAsync(Func<SqliteConnection, Task> work, CancellationToken ct = default) =>
        RunAsync(async sqlite =>
        {
            await work(sqlite).ConfigureAwait(false);
            return 0;
        }, ct);

    private void Exit()
    {
        _operation.Value!.Finished = true;
        _operation.Value = null;
        _gate.Release();
    }

    public string BackupDatabase(string backupDir, string filePrefix = "LongevityWC_", int maxBackupFiles = 5)
    {
        if (string.IsNullOrWhiteSpace(backupDir)) throw new ArgumentNullException(nameof(backupDir));
        if (maxBackupFiles < 1) maxBackupFiles = 1;

        Directory.CreateDirectory(backupDir);

        var backupFile = Path.Combine(backupDir, $"{filePrefix}{DateTime.UtcNow:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}.db");
        Run(sqlite =>
        {
            var expired = FindExpiredBackups(backupDir, filePrefix, maxBackupFiles);
            try
            {
                var destination = new SqliteConnectionStringBuilder { DataSource = backupFile, Pooling = false };
                using var dest = new SqliteConnection(destination.ToString());
                dest.Open();
                // The online backup reads committed WAL data even while an older reader is active.
                sqlite.BackupDatabase(dest);
            }
            catch
            {
                if (File.Exists(backupFile)) File.Delete(backupFile);
                throw;
            }
            foreach (var file in expired)
            {
                try { file.Delete(); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        });
        return backupFile;
    }

    private static FileInfo[] FindExpiredBackups(string backupDir, string prefix, int maxBackupFiles)
    {
        try
        {
            return new DirectoryInfo(backupDir).EnumerateFiles("*.db")
                .Where(file => IsManagedBackupName(file.Name, prefix))
                .OrderByDescending(file => file.CreationTimeUtc).ThenByDescending(file => file.Name, StringComparer.Ordinal)
                .Skip(maxBackupFiles - 1).ToArray();
        }
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }

    private static bool IsManagedBackupName(string fileName, string prefix)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName.AsSpan());
        if (!stem.StartsWith(prefix, StringComparison.Ordinal)) return false;
        var id = stem[prefix.Length..];
        // Older backups use the UTC timestamp alone. Newer ones append a GUID.
        return (id.Length == 15 || id.Length == 48 && id[15] == '_' && Guid.TryParseExact(id[16..], "N", out _))
            && id[8] == '_' && id[..8].IndexOfAnyExceptInRange('0', '9') < 0
            && id[9..15].IndexOfAnyExceptInRange('0', '9') < 0;
    }

    public void Dispose()
    {
        try
        {
            _watcher.Dispose();
        }
        catch
        {
        }

        var gateTaken = false;
        try
        {
            _gate.Wait();
            gateTaken = true;
            _sqlite.Dispose();
        }
        catch
        {
        }
        finally
        {
            if (gateTaken)
                _gate.Release();

            _gate.Dispose();
        }
    }

    private void ApplyPragmas(int busyTimeoutMs)
    {
        using (var cmd = _sqlite.CreateCommand())
        {
            cmd.CommandText = "PRAGMA foreign_keys=ON;";
            cmd.ExecuteNonQuery();
        }

        using (var cmd = _sqlite.CreateCommand())
        {
            cmd.CommandText = "PRAGMA journal_mode=WAL;";
            cmd.ExecuteNonQuery();
        }

        using (var cmd = _sqlite.CreateCommand())
        {
            cmd.CommandText = "PRAGMA synchronous=NORMAL;";
            cmd.ExecuteNonQuery();
        }

        using (var cmd = _sqlite.CreateCommand())
        {
            cmd.CommandText = $"PRAGMA busy_timeout={busyTimeoutMs};";
            cmd.ExecuteNonQuery();
        }

        using (var cmd = _sqlite.CreateCommand())
        {
            cmd.CommandText = "PRAGMA wal_autocheckpoint=250;";
            cmd.ExecuteNonQuery();
        }

        using (var cmd = _sqlite.CreateCommand())
        {
            cmd.CommandText = "PRAGMA journal_size_limit=16777216;";
            cmd.ExecuteNonQuery();
        }
    }

    private T ExecuteWithRetry<T>(Func<T> op)
    {
        var attempt = 0;
        var delay = _initialBackoffMs;

        while (true)
        {
            try
            {
                return op();
            }
            catch (SqliteException ex) when (IsBusyOrLocked(ex) && attempt < _maxRetries)
            {
                attempt++;
                Thread.Sleep(delay);
                delay = Math.Min(_maxBackoffMs, delay * 2);
            }
        }
    }

    private async Task<T> ExecuteWithRetryAsync<T>(Func<Task<T>> op, CancellationToken ct)
    {
        var attempt = 0;
        var delay = _initialBackoffMs;

        while (true)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                return await op().ConfigureAwait(false);
            }
            catch (SqliteException ex) when (IsBusyOrLocked(ex) && attempt < _maxRetries)
            {
                attempt++;
                await Task.Delay(delay, ct).ConfigureAwait(false);
                delay = Math.Min(_maxBackoffMs, delay * 2);
            }
        }
    }

    private static bool IsBusyOrLocked(SqliteException ex)
        => ex.SqliteErrorCode == 5 || ex.SqliteErrorCode == 6;
}
