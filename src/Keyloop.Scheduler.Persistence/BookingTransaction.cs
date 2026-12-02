using System.Data;
using System.Diagnostics;
using Dapper;
using Keyloop.Scheduler.Application;
using Keyloop.Scheduler.Domain;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Keyloop.Scheduler.Persistence;

/// <summary>
/// Statements 4 to 10 of data-model §5, in one method (ADR 0007 rule 5). The order is the lock
/// protocol of ADR 0005, and changing it, or the isolation level, breaks double-booking prevention.
/// Nothing here takes a request's cancellation token (contract §4), and nothing is retried.
/// </summary>
internal sealed class BookingTransaction(
    NpgsqlDataSource dataSource, PersistenceOptions options, ILogger<BookingTransaction> logger) : IBookingTransaction
{
    public async Task<BookingTransactionResult> ExecuteAsync(BookingTransactionRequest request)
    {
        // Runs only while statement 6 does. If that fails, it reads as the wait so far, and before
        // statement 6 it reads as zero.
        var waiting = new Stopwatch();
        // True only while statement 9 runs. A 40P01 names no constraint, so this is how the error
        // is known to come from the insert (ADR 0011 rule 1).
        var inserting = false;
        try
        {
            var command = request.Command;
            await using var connection = await dataSource.OpenConnectionAsync(CancellationToken.None);
            // Statement 4. Explicit, never the server's or the driver's default (ADR 0005 rule 1).
            await using var transaction =
                await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, CancellationToken.None);

            try
            {
                // Statement 5, first, so that no wait in this transaction is unbounded.
                await connection.ExecuteAsync(Sql.SetLockTimeout(options.LockTimeoutMs), transaction: transaction);

                // Statement 6, on its own (ADR 0005 rule 2).
                try
                {
                    waiting.Start();
                    try
                    {
                        // QuerySingleAsync, not ExecuteAsync, which succeeds with no row and would
                        // let the booking go on unlocked (data-model §10.1).
                        await connection.QuerySingleAsync<int>(
                            Sql.LockDealership, new { command.DealershipId }, transaction);
                    }
                    finally
                    {
                        // Before any catch below, so that no rollback is counted as lock wait.
                        waiting.Stop();
                    }
                }
                catch (InvalidOperationException missing)
                {
                    // The server hasn't aborted the transaction, so this rollback is required.
                    await TryRollbackAsync(transaction, command.DealershipId, missing);
                    BookingTransactionLog.LockRowMissing(logger, command.DealershipId, missing);
                    throw new LockRowMissingException(missing);
                }

                var lockWait = waiting.Elapsed;

                // Statement 7. Every statement from here sees what the previous lock holder committed.
                var stored = await AppointmentReader.FindByKeyAsync(
                    connection, transaction, command.IdempotencyKey, CancellationToken.None);
                if (stored is not null)
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    return InsertErrorMapper.ForStoredKey(stored, request.Fingerprint, lockWait);
                }

                // Statement 8.
                var busy = await connection.QueryAsync<BusyAppointment>(
                    Sql.Overlapping,
                    new { command.DealershipId, command.VehicleId, request.Interval.StartUtc, request.Interval.EndUtc },
                    transaction);

                var pick = Allocation.Pick(
                    request.Resources.Bays, request.Resources.QualifiedTechnicians, busy.AsList(), command.VehicleId);
                if (pick is NotAvailable notAvailable)
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    return new BookingTransactionResult.Unavailable(notAvailable.Reasons, lockWait);
                }

                var allocated = (Allocated)pick;
                var appointment = new AppointmentView(
                    request.NewAppointmentId,
                    "Confirmed",
                    command.CustomerId,
                    command.VehicleId,
                    command.DealershipId,
                    new ServiceTypeRef(request.ServiceType.Id, request.ServiceType.Code, request.ServiceType.Name),
                    new ResourceRef(allocated.Bay.Id, allocated.Bay.Code),
                    new ResourceRef(allocated.Technician.Id, allocated.Technician.Code),
                    request.Interval.StartUtc,
                    request.Interval.EndUtc);

                // Statement 9.
                inserting = true;
                await connection.ExecuteAsync(
                    Sql.InsertAppointment,
                    new
                    {
                        appointment.Id,
                        appointment.CustomerId,
                        appointment.VehicleId,
                        ServiceTypeId = appointment.ServiceType.Id,
                        appointment.DealershipId,
                        ServiceBayId = appointment.ServiceBay.Id,
                        TechnicianId = appointment.Technician.Id,
                        appointment.StartAtUtc,
                        appointment.EndAtUtc,
                        command.IdempotencyKey,
                        request.Fingerprint,
                    },
                    transaction);
                inserting = false;

                // Statement 10. Only now is the booking confirmed (NFR-2).
                await transaction.CommitAsync(CancellationToken.None);
                return new BookingTransactionResult.Confirmed(appointment, lockWait);
            }
            catch (PostgresException error)
            {
                // Rolled back before anything else is done with the error (ADR 0007 rule 2b).
                var rolledBack = await TryRollbackAsync(transaction, command.DealershipId, error);
                var outcome =
                    await OutcomeOfDatabaseErrorAsync(
                        connection, request, error, inserting, rolledBack, waiting.Elapsed);
                if (outcome is null)
                {
                    throw;
                }

                return outcome;
            }
            catch (Exception error) when (error is not LockRowMissingException)
            {
                await TryRollbackAsync(transaction, command.DealershipId, error);
                throw;
            }
        }
        catch (Exception failure)
        {
            // Whatever leaves this method by throwing carries the lock wait (code-layout §3.2).
            FailedTransactionLockWait.Attach(failure, waiting.Elapsed);
            throw;
        }
    }

    /// <summary>ADR 0007 rule 4, after the rollback.</summary>
    /// <returns><c>null</c> if there is no outcome to give, and the caller rethrows the error.</returns>
    private async Task<BookingTransactionResult?> OutcomeOfDatabaseErrorAsync(
        NpgsqlConnection connection,
        BookingTransactionRequest request,
        PostgresException error,
        bool raisedByInsert,
        bool rolledBack,
        TimeSpan lockWait)
    {
        var dealershipId = request.Command.DealershipId;
        var kind = InsertErrorMapper.Classify(error, raisedByInsert);
        switch (kind)
        {
            case InsertErrorKind.LockTimeout:
                BookingTransactionLog.LockTimedOut(logger, dealershipId, lockWait, error);
                return new BookingTransactionResult.Busy(lockWait);

            case InsertErrorKind.IdempotencyKeyUnique
                or InsertErrorKind.VehicleOverlap
                or InsertErrorKind.InsertDeadlock:
                if (kind == InsertErrorKind.InsertDeadlock)
                {
                    // The answer is inferred, so it is always recorded (ADR 0011 rule 4).
                    BookingTransactionLog.InsertDeadlocked(logger, dealershipId, error.SqlState, error);
                }

                if (!rolledBack)
                {
                    // The conflict's own record. The failed rollback already has one.
                    BookingTransactionLog.ConflictAfterFailedRollback(
                        logger, dealershipId, error.SqlState, error.ConstraintName, error);
                }

                StoredBooking? stored;
                try
                {
                    stored = await LookUpKeyAgainAsync(connection, rolledBack, request.Command.IdempotencyKey);
                }
                catch (Exception lookupFailure)
                {
                    // The outcome depends on what the lookup would have found, so none is given.
                    BookingTransactionLog.ConflictLookupFailed(
                        logger, dealershipId, error.SqlState, error.ConstraintName, lookupFailure);
                    return null;
                }

                var outcome = InsertErrorMapper.MapAfterRelookup(kind, stored, request.Fingerprint, lockWait);
                if (outcome is null)
                {
                    BookingTransactionLog.UnexpectedConflict(logger, dealershipId, error.ConstraintName, error);
                    throw new UnexpectedInsertConflictException(error);
                }

                return outcome;

            case InsertErrorKind.BayOrTechnicianOverlap:
                BookingTransactionLog.LockProtocolViolated(logger, dealershipId, error.ConstraintName, error);
                throw new LockProtocolViolationException(error);

            default:
                BookingTransactionLog.DatabaseError(
                    logger, dealershipId, error.SqlState, error.ConstraintName, error);
                return null;
        }
    }

    // A new statement outside the failed transaction (ADR 0007 rules 2b and 4). After a rollback
    // it runs on the same connection, so the request needs no second one from the pool. If the
    // rollback failed, that connection can't be trusted, so a new one is opened. The choice is
    // made here and not left to Dapper, which silently reopens a closed connection but would use
    // an open one with a failed transaction. Either way there is one attempt (rule 3).
    private async Task<StoredBooking?> LookUpKeyAgainAsync(
        NpgsqlConnection bookingConnection, bool rolledBack, string key)
    {
        if (rolledBack)
        {
            return await AppointmentReader.FindByKeyAsync(
                bookingConnection, transaction: null, key, CancellationToken.None);
        }

        await using var freshConnection = await dataSource.OpenConnectionAsync(CancellationToken.None);
        return await AppointmentReader.FindByKeyAsync(
            freshConnection, transaction: null, key, CancellationToken.None);
    }

    // A failure here gets its own record, which names the error that led to the rollback. It never
    // replaces that error (ADR 0007 rule 2b).
    private async Task<bool> TryRollbackAsync(NpgsqlTransaction transaction, Guid dealershipId, Exception original)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None);
            return true;
        }
        catch (Exception rollbackFailure)
        {
            var databaseError = original as PostgresException;
            BookingTransactionLog.RollbackFailed(
                logger,
                dealershipId,
                original.GetType().Name,
                databaseError?.SqlState,
                databaseError?.ConstraintName,
                rollbackFailure);
            return false;
        }
    }
}
