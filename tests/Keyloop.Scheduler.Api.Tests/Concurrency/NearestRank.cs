namespace Keyloop.Scheduler.Api.Tests.Concurrency;

/// <summary>Nearest-rank percentiles: always a value that was measured, never one between two.</summary>
internal static class NearestRank
{
    public static double Percentile(IReadOnlyCollection<double> values, int percentile)
    {
        // Whole numbers, so that no rounding error moves the rank.
        var rank = ((percentile * values.Count) + 99) / 100;
        return values.Order().ElementAt(rank - 1);
    }
}
