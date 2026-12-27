using LongevityWorldCup.Website.Business;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class DatabaseManagerTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lwc-db-");

    [Fact]
    public async Task AFailedListenerDoesNotHideTheSameWriteFromOtherServices()
    {
        using var db = new DatabaseManager(dbPath: Path.Combine(_root.FullName, "test.db"));
        var observed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        db.DatabaseChanged += () => throw new InvalidOperationException("Failed refresh");
        db.DatabaseChanged += () => observed.TrySetResult();

        db.Run(connection =>
        {
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE Example (Id INTEGER PRIMARY KEY);";
            command.ExecuteNonQuery();
        });

        await observed.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task NestedWorkAfterAnAwaitUsesTheCallersConnection()
    {
        using var db = new DatabaseManager(dbPath: Path.Combine(_root.FullName, "test.db"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var value = await db.RunAsync(async connection =>
        {
            await Task.Yield();
            return await db.RunAsync(nested =>
            {
                Assert.Same(connection, nested);
                using var command = nested.CreateCommand();
                command.CommandText = "SELECT 42;";
                return Task.FromResult(command.ExecuteScalar());
            }, timeout.Token);
        }, timeout.Token);
        Assert.Equal(42L, value);
    }

    [Fact]
    public async Task DeferredWorkCannotReenterAnOperationThatHasAlreadyFinished()
    {
        using var db = new DatabaseManager(dbPath: Path.Combine(_root.FullName, "test.db"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempted = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);

        // Capture the first operation's context, then resume after a second one has the connection.
        async Task DeferredRead()
        {
            await start.Task;
            var read = db.RunAsync(_ => Task.CompletedTask, timeout.Token);
            attempted.SetResult(read);
            await read;
        }

        Task deferred = Task.CompletedTask;
        db.Run(_ => { deferred = DeferredRead(); });
        await db.RunAsync(async _ =>
        {
            start.SetResult();
            var read = await attempted.Task.WaitAsync(timeout.Token);
            Assert.False(read.IsCompleted);
        }, timeout.Token);
        await deferred;
    }

    [Fact]
    public async Task ShutdownDrainsAcceptedWorkAndRejectsLateArrivals()
    {
        await using var db = new DatabaseManager(dbPath: Path.Combine(_root.FullName, "test.db"));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var owner = db.RunAsync(async connection =>
        {
            await release.Task.WaitAsync(timeout.Token);
            // Work that's already running can still use its transaction after shutdown starts.
            return db.Run(other => ReferenceEquals(connection, other));
        });
        var queued = db.RunAsync(c => Task.FromResult(c.State), timeout.Token);
        using var cancel = new CancellationTokenSource();
        var cancelled = db.RunAsync(_ => Task.CompletedTask, cancel.Token);
        var closing = db.DisposeAsync().AsTask();
        try
        {
            Assert.False(closing.IsCompleted);
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
            await Assert.ThrowsAsync<ObjectDisposedException>(() => db.RunAsync(_ => Task.CompletedTask, timeout.Token));
            Assert.Throws<ObjectDisposedException>(() => db.Run(_ => 0));
            Assert.False(db.DisposeAsync().IsCompleted);
        }
        finally { release.TrySetResult(); }

        Assert.True(await owner);
        Assert.Equal(System.Data.ConnectionState.Open, await queued);
        await closing.WaitAsync(timeout.Token);
        Assert.Throws<ObjectDisposedException>(() => db.Run(_ => 0));
    }

    public void Dispose() => _root.Delete(recursive: true);
}
