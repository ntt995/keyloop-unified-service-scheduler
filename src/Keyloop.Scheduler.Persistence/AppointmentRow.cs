using Keyloop.Scheduler.Application;

namespace Keyloop.Scheduler.Persistence;

/// <summary>One row of <c>Sql.GetById</c> or <c>Sql.FindByKey</c>, as Dapper fills it.</summary>
internal sealed class AppointmentRow
{
    public Guid Id { get; init; }

    public string Status { get; init; } = string.Empty;

    public Guid CustomerId { get; init; }

    public Guid VehicleId { get; init; }

    public Guid DealershipId { get; init; }

    public Guid ServiceTypeId { get; init; }

    public string ServiceTypeCode { get; init; } = string.Empty;

    public string ServiceTypeName { get; init; } = string.Empty;

    public Guid ServiceBayId { get; init; }

    public string ServiceBayCode { get; init; } = string.Empty;

    public Guid TechnicianId { get; init; }

    public string TechnicianCode { get; init; } = string.Empty;

    public DateTime StartAtUtc { get; init; }

    public DateTime EndAtUtc { get; init; }

    public byte[] Fingerprint { get; init; } = [];

    public AppointmentView ToView() => new(
        Id,
        Status,
        CustomerId,
        VehicleId,
        DealershipId,
        new ServiceTypeRef(ServiceTypeId, ServiceTypeCode, ServiceTypeName),
        new ResourceRef(ServiceBayId, ServiceBayCode),
        new ResourceRef(TechnicianId, TechnicianCode),
        StartAtUtc,
        EndAtUtc);
}
