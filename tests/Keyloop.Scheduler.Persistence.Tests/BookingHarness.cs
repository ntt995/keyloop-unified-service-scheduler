using Keyloop.Scheduler.Application;
using Keyloop.Scheduler.Domain;
using Keyloop.Scheduler.Persistence.Tests.Schema;
using Keyloop.Scheduler.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Xunit;

namespace Keyloop.Scheduler.Persistence.Tests;

/// <summary>
/// The booking transaction against one database, wired as the Api will wire it: through
/// <c>AddPersistence</c>. Requests are built the way Application will build them, from the real
/// readers and the Domain rules.
/// </summary>
internal sealed class BookingHarness : IAsyncDisposable
{
    /// <summary>09:00 on the Monday of the test-clock baseline (docs/plan/README.md).</summary>
    public static readonly DateTimeOffset Nine = new(2027, 1, 11, 9, 0, 0, TimeSpan.Zero);

    private readonly ServiceProvider _provider;

    // The default lock timeout is long enough that only a test that wants "busy" gets it.
    public BookingHarness(
        string appConnectionString, int lockTimeoutMs = 5000, int maxPoolSize = 80, ILoggerProvider? alsoLogTo = null)
    {
        _provider = new ServiceCollection()
            .AddLogging(logging =>
            {
                logging.AddProvider(Logs);
                if (alsoLogTo is not null)
                {
                    logging.AddProvider(alsoLogTo);
                }
            })
            .AddPersistence(new PersistenceOptions
            {
                ConnectionString = appConnectionString,
                LockTimeoutMs = lockTimeoutMs,
                MaxPoolSize = maxPoolSize,
            })
            .BuildServiceProvider();
    }

    public CapturingLoggerProvider Logs { get; } = new();

    public NpgsqlDataSource DataSource => _provider.GetRequiredService<NpgsqlDataSource>();

    public IAppointmentReader Appointments => _provider.GetRequiredService<IAppointmentReader>();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>A new booking: by default C1's V1, an Oil Change at D1 at 09:00 under a new key.</summary>
    public async Task<BookingTransactionRequest> RequestAsync(
        Guid? customerId = null,
        Guid? vehicleId = null,
        Guid? serviceTypeId = null,
        Guid? dealershipId = null,
        DateTimeOffset? startAt = null,
        string? key = null)
    {
        var command = new CreateAppointmentCommand(
            key ?? Guid.NewGuid().ToString(),
            customerId ?? SeedIds.C1,
            vehicleId ?? SeedIds.V1,
            serviceTypeId ?? SeedIds.OilChange,
            dealershipId ?? SeedIds.D1,
            startAt ?? Nine);

        var references = _provider.GetRequiredService<IReferenceDataReader>();
        var data = await references.LoadAsync(command, Cancellation);
        var serviceType = data.ServiceType!;

        return new BookingTransactionRequest(
            command,
            serviceType,
            ServiceInterval.From(command.StartAt, serviceType.DurationMinutes),
            RequestFingerprint.Compute(
                command.CustomerId, command.VehicleId, command.ServiceTypeId, command.DealershipId, command.StartAt),
            await references.LoadResourcesAsync(command.DealershipId, command.ServiceTypeId, Cancellation),
            Guid.CreateVersion7());
    }

    public Task<BookingTransactionResult> ExecuteAsync(BookingTransactionRequest request) =>
        _provider.GetRequiredService<IBookingTransaction>().ExecuteAsync(request);

    public ValueTask DisposeAsync() => _provider.DisposeAsync();

    /// <summary>A committed Oil Change of someone else's vehicle, from <paramref name="startAt"/> for an hour.</summary>
    public static async Task BookOtherVehicleAsync(
        string ownerConnectionString, Guid bayId, Guid technicianId, DateTimeOffset startAt)
    {
        var (customer, vehicle) = await TestData.AddCustomerWithVehicleAsync(ownerConnectionString);
        await TestData.InsertAppointmentAsync(
            ownerConnectionString, Guid.CreateVersion7(), customer, vehicle, SeedIds.OilChange,
            SeedIds.D1, bayId, technicianId, startAt, startAt.AddHours(1));
    }

    public static Task<long> CountAsync(string ownerConnectionString) =>
        Db.ScalarAsync<long>(ownerConnectionString, "SELECT count(*) FROM appointment");

    public static Task<long> CountForKeyAsync(string ownerConnectionString, string key) =>
        Db.ScalarAsync<long>(
            ownerConnectionString, "SELECT count(*) FROM appointment WHERE idempotency_key = @key", ("key", key));
}
