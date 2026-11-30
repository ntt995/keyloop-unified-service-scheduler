using Keyloop.Scheduler.Application;
using Keyloop.Scheduler.Domain;
using Keyloop.Scheduler.TestSupport;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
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
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services
                .AddSingleton<IAppointmentReader, UnusedPorts>()
                .AddSingleton<IReferenceDataReader, UnusedPorts>()
                .AddSingleton<IBookingTransaction, UnusedPorts>()
                .AddSingleton<IBookingOutcomeSink, UnusedPorts>()
                .AddSingleton<TimeProvider>(new FakeClock(DateTimeOffset.UnixEpoch))));

        var booking = factory.Services.GetRequiredService<BookingService>();
        var queries = factory.Services.GetRequiredService<AppointmentQueries>();

        Assert.Same(booking, factory.Services.GetRequiredService<BookingService>());
        Assert.Same(queries, factory.Services.GetRequiredService<AppointmentQueries>());
    }

    [Fact]
    // T5-23: T4 and T6 register the ports. Until then the app must still start, also in
    // Development, where ASP.NET Core checks registrations when it builds the app.
    public void Program__PortsNotRegisteredYet__StillStartsInDevelopment()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(
            builder => builder.UseEnvironment("Development"));

        Assert.NotNull(factory.Services);
    }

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

        public Task<IReadOnlyList<DealershipFacts>> ListDealershipTimeZonesAsync(CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<BookingTransactionResult> ExecuteAsync(BookingTransactionRequest request) =>
            throw new NotSupportedException();

        public void Record(BookingOutcomeFacts facts) => throw new NotSupportedException();
    }
}
