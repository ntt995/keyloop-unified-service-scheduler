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

    // T3-19. No single input can fail all seven rules: ownership needs both records to exist, and
    // opening hours need a known service type and dealership. Three inputs cover the whole order.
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

    [Theory]
    // Contract §2.2 sets no upper limit on startAt, so these starts can reach this rule. Each one
    // ends after the last instant a DateTime can hold.
    [InlineData("9999-12-31T23:00:00Z", 60)]
    [InlineData("9999-12-31T22:00:00Z", 120)]
    [InlineData("9999-12-31T09:00:00-14:00", 120)]
    public void Evaluate__EndBeyondTheLastRepresentableTime__ReportsOutsideOpeningHours(
        string startAt, int minutes)
    {
        var inputs = Valid(startAt) with { DurationMinutes = minutes };

        AssertRules(inputs, Now, OutsideOpeningHours);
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
