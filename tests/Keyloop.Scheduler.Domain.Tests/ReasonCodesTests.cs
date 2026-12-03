using Xunit;

namespace Keyloop.Scheduler.Domain.Tests;

// The strings of contract §5.2. Renaming one is a breaking change.
[Trait("Category", "Unit")]
public class ReasonCodesTests
{
    [Theory]
    // T3-28
    [InlineData(BookingRuleCode.CustomerNotFound, "CUSTOMER_NOT_FOUND")]
    [InlineData(BookingRuleCode.VehicleNotFound, "VEHICLE_NOT_FOUND")]
    [InlineData(BookingRuleCode.VehicleNotOwnedByCustomer, "VEHICLE_NOT_OWNED_BY_CUSTOMER")]
    [InlineData(BookingRuleCode.ServiceTypeNotFound, "SERVICE_TYPE_NOT_FOUND")]
    [InlineData(BookingRuleCode.DealershipNotFound, "DEALERSHIP_NOT_FOUND")]
    [InlineData(BookingRuleCode.StartInPast, "START_IN_PAST")]
    [InlineData(BookingRuleCode.StartTooFarAhead, "START_TOO_FAR_AHEAD")]
    [InlineData(BookingRuleCode.OutsideOpeningHours, "OUTSIDE_OPENING_HOURS")]
    public void ToCode__BookingRuleCode__ReturnsTheContractCode(BookingRuleCode code, string expected)
    {
        Assert.Equal(expected, code.ToCode());
    }

    [Theory]
    // T3-28
    [InlineData(AvailabilityReason.NoBayAvailable, "NO_BAY_AVAILABLE")]
    [InlineData(AvailabilityReason.NoQualifiedTechnicianAvailable, "NO_QUALIFIED_TECHNICIAN_AVAILABLE")]
    [InlineData(AvailabilityReason.VehicleAlreadyBooked, "VEHICLE_ALREADY_BOOKED")]
    public void ToCode__AvailabilityReason__ReturnsTheContractCode(AvailabilityReason reason, string expected)
    {
        Assert.Equal(expected, reason.ToCode());
    }
}
