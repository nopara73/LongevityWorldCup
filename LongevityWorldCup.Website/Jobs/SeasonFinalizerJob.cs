using LongevityWorldCup.Website.Business;
using Quartz;

namespace LongevityWorldCup.Website.Jobs;

[DisallowConcurrentExecution]
public sealed class SeasonFinalizerJob : IJob
{
    private readonly SeasonFinalizerService _seasonFinalizer;
    private readonly BadgeDataService _badges;
    private readonly TimeProvider _clock;

    public SeasonFinalizerJob(SeasonFinalizerService seasonFinalizer, BadgeDataService badges, TimeProvider? clock = null)
    {
        _seasonFinalizer = seasonFinalizer ?? throw new ArgumentNullException(nameof(seasonFinalizer));
        _badges = badges ?? throw new ArgumentNullException(nameof(badges));
        _clock = clock ?? TimeProvider.System;
    }

    public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var season = _seasonFinalizer.TryFinalizeActiveSeason(_clock.GetUtcNow().UtcDateTime);
        if (season.IsDue)
            _badges.RefreshMissingSeasonAwards(season.SeasonId);
        return ValueTask.CompletedTask;
    }
}
