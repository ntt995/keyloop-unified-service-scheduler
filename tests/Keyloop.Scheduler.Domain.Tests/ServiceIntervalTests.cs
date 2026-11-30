using Xunit;
using static Keyloop.Scheduler.Domain.Tests.TestTimes;

namespace Keyloop.Scheduler.Domain.Tests;

[Trait("Category", "Unit")]
public class ServiceIntervalTests
{
    [Fact]
    // T3-01
    public void From__UtcStartAnd60Minutes__ReturnsOneHourUtcInterval()
    {
        var interval = ServiceInterval.From(At("2027-01-11T09:00:00Z"), 60);

        Assert.Equal(Utc("2027-01-11T09:00:00Z"), interval.StartUtc);
        Assert.Equal(Utc("2027-01-11T10:00:00Z"), interval.EndUtc);
        Assert.Equal(DateTimeKind.Utc, interval.StartUtc.Kind);
        Assert.Equal(DateTimeKind.Utc, interval.EndUtc.Kind);
    }

    [Fact]
    // T3-02
    public void From__StartWithOffset__ConvertsToUtc()
    {
        var interval = ServiceInterval.From(At("2026-06-01T09:00:00+01:00"), 60);

        Assert.Equal(Utc("2026-06-01T08:00:00Z"), interval.StartUtc);
        Assert.Equal(Utc("2026-06-01T09:00:00Z"), interval.EndUtc);
        Assert.Equal(DateTimeKind.Utc, interval.StartUtc.Kind);
        Assert.Equal(DateTimeKind.Utc, interval.EndUtc.Kind);
    }

    [Theory]
    // T3-03
    [InlineData("09:00", "10:00", "10:00", "11:00", false)]
    [InlineData("09:00", "10:00", "09:30", "10:30", true)]
    [InlineData("09:00", "11:00", "10:00", "10:30", true)]
    [InlineData("09:00", "10:00", "09:00", "10:00", true)]
    public void Overlaps__HalfOpenIntervals__IsTrueOnlyWhenTheyShareTime(
        string firstStart, string firstEnd, string secondStart, string secondEnd, bool expected)
    {
        var first = Interval(firstStart, firstEnd);
        var second = Interval(secondStart, secondEnd);

        Assert.Equal(expected, first.Overlaps(second));
        Assert.Equal(expected, second.Overlaps(first));
    }

    private static ServiceInterval Interval(string start, string end) =>
        new(Utc($"2027-01-11T{start}:00Z"), Utc($"2027-01-11T{end}:00Z"));
}
