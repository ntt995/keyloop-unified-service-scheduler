using System.Diagnostics;
using Keyloop.Scheduler.TestSupport;
using Npgsql;
using Xunit;

namespace Keyloop.Scheduler.Persistence.Tests;

/// <summary>
/// A second session that keeps a transaction open until told to commit. Disposing it without a
/// commit rolls back, which also frees anything still waiting on it.
/// </summary>
internal sealed class HeldTransaction : IAsyncDisposable
{
    private readonly NpgsqlConnection _connection;
    private readonly NpgsqlTransaction _transaction;

    private HeldTransaction(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        _connection = connection;
        _transaction = transaction;
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public static async Task<HeldTransaction> BeginAsync(string connectionString)
    {
        var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Cancellation);
        return new HeldTransaction(connection, await connection.BeginTransactionAsync(Cancellation));
    }

    public async Task ExecuteAsync(string sql)
    {
        await using var command = new NpgsqlCommand(sql, _connection);
        await command.ExecuteNonQueryAsync(Cancellation);
    }

    public Task LockDealershipAsync(Guid dealershipId) => ExecuteAsync(
        $"SELECT 1 FROM dealership_booking_lock WHERE dealership_id = '{dealershipId}' FOR UPDATE");

    public Task InsertAsync(
        Guid dealershipId,
        Guid bayId,
        Guid technicianId,
        (Guid CustomerId, Guid VehicleId) car,
        DateTimeOffset? startAt = null,
        string? key = null,
        byte[]? fingerprint = null)
    {
        var start = startAt ?? BookingHarness.Nine;
        return TestData.InsertAppointmentAsync(
            _connection, Guid.CreateVersion7(), car.CustomerId, car.VehicleId, SeedIds.OilChange,
            dealershipId, bayId, technicianId, start, start.AddHours(1),
            idempotencyKey: key, requestFingerprint: fingerprint);
    }

    public Task CommitAsync() => _transaction.CommitAsync(Cancellation);

    /// <summary>
    /// Waits about <paramref name="duration"/>, while the caller keeps its transaction open, and
    /// returns how long that really was. The time comes from <see cref="Stopwatch"/>, the clock that measures the booking's
    /// lock wait. <c>Task.Delay</c> runs on a coarser timer and can finish a little early (CI saw
    /// 299.94 ms for 300 ms), so a lock wait is bounded below by this value, not by the duration.
    /// </summary>
    public static async Task<TimeSpan> HoldAsync(TimeSpan duration)
    {
        var held = Stopwatch.StartNew();
        await Task.Delay(duration, Cancellation);
        return held.Elapsed;
    }

    public async ValueTask DisposeAsync()
    {
        await _transaction.DisposeAsync();
        await _connection.DisposeAsync();
    }

    /// <summary>
    /// Waits until <paramref name="booking"/> is blocked, commits this transaction and returns the
    /// booking's result. A booking that finishes without ever waiting fails the test.
    /// </summary>
    public async Task<T> CommitOnceBlockedAsync<T>(Task<T> booking, string appConnectionString)
    {
        var blocked = PgActivity.WaitForBlockedAppSessionAsync(appConnectionString, TimeSpan.FromSeconds(5));
        if (await Task.WhenAny(blocked, booking) == booking)
        {
            Assert.Fail($"The booking finished without waiting for anything: {await booking}");
        }

        await blocked;
        await CommitAsync();
        return await booking;
    }
}
