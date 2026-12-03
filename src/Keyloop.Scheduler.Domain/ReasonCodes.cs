namespace Keyloop.Scheduler.Domain;

// Contract §5.2 codes. The API responses and the outcome log both use these, so they're spelled here
// once. They're written out, not derived from the enum names, so a rename can't change the contract.
public static class ReasonCodes
{
    public static string ToCode(this BookingRuleCode code) => code switch
    {
        BookingRuleCode.CustomerNotFound => "CUSTOMER_NOT_FOUND",
        BookingRuleCode.VehicleNotFound => "VEHICLE_NOT_FOUND",
        BookingRuleCode.VehicleNotOwnedByCustomer => "VEHICLE_NOT_OWNED_BY_CUSTOMER",
        BookingRuleCode.ServiceTypeNotFound => "SERVICE_TYPE_NOT_FOUND",
        BookingRuleCode.DealershipNotFound => "DEALERSHIP_NOT_FOUND",
        BookingRuleCode.StartInPast => "START_IN_PAST",
        BookingRuleCode.StartTooFarAhead => "START_TOO_FAR_AHEAD",
        BookingRuleCode.OutsideOpeningHours => "OUTSIDE_OPENING_HOURS",
        _ => throw new ArgumentOutOfRangeException(nameof(code), code, message: null),
    };

    public static string ToCode(this AvailabilityReason reason) => reason switch
    {
        AvailabilityReason.NoBayAvailable => "NO_BAY_AVAILABLE",
        AvailabilityReason.NoQualifiedTechnicianAvailable => "NO_QUALIFIED_TECHNICIAN_AVAILABLE",
        AvailabilityReason.VehicleAlreadyBooked => "VEHICLE_ALREADY_BOOKED",
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, message: null),
    };
}
