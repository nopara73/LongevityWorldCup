using Microsoft.Extensions.Options;

namespace LongevityWorldCup.Website.Business.IndexNow;

public sealed class IndexNowWorker(
    IServiceProvider services,
    IHostEnvironment environment,
    IHostApplicationLifetime lifetime,
    IOptions<IndexNowOptions> options,
    ILogger<IndexNowWorker> logger,
    TimeProvider? clock = null) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!IndexNowOptions.CanSubmit(environment, options.Value)) return;

        // Startup must finish publishing athlete, badge and event snapshots and listening for
        // key verification before the first submission. No outbound calls run on requests.
        var time = clock ?? TimeProvider.System;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), time, stoppingToken);
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using (lifetime.ApplicationStarted.Register(() => started.TrySetResult()))
                await started.Task.WaitAsync(stoppingToken);

            using var timer = new PeriodicTimer(IndexNowOptions.ScanInterval, time);
            do
            {
                try
                {
                    var source = services.GetRequiredService<IndexNowContentSnapshot>();
                    var submitter = services.GetRequiredService<IndexNowSubmitter>();
                    var content = source.Build(stoppingToken);
                    var now = time.GetUtcNow();
                    submitter.Reconcile(content, now);
                    await submitter.SubmitNextBatchAsync(now, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    logger.LogError(ex, "IndexNow scan/submission failed; retaining the previous ledger for the next scan.");
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
