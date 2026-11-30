// =================================================================================================
// T4-INTEGRATION: PLACEHOLDER. Everything in this file is owned by ticket T4 (persistence).
//
// T5 was built in parallel with T4, so these are T4's port interfaces and DTOs, declared here only
// so T5 can compile and be tested with fake ports. They're transcribed from code-layout §3.2.
//
// When T4 is merged: DELETE THIS FILE and keep T4's declarations. If T4 declares them in this
// namespace, the duplicate names stop the build. In another namespace they wouldn't, so follow the
// integration checklist in docs/plan/T5-application.md.
// =================================================================================================

using Keyloop.Scheduler.Domain;

namespace Keyloop.Scheduler.Application;

public sealed record CreateAppointmentCommand(
    string IdempotencyKey,
    Guid CustomerId,
    Guid VehicleId,
    Guid ServiceTypeId,
    Guid DealershipId,
    DateTimeOffset StartAt);

public sealed record ServiceTypeRef(Guid Id, string Code, string Name);

public sealed record ResourceRef(Guid Id, string Code);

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

public sealed record StoredBooking(AppointmentView Appointment, byte[] Fingerprint);

public sealed record ServiceTypeFacts(Guid Id, string Code, string Name, int DurationMinutes);

public sealed record DealershipFacts(Guid Id, string TimeZoneId);

public sealed record BookingReferenceData(
    bool CustomerExists,
    bool VehicleExists,
    bool VehicleOwnedByCustomer,
    ServiceTypeFacts? ServiceType,
    DealershipFacts? Dealership);

public sealed record BookingResources(IReadOnlyList<Resource> Bays, IReadOnlyList<Resource> QualifiedTechnicians);

public sealed record BookingTransactionRequest(
    CreateAppointmentCommand Command,
    ServiceTypeFacts ServiceType,
    ServiceInterval Interval,
    byte[] Fingerprint,
    BookingResources Resources,
    Guid NewAppointmentId);

public abstract record BookingTransactionResult(TimeSpan LockWait)
{
    public sealed record Confirmed(AppointmentView Appointment, TimeSpan LockWait)
        : BookingTransactionResult(LockWait);

    public sealed record Replayed(AppointmentView Appointment, TimeSpan LockWait)
        : BookingTransactionResult(LockWait);

    public sealed record KeyReused(TimeSpan LockWait) : BookingTransactionResult(LockWait);

    public sealed record Unavailable(IReadOnlyList<AvailabilityReason> Reasons, TimeSpan LockWait)
        : BookingTransactionResult(LockWait);

    public sealed record Busy(TimeSpan LockWait) : BookingTransactionResult(LockWait);
}

public interface IAppointmentReader
{
    Task<AppointmentView?> GetByIdAsync(Guid id, CancellationToken ct);

    Task<StoredBooking?> FindByIdempotencyKeyAsync(string key, CancellationToken ct);
}

public interface IReferenceDataReader
{
    Task<BookingReferenceData> LoadAsync(CreateAppointmentCommand command, CancellationToken ct);

    Task<OpeningHours?> GetOpeningHoursAsync(Guid dealershipId, int isoDayOfWeek, CancellationToken ct);

    Task<BookingResources> LoadResourcesAsync(Guid dealershipId, Guid serviceTypeId, CancellationToken ct);

    Task<IReadOnlyList<DealershipFacts>> ListDealershipTimeZonesAsync(CancellationToken ct);
}

public interface IBookingTransaction
{
    // No CancellationToken, on purpose: a booking must never be cancelled between COMMIT and its
    // result (contract §4).
    Task<BookingTransactionResult> ExecuteAsync(BookingTransactionRequest request);
}
