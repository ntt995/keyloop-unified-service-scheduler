using Dapper;
using Keyloop.Scheduler.Application;
using Npgsql;

namespace Keyloop.Scheduler.Persistence;

internal sealed class AppointmentReader(NpgsqlDataSource dataSource) : IAppointmentReader
{
    public async Task<AppointmentView?> GetByIdAsync(Guid id, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        var row = await connection.QuerySingleOrDefaultAsync<AppointmentRow>(
            new CommandDefinition(Sql.GetById, new { Id = id }, cancellationToken: ct));
        return row?.ToView();
    }

    public async Task<StoredBooking?> FindByIdempotencyKeyAsync(string key, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        return await FindByKeyAsync(connection, transaction: null, key, ct);
    }

    /// <summary>
    /// The lookup by key on a connection the caller owns. The booking transaction runs it under the
    /// lock, and again after a rollback.
    /// </summary>
    internal static async Task<StoredBooking?> FindByKeyAsync(
        NpgsqlConnection connection, NpgsqlTransaction? transaction, string key, CancellationToken ct)
    {
        var row = await connection.QuerySingleOrDefaultAsync<AppointmentRow>(
            new CommandDefinition(Sql.FindByKey, new { Key = key }, transaction, cancellationToken: ct));
        return row is null ? null : new StoredBooking(row.ToView(), row.Fingerprint);
    }
}
