namespace Keyloop.Scheduler.Application;

public interface IBookingTransaction
{
    /// <summary>
    /// Locks the dealership, then checks, picks and inserts in one database transaction.
    /// It takes no <see cref="CancellationToken"/> on purpose: a booking must never be cancelled
    /// between the commit and its result (contract §4). Unexpected failures throw.
    /// </summary>
    Task<BookingTransactionResult> ExecuteAsync(BookingTransactionRequest request);
}
