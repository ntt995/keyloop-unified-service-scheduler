namespace Keyloop.Scheduler.Application;

/// <param name="IdempotencyKey">Already normalised to a lowercase hyphenated UUID by the Api parser.</param>
public sealed record CreateAppointmentCommand(
    string IdempotencyKey,
    Guid CustomerId,
    Guid VehicleId,
    Guid ServiceTypeId,
    Guid DealershipId,
    DateTimeOffset StartAt);
