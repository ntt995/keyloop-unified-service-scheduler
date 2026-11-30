using System.Diagnostics;
using Dapper;
using Keyloop.Scheduler.Application;
using Keyloop.Scheduler.Domain;
using Keyloop.Scheduler.Persistence.Tests.Schema;
using Keyloop.Scheduler.TestSupport;
using Microsoft.Extensions.Logging;
using Npgsql;
using Xunit;
using static Keyloop.Scheduler.Persistence.Tests.BookingHarness;

namespace Keyloop.Scheduler.Persistence.Tests;

// ADR 0005: the dealership lock, the isolation level and the bounded wait, each proven with a
// second session. Nothing sleeps: the tests wait until PostgreSQL says the booking is blocked.
[Trait("Category", "Integration")]
public sealed class BookingLockProtocolTests(PostgresFixture fixture) : IAsyncLifetime
{
    private static readonly TimeSpan LockTimeout = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan LockTimeoutCeiling = TimeSpan.FromMilliseconds(1500);

    private string Owner => fixture.OwnerConnectionString;

    private string App => fixture.AppConnectionString;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await fixture.ResetAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    // T4-09 (AC 1, V-10)
    public async Task Execute__WaitedForTheLock__SeesTheHoldersBookingAndAnswersUnavailable()
    {
        await using var harness = new BookingHarness(App);

        var result = await BookBehindTheLockHolderAsync(harness, Owner, App);

        var unavailable = Assert.IsType<BookingTransactionResult.Unavailable>(result);
        Assert.Equal([AvailabilityReason.NoBayAvailable], unavailable.Reasons);
        Assert.True(unavailable.LockWait > TimeSpan.Zero);
    }

    [Fact]
    // T4-10. No product code: this is why ADR 0005 rule 1 exists. Under Repeatable Read the waiter
    // keeps the snapshot from before the wait, so it can't see what the holder committed.
    public async Task CounterRun__RepeatableReadWaiter__SeesNothingAndHitsTheBackstop()
    {
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await holder.LockDealershipAsync(SeedIds.D1);
        await holder.InsertAsync(
            SeedIds.D1, SeedIds.D1_B2, SeedIds.D1_T2, await TestData.AddCustomerWithVehicleAsync(Owner));

        await using var waiter = new NpgsqlConnection(App);
        await waiter.OpenAsync(Cancellation);
        await using var transaction =
            await waiter.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, Cancellation);
        await waiter.ExecuteAsync("SELECT 1", transaction: transaction);
        var locking = waiter.QuerySingleAsync<int>(
            Sql.LockDealership, new { DealershipId = SeedIds.D1 }, transaction);
        await holder.CommitOnceBlockedAsync(locking, App);

        var seen = await waiter.ExecuteScalarAsync<long>(
            "SELECT count(*) FROM appointment WHERE dealership_id = @DealershipId",
            new { DealershipId = SeedIds.D1 },
            transaction);
        var (customer, vehicle) = await TestData.AddCustomerWithVehicleAsync(Owner);
        var error = await Assert.ThrowsAsync<PostgresException>(() => waiter.ExecuteAsync(
            Sql.InsertAppointment,
            new
            {
                Id = Guid.CreateVersion7(),
                CustomerId = customer,
                VehicleId = vehicle,
                ServiceTypeId = SeedIds.OilChange,
                DealershipId = SeedIds.D1,
                ServiceBayId = SeedIds.D1_B2,
                TechnicianId = SeedIds.D1_T3,
                StartAtUtc = Nine.UtcDateTime,
                EndAtUtc = Nine.UtcDateTime.AddHours(1),
                IdempotencyKey = Guid.NewGuid().ToString(),
                Fingerprint = new byte[32],
            },
            transaction));

