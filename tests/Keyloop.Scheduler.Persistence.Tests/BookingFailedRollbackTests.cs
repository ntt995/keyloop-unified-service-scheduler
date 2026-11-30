using System.Diagnostics;
using System.Net.Sockets;
using Keyloop.Scheduler.Application;
using Keyloop.Scheduler.Domain;
using Keyloop.Scheduler.TestSupport;
using Microsoft.Extensions.Logging;
using Npgsql;
using Xunit;
using static Keyloop.Scheduler.Persistence.Tests.BookingHarness;

namespace Keyloop.Scheduler.Persistence.Tests;

// ADR 0007 rule 2b: when the rollback fails, or the lookup after a conflict does. The faults are
// real: the network to PostgreSQL breaks at the message in question.
[Trait("Category", "Integration")]
public sealed class BookingFailedRollbackTests(PostgresFixture fixture) : IAsyncLifetime
{
    private const string Rollback = "ROLLBACK";

    // The text of Sql.FindByKey, which the booking also sends under the lock, before any rollback.
    private const string KeyLookup = "WHERE a.idempotency_key";

    private string Owner => fixture.OwnerConnectionString;

    private string App => fixture.AppConnectionString;

    public enum Conflict
    {
        VehicleBookedElsewhere,
        KeyUsedForAnotherRequest,
        SameRequestStored,
    }

