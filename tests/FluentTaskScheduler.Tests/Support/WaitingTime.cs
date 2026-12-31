using System.Threading.Channels;
using Microsoft.Extensions.Time.Testing;

namespace FluentTaskScheduler.Tests.Support;

/// <summary>Time that only passes when a test says so, and that knows for how long somebody has begun to wait.</summary>
public sealed class WaitingTime : FakeTimeProvider
{
    private readonly Channel<TimeSpan> _begun = Channel.CreateUnbounded<TimeSpan>();

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        ITimer timer = base.CreateTimer(callback, state, dueTime, period);
        _begun.Writer.TryWrite(dueTime);
        return timer;
    }

    /// <summary>The next wait that somebody begins or has begun, other than one of <paramref name="exceptFor"/>. Fails the test if there is none.</summary>
    public async Task<TimeSpan> NextWaitAsync(TimeSpan exceptFor)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        TimeSpan wait;
        do wait = await _begun.Reader.ReadAsync(limit.Token); while (wait == exceptFor);
        return wait;
    }
}
