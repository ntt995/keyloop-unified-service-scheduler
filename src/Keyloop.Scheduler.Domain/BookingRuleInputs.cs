namespace Keyloop.Scheduler.Domain;

// A null duration means the service type is unknown; a null zone means the dealership is unknown.
public sealed record BookingRuleInputs(
    bool CustomerExists,
    bool VehicleExists,
    bool VehicleOwnedByCustomer,
    int? DurationMinutes,
    TimeZoneInfo? DealershipZone,
    OpeningHours? DayWindow,
    DateTimeOffset StartAt);
