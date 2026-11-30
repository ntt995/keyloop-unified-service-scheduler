using System.Diagnostics;
using Dapper;
using Keyloop.Scheduler.Application;
using Keyloop.Scheduler.Domain;
using Keyloop.Scheduler.TestSupport;
using Microsoft.Extensions.Logging;
using Npgsql;
using Xunit;
using static Keyloop.Scheduler.Persistence.Tests.BookingHarness;

namespace Keyloop.Scheduler.Persistence.Tests;

// Every row of data-model §6 that a database error can reach. Each second session here skips the
// dealership lock or books at the other dealership, which is how an error gets past the checks
// made under the lock.
[Trait("Category", "Integration")]
public sealed class BookingErrorMappingTests(PostgresFixture fixture) : IAsyncLifetime
{
    private readonly BookingHarness _harness = new(fixture.AppConnectionString);

    private string Owner => fixture.OwnerConnectionString;

    private string App => fixture.AppConnectionString;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await fixture.ResetAsync();

    public ValueTask DisposeAsync() => _harness.DisposeAsync();

    [Theory]
    // T4-13 (AC 6): a bay or a technician overlap means the lock was skipped. The holder takes B1
    // with T3, or B2 with T1, and the booking picks B1 with T1.
    [InlineData(true)]
    [InlineData(false)]
    public async Task Execute__OverlapThatBypassedTheLock__LockProtocolViolation(bool sameBay)
    {
        var request = await _harness.RequestAsync();
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await holder.InsertAsync(
            SeedIds.D1,
            sameBay ? SeedIds.D1_B1 : SeedIds.D1_B2,
            sameBay ? SeedIds.D1_T3 : SeedIds.D1_T1,
            await TestData.AddCustomerWithVehicleAsync(Owner));

        await Assert.ThrowsAsync<LockProtocolViolationException>(
            () => holder.CommitOnceBlockedAsync(_harness.ExecuteAsync(request), App));

        var logged = Assert.Single(PersistenceLogs());
        Assert.Equal(LogLevel.Error, logged.Level);
        Assert.Equal(
            sameBay ? "appointment_bay_no_overlap" : "appointment_technician_no_overlap",
            logged.State["Constraint"]);
        await AssertNothingStoredOrLeftBehindAsync(request);
    }

    [Fact]
    // T4-14 (V-08, V-47): the vehicle is booked at D2, under another lock. This also shows that an
    // exclusion check waits for the other transaction.
    public async Task Execute__VehicleBookedElsewhereInFlight__VehicleAlreadyBooked()
    {
        var request = await _harness.RequestAsync();
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await holder.InsertAsync(SeedIds.D2, SeedIds.D2_B1, SeedIds.D2_T1, (SeedIds.C1, SeedIds.V1));

        var result = await holder.CommitOnceBlockedAsync(_harness.ExecuteAsync(request), App);

        var unavailable = Assert.IsType<BookingTransactionResult.Unavailable>(result);
        Assert.Equal([AvailabilityReason.VehicleAlreadyBooked], unavailable.Reasons);
        // An outcome decided after a conflict reports the lock wait too.
        Assert.True(unavailable.LockWait > TimeSpan.Zero);
        await AssertNothingStoredOrLeftBehindAsync(request);
    }

    [Fact]
    // T4-15 (V-04): the same key, used at D2 for another vehicle.
    public async Task Execute__KeyTakenElsewhereInFlight__KeyReused()
    {
        var request = await _harness.RequestAsync();
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await holder.InsertAsync(
            SeedIds.D2, SeedIds.D2_B1, SeedIds.D2_T1, await TestData.AddCustomerWithVehicleAsync(Owner),
            key: request.Command.IdempotencyKey);

        var result = await holder.CommitOnceBlockedAsync(_harness.ExecuteAsync(request), App);

        Assert.IsType<BookingTransactionResult.KeyReused>(result);
        Assert.True(result.LockWait > TimeSpan.Zero);
        Assert.Equal(1, await CountForKeyAsync(Owner, request.Command.IdempotencyKey));
        Assert.Equal(0, await PgActivity.CountIdleInTransactionAsync(App));
    }

