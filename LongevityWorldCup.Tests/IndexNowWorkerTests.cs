using LongevityWorldCup.Website.Business.IndexNow;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class IndexNowWorkerTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SlowStartupWaitsForListeningAndShutdownCancelsThatWait(bool stopBeforeListening)
    {
        using var lifetime = new StartupLifetime();
        var clock = new ScheduledTimeProvider(DateTimeOffset.UtcNow);
        var services = new ScanObserver();
        var environment = new IndexNowTests.TestEnvironment("") { EnvironmentName = Environments.Production };
        using var worker = new IndexNowWorker(services, environment, lifetime,
            Options.Create(new IndexNowOptions { Enabled = true }), NullLogger<IndexNowWorker>.Instance, clock);

        var timeout = TimeSpan.FromSeconds(10);
        await worker.StartAsync(default);
        try
        {
            var alarm = await clock.Scheduled.Task.WaitAsync(timeout);
            Assert.Equal(TimeSpan.FromSeconds(30), alarm.Delay);
            Assert.False(services.Requested.Task.IsCompleted);

            // The grace period has elapsed, but the host still cannot serve the key.
            clock.Advance(alarm.Delay);
            alarm.Wake();
            await lifetime.Waiting.Task.WaitAsync(timeout);
            Assert.False(services.Requested.Task.IsCompleted);

            if (!stopBeforeListening)
            {
                lifetime.Start();
                await services.Requested.Task.WaitAsync(timeout);
            }
        }
        finally
        {
            await worker.StopAsync(default).WaitAsync(timeout);
        }
        Assert.True(worker.ExecuteTask!.IsCompletedSuccessfully);
        Assert.Equal(!stopBeforeListening, services.Requested.Task.IsCompleted);
    }

    private sealed class ScanObserver : IServiceProvider
    {
        public TaskCompletionSource Requested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public object? GetService(Type serviceType)
        {
            if (serviceType == typeof(IndexNowContentSnapshot)) Requested.TrySetResult();
            return null;
        }
    }

    private sealed class StartupLifetime : IHostApplicationLifetime, IDisposable
    {
        private readonly CancellationTokenSource _started = new();
        public TaskCompletionSource Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken ApplicationStarted
        {
            get
            {
                Waiting.TrySetResult();
                return _started.Token;
            }
        }

        public CancellationToken ApplicationStopping => default;
        public CancellationToken ApplicationStopped => default;
        public void Start() => _started.Cancel();
        public void StopApplication() { }
        public void Dispose() => _started.Dispose();
    }
}
