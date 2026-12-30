using System.Threading.Channels;

namespace Time.Scheduling;

/// <summary>Coalesces wake-ups for a single waiting worker.</summary>
public sealed class CoalescingWakeSignal
{
    private readonly Channel<bool> notifications = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        SingleReader = true,
        FullMode = BoundedChannelFullMode.DropWrite
    });

    public void Notify() => notifications.Writer.TryWrite(true);

    /// <summary>Returns true for a notification and false when the maximum delay elapses.</summary>
    public async Task<bool> WaitAsync(TimeSpan maximumDelay, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(maximumDelay, timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, cancellationToken);
        try
        {
            await notifications.Reader.ReadAsync(linked.Token);
            return true;
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }
}
