namespace Keyloop.Scheduler.Application;

// The Outcome values of the booking log event (code-layout §5). ValidationFailed is recorded by the
// Api, because the Api parses the request.
public enum BookingOutcomeKind
{
    Confirmed,
    Replayed,
    ValidationFailed,
    KeyReused,
    Rejected,
    Unavailable,
    Busy,
    Cancelled,
    Error,
}
