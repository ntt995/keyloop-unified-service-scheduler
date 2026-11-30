namespace Keyloop.Scheduler.Api.Logging;

internal static partial class BookingLog
{
    // The §5 properties are the message's placeholders, so a console that prints only the message
    // still shows them all. The trace ID isn't one: it comes from the logging scope.
    [LoggerMessage(
        EventId = 1000,
        EventName = "BookingOutcome",
        Message = "Booking outcome {Outcome}. IdempotencyKey: {IdempotencyKey}, DealershipId: {DealershipId}, "
            + "ServiceTypeId: {ServiceTypeId}, StartAtUtc: {StartAtUtc}, EndAtUtc: {EndAtUtc}, Reasons: {Reasons}, "
            + "ServiceBayId: {ServiceBayId}, TechnicianId: {TechnicianId}, LockWaitMs: {LockWaitMs}")]
    public static partial void BookingOutcome(
        ILogger logger,
        LogLevel level,
        string outcome,
        string? idempotencyKey,
        Guid? dealershipId,
        Guid? serviceTypeId,
        DateTime? startAtUtc,
        DateTime? endAtUtc,
        string reasons,
        Guid? serviceBayId,
        Guid? technicianId,
        long? lockWaitMs);
}
