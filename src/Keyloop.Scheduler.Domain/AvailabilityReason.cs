namespace Keyloop.Scheduler.Domain;

// Declared in contract §5.2 catalogue order. The order of reported failures follows it.
public enum AvailabilityReason
{
    NoBayAvailable,
    NoQualifiedTechnicianAvailable,
    VehicleAlreadyBooked,
}
