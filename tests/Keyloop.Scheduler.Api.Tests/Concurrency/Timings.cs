namespace Keyloop.Scheduler.Api.Tests.Concurrency;

/// <summary>A summary of measured durations, in milliseconds, for the result artifacts.</summary>
internal sealed record Timings(int Count, double P50Ms, double P95Ms, double MaxMs)
{
    public static Timings Of(IEnumerable<double> milliseconds)
    {
        var values = milliseconds.ToArray();
        return new Timings(
            values.Length,
            Round(NearestRank.Percentile(values, 50)),
            Round(NearestRank.Percentile(values, 95)),
            Round(values.Max()));
    }

    public static double Round(double milliseconds) => Math.Round(milliseconds, 1);
}
