namespace Keyloop.Scheduler.Persistence;

// The failures Persistence can name. Each is thrown after the rollback and after one Error log with
// the specifics (code-layout §4). The Api answers all of them with a generic server error.

/// <summary>A bay or technician overlap reached the database, so the lock protocol of ADR 0005 was broken.</summary>
public sealed class LockProtocolViolationException(Exception innerException)
    : Exception("A bay or technician overlap reached the database: the lock protocol was broken.", innerException);

/// <summary>The dealership has no row to lock, so the booking can't be made safely (data-model §10.1).</summary>
public sealed class LockRowMissingException(Exception innerException)
    : Exception("The dealership has no booking-lock row.", innerException);

/// <summary>The database reported the idempotency key as used, but no appointment has it.</summary>
public sealed class UnexpectedInsertConflictException(Exception innerException)
    : Exception("The idempotency key was reported as used, but no appointment has it.", innerException);
