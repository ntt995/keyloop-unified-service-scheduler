using Keyloop.Scheduler.Domain;

namespace Keyloop.Scheduler.Application;

/// <summary>
/// Every outcome of the booking transaction that isn't a failure (data-model §5 statements 4-10 and
/// ADR 0007 rule 4). Failures throw. The subtypes are nested so that their names don't collide with
/// those of the booking outcome.
/// </summary>
/// <param name="LockWait">How long the request waited for the dealership lock.</param>
public abstract record BookingTransactionResult(TimeSpan LockWait)
{
    public sealed record Confirmed(AppointmentView Appointment, TimeSpan LockWait) : BookingTransactionResult(LockWait);

    /// <summary>The key was already stored for the same request.</summary>
    public sealed record Replayed(AppointmentView Appointment, TimeSpan LockWait) : BookingTransactionResult(LockWait);

    /// <summary>The key was already stored for a different request.</summary>
    public sealed record KeyReused(TimeSpan LockWait) : BookingTransactionResult(LockWait);

    public sealed record Unavailable(IReadOnlyList<AvailabilityReason> Reasons, TimeSpan LockWait)
        : BookingTransactionResult(LockWait);

    /// <summary>The lock timeout ran out. Nothing was stored.</summary>
    public sealed record Busy(TimeSpan LockWait) : BookingTransactionResult(LockWait);
}
