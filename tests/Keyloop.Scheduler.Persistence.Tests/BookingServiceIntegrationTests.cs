using Dapper;
using Keyloop.Scheduler.Application;
using Keyloop.Scheduler.Domain;
using Keyloop.Scheduler.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Xunit;
using static Keyloop.Scheduler.Persistence.Tests.BookingHarness;

namespace Keyloop.Scheduler.Persistence.Tests;

// The T4/T5 integration gate (docs/plan/T5-application.md): the real BookingService over the real
// adapters, for what its own tests could only assume of them with fake ports (I-A to I-H).
[Trait("Category", "Integration")]
public sealed class BookingServiceIntegrationTests : IAsyncLifetime
{
    private static readonly TimeSpan Hold = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan Ceiling = TimeSpan.FromSeconds(4);

    private readonly PostgresFixture _fixture;
    private readonly RecordingSink _sink = new();
    private readonly ServiceProvider _provider;

    public BookingServiceIntegrationTests(PostgresFixture fixture)
    {
        _fixture = fixture;
        _provider = new ServiceCollection()
            .AddLogging()
            .AddPersistence(new PersistenceOptions
            {
                ConnectionString = fixture.AppConnectionString,
                LockTimeoutMs = 5000,
            })
            .AddSingleton<IBookingOutcomeSink>(_sink)
            // 06:00 on the Monday of the test-clock baseline (docs/plan/README.md).
            .AddSingleton<TimeProvider>(new FakeClock(Nine.AddHours(-3)))
            .AddSingleton<BookingService>()
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });
    }

    private string Owner => _fixture.OwnerConnectionString;

    private string App => _fixture.AppConnectionString;

    private BookingService Service => _provider.GetRequiredService<BookingService>();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await _fixture.ResetAsync();

    public ValueTask DisposeAsync() => _provider.DisposeAsync();

    [Fact]
    // I-A, I-D, I-F
    public async Task Create__BookedThenRetriedThenKeyReused__ReplaysTheStoredBooking()
    {
        var command = Command();

        var first = Assert.IsType<BookingOutcome.Created>(await CreateAsync(command));
        var retry = Assert.IsType<BookingOutcome.Created>(await CreateAsync(command));
        var reused = await CreateAsync(command with { StartAt = Nine.AddHours(2) });

        Assert.Equal(first.Appointment, retry.Appointment);
        Assert.IsType<BookingOutcome.KeyReused>(reused);
        Assert.Equal(
            [BookingOutcomeKind.Confirmed, BookingOutcomeKind.Replayed, BookingOutcomeKind.KeyReused],
            _sink.Records.Select(record => record.Outcome));
        // The retry and the reuse were answered by the lookup, which never asks for the lock. The
        // transaction's own key check would give the same outcomes, with a wait.
        Assert.All(_sink.Records.Skip(1), record => Assert.Equal(TimeSpan.Zero, record.LockWait));

        // The ID given out is the stored row's.
        var stored = await _provider.GetRequiredService<IAppointmentReader>()
            .GetByIdAsync(first.Appointment.Id, Cancellation);
        Assert.Equal(first.Appointment, stored);
        Assert.Equal(7, first.Appointment.Id.Version);

        // DateTime equality ignores Kind, so each source of a view is checked: new, replay and fetch.
        foreach (var view in new[] { first.Appointment, retry.Appointment, stored! })
        {
            Assert.Equal(DateTimeKind.Utc, view.StartAtUtc.Kind);
            Assert.Equal(DateTimeKind.Utc, view.EndAtUtc.Kind);
        }

        Assert.Equal(DateTimeKind.Utc, _sink.Records[1].EndAtUtc?.Kind);
    }

    [Fact]
    // I-B
    public async Task Create__UnknownServiceTypeAndDealership__RejectedForBoth()
    {
        var unknown = new Guid("11111111-1111-7111-8111-111111111111");

        var outcome = await CreateAsync(Command() with { ServiceTypeId = unknown, DealershipId = unknown });

        var rejected = Assert.IsType<BookingOutcome.Rejected>(outcome);
        Assert.Equal(
            [BookingRuleCode.ServiceTypeNotFound, BookingRuleCode.DealershipNotFound], rejected.Rules);
    }

    [Fact]
    // I-C: the seed closes D1 on Sunday. The Monday window is used by every confirmed booking here.
    public async Task Create__ClosedDay__RejectedOutsideOpeningHours()
    {
        var outcome = await CreateAsync(Command() with { StartAt = Nine.AddDays(6) });

        var rejected = Assert.IsType<BookingOutcome.Rejected>(outcome);
        Assert.Equal([BookingRuleCode.OutsideOpeningHours], rejected.Rules);
    }

    [Fact]
    // I-E: an outcome comes back as a value, with the wait that was really spent on the lock.
    public async Task Create__WaitedForTheLock__ConfirmedAndRecordsTheMeasuredWait()
    {
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await holder.LockDealershipAsync(SeedIds.D1);
        var booking = CreateAsync(Command());
        await PgActivity.WaitForBlockedAppSessionAsync(App, TimeSpan.FromSeconds(5));
        var held = await HeldTransaction.HoldAsync(Hold);
        await holder.CommitAsync();

        Assert.IsType<BookingOutcome.Created>(await booking);

        var record = Assert.Single(_sink.Records);
        Assert.Equal(BookingOutcomeKind.Confirmed, record.Outcome);
        Assert.InRange(record.LockWait ?? TimeSpan.Zero, held, Ceiling);
    }

    [Theory]
    // I-E: the key check under the lock reports the wait too. It runs on the transaction itself,
    // because the service's own lookup would answer a stored key before any lock.
    [InlineData(0)]
    [InlineData(2)]
    public async Task Execute__StoredKeyFoundAfterALockWait__AnswersWithTheMeasuredWait(int hoursLater)
    {
        await using var harness = new BookingHarness(App);
        var original = await harness.RequestAsync();
        await harness.ExecuteAsync(original);
        var retry = await harness.RequestAsync(
            startAt: Nine.AddHours(hoursLater), key: original.Command.IdempotencyKey);
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await holder.LockDealershipAsync(SeedIds.D1);
        var booking = harness.ExecuteAsync(retry);
        await PgActivity.WaitForBlockedAppSessionAsync(App, TimeSpan.FromSeconds(5));
        var held = await HeldTransaction.HoldAsync(Hold);
        await holder.CommitAsync();

        var result = await booking;

        Assert.IsType(
            hoursLater == 0
                ? typeof(BookingTransactionResult.Replayed)
                : typeof(BookingTransactionResult.KeyReused),
            result);
        Assert.InRange(result.LockWait, held, Ceiling);
    }

    [Fact]
    // I-G: the wait travels from the failed transaction into the outcome record.
    public async Task Create__SessionEndedDuringTheLockWait__RecordsErrorWithThatWait()
    {
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await holder.LockDealershipAsync(SeedIds.D1);
        var booking = CreateAsync(Command());
        await PgActivity.WaitForBlockedAppSessionAsync(App, TimeSpan.FromSeconds(5));
        var held = await HeldTransaction.HoldAsync(Hold);
        await using (var killer = new NpgsqlConnection(App))
        {
            await killer.OpenAsync(Cancellation);
            await killer.ExecuteAsync("""
                SELECT pg_terminate_backend(pid) FROM pg_stat_activity
                WHERE usename = 'scheduler_app' AND datname = current_database() AND wait_event_type = 'Lock'
                """);
        }

        await Assert.ThrowsAsync<PostgresException>(() => booking);

        var record = Assert.Single(_sink.Records);
        Assert.Equal(BookingOutcomeKind.Error, record.Outcome);
        Assert.InRange(record.LockWait ?? TimeSpan.Zero, held, Ceiling);
    }

    [Fact]
    // I-H: a real read, blocked in the database, cancelled by a client that gives up.
    public async Task Create__ClientDisconnectsWhileAReadIsBlocked__RecordedAsCancelled()
    {
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await holder.ExecuteAsync("LOCK TABLE appointment IN ACCESS EXCLUSIVE MODE");
        using var client = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        var booking = Service.CreateAsync(Command(), client.Token, client.Token);
        await PgActivity.WaitForBlockedAppSessionAsync(App, TimeSpan.FromSeconds(5));

        await client.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => booking);

        var record = Assert.Single(_sink.Records);
        Assert.Equal(BookingOutcomeKind.Cancelled, record.Outcome);
        Assert.Equal(TimeSpan.Zero, record.LockWait);
    }

    [Fact]
    // The whole path with broken logging: the caller still gets "busy", and it's recorded as such.
    public async Task Create__LockTimeoutWhilePersistenceLoggingThrows__BusyAndRecordedAsBusy()
    {
        using var error = new CapturedStandardError();
        await using var provider = new ServiceCollection()
            .AddLogging(logging => logging.AddProvider(new ThrowingLoggerProvider()))
            .AddPersistence(new PersistenceOptions { ConnectionString = App, LockTimeoutMs = 500 })
            .AddSingleton<IBookingOutcomeSink>(_sink)
            .AddSingleton<TimeProvider>(new FakeClock(Nine.AddHours(-3)))
            .AddSingleton<BookingService>()
            .BuildServiceProvider();
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await holder.LockDealershipAsync(SeedIds.D1);

        var outcome = await provider.GetRequiredService<BookingService>()
            .CreateAsync(Command(), Cancellation, CancellationToken.None);

        Assert.IsType<BookingOutcome.Busy>(outcome);
        var record = Assert.Single(_sink.Records);
        Assert.Equal(BookingOutcomeKind.Busy, record.Outcome);
        Assert.True(record.LockWait > TimeSpan.Zero);
    }

    [Theory]
    // I-H: every statement of every read the Api can cancel. Locking the table makes the read stop
    // at the first of its statements that needs it.
    [InlineData("GetById", "appointment")]
    [InlineData("FindByKey", "appointment")]
    [InlineData("Load", "customer")]
    [InlineData("Load", "service_type")]
    [InlineData("Load", "dealership")]
    [InlineData("GetOpeningHours", "dealership_opening_hours")]
    [InlineData("LoadResources", "service_bay")]
    [InlineData("LoadResources", "technician_qualification")]
    public async Task Reader__TokenCancelledWhileBlocked__ThrowsOperationCanceled(string read, string table)
    {
        var appointments = _provider.GetRequiredService<IAppointmentReader>();
        var references = _provider.GetRequiredService<IReferenceDataReader>();
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await holder.ExecuteAsync($"LOCK TABLE {table} IN ACCESS EXCLUSIVE MODE");
        using var request = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        var reading = read switch
        {
            "GetById" => (Task)appointments.GetByIdAsync(Guid.CreateVersion7(), request.Token),
            "FindByKey" => appointments.FindByIdempotencyKeyAsync(Guid.NewGuid().ToString(), request.Token),
            "Load" => references.LoadAsync(Command(), request.Token),
            "GetOpeningHours" => references.GetOpeningHoursAsync(SeedIds.D1, 1, request.Token),
            "LoadResources" => references.LoadResourcesAsync(SeedIds.D1, SeedIds.OilChange, request.Token),
            _ => throw new ArgumentOutOfRangeException(nameof(read), read, message: null),
        };
        await PgActivity.WaitForBlockedAppSessionAsync(App, TimeSpan.FromSeconds(5));

        await request.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reading);
    }

    private Task<BookingOutcome> CreateAsync(CreateAppointmentCommand command) =>
        Service.CreateAsync(command, Cancellation, CancellationToken.None);

    private static CreateAppointmentCommand Command() => new(
        Guid.NewGuid().ToString(), SeedIds.C1, SeedIds.V1, SeedIds.OilChange, SeedIds.D1, Nine);

    private sealed class RecordingSink : IBookingOutcomeSink
    {
        public List<BookingOutcomeFacts> Records { get; } = [];

        public void Record(BookingOutcomeFacts facts) => Records.Add(facts);
    }
}
