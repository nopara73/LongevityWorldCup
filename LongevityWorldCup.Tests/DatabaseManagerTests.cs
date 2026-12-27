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

    public void Dispose() => _root.Delete(recursive: true);
}