    public async ValueTask InitializeAsync() => await fixture.ResetAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Theory]
    [InlineData(Conflict.VehicleBookedElsewhere, "23P01", "appointment_vehicle_no_overlap")]
    [InlineData(Conflict.KeyUsedForAnotherRequest, "23505", "appointment_idempotency_key_uq")]
    [InlineData(Conflict.SameRequestStored, "23505", "appointment_idempotency_key_uq")]
    public async Task Execute__RollbackFailsAfterAConflict__SameOutcomeThroughANewConnection(
        Conflict conflict, string sqlState, string constraint)
    {
        await using var network = new FaultyNetwork(App);
        // One pooled connection: the lookup only gets one if the broken one gave its place back.
        await using var harness = new BookingHarness(network.ConnectionString, maxPoolSize: 1);
        var request = await harness.RequestAsync();
        network.CutAt(Rollback);
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await ArrangeAsync(holder, conflict, request);

        var result = await holder.CommitOnceBlockedAsync(harness.ExecuteAsync(request), App);

        Assert.Equal(1, network.Cuts);
        switch (conflict)
        {
            case Conflict.VehicleBookedElsewhere:
                var unavailable = Assert.IsType<BookingTransactionResult.Unavailable>(result);
                Assert.Equal([AvailabilityReason.VehicleAlreadyBooked], unavailable.Reasons);
                break;
            case Conflict.KeyUsedForAnotherRequest:
                Assert.IsType<BookingTransactionResult.KeyReused>(result);
                break;
            default:
                var replayed = Assert.IsType<BookingTransactionResult.Replayed>(result);
                Assert.Equal(SeedIds.D1_B2, replayed.Appointment.ServiceBay.Id);
                break;
        }

        // Two records: the rollback's own failure, and the conflict it interrupted.
        Assert.Collection(
            PersistenceLogs(harness),
            rollback => AssertRollbackFailure(rollback, sqlState, constraint),
            original => AssertOriginalConflict(original, sqlState, constraint));
        Assert.Equal(0, await PgActivity.CountIdleInTransactionAsync(App));
        // The pool is usable again.
        Assert.IsType<BookingTransactionResult.Confirmed>(await harness.ExecuteAsync(
            await harness.RequestAsync(startAt: Nine.AddHours(3))));
    }

    [Fact]
    // The rollback is rejected but the connection stays open, so its transaction is still failed
    // and no statement on it would work. This takes a second pooled connection for a moment.
    public async Task Execute__RollbackRejectedOnAnOpenConnection__LooksTheKeyUpOnANewOne()
    {
        await using var network = new FaultyNetwork(App);
        await using var harness = new BookingHarness(network.ConnectionString);
        var request = await harness.RequestAsync();
        network.SpoilOnce(Rollback);
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await ArrangeAsync(holder, Conflict.VehicleBookedElsewhere, request);

        var result = await holder.CommitOnceBlockedAsync(harness.ExecuteAsync(request), App);

        Assert.Equal(1, network.Spoiled);
        var unavailable = Assert.IsType<BookingTransactionResult.Unavailable>(result);
        Assert.Equal([AvailabilityReason.VehicleAlreadyBooked], unavailable.Reasons);
        Assert.Collection(
            PersistenceLogs(harness),
            rollback =>
            {
                Assert.Equal("BookingRollbackFailed", rollback.EventId.Name);
                Assert.Equal(
                    PostgresErrorCodes.SyntaxError, Assert.IsType<PostgresException>(rollback.Exception).SqlState);
                Assert.Equal("23P01", rollback.State["OriginalSqlState"]);
            },
            original => AssertOriginalConflict(original, "23P01", "appointment_vehicle_no_overlap"));
        Assert.Equal(0, await PgActivity.CountIdleInTransactionAsync(App));
    }

    [Theory]
    [InlineData(Conflict.VehicleBookedElsewhere, "23P01", "appointment_vehicle_no_overlap")]
    [InlineData(Conflict.KeyUsedForAnotherRequest, "23505", "appointment_idempotency_key_uq")]
    public async Task Execute__RollbackAndNewConnectionBothFail__ThrowsTheConflictAndGivesNoOutcome(
        Conflict conflict, string sqlState, string constraint)
    {
        await using var network = new FaultyNetwork(App);
        await using var harness = new BookingHarness(network.ConnectionString, maxPoolSize: 1);
        var request = await harness.RequestAsync();
        network.CutAt(Rollback, thenRefuseConnections: true);
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await ArrangeAsync(holder, conflict, request);

        var error = await Assert.ThrowsAsync<PostgresException>(
            () => holder.CommitOnceBlockedAsync(harness.ExecuteAsync(request), App));

        Assert.Equal(sqlState, error.SqlState);
        Assert.Equal(constraint, error.ConstraintName);
        Assert.True(FailedTransactionLockWait.Find(error) > TimeSpan.Zero);
        // One attempt at the lookup, not a retry loop.
        Assert.Equal(1, network.RefusedConnections);
        Assert.Collection(
            PersistenceLogs(harness),
            rollback => AssertRollbackFailure(rollback, sqlState, constraint),
            original => AssertOriginalConflict(original, sqlState, constraint),
            lookup => AssertLookupFailure(lookup, sqlState, constraint));
        Assert.Equal(0, await PgActivity.CountIdleInTransactionAsync(App));
    }

    [Fact]
    public async Task Execute__RollbackWorksButTheLookupFails__ThrowsTheConflictWithoutAnotherTry()
    {
        await using var network = new FaultyNetwork(App);
        await using var harness = new BookingHarness(network.ConnectionString, maxPoolSize: 1);
        var request = await harness.RequestAsync();
        // The booking's own connection breaks at the lookup that follows its rollback.
        network.CutAt(KeyLookup, onceSent: Rollback, thenRefuseConnections: true);
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await ArrangeAsync(holder, Conflict.VehicleBookedElsewhere, request);

        var error = await Assert.ThrowsAsync<PostgresException>(
            () => holder.CommitOnceBlockedAsync(harness.ExecuteAsync(request), App));

        Assert.Equal("appointment_vehicle_no_overlap", error.ConstraintName);
        Assert.Equal(1, network.Cuts);
        Assert.Equal(0, network.RefusedConnections);
        AssertLookupFailure(Assert.Single(PersistenceLogs(harness)), "23P01", "appointment_vehicle_no_overlap");
        Assert.Equal(0, await PgActivity.CountIdleInTransactionAsync(App));
    }

    [Fact]
    public async Task Execute__RollbackFailsAndTheLookupOnTheNewConnectionFails__ThrowsTheConflict()
    {
        await using var network = new FaultyNetwork(App);
        await using var harness = new BookingHarness(network.ConnectionString);
        var request = await harness.RequestAsync();
        network.SpoilOnce(Rollback);
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await ArrangeAsync(holder, Conflict.VehicleBookedElsewhere, request);

        var booking = harness.ExecuteAsync(request);
        await PgActivity.WaitForBlockedAppSessionAsync(App, TimeSpan.FromSeconds(5));
        // Armed only now: the booking has already looked the key up once, under the lock.
        network.CutAt(KeyLookup);
        await holder.CommitAsync();
        var error = await Assert.ThrowsAsync<PostgresException>(() => booking);

        Assert.Equal("appointment_vehicle_no_overlap", error.ConstraintName);
        Assert.Equal(1, network.Spoiled);
        Assert.Equal(1, network.Cuts);
        Assert.Collection(
            PersistenceLogs(harness),
            rollback => Assert.Equal("BookingRollbackFailed", rollback.EventId.Name),
            original => AssertOriginalConflict(original, "23P01", "appointment_vehicle_no_overlap"),
            lookup => AssertLookupFailure(lookup, "23P01", "appointment_vehicle_no_overlap"));
        Assert.Equal(0, await PgActivity.CountIdleInTransactionAsync(App));
    }

    [Fact]
    public async Task Execute__RollbackFailsAfterALockTimeout__StillBusy()
    {
        await using var network = new FaultyNetwork(App);
        await using var harness = new BookingHarness(network.ConnectionString, lockTimeoutMs: 500);
        var request = await harness.RequestAsync();
        network.CutAt(Rollback);
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await holder.LockDealershipAsync(SeedIds.D1);

        var result = await harness.ExecuteAsync(request);

        Assert.IsType<BookingTransactionResult.Busy>(result);
        Assert.Equal(1, network.Cuts);
        Assert.Equal(
            ["BookingRollbackFailed", "BookingLockTimeout"],
            PersistenceLogs(harness).Select(entry => entry.EventId.Name));
    }

    [Fact]
    public async Task Execute__RollbackFailsAfterABayOverlap__StillALockProtocolViolation()
    {
        await using var network = new FaultyNetwork(App);
        await using var harness = new BookingHarness(network.ConnectionString);
        var request = await harness.RequestAsync();
        network.CutAt(Rollback);
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        // Without the dealership lock, as a writer that broke the protocol would.
        await holder.InsertAsync(
            SeedIds.D1, SeedIds.D1_B1, SeedIds.D1_T3, await TestData.AddCustomerWithVehicleAsync(Owner));

        await Assert.ThrowsAsync<LockProtocolViolationException>(
            () => holder.CommitOnceBlockedAsync(harness.ExecuteAsync(request), App));

        Assert.Equal(1, network.Cuts);
        Assert.Equal(
            ["BookingRollbackFailed", "BookingLockProtocolViolated"],
            PersistenceLogs(harness).Select(entry => entry.EventId.Name));
    }

    [Fact]
    // The reported wait is for the lock only, even when what follows the timeout is slow.
    public async Task Execute__SlowRollbackAfterALockTimeout__LockWaitLeavesTheRollbackOut()
    {
        var rollbackDelay = TimeSpan.FromSeconds(1);
        await using var network = new FaultyNetwork(App);
        await using var harness = new BookingHarness(network.ConnectionString, lockTimeoutMs: 500);
        var request = await harness.RequestAsync();
        network.DelayAt(Rollback, rollbackDelay);
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await holder.LockDealershipAsync(SeedIds.D1);

        var clock = Stopwatch.StartNew();
        var result = await harness.ExecuteAsync(request);
        var took = clock.Elapsed;

        var busy = Assert.IsType<BookingTransactionResult.Busy>(result);
        Assert.True(took >= rollbackDelay + TimeSpan.FromMilliseconds(450), $"The rollback wasn't slow: {took}.");
        Assert.InRange(busy.LockWait, TimeSpan.FromMilliseconds(450), TimeSpan.FromMilliseconds(1200));
    }

    // A second session whose commit makes the booking's insert fail.
    private async Task ArrangeAsync(HeldTransaction holder, Conflict conflict, BookingTransactionRequest request)
    {
        var key = request.Command.IdempotencyKey;
        switch (conflict)
        {
            case Conflict.VehicleBookedElsewhere:
                await holder.InsertAsync(SeedIds.D2, SeedIds.D2_B1, SeedIds.D2_T1, (SeedIds.C1, SeedIds.V1));
                break;
            case Conflict.KeyUsedForAnotherRequest:
                await holder.InsertAsync(
                    SeedIds.D2, SeedIds.D2_B1, SeedIds.D2_T1,
                    await TestData.AddCustomerWithVehicleAsync(Owner), key: key);
                break;
            default:
                await holder.InsertAsync(
                    SeedIds.D1, SeedIds.D1_B2, SeedIds.D1_T2, (SeedIds.C1, SeedIds.V1),
                    key: key, fingerprint: request.Fingerprint);
                break;
        }
    }

    private static void AssertRollbackFailure(CapturedLog entry, string sqlState, string constraint)
    {
        Assert.Equal("BookingRollbackFailed", entry.EventId.Name);
        Assert.Equal(LogLevel.Error, entry.Level);
        // Its exception is the rollback's own. The conflict is named, and has its own record.
        Assert.NotNull(entry.Exception);
        Assert.IsNotType<PostgresException>(entry.Exception);
        Assert.IsNotType<AggregateException>(entry.Exception);
        Assert.Equal(sqlState, entry.State["OriginalSqlState"]);
        Assert.Equal(constraint, entry.State["OriginalConstraint"]);
    }

    private static void AssertOriginalConflict(CapturedLog entry, string sqlState, string constraint)
    {
        Assert.Equal("BookingConflictAfterFailedRollback", entry.EventId.Name);
        Assert.Equal(LogLevel.Warning, entry.Level);
        var conflict = Assert.IsType<PostgresException>(entry.Exception);
        Assert.Equal(sqlState, conflict.SqlState);
        Assert.Equal(constraint, entry.State["Constraint"]);
    }

    private static void AssertLookupFailure(CapturedLog entry, string sqlState, string constraint)
    {
        Assert.Equal("BookingConflictLookupFailed", entry.EventId.Name);
        Assert.Equal(LogLevel.Error, entry.Level);
        // The network failure, not the conflict. Npgsql usually wraps it, but a connection reset
        // while it is opening can surface as a bare SocketException (seen on macOS).
        Assert.True(
            entry.Exception is (NpgsqlException or SocketException) and not PostgresException,
            $"Not a network failure: {entry.Exception?.GetType().Name}");
        Assert.Equal(sqlState, entry.State["SqlState"]);
        Assert.Equal(constraint, entry.State["Constraint"]);
    }

    private static IReadOnlyList<CapturedLog> PersistenceLogs(BookingHarness harness) =>
    [
        .. harness.Logs.Entries.Where(
            entry => entry.Category.StartsWith("Keyloop.Scheduler.Persistence.", StringComparison.Ordinal)),
    ];
}
