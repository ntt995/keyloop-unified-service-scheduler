using Keyloop.Scheduler.Domain;

namespace Keyloop.Scheduler.Application;

/// <param name="NewAppointmentId">From <c>Guid.CreateVersion7()</c> in Application (data-model §1).</param>
public sealed record BookingTransactionRequest(
    CreateAppointmentCommand Command,
    ServiceTypeFacts ServiceType,
    ServiceInterval Interval,
    byte[] Fingerprint,
    BookingResources Resources,
    Guid NewAppointmentId);
