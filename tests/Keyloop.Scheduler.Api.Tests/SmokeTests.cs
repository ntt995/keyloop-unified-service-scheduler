using Xunit;

namespace Keyloop.Scheduler.Api.Tests;

// Trait is Unit, not Integration: the test needs no Docker, so it also runs in
// `VERIFY_SKIP_INTEGRATION=1` mode and every test project is proven in both modes.
[Trait("Category", "Unit")]
public class SmokeTests
{
    [Fact]
    // T1-03. Compiles only while `public partial class Program;` is visible to this project,
    // which WebApplicationFactory<Program> needs (ADR 0009 decision 2).
    public void ApiTestProject__TestRuns__ProgramIsVisible()
    {
        Assert.Equal("Keyloop.Scheduler.Api", typeof(Program).Assembly.GetName().Name);
    }
}
