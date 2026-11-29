using Xunit;

namespace Keyloop.Scheduler.TestSupport;

// T4 onwards relies on these behaviours, so they are pinned here, where the double lives.
[Trait("Category", "Unit")]
public class FakeClockTests
{
    private static readonly DateTimeOffset Baseline = new(2027, 1, 11, 6, 0, 0, TimeSpan.Zero);

    [Fact]
    public void GetUtcNow__AfterConstructionAndSet__ReturnsTheLastValueInUtc()
    {
        var clock = new FakeClock(Baseline);
        Assert.Equal(Baseline, clock.GetUtcNow());

        clock.Set(new DateTimeOffset(2027, 1, 11, 10, 30, 0, TimeSpan.FromHours(1)));

        var now = clock.GetUtcNow();
        Assert.Equal(new DateTimeOffset(2027, 1, 11, 9, 30, 0, TimeSpan.Zero), now);
        Assert.Equal(TimeSpan.Zero, now.Offset);
    }

    [Fact]
    public void UtcNowCalls__GetUtcNowCalledTwice__CountsBothAndNothingElse()
    {
        var clock = new FakeClock(Baseline);
        clock.Set(Baseline.AddHours(1));
        Assert.Equal(0, clock.UtcNowCalls);

        clock.GetUtcNow();
        clock.GetUtcNow();

        Assert.Equal(2, clock.UtcNowCalls);
    }
}
