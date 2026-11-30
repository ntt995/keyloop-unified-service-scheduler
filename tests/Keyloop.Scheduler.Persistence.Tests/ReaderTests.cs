using System.Security.Cryptography;
using Keyloop.Scheduler.Application;
using Keyloop.Scheduler.Domain;
using Keyloop.Scheduler.TestSupport;
using Npgsql;
using Xunit;

namespace Keyloop.Scheduler.Persistence.Tests;

// Statements 1 to 3 and fetch by ID, read as scheduler_app from the real schema and seed.
[Trait("Category", "Integration")]
public sealed class ReaderTests(PostgresFixture fixture) : IAsyncLifetime
{
    private static readonly Guid Unknown = new("11111111-1111-7111-8111-111111111111");
    private static readonly DateTimeOffset NineUtc = new(2027, 1, 11, 9, 0, 0, TimeSpan.Zero);

    private readonly NpgsqlDataSource _dataSource = NpgsqlDataSource.Create(fixture.AppConnectionString);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private AppointmentReader Appointments => new(_dataSource);

    private ReferenceDataReader References => new(_dataSource);

    public async ValueTask InitializeAsync() => await fixture.ResetAsync();

    public ValueTask DisposeAsync() => _dataSource.DisposeAsync();

    [Fact]
    // T4-01
    public async Task GetById__StoredAppointment__EveryFieldOfTheRepresentation()
    {
        var id = Guid.CreateVersion7();
        await InsertAsync(id, key: Guid.NewGuid().ToString(), fingerprint: null);

        var view = await Appointments.GetByIdAsync(id, Cancellation);

        Assert.NotNull(view);
        Assert.Equal(Expected(id), view);
        Assert.Equal(DateTimeKind.Utc, view.StartAtUtc.Kind);
        Assert.Equal(DateTimeKind.Utc, view.EndAtUtc.Kind);
    }

    [Fact]
    // T4-01
    public async Task GetById__UnknownId__Null()
    {
        await InsertAsync(Guid.CreateVersion7(), key: Guid.NewGuid().ToString(), fingerprint: null);

        Assert.Null(await Appointments.GetByIdAsync(Unknown, Cancellation));
    }

    [Fact]
    // T4-02
    public async Task FindByIdempotencyKey__StoredKey__AppointmentAndFingerprint()
    {
        var id = Guid.CreateVersion7();
        var key = Guid.NewGuid().ToString();
        var fingerprint = RandomNumberGenerator.GetBytes(32);
        await InsertAsync(id, key, fingerprint);

        var stored = await Appointments.FindByIdempotencyKeyAsync(key, Cancellation);

        Assert.NotNull(stored);
        Assert.Equal(Expected(id), stored.Appointment);
        Assert.Equal(fingerprint, stored.Fingerprint);
    }

    [Fact]
    // T4-02
    public async Task FindByIdempotencyKey__UnknownKey__Null()
    {
        await InsertAsync(Guid.CreateVersion7(), key: Guid.NewGuid().ToString(), fingerprint: null);

        Assert.Null(await Appointments.FindByIdempotencyKeyAsync(Guid.NewGuid().ToString(), Cancellation));
    }

    [Fact]
    // T4-03
    public async Task Load__EverythingKnown__AllTrueAndTheFacts()
    {
        var data = await References.LoadAsync(Command(), Cancellation);

        Assert.Equal(
            new BookingReferenceData(
                CustomerExists: true,
                VehicleExists: true,
                VehicleOwnedByCustomer: true,
                new ServiceTypeFacts(SeedIds.OilChange, "OIL_CHANGE", "Oil Change", 60),
                new DealershipFacts(SeedIds.D1, "Europe/London")),
            data);
    }

    [Fact]
    // T4-03
    public async Task Load__UnknownCustomer__NoCustomerAndNotOwned()
    {
        var data = await References.LoadAsync(Command() with { CustomerId = Unknown }, Cancellation);

        Assert.False(data.CustomerExists);
        Assert.True(data.VehicleExists);
        Assert.False(data.VehicleOwnedByCustomer);
        Assert.NotNull(data.ServiceType);
        Assert.NotNull(data.Dealership);
    }

    [Fact]
    // T4-03
    public async Task Load__UnknownVehicle__NoVehicleAndNotOwned()
    {
        var data = await References.LoadAsync(Command() with { VehicleId = Unknown }, Cancellation);

        Assert.True(data.CustomerExists);
        Assert.False(data.VehicleExists);
        Assert.False(data.VehicleOwnedByCustomer);
    }

