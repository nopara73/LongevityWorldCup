using Microsoft.Data.Sqlite;
using LongevityWorldCup.Website.Tools;

namespace LongevityWorldCup.Website.Business;

public sealed class DatabaseManager : IDisposable, IAsyncDisposable
{
    private readonly SqliteConnection _sqlite;
    private readonly Lock _lifetime = new();
    private TaskCompletionSource? _drained;
    private int _admitted;
    private readonly Lazy<Task> _shutdown;
    private readonly SemaphoreSlim _gate = new(1, 1);
    // Nested calls share the connection only for the lifetime of their outer call.
    // A continuation can inherit its execution context and resume after it ends.
    private sealed class Operation(DatabaseManager database) : IDisposable
    {
        private DatabaseManager? _owner = database;
        public bool Finished => Volatile.Read(ref _owner) is null;

        public void Dispose()
        {
            var owner = Interlocked.Exchange(ref _owner, null);
            if (owner is null) return;
            // A cancelled caller can leave the queue before acquiring the gate.
            if (owner._operation.Value == this)
            {
                owner._operation.Value = null;
                owner._gate.Release();
            }
            lock (owner._lifetime)
                if (--owner._admitted == 0) owner._drained?.TrySetResult();
        }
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
        try
        {
            _sqlite.Open();
            ApplyPragmas(busyTimeoutMs);
            _watcher = new DatabaseFileWatcher(DbPath, TimeSpan.FromMilliseconds(watchPollIntervalMs), logger);
            _shutdown = new(CloseAsync);
        }
        catch
        {
            _sqlite.Dispose();
            _gate.Dispose();
            throw;
        }
    }

    public T Run<T>(Func<SqliteConnection, T> work)
    {
        using var operation = Admit();
        if (operation is not null)
        {
            _gate.Wait();
            _operation.Value = operation;
        }
        return ExecuteWithRetry(work);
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
        using var operation = Admit();
        if (operation is not null)
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            // Set the context here so nested work can reenter across awaits.
            _operation.Value = operation;
        }
        return await ExecuteWithRetryAsync(work, ct).ConfigureAwait(false);
    }

    public Task RunAsync(Func<SqliteConnection, Task> work, CancellationToken ct = default) =>
        RunAsync(async sqlite =>
        {
            await work(sqlite).ConfigureAwait(false);
            return 0;
        }, ct);

    private Operation? Admit()
    {
        if (_operation.Value is { Finished: false }) return null;
        lock (_lifetime)
        {
            ObjectDisposedException.ThrowIf(_drained is not null, this);
            _admitted++;
        }
        return new(this);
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

    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    public ValueTask DisposeAsync()
    {
        if (_operation.Value is { Finished: false })
            throw new InvalidOperationException("A database operation cannot wait for its own shutdown.");
        return new(_shutdown.Value);
    }

    private async Task CloseAsync()
    {
        // Stop new work before detaching the watcher. Dispose the semaphore only
        // after both its current owner and callers already waiting for it finish.
        lock (_lifetime)
        {
            _drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
            if (_admitted == 0) _drained.SetResult();
        }
        _watcher.Dispose();
        await _drained.Task.ConfigureAwait(false);
        _sqlite.Dispose();
        _gate.Dispose();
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

    private T ExecuteWithRetry<T>(Func<SqliteConnection, T> work)
    {
        var attempt = 0;
        var delay = _initialBackoffMs;

        while (true)
        {
            try
            {
                return work(_sqlite);
            }
            catch (SqliteException ex) when (IsBusyOrLocked(ex) && attempt < _maxRetries)
            {
                attempt++;
                Thread.Sleep(delay);
                delay = Math.Min(_maxBackoffMs, delay * 2);
            }
        }
    }

    private async Task<T> ExecuteWithRetryAsync<T>(Func<SqliteConnection, Task<T>> work, CancellationToken ct)
    {
        var attempt = 0;
        var delay = _initialBackoffMs;

        while (true)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                return await work(_sqlite).ConfigureAwait(false);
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
