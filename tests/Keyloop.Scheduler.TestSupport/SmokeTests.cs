using Xunit;

namespace Keyloop.Scheduler.TestSupport;

[Trait("Category", "Unit")]
public class SmokeTests
{
    [Fact]
    // T1-03
    public void TestSupportProject__TestRuns__RunnerIsWired()
    {
        Assert.Equal("Keyloop.Scheduler.TestSupport", typeof(SmokeTests).Assembly.GetName().Name);
    }
}
