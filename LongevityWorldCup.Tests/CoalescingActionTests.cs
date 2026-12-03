using LongevityWorldCup.Website.Tools;
using Xunit;

namespace LongevityWorldCup.Tests;

public sealed class CoalescingActionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RequestsDuringARunGetOneMorePassEvenIfTheFirstRunFails(bool failFirst)
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var failure = new InvalidOperationException("First pass failed.");
        var calls = 0;
        var refresh = new CoalescingAction(() =>
        {
            if (Interlocked.Increment(ref calls) != 1) return;
            entered.Set();
            Assert.True(release.Wait(TimeSpan.FromSeconds(10)));
            if (failFirst) throw failure;
        });
        var worker = Task.Run(() => Record.Exception(refresh.Invoke));
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
            refresh.Invoke();
            refresh.Invoke();
            Assert.Equal(1, Volatile.Read(ref calls));
        }
        finally
        {
            release.Set();
        }

        Assert.Same(failFirst ? failure : null, await worker);
        Assert.Equal(2, calls);
        refresh.Invoke();
        Assert.Equal(3, calls);
    }
}
