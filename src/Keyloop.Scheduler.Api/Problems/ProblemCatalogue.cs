namespace Keyloop.Scheduler.Api.Problems;

internal sealed record ProblemSpec(int Status, string Type, string Title);

// Contract §5.2, verbatim. A code is part of the contract: renaming one breaks clients.
internal static class ProblemCatalogue
{
    public static ProblemSpec For(string code) => code switch
    {
        ProblemCodes.ValidationFailed => new(
            StatusCodes.Status400BadRequest, "/problems/validation-failed", "The request is not valid"),
        ProblemCodes.UnsupportedMediaType => new(
            StatusCodes.Status415UnsupportedMediaType,
            "/problems/unsupported-media-type",
            "The request body must be JSON"),
        ProblemCodes.BookingRejected => new(
            StatusCodes.Status422UnprocessableEntity,
            "/problems/booking-rejected",
            "The booking breaks one or more booking rules"),
        ProblemCodes.IdempotencyKeyReused => new(
            StatusCodes.Status422UnprocessableEntity,
            "/problems/idempotency-key-reused",
            "The idempotency key was already used for a different request"),
        ProblemCodes.SlotUnavailable => new(
            StatusCodes.Status409Conflict, "/problems/slot-unavailable", "The requested time is not available"),
        ProblemCodes.Busy => new(
            StatusCodes.Status503ServiceUnavailable, "/problems/busy", "The dealership is busy; retry shortly"),
        ProblemCodes.AppointmentNotFound => new(
            StatusCodes.Status404NotFound, "/problems/appointment-not-found", "The appointment does not exist"),
        ProblemCodes.InternalError => new(
            StatusCodes.Status500InternalServerError, "/problems/internal-error", "An unexpected error occurred"),
        _ => throw new ArgumentOutOfRangeException(nameof(code), code, message: null),
    };
}
