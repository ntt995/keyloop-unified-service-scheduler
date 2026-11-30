using Keyloop.Scheduler.Application;
using Keyloop.Scheduler.Domain;
using Keyloop.Scheduler.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;
using Xunit;

namespace Keyloop.Scheduler.Api.Tests;

// Program is the composition root for the Application services (code-layout §3.4). Unit, like the
// smoke test: no Docker and no database.
[Trait("Category", "Unit")]
public class CompositionTests
{
    [Fact]
    // T5-22
    public void Program__PortsSupplied__ResolvesTheApplicationServicesAsSingletons()
    {
        using var factory = NoDatabase(services => services
            .AddSingleton<IAppointmentReader, UnusedPorts>()
            .AddSingleton<IReferenceDataReader, UnusedPorts>()
            .AddSingleton<IBookingTransaction, UnusedPorts>()
            .AddSingleton<IBookingOutcomeSink, UnusedPorts>()
            .AddSingleton<TimeProvider>(new FakeClock(DateTimeOffset.UnixEpoch)));

        var booking = factory.Services.GetRequiredService<BookingService>();
        var queries = factory.Services.GetRequiredService<AppointmentQueries>();

        Assert.Same(booking, factory.Services.GetRequiredService<BookingService>());
        Assert.Same(queries, factory.Services.GetRequiredService<AppointmentQueries>());
    }

    [Fact]
    // Replaces T5-23. In Development, ASP.NET Core checks every registration when it builds the app.
    // Only the start-up check's reader is faked; the data source never connects here.
    public void Program__RealRegistrations__StartsInDevelopment()
    {
        using var factory = NoDatabase(services => services.AddSingleton<IReferenceDataReader, UnusedPorts>());

        Assert.NotNull(factory.Services);
    }

    [Fact]
    // The Application services are plain registrations, so a missing dependency stops start-up
    // instead of failing the first booking.
    public void Program__OutcomeSinkNotRegistered__FailsToStartInDevelopment()
    {
        using var factory = NoDatabase(services => services
            .AddSingleton<IReferenceDataReader, UnusedPorts>()
            .RemoveAll<IBookingOutcomeSink>());

        var failure = Assert.ThrowsAny<Exception>(() => factory.Services);

        Assert.Contains(nameof(IBookingOutcomeSink), failure.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    // Contract §7: every log line of a request carries its trace ID. The scope holds it, and the
    // default console formatter prints neither scopes nor named properties.
    public void Program__ConsoleLog__IsJsonWithScopes()
    {
        using var factory = NoDatabase(services => services.AddSingleton<IReferenceDataReader, UnusedPorts>());

        var console = factory.Services.GetRequiredService<IOptionsMonitor<ConsoleLoggerOptions>>().CurrentValue;
        var json = factory.Services.GetRequiredService<IOptionsMonitor<JsonConsoleFormatterOptions>>().CurrentValue;

        Assert.Equal(ConsoleFormatterNames.Json, console.FormatterName);
        Assert.True(json.IncludeScopes);
    }

    private static KeyloopApiFactory NoDatabase(Action<IServiceCollection> replace) =>
        new KeyloopApiFactory("Host=no-database.invalid;Database=unused;Username=unused").WithServices(replace);

    // Composition only constructs the services. Nothing calls a port.
    private sealed class UnusedPorts :
        IAppointmentReader, IReferenceDataReader, IBookingTransaction, IBookingOutcomeSink
    {
        public Task<AppointmentView?> GetByIdAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();

        public Task<StoredBooking?> FindByIdempotencyKeyAsync(string key, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<BookingReferenceData> LoadAsync(CreateAppointmentCommand command, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<OpeningHours?> GetOpeningHoursAsync(Guid dealershipId, int isoDayOfWeek, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<BookingResources> LoadResourcesAsync(Guid dealershipId, Guid serviceTypeId, CancellationToken ct) =>
            throw new NotSupportedException();

        // Asked at start-up by the time-zone check.
        public Task<IReadOnlyList<DealershipFacts>> ListDealershipTimeZonesAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<DealershipFacts>>([]);

        public Task<BookingTransactionResult> ExecuteAsync(BookingTransactionRequest request) =>
            throw new NotSupportedException();

        public void Record(BookingOutcomeFacts facts) => throw new NotSupportedException();
    }
}
