using System.Globalization;

namespace Keyloop.Scheduler.Domain.Tests;

internal static class TestTimes
{
    public static DateTimeOffset At(string rfc3339) => DateTimeOffset.Parse(rfc3339, CultureInfo.InvariantCulture);

    public static DateTime Utc(string rfc3339) => At(rfc3339).UtcDateTime;
}
