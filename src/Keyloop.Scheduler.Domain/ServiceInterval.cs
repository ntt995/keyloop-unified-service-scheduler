namespace Keyloop.Scheduler.Domain;

// Half-open [start, end): an appointment ending at 10:00 doesn't overlap one starting then (FR-2).
public readonly record struct ServiceInterval(DateTime StartUtc, DateTime EndUtc)
{
    public static ServiceInterval From(DateTimeOffset startAt, int durationMinutes)
    {
        var startUtc = startAt.UtcDateTime;

        // The duration is added in UTC, so a booking across a DST change keeps its real length (I-5).
        return new ServiceInterval(startUtc, startUtc.AddMinutes(durationMinutes));
    }

    public bool Overlaps(ServiceInterval other) => StartUtc < other.EndUtc && other.StartUtc < EndUtc;
}
