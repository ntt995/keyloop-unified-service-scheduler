namespace Keyloop.Scheduler.Application;

// How a booking transaction that throws still reports its lock wait. Only Persistence can measure
// it, and a thrown transaction has no BookingTransactionResult to carry it. It travels in
// Exception.Data, so the exception keeps its type and the Api's handler still sees what failed.
public static class FailedTransactionLockWait
{
    private const string Key = "Keyloop.Scheduler.LockWait";

    // Zero means the transaction failed before it asked for the lock.
    public static void Attach(Exception failure, TimeSpan lockWait) => failure.Data[Key] = lockWait;

    // Null means nothing was attached, so the wait is unknown.
    public static TimeSpan? Find(Exception failure) => failure.Data[Key] as TimeSpan?;
}
