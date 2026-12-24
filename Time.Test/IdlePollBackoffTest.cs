using Time.Scheduling;

namespace Time.Test;

public sealed class IdlePollBackoffTest
{
    [Fact]
    public void Empty_Polls_Grow_To_The_Cap_And_Reset_To_The_First_Window()
    {
        var backoff = new IdlePollBackoff();
        TimeSpan interval = TimeSpan.FromSeconds(2);
        TimeSpan maximum = TimeSpan.FromSeconds(12);

        Assert.InRange(backoff.NextDelay(interval, maximum), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(4));
        Assert.InRange(backoff.NextDelay(interval, maximum), TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(8));
        Assert.InRange(backoff.NextDelay(interval, maximum), TimeSpan.FromSeconds(9), maximum);
        Assert.InRange(backoff.NextDelay(interval, maximum), TimeSpan.FromSeconds(9), maximum);

        backoff.Reset();
        Assert.InRange(backoff.NextDelay(interval, maximum), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(4));
        Assert.Equal(interval, backoff.NextDelay(interval, interval));
    }
}
