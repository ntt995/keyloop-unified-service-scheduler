namespace Keyloop.Scheduler.Application;

// Exactly the facts of code-layout §5. IDs, times and contract codes only: no names, no free text
// and no exception object, so nothing personal or internal can reach the log (NFR-7, AGENTS.md §6).
// A null means the fact isn't known. So LockWait is zero only if the booking never asked for the
// lock, and null if it did, or may have, and nothing reported how long it waited.
public sealed record BookingOutcomeFacts(
    BookingOutcomeKind Outcome,
    string? IdempotencyKey,
    Guid? DealershipId,
    Guid? ServiceTypeId,
    DateTime? StartAtUtc,
    DateTime? EndAtUtc,
    IReadOnlyList<string> Reasons,
    Guid? ServiceBayId,
    Guid? TechnicianId,
    TimeSpan? LockWait);
