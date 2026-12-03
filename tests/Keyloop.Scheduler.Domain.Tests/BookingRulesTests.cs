using Xunit;
using static Keyloop.Scheduler.Domain.BookingRuleCode;
using static Keyloop.Scheduler.Domain.Tests.TestTimes;

namespace Keyloop.Scheduler.Domain.Tests;

// Stage 3 of contract §2.3: every rule that fails and can be checked, in catalogue order.
[Trait("Category", "Unit")]
public class BookingRulesTests
{
    private static readonly DateTimeOffset Now = At("2027-01-11T06:00:00Z");
    private static readonly TimeZoneInfo London = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    [Fact]
    // T3-13
    public void Evaluate__StartEqualsNow__IsAccepted()
    {
        AssertRules(Valid("2027-01-11T09:00:00Z"), At("2027-01-11T09:00:00Z"));
    }

    [Fact]
    // T3-13
    public void Evaluate__StartOneMinuteBeforeNow__ReportsStartInPast()
    {
        AssertRules(Valid("2027-01-11T09:00:00Z"), At("2027-01-11T09:01:00Z"), StartInPast);
    }

    [Fact]
    // T3-13. The clock has seconds; the start, a whole minute, is 30 seconds behind it.
    public void Evaluate__NowIsSecondsAfterStart__ReportsStartInPast()
    {
        var inputs = Valid("2027-01-11T09:00:00Z");

        AssertRules(inputs, At("2027-01-11T09:00:30Z"), StartInPast);
    }

    [Fact]
    // Requirements A-12: a start exactly 6 months after now is accepted.
    public void Evaluate__StartExactlySixMonthsAhead__IsAccepted()
    {
        AssertRules(Valid("2027-01-11T09:00:00Z"), At("2026-07-11T09:00:00Z"));
    }

    [Fact]
    // Requirements A-12
    public void Evaluate__StartOneMinuteMoreThanSixMonthsAhead__ReportsStartTooFarAhead()
    {
        AssertRules(Valid("2027-01-11T09:01:00Z"), At("2026-07-11T09:00:00Z"), StartTooFarAhead);
    }

    [Fact]
    // Requirements A-12. The clock has seconds; the start is one second past the limit.
    public void Evaluate__StartOneSecondMoreThanSixMonthsAhead__ReportsStartTooFarAhead()
    {
        AssertRules(Valid("2027-01-11T09:00:00Z"), At("2026-07-11T08:59:59Z"), StartTooFarAhead);
    }

    [Theory]
    // Requirements A-12: when the month 6 months on is shorter, the limit is its last day. 2027 is
    // not a leap year and 2028 is. Both limit days are given an opening-hours window, so only the
    // horizon decides.
    [InlineData("2026-08-31T09:00:00Z", "2027-02-28T09:00:00Z", 7, true)]
    [InlineData("2026-08-31T09:00:00Z", "2027-03-01T09:00:00Z", 1, false)]
    [InlineData("2027-08-31T09:00:00Z", "2028-02-29T09:00:00Z", 2, true)]
    [InlineData("2027-08-31T09:00:00Z", "2028-03-01T09:00:00Z", 3, false)]
    public void Evaluate__SixMonthsFromAMonthEnd__EndsOnTheLastDayOfTheShorterMonth(
        string now, string startAt, int isoDayOfWeek, bool accepted)
    {
        var inputs = Valid(startAt) with
        {
            DayWindow = new OpeningHours(isoDayOfWeek, new TimeOnly(8, 0), new TimeOnly(18, 0)),
        };

        AssertRules(inputs, At(now), accepted ? [] : [StartTooFarAhead]);
    }

    [Fact]
    // Requirements A-12: the months are counted in UTC, not in the clock's offset. 2026-08-30T23:30-01:00
    // is 2026-08-31T00:30Z, so the limit is 2027-02-28T00:30Z. Counted at -01:00 it would be
    // 2027-02-28T23:30-01:00, a day later, and this start would pass. 00:00 is also outside opening hours.
    public void Evaluate__ClockWithAnOffset__CountsTheMonthsInUtc()
    {
        var inputs = Valid("2027-03-01T00:00:00Z");

        AssertRules(inputs, At("2026-08-30T23:30:00-01:00"), StartTooFarAhead, OutsideOpeningHours);
    }

    [Fact]
    // T3-15
    public void Evaluate__EverythingValid__ReturnsNoRules()
    {
        AssertRules(Valid("2027-01-11T09:00:00Z"), Now);
    }

    [Fact]
    // T3-16. 05:00 is before opening, so guessing a duration would add OutsideOpeningHours.
    public void Evaluate__UnknownServiceTypeAndStartInPast__SkipsOpeningHours()
    {
        var inputs = Valid("2027-01-11T05:00:00Z") with { DurationMinutes = null };

        AssertRules(inputs, Now, ServiceTypeNotFound, StartInPast);
    }

    [Fact]
    // T3-17
    public void Evaluate__UnknownCustomer__DoesNotCheckOwnership()
    {
        var inputs = Valid("2027-01-11T09:00:00Z") with
        {
            CustomerExists = false,
            VehicleOwnedByCustomer = false,
        };

        AssertRules(inputs, Now, CustomerNotFound);
    }

