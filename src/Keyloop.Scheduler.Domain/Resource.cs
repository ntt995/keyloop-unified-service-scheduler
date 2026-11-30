namespace Keyloop.Scheduler.Domain;

// A service bay or a technician.
public sealed record Resource(Guid Id, string Code);
