using Xunit;

namespace Keyloop.Scheduler.Persistence.Tests;

// Trait is Unit, not Integration: the test needs no Docker, so it also runs in
// `VERIFY_SKIP_INTEGRATION=1` mode and every test project is proven in both modes.
[Trait("Category", "Unit")]
public class SmokeTests
{
    [Fact]
    // T1-03
    public void PersistenceTestProject__TestRuns__RunnerIsWired()
    {
        Assert.Equal("Keyloop.Scheduler.Persistence.Tests", typeof(SmokeTests).Assembly.GetName().Name);
    }
}
