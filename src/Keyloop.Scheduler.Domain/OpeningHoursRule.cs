namespace Keyloop.Scheduler.Domain;

// data-model §9: opening hours are local, so both ends are judged on the dealership's clock.
public static class OpeningHoursRule
{
    public static int LocalIsoDayOfWeek(DateTime startUtc, TimeZoneInfo zone)
    {
        var day = TimeZoneInfo.ConvertTimeFromUtc(startUtc, zone).DayOfWeek;

        return day == DayOfWeek.Sunday ? 7 : (int)day;
    }

    // A null dayWindow means the dealership is closed that day.
    public static bool IsWithin(ServiceInterval interval, TimeZoneInfo zone, OpeningHours? dayWindow)
    {
        if (dayWindow is null)
        {
            return false;
        }

        // A window for another day is a caller bug. Judging it would give a plausible wrong answer.
        if (dayWindow.IsoDayOfWeek != LocalIsoDayOfWeek(interval.StartUtc, zone))
        {
            throw new ArgumentException("The window isn't for the interval's local start day.", nameof(dayWindow));
        }

        var localStart = TimeZoneInfo.ConvertTimeFromUtc(interval.StartUtc, zone);
        var localEnd = TimeZoneInfo.ConvertTimeFromUtc(interval.EndUtc, zone);

        // A service may end exactly at closing time, because the interval is half-open.
        return localStart.Date == localEnd.Date
            && TimeOnly.FromDateTime(localStart) >= dayWindow.OpensAt
            && TimeOnly.FromDateTime(localEnd) <= dayWindow.ClosesAt;
    }
}
