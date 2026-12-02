using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;

namespace Keyloop.Scheduler.Persistence;

// LoggerMessage.Define, not the [LoggerMessage] generator: Npgsql passes the logging package on
// without its analyzers, and Persistence takes no package of its own for it.
internal static class BookingTransactionLog
{
    private static readonly Action<ILogger, Guid, long, Exception?> LockTimedOutMessage =
        LoggerMessage.Define<Guid, long>(
            LogLevel.Warning,
            new EventId(2000, "BookingLockTimeout"),
            "The booking at dealership {DealershipId} ran into the lock timeout. Lock wait: {LockWaitMs} ms.");

    private static readonly Action<ILogger, Guid, Exception?> LockRowMissingMessage =
        LoggerMessage.Define<Guid>(
            LogLevel.Error,
            new EventId(2001, "BookingLockRowMissing"),
            "Dealership {DealershipId} has no booking-lock row, so it can't be booked.");

    private static readonly Action<ILogger, Guid, string?, Exception?> LockProtocolViolatedMessage =
        LoggerMessage.Define<Guid, string?>(
            LogLevel.Error,
            new EventId(2002, "BookingLockProtocolViolated"),
            "Lock protocol violated at dealership {DealershipId}: the insert broke {Constraint}.");

    private static readonly Action<ILogger, Guid, string?, Exception?> UnexpectedConflictMessage =
        LoggerMessage.Define<Guid, string?>(
            LogLevel.Error,
            new EventId(2003, "BookingUnexpectedConflict"),
            "The booking at dealership {DealershipId} broke {Constraint}, but no appointment has its key.");

    private static readonly Action<ILogger, Guid, string, string?, Exception?> DatabaseErrorMessage =
        LoggerMessage.Define<Guid, string, string?>(
            LogLevel.Error,
            new EventId(2004, "BookingDatabaseError"),
            "The booking at dealership {DealershipId} failed with SQLSTATE {SqlState}, constraint {Constraint}.");

    private static readonly Action<ILogger, Guid, string, string?, string?, Exception?> RollbackFailedMessage =
        LoggerMessage.Define<Guid, string, string?, string?>(
            LogLevel.Error,
            new EventId(2005, "BookingRollbackFailed"),
            "The rollback of a failed booking at dealership {DealershipId} failed. The booking had failed with {OriginalError}, SQLSTATE {OriginalSqlState}, constraint {OriginalConstraint}.");

    private static readonly Action<ILogger, Guid, string, string?, Exception?> ConflictAfterFailedRollbackMessage =
        LoggerMessage.Define<Guid, string, string?>(
            LogLevel.Warning,
            new EventId(2006, "BookingConflictAfterFailedRollback"),
            "The booking at dealership {DealershipId} conflicted: SQLSTATE {SqlState}, constraint {Constraint}. Its rollback had failed, so the key is looked up on a new connection.");

    private static readonly Action<ILogger, Guid, string, string?, Exception?> ConflictLookupFailedMessage =
        LoggerMessage.Define<Guid, string, string?>(
            LogLevel.Error,
            new EventId(2007, "BookingConflictLookupFailed"),
            "The key lookup after a conflict at dealership {DealershipId} (SQLSTATE {SqlState}, constraint {Constraint}) failed. The outcome is unknown, so the conflict is rethrown.");

    private static readonly Action<ILogger, Guid, string, Exception?> InsertDeadlockedMessage =
        LoggerMessage.Define<Guid, string>(
            LogLevel.Warning,
            new EventId(2008, "BookingInsertDeadlock"),
            "The insert of a booking at dealership {DealershipId} was aborted by a deadlock (SQLSTATE {SqlState}). The key is looked up and, if nothing is stored, the booking is answered as a vehicle conflict without having seen the other booking commit (ADR 0011).");

    public static void LockTimedOut(ILogger logger, Guid dealershipId, TimeSpan lockWait, Exception error) =>
        Write(dealershipId, () =>
            LockTimedOutMessage(logger, dealershipId, (long)lockWait.TotalMilliseconds, error));

    public static void LockRowMissing(ILogger logger, Guid dealershipId, Exception error) =>
        Write(dealershipId, () => LockRowMissingMessage(logger, dealershipId, error));

    public static void LockProtocolViolated(ILogger logger, Guid dealershipId, string? constraint, Exception error) =>
        Write(dealershipId, () => LockProtocolViolatedMessage(logger, dealershipId, constraint, error));

    public static void UnexpectedConflict(ILogger logger, Guid dealershipId, string? constraint, Exception error) =>
        Write(dealershipId, () => UnexpectedConflictMessage(logger, dealershipId, constraint, error));

    public static void DatabaseError(
        ILogger logger, Guid dealershipId, string sqlState, string? constraint, Exception error) =>
        Write(dealershipId, () => DatabaseErrorMessage(logger, dealershipId, sqlState, constraint, error));

    public static void RollbackFailed(
        ILogger logger,
        Guid dealershipId,
        string originalError,
        string? originalSqlState,
        string? originalConstraint,
        Exception rollbackFailure) =>
        Write(dealershipId, () => RollbackFailedMessage(
            logger, dealershipId, originalError, originalSqlState, originalConstraint, rollbackFailure));

    public static void ConflictAfterFailedRollback(
        ILogger logger, Guid dealershipId, string sqlState, string? constraint, Exception conflict) =>
        Write(dealershipId, () =>
            ConflictAfterFailedRollbackMessage(logger, dealershipId, sqlState, constraint, conflict));

    public static void ConflictLookupFailed(
        ILogger logger, Guid dealershipId, string sqlState, string? constraint, Exception lookupFailure) =>
        Write(dealershipId, () =>
            ConflictLookupFailedMessage(logger, dealershipId, sqlState, constraint, lookupFailure));

    public static void InsertDeadlocked(ILogger logger, Guid dealershipId, string sqlState, Exception error) =>
        Write(dealershipId, () => InsertDeadlockedMessage(logger, dealershipId, sqlState, error));

    // Logging is telemetry, so it never changes the booking's outcome (code-layout §4), and a
    // logging provider that throws makes the log call throw. Standard error doesn't depend on the
    // logging pipeline.
    private static void Write(Guid dealershipId, Action log, [CallerMemberName] string name = "")
    {
        try
        {
            log();
        }
        catch (Exception loggingFailure)
        {
            try
            {
                Console.Error.WriteLine(
                    $"Persistence log {name} for dealership {dealershipId} may not have been written: {loggingFailure}");
            }
            catch (Exception)
            {
                // Silent, as in BookingService, an exception to AGENTS.md §6 (code-layout §4): the
                // logger and the fallback have both failed, and throwing would change the outcome.
            }
        }
    }
}