    [Fact]
    // T4-16: a writer that skips the lock stores the identical request first.
    public async Task Execute__SameRequestStoredByAWriterThatSkippedTheLock__Replayed()
    {
        var request = await _harness.RequestAsync();
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await holder.InsertAsync(
            SeedIds.D1, SeedIds.D1_B2, SeedIds.D1_T2, (SeedIds.C1, SeedIds.V1),
            key: request.Command.IdempotencyKey, fingerprint: request.Fingerprint);

        var result = await holder.CommitOnceBlockedAsync(_harness.ExecuteAsync(request), App);

        var replayed = Assert.IsType<BookingTransactionResult.Replayed>(result);
        Assert.True(replayed.LockWait > TimeSpan.Zero);
        Assert.Equal(SeedIds.D1_B2, replayed.Appointment.ServiceBay.Id);
        Assert.Equal(SeedIds.D1_T2, replayed.Appointment.Technician.Id);
        Assert.Equal(1, await CountAsync(Owner));
    }

    [Theory]
    // T4-17 (AC 5, V-18, V-47): one insert breaks the unique key and the vehicle constraint.
    // PostgreSQL names only one, and which one depends on the order they were created in.
    [InlineData(false, "23505")]
    [InlineData(true, "23P01")]
    public async Task Execute__KeyAndVehicleBothTaken__KeyReusedWhicheverErrorIsReported(
        bool uniqueKeyCreatedLast, string reportedByPostgres)
    {
        await using var isolated = await fixture.CreateIsolatedDatabaseAsync();
        if (uniqueKeyCreatedLast)
        {
            await using var alter = await HeldTransaction.BeginAsync(isolated.OwnerConnectionString);
            await alter.ExecuteAsync("""
                ALTER TABLE appointment DROP CONSTRAINT appointment_idempotency_key_uq;
                ALTER TABLE appointment ADD CONSTRAINT appointment_idempotency_key_uq UNIQUE (idempotency_key);
                """);
            await alter.CommitAsync();
        }

        await using var harness = new BookingHarness(isolated.AppConnectionString);
        var request = await harness.RequestAsync();
        await using var holder = await HeldTransaction.BeginAsync(isolated.OwnerConnectionString);
        await holder.InsertAsync(
            SeedIds.D2, SeedIds.D2_B1, SeedIds.D2_T1, (SeedIds.C1, SeedIds.V1),
            key: request.Command.IdempotencyKey);

        var result = await holder.CommitOnceBlockedAsync(
            harness.ExecuteAsync(request), isolated.AppConnectionString);

        Assert.IsType<BookingTransactionResult.KeyReused>(result);
        // The two cases really are different: the same row, inserted again, draws a different error.
        var again = await Assert.ThrowsAsync<PostgresException>(() => TestData.InsertAppointmentAsync(
            isolated.OwnerConnectionString, Guid.CreateVersion7(), SeedIds.C1, SeedIds.V1, SeedIds.OilChange,
            SeedIds.D1, SeedIds.D1_B1, SeedIds.D1_T1, Nine, Nine.AddHours(1),
            idempotencyKey: request.Command.IdempotencyKey));
        Assert.Equal(reportedByPostgres, again.SqlState);
    }

    [Fact]
    // T4-17, the control: the same vehicle under another key.
    public async Task Execute__OnlyTheVehicleTaken__VehicleAlreadyBooked()
    {
        var request = await _harness.RequestAsync();
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await holder.InsertAsync(
            SeedIds.D2, SeedIds.D2_B1, SeedIds.D2_T1, (SeedIds.C1, SeedIds.V1), key: Guid.NewGuid().ToString());

        var result = await holder.CommitOnceBlockedAsync(_harness.ExecuteAsync(request), App);

        var unavailable = Assert.IsType<BookingTransactionResult.Unavailable>(result);
        Assert.Equal([AvailabilityReason.VehicleAlreadyBooked], unavailable.Reasons);
    }

    [Fact]
    // T4-23 (V-47): the lock timeout also bounds a wait that no statement asked for. The insert
    // waits on the exclusion check, and the holder never commits.
    public async Task Execute__InsertWaitsPastTheLockTimeout__Busy()
    {
        await using var harness = new BookingHarness(App, lockTimeoutMs: 500);
        var request = await harness.RequestAsync();
        BookingTransactionResult result;
        TimeSpan took;
        await using (var holder = await HeldTransaction.BeginAsync(Owner))
        {
            await holder.InsertAsync(SeedIds.D2, SeedIds.D2_B1, SeedIds.D2_T1, (SeedIds.C1, SeedIds.V1));

            var clock = Stopwatch.StartNew();
            result = await harness.ExecuteAsync(request);
            took = clock.Elapsed;
        }

        var busy = Assert.IsType<BookingTransactionResult.Busy>(result);
        Assert.InRange(took, TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(1500));
        // The dealership lock was free. LockWait reports only that wait.
        Assert.InRange(busy.LockWait, TimeSpan.Zero, TimeSpan.FromMilliseconds(400));
        await AssertNothingStoredOrLeftBehindAsync(request);
    }

