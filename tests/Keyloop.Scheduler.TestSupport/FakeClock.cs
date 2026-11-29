namespace Keyloop.Scheduler.TestSupport;

/// <summary>
/// A <see cref="TimeProvider"/> whose time only moves when a test says so (ADR 0009 decision 4).
/// </summary>
public sealed class FakeClock : TimeProvider
{
    private long _utcTicks;
    private int _utcNowCalls;

    public FakeClock(DateTimeOffset now) => Set(now);

    /// <summary>How many times <see cref="GetUtcNow"/> was called, so a test can prove that a code path never read the clock.</summary>
    public int UtcNowCalls => Volatile.Read(ref _utcNowCalls);

    public void Set(DateTimeOffset now) => Interlocked.Exchange(ref _utcTicks, now.UtcTicks);

    public override DateTimeOffset GetUtcNow()
    {
        Interlocked.Increment(ref _utcNowCalls);
        return new DateTimeOffset(Interlocked.Read(ref _utcTicks), TimeSpan.Zero);
    }
}
