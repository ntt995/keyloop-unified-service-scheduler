using Keyloop.Scheduler.Application;
using Keyloop.Scheduler.Domain;
using Npgsql;

namespace Keyloop.Scheduler.Persistence;

/// <summary>
/// ADR 0007 rule 4 and data-model §6, in one place. The constraint names are the ones the schema
/// script gives them.
/// </summary>
internal static class InsertErrorMapper
{
    private const string IdempotencyKeyConstraint = "appointment_idempotency_key_uq";
    private const string VehicleConstraint = "appointment_vehicle_no_overlap";
    private const string BayConstraint = "appointment_bay_no_overlap";
    private const string TechnicianConstraint = "appointment_technician_no_overlap";

    /// <param name="raisedByInsert">
    /// Whether statement 9 raised the error. A deadlock names no constraint, so only this tells one
    /// from the insert (ADR 0011 rule 1) from a deadlock anywhere else, which stays unexpected.
    /// </param>
    public static InsertErrorKind Classify(PostgresException e, bool raisedByInsert) =>
        (e.SqlState, e.ConstraintName) switch
        {
            (PostgresErrorCodes.LockNotAvailable, _) => InsertErrorKind.LockTimeout,
            (PostgresErrorCodes.DeadlockDetected, _) when raisedByInsert => InsertErrorKind.InsertDeadlock,
            (PostgresErrorCodes.UniqueViolation, IdempotencyKeyConstraint) => InsertErrorKind.IdempotencyKeyUnique,
            (PostgresErrorCodes.ExclusionViolation, VehicleConstraint) => InsertErrorKind.VehicleOverlap,
            (PostgresErrorCodes.ExclusionViolation, BayConstraint or TechnicianConstraint) =>
                InsertErrorKind.BayOrTechnicianOverlap,
            (PostgresErrorCodes.ForeignKeyViolation or PostgresErrorCodes.CheckViolation, _) =>
                InsertErrorKind.OtherConstraint,
            _ => InsertErrorKind.Unexpected,
        };

    /// <summary>
    /// The outcome of a unique-key violation, a vehicle violation or a deadlock on the insert (ADR
    /// 0011), decided by looking the key up again. One insert can break both constraints and
    /// PostgreSQL reports only one, so the error alone never decides. A stored key wins over
    /// availability, as in the booking order.
    /// </summary>
    /// <returns><c>null</c> if there is no such outcome: a unique violation with the key not stored.</returns>
    public static BookingTransactionResult? MapAfterRelookup(
        InsertErrorKind kind, StoredBooking? stored, byte[] requestFingerprint, TimeSpan lockWait)
    {
        if (kind is not (InsertErrorKind.IdempotencyKeyUnique
            or InsertErrorKind.VehicleOverlap
            or InsertErrorKind.InsertDeadlock))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "This kind is not followed by a key lookup.");
        }

        if (stored is not null)
        {
            return ForStoredKey(stored, requestFingerprint, lockWait);
        }

        return kind is InsertErrorKind.VehicleOverlap or InsertErrorKind.InsertDeadlock
            ? new BookingTransactionResult.Unavailable([AvailabilityReason.VehicleAlreadyBooked], lockWait)
            : null;
    }

    /// <summary>The same request is replayed. A different one under the same key is refused.</summary>
    public static BookingTransactionResult ForStoredKey(
        StoredBooking stored, byte[] requestFingerprint, TimeSpan lockWait) =>
        stored.Fingerprint.AsSpan().SequenceEqual(requestFingerprint)
            ? new BookingTransactionResult.Replayed(stored.Appointment, lockWait)
            : new BookingTransactionResult.KeyReused(lockWait);
}