    [Fact]
    // T4-03
    public async Task Load__UnknownServiceType__NullServiceType()
    {
        var data = await References.LoadAsync(Command() with { ServiceTypeId = Unknown }, Cancellation);

        Assert.Null(data.ServiceType);
        Assert.NotNull(data.Dealership);
    }

    [Fact]
    // T4-03
    public async Task Load__UnknownDealership__NullDealership()
    {
        var data = await References.LoadAsync(Command() with { DealershipId = Unknown }, Cancellation);

        Assert.Null(data.Dealership);
        Assert.NotNull(data.ServiceType);
    }

    [Fact]
    // T4-03
    public async Task Load__VehicleOfAnotherCustomer__BothExistButNotOwned()
    {
        var data = await References.LoadAsync(Command() with { VehicleId = SeedIds.V2 }, Cancellation);

        Assert.True(data.CustomerExists);
        Assert.True(data.VehicleExists);
        Assert.False(data.VehicleOwnedByCustomer);
    }

    [Fact]
    // T4-04
    public async Task GetOpeningHours__OpenDay__ItsWindow()
    {
        var monday = await References.GetOpeningHoursAsync(SeedIds.D1, 1, Cancellation);

        Assert.Equal(new OpeningHours(1, new TimeOnly(8, 0), new TimeOnly(18, 0)), monday);
    }

    [Fact]
    // T4-04
    public async Task GetOpeningHours__ClosedDay__Null()
    {
        Assert.Null(await References.GetOpeningHoursAsync(SeedIds.D1, 7, Cancellation));
    }

    [Fact]
    // T4-04
    public async Task LoadResources__BrakeServiceAtD1__ItsBaysAndOnlyTheQualifiedTechnician()
    {
        var resources = await References.LoadResourcesAsync(SeedIds.D1, SeedIds.BrakeService, Cancellation);

        Assert.Equal([new Resource(SeedIds.D1_B1, "B1"), new Resource(SeedIds.D1_B2, "B2")], ByCode(resources.Bays));
        Assert.Equal([new Resource(SeedIds.D1_T1, "T1")], ByCode(resources.QualifiedTechnicians));
    }

    [Fact]
    // T4-04
    public async Task LoadResources__OilChangeAtD1__AllThreeTechnicians()
    {
        var resources = await References.LoadResourcesAsync(SeedIds.D1, SeedIds.OilChange, Cancellation);

        Assert.Equal(
            [new Resource(SeedIds.D1_T1, "T1"), new Resource(SeedIds.D1_T2, "T2"), new Resource(SeedIds.D1_T3, "T3")],
            ByCode(resources.QualifiedTechnicians));
    }

    [Fact]
    // T4-05
    public async Task ListDealershipTimeZones__Seed__BothDealerships()
    {
        var dealerships = await References.ListDealershipTimeZonesAsync(Cancellation);

        Assert.Equal(
            [new DealershipFacts(SeedIds.D1, "Europe/London"), new DealershipFacts(SeedIds.D2, "Europe/London")],
            dealerships.OrderBy(dealership => dealership.Id));
    }

    // Every value differs from the others of its kind, so two swapped columns can't go unnoticed.
    private Task InsertAsync(Guid id, string key, byte[]? fingerprint) => TestData.InsertAppointmentAsync(
        fixture.OwnerConnectionString, id, SeedIds.C2, SeedIds.V2, SeedIds.OilChange, SeedIds.D1,
        SeedIds.D1_B2, SeedIds.D1_T3, NineUtc, NineUtc.AddHours(1), idempotencyKey: key,
        requestFingerprint: fingerprint);

    private static AppointmentView Expected(Guid id) => new(
        id,
        "Confirmed",
        SeedIds.C2,
        SeedIds.V2,
        SeedIds.D1,
        new ServiceTypeRef(SeedIds.OilChange, "OIL_CHANGE", "Oil Change"),
        new ResourceRef(SeedIds.D1_B2, "B2"),
        new ResourceRef(SeedIds.D1_T3, "T3"),
        NineUtc.UtcDateTime,
        NineUtc.UtcDateTime.AddHours(1));

    private static CreateAppointmentCommand Command() => new(
        Guid.NewGuid().ToString(), SeedIds.C1, SeedIds.V1, SeedIds.OilChange, SeedIds.D1, NineUtc);

    private static IEnumerable<Resource> ByCode(IReadOnlyList<Resource> resources) =>
        resources.OrderBy(resource => resource.Code, StringComparer.Ordinal);
}
