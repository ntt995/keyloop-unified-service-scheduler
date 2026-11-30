namespace Keyloop.Scheduler.Application;

public sealed record ServiceTypeFacts(Guid Id, string Code, string Name, int DurationMinutes);

public sealed record DealershipFacts(Guid Id, string TimeZoneId);

/// <summary>
/// The reference data a new booking is judged on (data-model §5 statement 2), without opening
/// hours. A <c>null</c> record means the ID is unknown.
/// </summary>
public sealed record BookingReferenceData(
    bool CustomerExists,
    bool VehicleExists,
    bool VehicleOwnedByCustomer,
    ServiceTypeFacts? ServiceType,
    DealershipFacts? Dealership);
