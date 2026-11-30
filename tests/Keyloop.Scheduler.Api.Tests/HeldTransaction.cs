using Keyloop.Scheduler.TestSupport;
using Npgsql;
using Xunit;

namespace Keyloop.Scheduler.Api.Tests;

/// <summary>
/// An owner session that keeps a transaction open until told to commit. Disposing it without a
/// commit rolls back, which also frees anything still waiting on it. (The Persistence tests have
/// their own, which is internal to that project.)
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

    public async Task LockDealershipAsync(Guid dealershipId)
    {
        await using var command = new NpgsqlCommand(
            "SELECT 1 FROM dealership_booking_lock WHERE dealership_id = @id FOR UPDATE", _connection);
        command.Parameters.AddWithValue("id", dealershipId);
        await command.ExecuteNonQueryAsync(Cancellation);
    }

    /// <summary>
    /// As the owner, and committed: dealership D9 with opening hours, a bay and a qualified
    /// technician, but no booking-lock row.
    /// </summary>
    public async Task ArrangeDealershipWithoutALockRowAsync(Guid dealership, Guid bay, Guid technician)
    {
        await using var command = new NpgsqlCommand(
            $"""
            INSERT INTO dealership (id, name, time_zone) VALUES ('{dealership}', 'Dealership D9', 'Europe/London');
            INSERT INTO dealership_opening_hours VALUES ('{dealership}', 1, '08:00', '18:00');
            INSERT INTO service_bay (id, dealership_id, code) VALUES ('{bay}', '{dealership}', 'B1');
            INSERT INTO technician (id, dealership_id, code) VALUES ('{technician}', '{dealership}', 'T1');
            INSERT INTO technician_qualification VALUES ('{technician}', '{SeedIds.OilChange}');
            """,
            _connection);
        await command.ExecuteNonQueryAsync(Cancellation);
        await _transaction.CommitAsync(Cancellation);
    }

    /// <summary>An uncommitted Oil Change at 09:00.</summary>
    public Task InsertAsync(
        Guid dealershipId, Guid bayId, Guid technicianId, (Guid CustomerId, Guid VehicleId) car, string? key = null)
    {
        var start = new DateTimeOffset(2027, 1, 11, 9, 0, 0, TimeSpan.Zero);
        return TestData.InsertAppointmentAsync(
            _connection, Guid.CreateVersion7(), car.CustomerId, car.VehicleId, SeedIds.OilChange,
            dealershipId, bayId, technicianId, start, start.AddHours(1), idempotencyKey: key);
    }

    /// <summary>
    /// Waits until the request is blocked in the database, commits this transaction and returns the
    /// response. A request that finishes without ever waiting fails the test.
    /// </summary>
    public async Task<HttpResponseMessage> CommitOnceBlockedAsync(
        Task<HttpResponseMessage> request, string appConnectionString)
    {
        var blocked = PgActivity.WaitForBlockedAppSessionAsync(appConnectionString, TimeSpan.FromSeconds(5));
        if (await Task.WhenAny(blocked, request) == request)
        {
            Assert.Fail($"The request finished without waiting for anything: {(int)(await request).StatusCode}");
        }

        await blocked;
        await _transaction.CommitAsync(Cancellation);
        return await request;
    }

    public async ValueTask DisposeAsync()
    {
        await _transaction.DisposeAsync();
        await _connection.DisposeAsync();
    }
}
