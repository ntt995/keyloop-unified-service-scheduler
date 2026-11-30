namespace Keyloop.Scheduler.Api.Parsing;

/// <summary>The request body of contract §2.2. The parser fills it after validation.</summary>
internal sealed record CreateAppointmentRequest(
    Guid CustomerId, Guid VehicleId, Guid ServiceTypeId, Guid DealershipId, DateTimeOffset StartAt);