        Assert.Equal(0, seen);
        Assert.Equal("23P01", error.SqlState);
        Assert.Equal("appointment_bay_no_overlap", error.ConstraintName);
    }

    [Fact]
    // T4-11 (AC 2, V-16, V-47). The role's default is the level that breaks the protocol.
    public async Task Execute__RoleDefaultIsRepeatableRead__StillReadCommitted()
    {
        await using var isolated = await fixture.CreateIsolatedDatabaseAsync();
        await Db.SqlStateOfAsync(
            isolated.AppConnectionString,
            $"ALTER ROLE scheduler_app IN DATABASE \"{isolated.Name}\" SET default_transaction_isolation = 'repeatable read'");
        await using var harness = new BookingHarness(isolated.AppConnectionString);
        // Without this, the test would prove nothing.
        await using (var probe = await harness.DataSource.OpenConnectionAsync(Cancellation))
        {
            Assert.Equal(
                "repeatable read",
                await probe.ExecuteScalarAsync<string>("SHOW default_transaction_isolation"));
        }

        var result = await BookBehindTheLockHolderAsync(
            harness, isolated.OwnerConnectionString, isolated.AppConnectionString);

        var unavailable = Assert.IsType<BookingTransactionResult.Unavailable>(result);
        Assert.Equal([AvailabilityReason.NoBayAvailable], unavailable.Reasons);
    }

    [Fact]
    // T4-12 (AC 3, V-13). One pooled connection, so SHOW afterwards runs on the booking's own.
    public async Task Execute__LockHeldPastTheTimeout__BusyWithNothingStoredOrLeftBehind()
    {
        await using var harness = new BookingHarness(App, lockTimeoutMs: 500, maxPoolSize: 1);
        var request = await harness.RequestAsync();
        BookingTransactionResult result;
        TimeSpan took;
        await using (var holder = await HeldTransaction.BeginAsync(Owner))
        {
            await holder.LockDealershipAsync(SeedIds.D1);

            var clock = Stopwatch.StartNew();
            result = await harness.ExecuteAsync(request);
            took = clock.Elapsed;
        }

        var busy = Assert.IsType<BookingTransactionResult.Busy>(result);
        Assert.InRange(took, LockTimeout, LockTimeoutCeiling);
        Assert.InRange(busy.LockWait, LockTimeout * 0.9, LockTimeoutCeiling);
        Assert.Equal(0, await CountForKeyAsync(Owner, request.Command.IdempotencyKey));
        Assert.Equal("0", await ShowLockTimeoutAsync(harness));
        Assert.Equal(0, await PgActivity.CountIdleInTransactionAsync(App));
        Assert.Equal(LogLevel.Warning, Assert.Single(PersistenceLogs(harness)).Level);
    }

    [Fact]
    // AC 3, ADR 0007 rule 2: SET LOCAL ends with the transaction. T4-12 can't show a plain SET
    // leaking: a rollback undoes it, and Npgsql resets a connection returned to its pool. So this
    // booking commits, with the reset switched off.
    public async Task Execute__CommittedBooking__LeavesNoLockTimeoutOnTheConnection()
    {
        var withoutReset = new NpgsqlConnectionStringBuilder(App) { NoResetOnClose = true }.ConnectionString;
        await using var harness = new BookingHarness(withoutReset, lockTimeoutMs: 500, maxPoolSize: 1);

        var result = await harness.ExecuteAsync(await harness.RequestAsync());

        Assert.IsType<BookingTransactionResult.Confirmed>(result);
        Assert.Equal("0", await ShowLockTimeoutAsync(harness));
    }

    [Fact]
    // T4-18 (AC 7, V-28). Its own database, because the seed has a lock row for every dealership.
    public async Task Execute__DealershipWithoutALockRow__ThrowsAndInsertsNothing()
    {
        await using var isolated = await fixture.CreateIsolatedDatabaseAsync();
        var (dealership, bay, technician) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await using (var arrange = await HeldTransaction.BeginAsync(isolated.OwnerConnectionString))
        {
            await arrange.ExecuteAsync($"""
                INSERT INTO dealership (id, name, time_zone) VALUES ('{dealership}', 'Dealership D9', 'Europe/London');
                INSERT INTO dealership_opening_hours VALUES ('{dealership}', 1, '08:00', '18:00');
                INSERT INTO service_bay (id, dealership_id, code) VALUES ('{bay}', '{dealership}', 'B1');
                INSERT INTO technician (id, dealership_id, code) VALUES ('{technician}', '{dealership}', 'T1');
                INSERT INTO technician_qualification VALUES ('{technician}', '{SeedIds.OilChange}');
                """);
            await arrange.CommitAsync();
        }

        // One pooled connection: the next booking only works if this one came back clean.
        await using var harness = new BookingHarness(isolated.AppConnectionString, maxPoolSize: 1);
        var request = await harness.RequestAsync(dealershipId: dealership);

        var failure = await Assert.ThrowsAsync<LockRowMissingException>(() => harness.ExecuteAsync(request));

        // The lock was asked for, so a wait is reported, however short.
        Assert.True(FailedTransactionLockWait.Find(failure) > TimeSpan.Zero);
        var logged = Assert.Single(PersistenceLogs(harness));
        Assert.Equal(LogLevel.Error, logged.Level);
        Assert.Equal(dealership, logged.State["DealershipId"]);
        Assert.Contains(dealership.ToString(), logged.Message, StringComparison.Ordinal);
        Assert.Equal(0, await CountAsync(isolated.OwnerConnectionString));
        Assert.Equal(0, await PgActivity.CountIdleInTransactionAsync(isolated.AppConnectionString));
        Assert.IsType<BookingTransactionResult.Confirmed>(
            await harness.ExecuteAsync(await harness.RequestAsync()));
    }

    /// <summary>
    /// T4-09's arrangement: B1 and T1 are booked, and a session that holds D1's lock has booked B2
    /// and T2 but not committed. The booking under test asks for 09:30.
    /// </summary>
    private static async Task<BookingTransactionResult> BookBehindTheLockHolderAsync(
        BookingHarness harness, string owner, string app)
    {
        await BookOtherVehicleAsync(owner, SeedIds.D1_B1, SeedIds.D1_T1, Nine);
        var request = await harness.RequestAsync(startAt: Nine.AddMinutes(30));
        await using var holder = await HeldTransaction.BeginAsync(owner);
        await holder.LockDealershipAsync(SeedIds.D1);
        await holder.InsertAsync(
            SeedIds.D1, SeedIds.D1_B2, SeedIds.D1_T2, await TestData.AddCustomerWithVehicleAsync(owner));

        return await holder.CommitOnceBlockedAsync(harness.ExecuteAsync(request), app);
    }

    private static async Task<string?> ShowLockTimeoutAsync(BookingHarness harness)
    {
        await using var connection = await harness.DataSource.OpenConnectionAsync(Cancellation);
        return await connection.ExecuteScalarAsync<string>("SHOW lock_timeout");
    }

    private static IEnumerable<CapturedLog> PersistenceLogs(BookingHarness harness) =>
        harness.Logs.Entries.Where(
            entry => entry.Category.StartsWith("Keyloop.Scheduler.Persistence.", StringComparison.Ordinal));
}
