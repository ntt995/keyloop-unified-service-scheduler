using System.Diagnostics;
using Keyloop.Scheduler.Api.Problems;
using Keyloop.Scheduler.Application;
using Keyloop.Scheduler.Domain;

namespace Keyloop.Scheduler.Api.Endpoints;

// The outcome-to-HTTP table of contract §4, with the entry fields of §5.1. A detail sentence is
// built only from the failed reasons, never from request data or an exception.
internal static class BookingResults
{
    private const string VehicleIdField = "vehicleId";

    public static IResult From(HttpContext ctx, BookingOutcome outcome)
    {
        switch (outcome)
        {
            case BookingOutcome.Created created:
                return Results.Created(
                    $"/appointments/{created.Appointment.Id:D}", AppointmentResponse.From(created.Appointment));

            case BookingOutcome.KeyReused:
                return ProblemWriter.Problem(
                    ctx,
                    ProblemCodes.IdempotencyKeyReused,
                    [new FieldError(ProblemCodes.IdempotencyKeyReused, "Idempotency-Key")],
                    "Send a new Idempotency-Key for a different request.");

            case BookingOutcome.Rejected rejected:
                return ProblemWriter.Problem(
                    ctx,
                    ProblemCodes.BookingRejected,
                    [.. rejected.Rules.Select(rule => new FieldError(rule.ToCode(), Describe(rule).Field))],
                    string.Join(' ', rejected.Rules.Select(rule => Describe(rule).Sentence)));

            case BookingOutcome.Unavailable unavailable:
                return ProblemWriter.Problem(
                    ctx,
                    ProblemCodes.SlotUnavailable,
                    [.. unavailable.Reasons.Select(reason => new FieldError(reason.ToCode(), Describe(reason).Field))],
                    string.Join(' ', unavailable.Reasons.Select(reason => Describe(reason).Sentence)));

            case BookingOutcome.Busy:
                // A burst clears in about a second. The only status that invites a retry (§4).
                ctx.Response.Headers.RetryAfter = "1";
                return ProblemWriter.Problem(
                    ctx, ProblemCodes.Busy, [], "The dealership is handling other bookings. Retry shortly.");

            default:
                throw new UnreachableException($"Unknown booking outcome: {outcome.GetType().Name}");
        }
    }

    private static (string Field, string Sentence) Describe(BookingRuleCode rule) => rule switch
    {
        BookingRuleCode.CustomerNotFound => ("customerId", "The customer does not exist."),
        BookingRuleCode.VehicleNotFound => (VehicleIdField, "The vehicle does not exist."),
        BookingRuleCode.VehicleNotOwnedByCustomer =>
            (VehicleIdField, "The vehicle does not belong to the customer."),
        BookingRuleCode.ServiceTypeNotFound => ("serviceTypeId", "The service type does not exist."),
        BookingRuleCode.DealershipNotFound => ("dealershipId", "The dealership does not exist."),
        BookingRuleCode.StartInPast => ("startAt", "The start time is in the past."),
        BookingRuleCode.StartTooFarAhead =>
            ("startAt", $"The start time is more than {BookingRules.BookingHorizonMonths} months ahead."),
        BookingRuleCode.OutsideOpeningHours =>
            ("startAt", "The service does not fit within the dealership's opening hours."),
        _ => throw new UnreachableException($"Unknown booking rule: {rule}"),
    };

    // The two resource reasons are about the slot, so they have no field.
    private static (string? Field, string Sentence) Describe(AvailabilityReason reason) => reason switch
    {
        AvailabilityReason.NoBayAvailable => (null, "No service bay is free for the whole service duration."),
        AvailabilityReason.NoQualifiedTechnicianAvailable =>
            (null, "No qualified technician is free for the whole service duration."),
        AvailabilityReason.VehicleAlreadyBooked =>
            (VehicleIdField, "The vehicle already has an appointment that overlaps this time."),
        _ => throw new UnreachableException($"Unknown availability reason: {reason}"),
    };
}
