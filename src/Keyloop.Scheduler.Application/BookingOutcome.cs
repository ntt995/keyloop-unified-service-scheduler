using Keyloop.Scheduler.Domain;

namespace Keyloop.Scheduler.Application;

// What the Api maps to HTTP (contract §4). A replay is Created, because the contract makes it
// identical to the original.
public abstract record BookingOutcome
{
    public sealed record Created(AppointmentView Appointment) : BookingOutcome;

    public sealed record KeyReused : BookingOutcome;

    // Every failed stage-3 rule, in contract catalogue order.
    public sealed record Rejected(IReadOnlyList<BookingRuleCode> Rules) : BookingOutcome;

    public sealed record Unavailable(IReadOnlyList<AvailabilityReason> Reasons) : BookingOutcome;

    public sealed record Busy : BookingOutcome;
}
