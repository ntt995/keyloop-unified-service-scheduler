using System.Net;
using System.Net.Sockets;
using Dapper;
using Keyloop.Scheduler.Application;
using Keyloop.Scheduler.TestSupport;
using Npgsql;
using Xunit;
using static Keyloop.Scheduler.Persistence.Tests.BookingHarness;

namespace Keyloop.Scheduler.Persistence.Tests;

// A transaction that throws has no result to carry its lock wait, so the exception does
// (code-layout §3.2, T4/T5 gate I-G). Where a test holds a lock for a set time, that time is what's
// being measured: it starts once PostgreSQL says the booking is blocked, so the wait is at least it.
[Trait("Category", "Integration")]
public sealed class BookingLockWaitOnFailureTests(PostgresFixture fixture) : IAsyncLifetime
{
    private static readonly TimeSpan Hold = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan Ceiling = TimeSpan.FromSeconds(4);

    private string Owner => fixture.OwnerConnectionString;

    private string App => fixture.AppConnectionString;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await fixture.ResetAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Execute__NoConnectionToBeHad__ThrowsWithAZeroWait()
    {
        await using var working = new BookingHarness(App);
        var request = await working.RequestAsync();
        var nowhere = new NpgsqlConnectionStringBuilder(App) { Port = UnusedPort() }.ConnectionString;
        await using var harness = new BookingHarness(nowhere);

        var failure = await Assert.ThrowsAnyAsync<Exception>(() => harness.ExecuteAsync(request));

        Assert.Equal(TimeSpan.Zero, FailedTransactionLockWait.Find(failure));
    }

    [Fact]
    public async Task Execute__FailsBeforeTheLockIsRequested__ThrowsWithAZeroWait()
    {
        await using var network = new FaultyNetwork(App);
        await using var harness = new BookingHarness(network.ConnectionString);
        var request = await harness.RequestAsync();
        network.CutAt("SET LOCAL lock_timeout");

        var failure = await Assert.ThrowsAnyAsync<Exception>(() => harness.ExecuteAsync(request));

        Assert.Equal(1, network.Cuts);
        Assert.Equal(TimeSpan.Zero, FailedTransactionLockWait.Find(failure));
    }

    [Fact]
    // The lock statement itself fails: the wait is what had passed by then.
    public async Task Execute__SessionEndedDuringTheLockWait__ThrowsWithTheWaitSoFar()
    {
        await using var harness = new BookingHarness(App);
        var request = await harness.RequestAsync();
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await holder.LockDealershipAsync(SeedIds.D1);
        var booking = harness.ExecuteAsync(request);
        await PgActivity.WaitForBlockedAppSessionAsync(App, TimeSpan.FromSeconds(5));
        await Task.Delay(Hold, Cancellation);

        await using (var killer = new NpgsqlConnection(App))
        {
            await killer.OpenAsync(Cancellation);
            await killer.ExecuteAsync("""
                SELECT pg_terminate_backend(pid) FROM pg_stat_activity
                WHERE usename = 'scheduler_app' AND datname = current_database() AND wait_event_type = 'Lock'
                """);
        }

        var failure = await Assert.ThrowsAsync<PostgresException>(() => booking);

        Assert.InRange(FailedTransactionLockWait.Find(failure) ?? TimeSpan.Zero, Hold, Ceiling);
    }

    [Fact]
    // A failure after the lock was granted, and not one PostgreSQL reports: the connection breaks.
    public async Task Execute__ConnectionLostAfterALockWait__ThrowsWithThatWait()
    {
        await using var network = new FaultyNetwork(App);
        await using var harness = new BookingHarness(network.ConnectionString);
        var request = await harness.RequestAsync();
        network.CutAt("INSERT INTO appointment");
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await holder.LockDealershipAsync(SeedIds.D1);
        var booking = harness.ExecuteAsync(request);
        await PgActivity.WaitForBlockedAppSessionAsync(App, TimeSpan.FromSeconds(5));
        await Task.Delay(Hold, Cancellation);
        await holder.CommitAsync();

        var failure = await Assert.ThrowsAnyAsync<Exception>(() => booking);

        Assert.Equal(1, network.Cuts);
        Assert.IsNotType<PostgresException>(failure);
        Assert.InRange(FailedTransactionLockWait.Find(failure) ?? TimeSpan.Zero, Hold, Ceiling);
    }

    [Fact]
    // The wait reported is for the dealership lock only. The insert's later wait isn't part of it.
    public async Task Execute__LockProtocolViolationAfterALockWait__ThrowsWithOnlyThatWait()
    {
        var laterWait = TimeSpan.FromSeconds(2);
        await using var harness = new BookingHarness(App);
        var request = await harness.RequestAsync();
        // A writer that skips the lock takes B1, which the booking will pick.
        await using var skipper = await HeldTransaction.BeginAsync(Owner);
        await skipper.InsertAsync(
            SeedIds.D1, SeedIds.D1_B1, SeedIds.D1_T3, await TestData.AddCustomerWithVehicleAsync(Owner));
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await holder.LockDealershipAsync(SeedIds.D1);
        var booking = harness.ExecuteAsync(request);
        await PgActivity.WaitForBlockedAppSessionAsync(App, TimeSpan.FromSeconds(5));
        await Task.Delay(Hold, Cancellation);
        await holder.CommitAsync();
        await Task.Delay(laterWait, Cancellation);
        await skipper.CommitAsync();

        var failure = await Assert.ThrowsAsync<LockProtocolViolationException>(() => booking);

        Assert.InRange(FailedTransactionLockWait.Find(failure) ?? TimeSpan.Zero, Hold, laterWait);
    }

    // A port that was free a moment ago, with nothing listening on it now.
    private static int UnusedPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
