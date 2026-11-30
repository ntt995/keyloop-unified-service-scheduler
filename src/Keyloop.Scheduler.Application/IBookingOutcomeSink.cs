namespace Keyloop.Scheduler.Application;

// The outcome-reporting port. Application references no logging package, so the Api implements this
// and writes the log event (code-layout §2, §5).
//
// Record is synchronous. If it throws, BookingService writes the failure to standard error and the
// booking's result is unchanged, but the outcome event may be lost.
public interface IBookingOutcomeSink
{
    void Record(BookingOutcomeFacts facts);
}
