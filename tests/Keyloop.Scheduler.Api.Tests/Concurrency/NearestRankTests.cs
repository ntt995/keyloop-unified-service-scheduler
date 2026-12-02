using Xunit;

namespace Keyloop.Scheduler.Api.Tests.Concurrency;

// The percentile behind the NFR-4 verdict, so it is pinned on its own.
[Trait("Category", "Unit")]
public sealed class NearestRankTests
{
    [Theory]
    // Nearest rank: the value at position ceil(percentile / 100 * count), counted from 1.
    [InlineData(200, 95, 190)]
    [InlineData(200, 50, 100)]
    [InlineData(50, 95, 48)]
    [InlineData(1, 95, 1)]
    [InlineData(20, 100, 20)]
    public void Percentile__ValuesOneToCount__TheValueAtTheNearestRank(int count, int percentile, int expected)
    {
        // Unsorted on purpose.
        var values = Enumerable.Range(1, count).Reverse().Select(value => (double)value).ToArray();

        Assert.Equal(expected, NearestRank.Percentile(values, percentile));
    }
}
