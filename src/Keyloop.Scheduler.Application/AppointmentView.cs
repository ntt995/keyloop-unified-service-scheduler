namespace Keyloop.Scheduler.Application;

public sealed record ServiceTypeRef(Guid Id, string Code, string Name);

public sealed record ResourceRef(Guid Id, string Code);

/// <summary>An appointment as a caller sees it: exactly the fields of contract §3.2.</summary>
public sealed record AppointmentView(
    Guid Id,
    string Status,
    Guid CustomerId,
    Guid VehicleId,
    Guid DealershipId,
    ServiceTypeRef ServiceType,
    ResourceRef ServiceBay,
    ResourceRef Technician,
    DateTime StartAtUtc,
    DateTime EndAtUtc);
