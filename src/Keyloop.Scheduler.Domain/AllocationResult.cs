namespace Keyloop.Scheduler.Domain;

public abstract record AllocationResult;

public sealed record Allocated(Resource Bay, Resource Technician) : AllocationResult;

// Reasons is never empty and is in AvailabilityReason order.
public sealed record NotAvailable(IReadOnlyList<AvailabilityReason> Reasons) : AllocationResult;
