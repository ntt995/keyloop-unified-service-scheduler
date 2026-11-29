using Xunit;

namespace Keyloop.Scheduler.TestSupport;

// Needs no Docker: with or without it, an image on a registry that refuses connections can't start.
[Trait("Category", "Unit")]
public class PostgresFixtureStartupTests
{
    private const string UnstartableImage = "127.0.0.1:1/keyloop/no-such-image:0";

    [Fact]
    public async Task InitializeAsync__ContainerCannotStart__ThrowsAtFirstDatabaseUseWithTheCause()
    {
        await using var fixture = new PostgresFixture(UnstartableImage);

        // xUnit runs this for every run of the assembly, unit-only runs included, so it must not throw.
        await fixture.InitializeAsync();

        var error = Assert.Throws<InvalidOperationException>(() => fixture.OwnerConnectionString);
        Assert.NotNull(error.InnerException);
        Assert.Throws<InvalidOperationException>(() => fixture.AppConnectionString);
        var reset = await Assert.ThrowsAsync<InvalidOperationException>(fixture.ResetAsync);
        var isolated = await Assert.ThrowsAsync<InvalidOperationException>(fixture.CreateIsolatedDatabaseAsync);
        Assert.Same(error.InnerException, reset.InnerException);
        Assert.Same(error.InnerException, isolated.InnerException);
    }
}
