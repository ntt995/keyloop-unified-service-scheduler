namespace Keyloop.Scheduler.Application;

// The outcome-reporting port. Application references no logging package, so the Api implements this
// and writes the log event (code-layout §2, §5).
public interface IBookingOutcomeSink
{
    void Record(BookingOutcomeFacts facts);
}
