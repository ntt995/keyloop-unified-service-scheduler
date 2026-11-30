using Keyloop.Scheduler.Application;

namespace Keyloop.Scheduler.Api.Logging;

// The only writer of the booking-outcome event (code-layout §5), for Application's outcomes and for
// the Api's own ValidationFailed. It doesn't guard the logger: each caller does (code-layout §4).
internal sealed class LoggingBookingOutcomeSink(ILogger<LoggingBookingOutcomeSink> logger) : IBookingOutcomeSink
{
    public void Record(BookingOutcomeFacts facts)
    {
        var level = facts.Outcome == BookingOutcomeKind.Error ? LogLevel.Error : LogLevel.Information;
        if (!logger.IsEnabled(level))
        {
            return;
        }

        var outcome = facts.Outcome.ToString();
        var reasons = string.Join(",", facts.Reasons);
        // Null stays null: an unknown wait is never reported as zero.
        var lockWaitMs = (long?)facts.LockWait?.TotalMilliseconds;

        BookingLog.BookingOutcome(
            logger,
            level,
            outcome,
            facts.IdempotencyKey,
            facts.DealershipId,
            facts.ServiceTypeId,
            facts.StartAtUtc,
            facts.EndAtUtc,
            reasons,
            facts.ServiceBayId,
            facts.TechnicianId,
            lockWaitMs);
    }
}
