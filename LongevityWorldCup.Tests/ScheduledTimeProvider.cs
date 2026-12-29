namespace LongevityWorldCup.Tests;

// Expose the first alarm so the test decides when its callback can run.
internal sealed class ScheduledTimeProvider(DateTimeOffset now) : TimeProvider
{
    private long _utcTicks = now.UtcTicks;
    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _utcTicks), TimeSpan.Zero);
    public void Advance(TimeSpan duration) => Interlocked.Add(ref _utcTicks, duration.Ticks);

    public TaskCompletionSource<(TimeSpan Delay, Action Wake)> Scheduled { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new Alarm(delay => Scheduled.TrySetResult((delay, () => callback(state))));
        timer.Change(dueTime, period);
        return timer;
    }

    private sealed class Alarm(Action<TimeSpan> schedule) : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime != Timeout.InfiniteTimeSpan) schedule(dueTime);
            return true;
        }

        public void Dispose() { }
        public ValueTask DisposeAsync() => default;
    }
}
