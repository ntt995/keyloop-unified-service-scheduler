using Keyloop.Scheduler.TestSupport;
using Npgsql;
using Xunit;

namespace Keyloop.Scheduler.Persistence.Tests;

// PgActivity lets two-session tests coordinate on real blocking instead of sleeping, so it has to
// see what the scheduler_app sessions are doing.
[Trait("Category", "Integration")]
public class PgActivityTests(PostgresFixture fixture)
{
    private const string LockD1 =
        "SELECT 1 FROM dealership_booking_lock WHERE dealership_id = '00000000-0000-7000-8000-000000000d01' FOR UPDATE";

    [Fact]
    public async Task WaitForBlockedAppSession__AppWaitsOnALock__Returns()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var holder = new NpgsqlConnection(fixture.OwnerConnectionString);
        await holder.OpenAsync(cancellation);
        await using var held = await holder.BeginTransactionAsync(cancellation);
        await ExecuteAsync(holder, LockD1);

        await using var waiter = new NpgsqlConnection(fixture.AppConnectionString);
        await waiter.OpenAsync(cancellation);
        var blocked = ExecuteAsync(waiter, LockD1);

        await PgActivity.WaitForBlockedAppSessionAsync(fixture.AppConnectionString, TimeSpan.FromSeconds(5));

        Assert.False(blocked.IsCompleted);
        await held.RollbackAsync(cancellation);
        await blocked;
    }

    [Fact]
    public async Task WaitForBlockedAppSession__NothingBlocked__ThrowsTimeout()
    {
        await Assert.ThrowsAsync<TimeoutException>(() =>
            PgActivity.WaitForBlockedAppSessionAsync(fixture.AppConnectionString, TimeSpan.FromMilliseconds(300)));
    }

    [Fact]
    public async Task CountIdleInTransaction__OpenThenRolledBack__OneThenZero()
    {
        var cancellation = TestContext.Current.CancellationToken;
        await using var connection = new NpgsqlConnection(fixture.AppConnectionString);
        await connection.OpenAsync(cancellation);
        await using var transaction = await connection.BeginTransactionAsync(cancellation);
        await ExecuteAsync(connection, "SELECT 1");

        var whileOpen = await PgActivity.CountIdleInTransactionAsync(fixture.AppConnectionString);
        await transaction.RollbackAsync(cancellation);
        var afterRollback = await PgActivity.CountIdleInTransactionAsync(fixture.AppConnectionString);

        Assert.Equal(1, whileOpen);
        Assert.Equal(0, afterRollback);
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }
}
