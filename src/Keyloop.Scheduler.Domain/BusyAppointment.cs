namespace Keyloop.Scheduler.Domain;

// A confirmed appointment that overlaps the requested interval (data-model §5, statement 8).
public sealed record BusyAppointment(Guid ServiceBayId, Guid TechnicianId, Guid VehicleId);
