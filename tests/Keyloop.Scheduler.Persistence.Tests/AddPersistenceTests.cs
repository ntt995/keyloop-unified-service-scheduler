using Keyloop.Scheduler.Application;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Keyloop.Scheduler.Persistence.Tests;

// Building the services opens no connection, so no database is needed.
[Trait("Category", "Unit")]
public class AddPersistenceTests
{
    // A new value each run, so no password is written in the repository (T2-12).
    private static readonly string PasswordMarker = Guid.NewGuid().ToString("N");

    private static PersistenceOptions Valid() => new()
    {
        ConnectionString = new NpgsqlConnectionStringBuilder
        {
            Host = "db",
            Database = "scheduler",
            Username = "scheduler_app",
            Password = PasswordMarker,
        }.ConnectionString,
        LockTimeoutMs = 3000,
        CommandTimeoutSeconds = 11,
        MaxPoolSize = 12,
        ConnectTimeoutSeconds = 13,
    };

    [Fact]
    // ADR 0007 rule 2a: the host must not start with a missing or zero lock timeout.
    public void AddPersistence__InvalidOptions__ThrowsAtOnceNamingTheProblemOnly()
    {
        var services = new ServiceCollection();

        var error = Assert.Throws<InvalidOperationException>(
            () => services.AddPersistence(Valid() with { LockTimeoutMs = 0 }));

        Assert.Contains("LockTimeoutMs", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(PasswordMarker, error.Message, StringComparison.Ordinal);
        Assert.Empty(services);
    }

    [Fact]
    // The booking transaction logs, so the host has to provide logging.
    public async Task AddPersistence__ValidOptions__ResolvesThePortsOverOneDataSource()
    {
        await using var provider = new ServiceCollection()
            .AddLogging()
            .AddPersistence(Valid())
            .BuildServiceProvider();

        Assert.IsType<AppointmentReader>(provider.GetRequiredService<IAppointmentReader>());
        Assert.IsType<ReferenceDataReader>(provider.GetRequiredService<IReferenceDataReader>());
        Assert.IsType<BookingTransaction>(provider.GetRequiredService<IBookingTransaction>());
        Assert.Same(provider.GetRequiredService<NpgsqlDataSource>(), provider.GetRequiredService<NpgsqlDataSource>());
    }

    [Fact]
    // data-model §10.2: pool size and both timeouts reach the connection.
    public async Task AddPersistence__ValidOptions__AppliesPoolAndTimeouts()
    {
        await using var provider = new ServiceCollection().AddPersistence(Valid()).BuildServiceProvider();

        var applied = new NpgsqlConnectionStringBuilder(provider.GetRequiredService<NpgsqlDataSource>().ConnectionString);

        Assert.Equal(11, applied.CommandTimeout);
        Assert.Equal(12, applied.MaxPoolSize);
        Assert.Equal(13, applied.Timeout);
        Assert.Equal("db", applied.Host);
    }
}
