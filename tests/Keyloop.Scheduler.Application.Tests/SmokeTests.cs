using Xunit;

namespace Keyloop.Scheduler.Application.Tests;

[Trait("Category", "Unit")]
public class SmokeTests
{
    [Fact]
    // T1-03
    public void ApplicationTestProject__TestRuns__ApplicationAssemblyIsLoaded()
    {
        Assert.Equal("Keyloop.Scheduler.Application", typeof(BookingService).Assembly.GetName().Name);
    }
}
