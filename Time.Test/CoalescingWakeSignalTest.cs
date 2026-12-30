using Time.Scheduling;

namespace Time.Test;

public sealed class CoalescingWakeSignalTest
{
    [Fact]
    public async Task Notifications_Coalesce_Until_A_Waiter_Takes_One()
    {
        var signal = new CoalescingWakeSignal();
        signal.Notify();
        signal.Notify();

        Assert.True(await signal.WaitAsync(TimeSpan.FromSeconds(1), TimeProvider.System, TestContext.Current.CancellationToken));
        Assert.False(await signal.WaitAsync(TimeSpan.Zero, TimeProvider.System, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_Notification_Wakes_An_Active_Wait_And_Caller_Cancellation_Propagates()
    {
        var signal = new CoalescingWakeSignal();
        var wait = signal.WaitAsync(TimeSpan.FromMinutes(1), TimeProvider.System, TestContext.Current.CancellationToken);
        signal.Notify();
        Assert.True(await wait);

        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            signal.WaitAsync(TimeSpan.FromMinutes(1), TimeProvider.System, cancellation.Token));
    }
}