    [Theory]
    // T4-24 (V-29): requests that Application would never build. They are bugs, so they surface.
    [InlineData(true, "23503", "appointment_technician_qualified_fk")]
    [InlineData(false, "23514", "appointment_interval_ck")]
    public async Task Execute__RequestThatBreaksAConstraint__ThrowsTheDatabaseError(
        bool unqualifiedTechnician, string sqlState, string constraint)
    {
        var request = unqualifiedTechnician
            ? await UnqualifiedTechnicianAsync()
            : await EmptyIntervalAsync();

        var error = await Assert.ThrowsAsync<PostgresException>(() => _harness.ExecuteAsync(request));

        Assert.Equal(sqlState, error.SqlState);
        Assert.Equal(constraint, error.ConstraintName);
        Assert.True(FailedTransactionLockWait.Find(error) > TimeSpan.Zero);
        var logged = Assert.Single(PersistenceLogs());
        Assert.Equal(LogLevel.Error, logged.Level);
        Assert.Equal(constraint, logged.State["Constraint"]);
        await AssertNothingStoredOrLeftBehindAsync(request);
    }

    [Fact]
    // ADR 0007 rule 2b: a rollback that fails is logged and never replaces the original error.
    // Ending the booking's own session while it waits breaks its connection.
    public async Task Execute__ConnectionKilledMidBooking__OriginalErrorSurvivesTheFailedRollback()
    {
        var request = await _harness.RequestAsync();
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await holder.LockDealershipAsync(SeedIds.D1);
        var booking = _harness.ExecuteAsync(request);
        await PgActivity.WaitForBlockedAppSessionAsync(App, TimeSpan.FromSeconds(5));

        await using (var killer = new NpgsqlConnection(App))
        {
            await killer.OpenAsync(Cancellation);
            await killer.ExecuteAsync("""
                SELECT pg_terminate_backend(pid) FROM pg_stat_activity
                WHERE usename = 'scheduler_app' AND datname = current_database() AND wait_event_type = 'Lock'
                """);
        }

        var error = await Assert.ThrowsAsync<PostgresException>(() => booking);

        Assert.Equal(PostgresErrorCodes.AdminShutdown, error.SqlState);
        Assert.Equal(
            ["BookingRollbackFailed", "BookingDatabaseError"],
            PersistenceLogs().Select(entry => entry.EventId.Name));
        Assert.All(PersistenceLogs(), entry => Assert.Equal(LogLevel.Error, entry.Level));
        await AssertNothingStoredOrLeftBehindAsync(request);
    }

    private async Task<BookingTransactionRequest> UnqualifiedTechnicianAsync()
    {
        var request = await _harness.RequestAsync(serviceTypeId: SeedIds.BrakeService);
        return request with
        {
            Resources = request.Resources with { QualifiedTechnicians = [new Resource(SeedIds.D1_T2, "T2")] },
        };
    }

    private async Task<BookingTransactionRequest> EmptyIntervalAsync()
    {
        var request = await _harness.RequestAsync();
        return request with { Interval = new ServiceInterval(Nine.UtcDateTime, Nine.UtcDateTime) };
    }

    private async Task AssertNothingStoredOrLeftBehindAsync(BookingTransactionRequest request)
    {
        Assert.Equal(0, await CountForKeyAsync(Owner, request.Command.IdempotencyKey));
        Assert.Equal(0, await PgActivity.CountIdleInTransactionAsync(App));
    }

    // The shared harness logs for every test in this class; xUnit makes a new one per test.
    private IReadOnlyList<CapturedLog> PersistenceLogs() =>
    [
        .. _harness.Logs.Entries.Where(
            entry => entry.Category.StartsWith("Keyloop.Scheduler.Persistence.", StringComparison.Ordinal)),
    ];
}
