using Xunit;

namespace Keyloop.Scheduler.Domain.Tests;

[Trait("Category", "Unit")]
public class SmokeTests
{
    [Fact]
    // T1-03
    public void DomainTestProject__TestRuns__DomainAssemblyIsLoaded()
    {
        Assert.Equal("Keyloop.Scheduler.Domain", typeof(ServiceInterval).Assembly.GetName().Name);
    }
}
