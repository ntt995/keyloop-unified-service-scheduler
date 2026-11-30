using Xunit;
using static Keyloop.Scheduler.Domain.Tests.TestTimes;

namespace Keyloop.Scheduler.Domain.Tests;

// D1 is in Europe/London and opens 08:00-18:00. On 2027-01-11, a Monday, London is on GMT,
// so local time equals UTC.
[Trait("Category", "Unit")]
public class OpeningHoursRuleTests
{
    private const int OilChange = 60;
    private const int BrakeService = 120;

    private static readonly TimeZoneInfo London = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");
    private static readonly OpeningHours Monday = new(1, new TimeOnly(8, 0), new TimeOnly(18, 0));

    [Fact]
    // T3-04
    public void IsWithin__StartsAtOpening__IsTrue()
    {
        Assert.True(IsWithin("2027-01-11T08:00:00Z", OilChange, Monday));
    }

    [Fact]
    // T3-05
    public void IsWithin__EndsExactlyAtClosing__IsTrue()
    {
        Assert.True(IsWithin("2027-01-11T16:00:00Z", BrakeService, Monday));
    }

    [Theory]
    // T3-06
    [InlineData("2027-01-11T17:01:00Z", OilChange)]
    [InlineData("2027-01-11T17:00:00Z", BrakeService)]
    public void IsWithin__EndsAfterClosing__IsFalse(string startAt, int minutes)
    {
        Assert.False(IsWithin(startAt, minutes, Monday));
    }

    [Fact]
    // T3-07
    public void IsWithin__StartsBeforeOpening__IsFalse()
    {
        Assert.False(IsWithin("2027-01-11T07:59:00Z", OilChange, Monday));
    }

    [Fact]
    // T3-08
    public void IsWithin__ClosedDay__IsFalse()
    {
        Assert.False(IsWithin("2027-01-10T10:00:00Z", OilChange, dayWindow: null));
    }

    [Fact]
    // data-model §9. 2027-01-12 is a Tuesday, so Monday's window is the caller's mistake. It must not
    // be judged, or reported to the user as outside opening hours.
    public void IsWithin__WindowForAnotherDay__Throws()
    {
        var error = Assert.Throws<ArgumentException>(
            () => IsWithin("2027-01-12T10:00:00Z", OilChange, Monday));

        Assert.Equal("dayWindow", error.ParamName);
    }

    [Fact]
    // T3-09. Both local clock readings are inside the window, so only the date check can reject this.
    public void IsWithin__CrossesLocalMidnight__IsFalse()
    {
        var lateWindow = new OpeningHours(1, new TimeOnly(0, 0), new TimeOnly(23, 59));

        Assert.False(IsWithin("2027-01-11T23:30:00Z", OilChange, lateWindow));
    }

    [Theory]
    // T3-10
    [InlineData("2026-03-29T08:00:00Z", true)] // 09:00 BST, the day the clocks go forward
    [InlineData("2026-03-30T07:00:00Z", true)] // 08:00 BST
    [InlineData("2026-03-30T06:59:00Z", false)] // 07:59 BST
    [InlineData("2026-03-28T08:00:00Z", true)] // 08:00 GMT, the day before
    public void IsWithin__AroundSpringDstChange__JudgesTheLocalClock(string startAt, bool expected)
    {
        Assert.Equal(expected, IsWithinEveryDay(startAt, OilChange, new TimeOnly(8, 0), new TimeOnly(18, 0)));
    }

    [Fact]
    // T3-11
    public void From__AcrossAutumnDstChange__KeepsTheRealDuration()
    {
        // 01:30 BST plus two real hours is 02:30 GMT: three hours later on the wall clock.
        var interval = ServiceInterval.From(At("2026-10-25T00:30:00Z"), BrakeService);

        Assert.Equal(Utc("2026-10-25T02:30:00Z"), interval.EndUtc);
    }

    [Theory]
    // T3-11
    [InlineData("2026-10-25T00:30:00Z", BrakeService, "00:00", "23:00", true)] // 01:30 BST to 02:30 GMT
    [InlineData("2026-10-24T07:00:00Z", OilChange, "08:00", "18:00", true)] // 08:00 BST, the day before
    [InlineData("2026-10-26T07:00:00Z", OilChange, "08:00", "18:00", false)] // 07:00 GMT, the day after
    public void IsWithin__AroundAutumnDstChange__JudgesTheLocalClock(
        string startAt, int minutes, string opensAt, string closesAt, bool expected)
    {
        var opens = TimeOnly.ParseExact(opensAt, "HH:mm", null);
        var closes = TimeOnly.ParseExact(closesAt, "HH:mm", null);

        Assert.Equal(expected, IsWithinEveryDay(startAt, minutes, opens, closes));
    }

    [Theory]
    // T3-12
    [InlineData("2027-01-10T12:00:00Z", 7)]
    [InlineData("2027-01-11T12:00:00Z", 1)]
    [InlineData("2026-03-28T23:30:00Z", 6)] // Saturday 23:30 GMT
    [InlineData("2026-06-06T23:30:00Z", 7)] // Sunday 00:30 BST
    public void LocalIsoDayOfWeek__UtcInstant__ReturnsTheLocalIsoDay(string startUtc, int expected)
    {
        Assert.Equal(expected, OpeningHoursRule.LocalIsoDayOfWeek(Utc(startUtc), London));
    }

    private static bool IsWithin(string startAt, int minutes, OpeningHours? dayWindow) =>
        OpeningHoursRule.IsWithin(ServiceInterval.From(At(startAt), minutes), London, dayWindow);

    // A synthetic seven-day window, because the seed is closed on Sundays, when UK clocks change.
    private static bool IsWithinEveryDay(string startAt, int minutes, TimeOnly opensAt, TimeOnly closesAt)
    {
        var day = OpeningHoursRule.LocalIsoDayOfWeek(Utc(startAt), London);

        return IsWithin(startAt, minutes, new OpeningHours(day, opensAt, closesAt));
    }
}
