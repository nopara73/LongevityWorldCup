using LongevityWorldCup.Website.Business;
using Quartz;

namespace LongevityWorldCup.Website.Jobs;

[DisallowConcurrentExecution]
public abstract class PlacementSnapshotJob(ILogger logger, AthleteDataService athletes, PlacementPeriod period) : IJob
{
    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        var count = await athletes.RecordPlacementsAsync(period, cancellationToken);
        logger.LogInformation("{Period} placements stored for {Count} athletes", period, count);
    }
}

public sealed class DailyJob(ILogger<DailyJob> logger, AthleteDataService athletes)
    : PlacementSnapshotJob(logger, athletes, PlacementPeriod.Daily) { }

public sealed class WeeklyJob(ILogger<WeeklyJob> logger, AthleteDataService athletes)
    : PlacementSnapshotJob(logger, athletes, PlacementPeriod.Weekly) { }

public sealed class MonthlyJob(ILogger<MonthlyJob> logger, AthleteDataService athletes)
    : PlacementSnapshotJob(logger, athletes, PlacementPeriod.Monthly) { }

public sealed class YearlyJob(ILogger<YearlyJob> logger, AthleteDataService athletes)
    : PlacementSnapshotJob(logger, athletes, PlacementPeriod.Yearly) { }
