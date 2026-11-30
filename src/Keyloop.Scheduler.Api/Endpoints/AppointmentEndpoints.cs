using Keyloop.Scheduler.Api.Logging;
using Keyloop.Scheduler.Api.Parsing;
using Keyloop.Scheduler.Api.Problems;
using Keyloop.Scheduler.Api.Startup;
using Keyloop.Scheduler.Application;
using Microsoft.AspNetCore.Mvc;

namespace Keyloop.Scheduler.Api.Endpoints;

internal static class AppointmentEndpoints
{
    // A valid request is about 250 bytes (contract §1).
    private const int MaxBodyBytes = 16 * 1024;

    public static IEndpointRouteBuilder MapAppointments(this IEndpointRouteBuilder app)
    {
        app.MapPost("/appointments", CreateAsync);
        // No route constraint: a malformed ID is a 400 that names it, not a 404 (contract §3.1).
        app.MapGet("/appointments/{id}", GetAsync);
        return app;
    }

    [RequestSizeLimit(MaxBodyBytes)]
    private static async Task<IResult> CreateAsync(
        HttpContext ctx, BookingService bookings, IBookingOutcomeSink outcomes)
    {
        if (!ctx.Request.HasJsonContentType())
        {
            return ProblemPipeline.UnsupportedMediaType(ctx);
        }

        // Read whole and parsed by hand. A body over the limit throws here, and the exception
        // handler keeps the framework's 413.
        using var body = new MemoryStream();
        await ctx.Request.Body.CopyToAsync(body, ctx.RequestAborted);
        var key = ctx.Request.Headers.TryGetValue("Idempotency-Key", out var values) ? values.ToString() : null;

        switch (CreateAppointmentParser.Parse(body.GetBuffer().AsSpan(0, (int)body.Length), key))
        {
            case ParseResult.Ok ok:
                var outcome = await bookings.CreateAsync(ok.Command, ctx.RequestAborted, ctx.ClientAborted());
                // The booking can outlive the request, because its transaction takes no token. A
                // request that timed out gets the contract's 500, not a late result, which could
                // also arrive cut short. A retry with the same key finds what happened (§4).
                ctx.RequestAborted.ThrowIfCancellationRequested();
                return BookingResults.From(ctx, outcome);

            case ParseResult.Invalid invalid:
                RecordValidationFailed(outcomes, invalid);
                return ValidationFailed(ctx, invalid.Errors);

            default:
                throw new System.Diagnostics.UnreachableException("Unknown parse result.");
        }
    }

    private static async Task<IResult> GetAsync(string id, HttpContext ctx, AppointmentQueries appointments)
    {
        if (!UuidText.TryParse(id, out var appointmentId))
        {
            return ValidationFailed(ctx, [new FieldError("INVALID_UUID", "id")]);
        }

        var appointment = await appointments.GetAsync(appointmentId, ctx.RequestAborted);
        return appointment is null
            ? ProblemWriter.Problem(ctx, ProblemCodes.AppointmentNotFound, [], "No appointment has this ID.")
            : Results.Ok(AppointmentResponse.From(appointment));
    }

    private static IResult ValidationFailed(HttpContext ctx, IReadOnlyList<FieldError> errors) =>
        ProblemWriter.Problem(ctx, ProblemCodes.ValidationFailed, errors, "See errors for each invalid value.");

    // Stage 1 runs here, so the Api records its outcome, through the same sink (code-layout §5).
    // BookingService guards only its own record, so this one is guarded the same way (§4).
    private static void RecordValidationFailed(IBookingOutcomeSink outcomes, ParseResult.Invalid invalid) =>
        BestEffort.Run(
            $"Booking outcome {BookingOutcomeKind.ValidationFailed}",
            () => outcomes.Record(new BookingOutcomeFacts(
                BookingOutcomeKind.ValidationFailed,
                invalid.IdempotencyKey,
                invalid.DealershipId,
                invalid.ServiceTypeId,
                invalid.StartAt?.UtcDateTime,
                EndAtUtc: null,
                Reasons: [],
                ServiceBayId: null,
                TechnicianId: null,
                LockWait: TimeSpan.Zero)));
}
