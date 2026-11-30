namespace Keyloop.Scheduler.Api.Problems;

// The top-level codes of contract §5.2.
internal static class ProblemCodes
{
    public const string ValidationFailed = "VALIDATION_FAILED";
    public const string UnsupportedMediaType = "UNSUPPORTED_MEDIA_TYPE";
    public const string BookingRejected = "BOOKING_REJECTED";
    public const string IdempotencyKeyReused = "IDEMPOTENCY_KEY_REUSED";
    public const string SlotUnavailable = "SLOT_UNAVAILABLE";
    public const string Busy = "BUSY";
    public const string AppointmentNotFound = "APPOINTMENT_NOT_FOUND";
    public const string InternalError = "INTERNAL_ERROR";
}
