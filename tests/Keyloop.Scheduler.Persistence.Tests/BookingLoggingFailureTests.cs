using Keyloop.Scheduler.Application;
using Keyloop.Scheduler.Domain;
using Keyloop.Scheduler.TestSupport;
using Xunit;
using static Keyloop.Scheduler.Persistence.Tests.BookingHarness;

namespace Keyloop.Scheduler.Persistence.Tests;

// Telemetry never changes a booking's outcome (code-layout §4). Each test takes a path that logs,
// with a logging provider that throws, and expects what a working logger would have given.
[Trait("Category", "Integration")]
public sealed class BookingLoggingFailureTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string Rollback = "ROLLBACK";

    private readonly ThrowingLoggerProvider _broken = new();
    private readonly CapturedStandardError _error = new();

    private string Owner => fixture.OwnerConnectionString;

    private string App => fixture.AppConnectionString;

    public async ValueTask InitializeAsync() => await fixture.ResetAsync();

    public ValueTask DisposeAsync()
    {
        _error.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    // ADR 0007 rule 4: a lock timeout is "busy", never a server error.
    public async Task Execute__LockTimeoutAndLoggerThrows__StillBusy()
    {
        await using var harness = new BookingHarness(App, lockTimeoutMs: 500, alsoLogTo: _broken);
        var request = await harness.RequestAsync();
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await holder.LockDealershipAsync(SeedIds.D1);

        var result = await harness.ExecuteAsync(request);

        Assert.IsType<BookingTransactionResult.Busy>(result);
        AssertLoggingFailed(writes: 1, "LockTimedOut");
    }

    [Fact]
    public async Task Execute__MissingLockRowAndLoggerThrows__StillThrowsTheMissingRow()
    {
        await using var isolated = await fixture.CreateIsolatedDatabaseAsync();
        await ExecuteAsOwnerAsync(
            isolated.OwnerConnectionString,
            $"DELETE FROM dealership_booking_lock WHERE dealership_id = '{SeedIds.D1}'");
        await using var harness = new BookingHarness(isolated.AppConnectionString, alsoLogTo: _broken);
        var request = await harness.RequestAsync();

        await Assert.ThrowsAsync<LockRowMissingException>(() => harness.ExecuteAsync(request));

        AssertLoggingFailed(writes: 1, "LockRowMissing");
    }

    [Fact]
    public async Task Execute__LockProtocolViolationAndLoggerThrows__StillThrowsTheViolation()
    {
        await using var harness = new BookingHarness(App, alsoLogTo: _broken);
        var request = await harness.RequestAsync();
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await holder.InsertAsync(
            SeedIds.D1, SeedIds.D1_B1, SeedIds.D1_T3, await TestData.AddCustomerWithVehicleAsync(Owner));

        await Assert.ThrowsAsync<LockProtocolViolationException>(
            () => holder.CommitOnceBlockedAsync(harness.ExecuteAsync(request), App));

        AssertLoggingFailed(writes: 1, "LockProtocolViolated");
    }

    [Fact]
    public async Task Execute__ConstraintViolationAndLoggerThrows__StillThrowsTheDatabaseError()
    {
        await using var harness = new BookingHarness(App, alsoLogTo: _broken);
        var request = await harness.RequestAsync();
        var empty = request with { Interval = new ServiceInterval(Nine.UtcDateTime, Nine.UtcDateTime) };

        var error = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => harness.ExecuteAsync(empty));

        Assert.Equal("appointment_interval_ck", error.ConstraintName);
        AssertLoggingFailed(writes: 1, "DatabaseError");
    }

    [Fact]
    // ADR 0007 rule 2b: neither a failed rollback nor its log may replace the original error, so the
    // conflict still gets its outcome.
    public async Task Execute__FailedRollbackAndLoggerThrows__SameOutcome()
    {
        await using var network = new FaultyNetwork(App);
        await using var harness = new BookingHarness(network.ConnectionString, alsoLogTo: _broken);
        var request = await harness.RequestAsync();
        network.CutAt(Rollback);
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await holder.InsertAsync(SeedIds.D2, SeedIds.D2_B1, SeedIds.D2_T1, (SeedIds.C1, SeedIds.V1));

        var result = await holder.CommitOnceBlockedAsync(harness.ExecuteAsync(request), App);

        var unavailable = Assert.IsType<BookingTransactionResult.Unavailable>(result);
        Assert.Equal([AvailabilityReason.VehicleAlreadyBooked], unavailable.Reasons);
        AssertLoggingFailed(writes: 2, "RollbackFailed", "ConflictAfterFailedRollback");
    }

    [Fact]
    public async Task Execute__FailedLookupAfterAConflictAndLoggerThrows__StillThrowsTheConflict()
    {
        await using var network = new FaultyNetwork(App);
        await using var harness = new BookingHarness(
            network.ConnectionString, maxPoolSize: 1, alsoLogTo: _broken);
        var request = await harness.RequestAsync();
        network.CutAt(Rollback, thenRefuseConnections: true);
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await holder.InsertAsync(SeedIds.D2, SeedIds.D2_B1, SeedIds.D2_T1, (SeedIds.C1, SeedIds.V1));

        var error = await Assert.ThrowsAsync<Npgsql.PostgresException>(
            () => holder.CommitOnceBlockedAsync(harness.ExecuteAsync(request), App));

        Assert.Equal("appointment_vehicle_no_overlap", error.ConstraintName);
        AssertLoggingFailed(writes: 3, "ConflictLookupFailed");
    }

    [Fact]
    // A trigger reports the key as used while no row has it, which real traffic can't arrange.
    public async Task Execute__UnexpectedConflictAndLoggerThrows__StillThrowsIt()
    {
        await using var isolated = await fixture.CreateIsolatedDatabaseAsync();
        await ExecuteAsOwnerAsync(isolated.OwnerConnectionString, """
            CREATE FUNCTION report_key_as_used() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                RAISE EXCEPTION 'scripted'
                    USING ERRCODE = 'unique_violation', CONSTRAINT = 'appointment_idempotency_key_uq';
            END $$;
            CREATE TRIGGER report_key_as_used BEFORE INSERT ON appointment
                FOR EACH ROW EXECUTE FUNCTION report_key_as_used();
            """);
        await using var harness = new BookingHarness(isolated.AppConnectionString, alsoLogTo: _broken);
        var request = await harness.RequestAsync();

        var failure = await Assert.ThrowsAsync<UnexpectedInsertConflictException>(
            () => harness.ExecuteAsync(request));

        Assert.True(FailedTransactionLockWait.Find(failure) > TimeSpan.Zero);
        AssertLoggingFailed(writes: 1, "UnexpectedConflict");
    }

    private static async Task ExecuteAsOwnerAsync(string ownerConnectionString, string sql)
    {
        await using var transaction = await HeldTransaction.BeginAsync(ownerConnectionString);
        await transaction.ExecuteAsync(sql);
        await transaction.CommitAsync();
    }

    // The path really did log, and each lost record is named on standard error.
    private void AssertLoggingFailed(int writes, params string[] lost)
    {
        Assert.Equal(writes, _broken.Writes);
        Assert.All(lost, name => Assert.Contains(name, _error.Text, StringComparison.Ordinal));
    }
}
