using System.Globalization;

namespace Keyloop.Scheduler.Api;

internal static class UtcText
{
    /// <summary>A UTC time as the contract writes it (§1): <c>2026-06-01T08:00:00Z</c>.</summary>
    public static string Format(DateTime utc) =>
        utc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