    [Fact]
    // T3-17
    public void Evaluate__UnknownVehicle__DoesNotCheckOwnership()
    {
        var inputs = Valid("2027-01-11T09:00:00Z") with
        {
            VehicleExists = false,
            VehicleOwnedByCustomer = false,
        };

        AssertRules(inputs, Now, VehicleNotFound);
    }

    [Fact]
    // T3-17
    public void Evaluate__VehicleOfAnotherCustomer__ReportsNotOwned()
    {
        var inputs = Valid("2027-01-11T09:00:00Z") with { VehicleOwnedByCustomer = false };

        AssertRules(inputs, Now, VehicleNotOwnedByCustomer);
    }

    [Fact]
    // T3-18. An unknown dealership has no zone and no opening-hours row.
    public void Evaluate__UnknownDealershipOutsideHours__SkipsOpeningHours()
    {
        var inputs = Valid("2027-01-11T07:00:00Z") with { DealershipZone = null, DayWindow = null };

        AssertRules(inputs, Now, DealershipNotFound);
    }

    [Fact]
    // A known dealership with no opening-hours row for that day is closed. 2027-01-17 is a Sunday.
    public void Evaluate__ClosedDay__ReportsOutsideOpeningHours()
    {
        var inputs = Valid("2027-01-17T10:00:00Z") with { DayWindow = null };

        AssertRules(inputs, Now, OutsideOpeningHours);
    }

    // T3-19. No single input can fail all eight rules: ownership needs both records to exist, opening
    // hours need a known service type and dealership, and a start can't be both past and too far ahead.
    // Four inputs cover the whole order.
    [Fact]
    public void Evaluate__EveryReferenceMissingAndStartInPast__ListsThemInCatalogueOrder()
    {
        var inputs = new BookingRuleInputs(
            CustomerExists: false,
            VehicleExists: false,
            VehicleOwnedByCustomer: false,
            DurationMinutes: null,
            DealershipZone: null,
            DayWindow: null,
            StartAt: At("2027-01-11T05:00:00Z"));

        AssertRules(
            inputs, Now,
            CustomerNotFound, VehicleNotFound, ServiceTypeNotFound, DealershipNotFound, StartInPast);
    }

    [Fact]
    // T3-19
    public void Evaluate__NotOwnedAndUnknownServiceAndDealership__ListsThemInCatalogueOrder()
    {
        var inputs = Valid("2027-01-11T05:00:00Z") with
        {
            VehicleOwnedByCustomer = false,
            DurationMinutes = null,
            DealershipZone = null,
            DayWindow = null,
        };

        AssertRules(inputs, Now, VehicleNotOwnedByCustomer, ServiceTypeNotFound, DealershipNotFound, StartInPast);
    }

    [Fact]
    // T3-19
    public void Evaluate__NotOwnedInPastAndOutsideHours__ListsThemInCatalogueOrder()
    {
        var inputs = Valid("2027-01-11T05:00:00Z") with { VehicleOwnedByCustomer = false };

        AssertRules(inputs, Now, VehicleNotOwnedByCustomer, StartInPast, OutsideOpeningHours);
    }

    [Fact]
    // T3-19, requirements A-12. 2027-07-12 is a Monday, more than 6 months after Now; 05:00 is before opening.
    public void Evaluate__NotOwnedTooFarAheadAndOutsideHours__ListsThemInCatalogueOrder()
    {
        var inputs = Valid("2027-07-12T05:00:00Z") with { VehicleOwnedByCustomer = false };

        AssertRules(inputs, Now, VehicleNotOwnedByCustomer, StartTooFarAhead, OutsideOpeningHours);
    }

    [Theory]
    // Stage 3 lists every rule that can be checked, so a start beyond the 6-month horizon still
    // reaches the opening-hours rule. Each of these ends after the last instant a DateTime can hold.
    [InlineData("9999-12-31T23:00:00Z", 60)]
    [InlineData("9999-12-31T22:00:00Z", 120)]
    [InlineData("9999-12-31T09:00:00-14:00", 120)]
    public void Evaluate__EndBeyondTheLastRepresentableTime__ReportsOutsideOpeningHours(
        string startAt, int minutes)
    {
        var inputs = Valid(startAt) with { DurationMinutes = minutes };

        AssertRules(inputs, Now, StartTooFarAhead, OutsideOpeningHours);
    }

    // A 60-minute service at a London dealership on a Monday that opens 08:00-18:00.
    private static BookingRuleInputs Valid(string startAt) => new(
        CustomerExists: true,
        VehicleExists: true,
        VehicleOwnedByCustomer: true,
        DurationMinutes: 60,
        DealershipZone: London,
        DayWindow: new OpeningHours(1, new TimeOnly(8, 0), new TimeOnly(18, 0)),
        StartAt: At(startAt));

    private static void AssertRules(BookingRuleInputs inputs, DateTimeOffset now, params BookingRuleCode[] expected)
    {
        Assert.Equal(expected, BookingRules.Evaluate(inputs, now).ToArray());
    }
}
