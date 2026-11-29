namespace Keyloop.Scheduler.Domain;

// One dealership_opening_hours row: the local-time window for one ISO day (1 = Monday, 7 = Sunday).
public sealed record OpeningHours(int IsoDayOfWeek, TimeOnly OpensAt, TimeOnly ClosesAt);
