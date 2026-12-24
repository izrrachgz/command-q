namespace Time.Scheduling;

/// <summary>Tracks bounded, jittered waits for one worker's consecutive empty polls.</summary>
public sealed class IdlePollBackoff
{
    private long _ceilingTicks;

    /// <summary>Advances the idle delay and samples its upper quarter to stagger polling workers.</summary>
    public TimeSpan NextDelay(TimeSpan interval, TimeSpan maximum)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximum, interval);

        long previous = Math.Clamp(_ceilingTicks, interval.Ticks, maximum.Ticks);
        _ceilingTicks = previous + Math.Min(previous, maximum.Ticks - previous);
        long minimumTicks = Math.Max(interval.Ticks, _ceilingTicks - _ceilingTicks / 4);
        return TimeSpan.FromTicks(minimumTicks + Random.Shared.NextInt64(_ceilingTicks - minimumTicks + 1));
    }

    /// <summary>Starts a new idle period after work or a wake notification.</summary>
    public void Reset() => _ceilingTicks = 0;
}
