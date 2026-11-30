using System.Diagnostics;
using Keyloop.Scheduler.Domain;

namespace Keyloop.Scheduler.Application;

public sealed class BookingService(
    IAppointmentReader appointments,
    IReferenceDataReader referenceData,
    IBookingTransaction bookingTransaction,
    IBookingOutcomeSink outcomes,
    TimeProvider timeProvider)
{
    // The booking order of architecture.md §3.1, items 2 to 7. The order is the behaviour.
    public async Task<BookingOutcome> CreateAsync(CreateAppointmentCommand command, CancellationToken ct)
    {
        // The facts say Error until a decision replaces them. So the finally block records exactly
        // once, and reports a failure without catching the exception.
        var facts = FactsBeforeAnyDecision(command);
        try
        {
            var fingerprint = RequestFingerprint.Compute(
                command.CustomerId, command.VehicleId, command.ServiceTypeId, command.DealershipId, command.StartAt);

            // The replay lookup comes before any time-sensitive rule, so a retry sent after the
            // start time still gets the original (NFR-3).
            var stored = await appointments.FindByIdempotencyKeyAsync(command.IdempotencyKey, ct);
            if (stored is not null)
            {
                if (!stored.Fingerprint.AsSpan().SequenceEqual(fingerprint))
                {
                    facts = facts with { Outcome = BookingOutcomeKind.KeyReused };
                    return new BookingOutcome.KeyReused();
                }

                facts = Booked(
                    facts with { EndAtUtc = stored.Appointment.EndAtUtc },
                    BookingOutcomeKind.Replayed,
                    stored.Appointment);
                return new BookingOutcome.Created(stored.Appointment);
            }

            // Everything up to the transaction runs before the dealership lock, to keep it short.
            var references = await referenceData.LoadAsync(command, ct);
            var zone = references.Dealership is { } dealership
                ? TimeZoneInfo.FindSystemTimeZoneById(dealership.TimeZoneId)
                : null;

            ServiceInterval? interval = null;
            OpeningHours? dayWindow = null;
            if (references.ServiceType is { } known && zone is not null && EndFits(command.StartAt, known.DurationMinutes))
            {
                interval = ServiceInterval.From(command.StartAt, known.DurationMinutes);
                facts = facts with { EndAtUtc = interval.Value.EndUtc };
                dayWindow = await referenceData.GetOpeningHoursAsync(
                    command.DealershipId, OpeningHoursRule.LocalIsoDayOfWeek(interval.Value.StartUtc, zone), ct);
            }

            var failed = BookingRules.Evaluate(
                new BookingRuleInputs(
                    references.CustomerExists,
                    references.VehicleExists,
                    references.VehicleOwnedByCustomer,
                    references.ServiceType?.DurationMinutes,
                    zone,
                    dayWindow,
                    command.StartAt),
                timeProvider.GetUtcNow());
            if (failed.Count > 0)
            {
                facts = facts with
                {
                    Outcome = BookingOutcomeKind.Rejected,
                    Reasons = failed.Select(code => code.ToCode()).ToArray(),
                };
                return new BookingOutcome.Rejected(failed);
            }

            var resources = await referenceData.LoadResourcesAsync(command.DealershipId, command.ServiceTypeId, ct);

            // No token from here on: the port takes none (contract §4). With no failed rule, the
            // service type is known and the interval was computed.
            var result = await bookingTransaction.ExecuteAsync(new BookingTransactionRequest(
                command, references.ServiceType!, interval!.Value, fingerprint, resources, Guid.CreateVersion7()));

            (var outcome, facts) = Decide(result, facts with { LockWait = result.LockWait });
            return outcome;
        }
        finally
        {
            outcomes.Record(facts);
        }
    }

    private static (BookingOutcome Outcome, BookingOutcomeFacts Facts) Decide(
        BookingTransactionResult result, BookingOutcomeFacts facts) => result switch
        {
            BookingTransactionResult.Confirmed confirmed => (
                new BookingOutcome.Created(confirmed.Appointment),
                Booked(facts, BookingOutcomeKind.Confirmed, confirmed.Appointment)),
            BookingTransactionResult.Replayed replayed => (
                new BookingOutcome.Created(replayed.Appointment),
                Booked(facts, BookingOutcomeKind.Replayed, replayed.Appointment)),
            BookingTransactionResult.KeyReused => (
                new BookingOutcome.KeyReused(),
                facts with { Outcome = BookingOutcomeKind.KeyReused }),
            BookingTransactionResult.Unavailable unavailable => (
                new BookingOutcome.Unavailable(unavailable.Reasons),
                facts with
                {
                    Outcome = BookingOutcomeKind.Unavailable,
                    Reasons = unavailable.Reasons.Select(reason => reason.ToCode()).ToArray(),
                }),
            BookingTransactionResult.Busy => (
                new BookingOutcome.Busy(),
                facts with { Outcome = BookingOutcomeKind.Busy }),
            _ => throw new UnreachableException($"Unknown transaction result: {result.GetType().Name}"),
        };

    private static BookingOutcomeFacts FactsBeforeAnyDecision(CreateAppointmentCommand command) => new(
        BookingOutcomeKind.Error,
        command.IdempotencyKey,
        command.DealershipId,
        command.ServiceTypeId,
        command.StartAt.UtcDateTime,
        EndAtUtc: null,
        Reasons: [],
        ServiceBayId: null,
        TechnicianId: null,
        LockWait: TimeSpan.Zero);

    private static BookingOutcomeFacts Booked(
        BookingOutcomeFacts facts, BookingOutcomeKind outcome, AppointmentView appointment) => facts with
        {
            Outcome = outcome,
            ServiceBayId = appointment.ServiceBay.Id,
            TechnicianId = appointment.Technician.Id,
        };

    // The contract sets no upper limit on startAt, so the end may not fit in a DateTime. In that
    // case BookingRules rejects the request without needing an interval.
    private static bool EndFits(DateTimeOffset startAt, int durationMinutes) =>
        startAt.UtcDateTime <= DateTime.MaxValue.AddMinutes(-durationMinutes);
}
