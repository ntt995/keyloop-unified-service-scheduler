namespace Keyloop.Scheduler.Domain;

public static class BookingRules
{
    // Requirements A-12: a fixed limit, the same for every dealership.
    public const int BookingHorizonMonths = 6;

    // Contract §2.3, stage 3. Every failed rule is reported, and a rule is skipped when the data it
    // needs doesn't exist. The checks run in BookingRuleCode order, so the result is already sorted.
    public static IReadOnlyList<BookingRuleCode> Evaluate(BookingRuleInputs inputs, DateTimeOffset now)
    {
        var failed = new List<BookingRuleCode>();

        if (!inputs.CustomerExists)
        {
            failed.Add(BookingRuleCode.CustomerNotFound);
        }

        if (!inputs.VehicleExists)
        {
            failed.Add(BookingRuleCode.VehicleNotFound);
        }

        if (inputs.CustomerExists && inputs.VehicleExists && !inputs.VehicleOwnedByCustomer)
        {
            failed.Add(BookingRuleCode.VehicleNotOwnedByCustomer);
        }

        if (inputs.DurationMinutes is null)
        {
            failed.Add(BookingRuleCode.ServiceTypeNotFound);
        }

        if (inputs.DealershipZone is null)
        {
            failed.Add(BookingRuleCode.DealershipNotFound);
        }

        if (inputs.StartAt < now)
        {
            failed.Add(BookingRuleCode.StartInPast);
        }

        // Calendar months in UTC, so the limit doesn't depend on the clock's offset. AddMonths moves a
        // day that the later month lacks to its last day (31 August -> 28 or 29 February).
        if (inputs.StartAt > now.ToUniversalTime().AddMonths(BookingHorizonMonths))
        {
            failed.Add(BookingRuleCode.StartTooFarAhead);
        }

        if (inputs is { DurationMinutes: { } duration, DealershipZone: { } zone }
            && !FitsOpeningHours(inputs.StartAt, duration, zone, inputs.DayWindow))
        {
            failed.Add(BookingRuleCode.OutsideOpeningHours);
        }

        return failed;
    }

    // A start beyond the horizon still reaches this rule, because stage 3 reports every rule it can
    // check. In the last hours of year 9999, the UTC end can't be held in a DateTime. That start is
    // reported as outside opening hours too, and not left to fail as a server error.
    private static bool FitsOpeningHours(
        DateTimeOffset startAt, int durationMinutes, TimeZoneInfo zone, OpeningHours? dayWindow) =>
        startAt.UtcDateTime <= DateTime.MaxValue.AddMinutes(-durationMinutes)
        && OpeningHoursRule.IsWithin(ServiceInterval.From(startAt, durationMinutes), zone, dayWindow);
}
