using System.Globalization;
using Keyloop.Scheduler.Application;

namespace Keyloop.Scheduler.Api.Endpoints;

internal sealed record ServiceTypeResponse(string Id, string Code, string Name);

internal sealed record ResourceResponse(string Id, string Code);

/// <summary>The appointment of contract §3.2: lower-case IDs, and UTC times in whole seconds (§1).</summary>
internal sealed record AppointmentResponse(
    string Id,
    string Status,
    string CustomerId,
    string VehicleId,
    string DealershipId,
    ServiceTypeResponse ServiceType,
    ResourceResponse ServiceBay,
    ResourceResponse Technician,
    string StartAt,
    string EndAt)
{
    public static AppointmentResponse From(AppointmentView appointment) => new(
        Text(appointment.Id),
        appointment.Status,
        Text(appointment.CustomerId),
        Text(appointment.VehicleId),
        Text(appointment.DealershipId),
        new ServiceTypeResponse(
            Text(appointment.ServiceType.Id), appointment.ServiceType.Code, appointment.ServiceType.Name),
        Resource(appointment.ServiceBay),
        Resource(appointment.Technician),
        Text(appointment.StartAtUtc),
        Text(appointment.EndAtUtc));

    private static ResourceResponse Resource(ResourceRef resource) => new(Text(resource.Id), resource.Code);

    private static string Text(Guid id) => id.ToString("D");

    private static string Text(DateTime utc) =>
        utc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
