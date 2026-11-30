using Dapper;
using Keyloop.Scheduler.TestSupport;
using Microsoft.Extensions.Options;
using Npgsql;
using Xunit;

namespace Keyloop.Scheduler.Api.Tests;

// What the app refuses to start with.
[Trait("Category", "Integration")]
public sealed class StartupTests(PostgresFixture fixture)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    // T6-16 (V-14, ADR 0007 rule 2a): lock < command (10 s) < HTTP (15 s), and the lock timeout is required.
    [InlineData("Persistence:LockTimeoutMs", null)]
    [InlineData("Persistence:LockTimeoutMs", "0")]
    [InlineData("Persistence:LockTimeoutMs", "-1")]
    [InlineData("Persistence:LockTimeoutMs", "10000")]
    [InlineData("Persistence:CommandTimeoutSeconds", "0")]
    [InlineData("Http:RequestTimeoutSeconds", "10")]
    [InlineData("Http:RequestTimeoutSeconds", "5")]
    public void Start__TimeoutsMissingOrOutOfOrder__FailsValidation(string setting, string? value)
    {
        using var factory = new KeyloopApiFactory(fixture.AppConnectionString).WithSettings((setting, value));

        var failure = Assert.Throws<OptionsValidationException>(() => factory.Services);

        Assert.NotEmpty(failure.Failures);
        Assert.DoesNotContain(
            new NpgsqlConnectionStringBuilder(fixture.AppConnectionString).Password!,
            failure.ToString(),
            StringComparison.Ordinal);
    }

    [Fact]
    // T6-17 (V-27): a zone the system doesn't know would misjudge opening hours at run time.
    public async Task Start__DealershipWithAnUnknownTimeZone__FailsNamingTheDealership()
    {
        await using var isolated = await fixture.CreateIsolatedDatabaseAsync();
        await using (var connection = new NpgsqlConnection(isolated.OwnerConnectionString))
        {
            await connection.OpenAsync(Cancellation);
            await connection.ExecuteAsync(
                "UPDATE dealership SET time_zone = 'Mars/Olympus' WHERE id = @id", new { id = SeedIds.D2 });
        }

        await using var factory = new KeyloopApiFactory(isolated.AppConnectionString);

        var failure = Assert.ThrowsAny<InvalidOperationException>(() => factory.Services);

        Assert.Contains(SeedIds.D2.ToString(), failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Start__SeedDataAndDefaults__Starts()
    {
        using var factory = new KeyloopApiFactory(fixture.AppConnectionString);

        Assert.NotNull(factory.Services);
    }
}
