namespace Keyloop.Scheduler.Application;

// The outcome-reporting port. Application references no logging package, so the Api implements this
// and writes the log event (code-layout §2, §5).
//
// Record must not throw. BookingService calls it from a finally block, so its exception would
// replace the booking's own failure, or turn a committed booking into an error.
public interface IBookingOutcomeSink
{
    void Record(BookingOutcomeFacts facts);
}
