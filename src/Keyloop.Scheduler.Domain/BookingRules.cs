namespace Keyloop.Scheduler.Domain;

public static class BookingRules
{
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

        if (inputs is { DurationMinutes: { } duration, DealershipZone: { } zone }
            && !OpeningHoursRule.IsWithin(ServiceInterval.From(inputs.StartAt, duration), zone, inputs.DayWindow))
        {
            failed.Add(BookingRuleCode.OutsideOpeningHours);
        }

        return failed;
    }
}
