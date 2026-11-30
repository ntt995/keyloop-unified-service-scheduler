using System.Security.Cryptography;
using System.Text;
using Npgsql;

namespace Keyloop.Scheduler.TestSupport;

/// <summary>
/// Arranges data as the owner role. It is for setting up state only: the code under test never
/// uses it, and it bypasses every rule except the database constraints. The seed is not changed;
/// extra customers and vehicles come from here.
/// </summary>
public static class TestData
{
    public static async Task<(Guid CustomerId, Guid VehicleId)> AddCustomerWithVehicleAsync(string ownerConnectionString)
    {
        var customerId = Guid.CreateVersion7();
        var vehicleId = Guid.CreateVersion7();

        await using var connection = new NpgsqlConnection(ownerConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        await using (var insertCustomer = new NpgsqlCommand("INSERT INTO customer (id) VALUES (@id)", connection, transaction))
        {
            insertCustomer.Parameters.AddWithValue("id", customerId);
            await insertCustomer.ExecuteNonQueryAsync();
        }

        await using (var insertVehicle = new NpgsqlCommand(
            "INSERT INTO vehicle (id, customer_id) VALUES (@id, @customer)", connection, transaction))
        {
            insertVehicle.Parameters.AddWithValue("id", vehicleId);
            insertVehicle.Parameters.AddWithValue("customer", customerId);
            await insertVehicle.ExecuteNonQueryAsync();
        }

        await transaction.CommitAsync();
        return (customerId, vehicleId);
    }

    /// <summary>
    /// Inserts one row into <c>appointment</c> with every column given. A database constraint that
    /// the row violates surfaces as a <see cref="PostgresException"/>, which constraint tests rely on.
    /// </summary>
    /// <param name="status">Defaults to <c>Confirmed</c>, the only value the table accepts.</param>
    /// <param name="idempotencyKey">Defaults to a new GUID, so rows arranged one after another never collide.</param>
    /// <param name="requestFingerprint">Defaults to the SHA-256 of the key (32 bytes, as the table requires).</param>
    /// <param name="createdAt">Defaults to the table's own default, <c>now()</c>.</param>
    public static async Task InsertAppointmentAsync(
        string ownerConnectionString,
        Guid id,
        Guid customerId,
        Guid vehicleId,
        Guid serviceTypeId,
        Guid dealershipId,
        Guid serviceBayId,
        Guid technicianId,
        DateTimeOffset startAt,
        DateTimeOffset endAt,
        string status = "Confirmed",
        string? idempotencyKey = null,
        byte[]? requestFingerprint = null,
        DateTimeOffset? createdAt = null)
    {
        await using var connection = new NpgsqlConnection(ownerConnectionString);
        await connection.OpenAsync();
        await InsertAppointmentAsync(
            connection, id, customerId, vehicleId, serviceTypeId, dealershipId, serviceBayId, technicianId,
            startAt, endAt, status, idempotencyKey, requestFingerprint, createdAt);
    }

    /// <summary>
    /// The same insert on a connection the caller owns. If that connection has an open transaction,
    /// the row stays uncommitted until the caller ends it.
    /// </summary>
    public static async Task InsertAppointmentAsync(
        NpgsqlConnection connection,
        Guid id,
        Guid customerId,
        Guid vehicleId,
        Guid serviceTypeId,
        Guid dealershipId,
        Guid serviceBayId,
        Guid technicianId,
        DateTimeOffset startAt,
        DateTimeOffset endAt,
        string status = "Confirmed",
        string? idempotencyKey = null,
        byte[]? requestFingerprint = null,
        DateTimeOffset? createdAt = null)
    {
        var key = idempotencyKey ?? Guid.NewGuid().ToString();
        var fingerprint = requestFingerprint ?? SHA256.HashData(Encoding.UTF8.GetBytes(key));

        await using var command = new NpgsqlCommand(
            """
            INSERT INTO appointment
              (id, customer_id, vehicle_id, service_type_id, dealership_id, service_bay_id, technician_id,
               start_at, end_at, status, idempotency_key, request_fingerprint, created_at)
            VALUES
              (@id, @customer, @vehicle, @serviceType, @dealership, @bay, @technician,
               @startAt, @endAt, @status, @key, @fingerprint, COALESCE(@createdAt, now()))
            """,
            connection);

        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("customer", customerId);
        command.Parameters.AddWithValue("vehicle", vehicleId);
        command.Parameters.AddWithValue("serviceType", serviceTypeId);
        command.Parameters.AddWithValue("dealership", dealershipId);
        command.Parameters.AddWithValue("bay", serviceBayId);
        command.Parameters.AddWithValue("technician", technicianId);
        // Npgsql accepts a DateTimeOffset for timestamptz only with offset 0 (ADR 0007, A-9).
        command.Parameters.AddWithValue("startAt", startAt.ToUniversalTime());
        command.Parameters.AddWithValue("endAt", endAt.ToUniversalTime());
        command.Parameters.AddWithValue("status", status);
        command.Parameters.AddWithValue("key", key);
        command.Parameters.AddWithValue("fingerprint", fingerprint);
        command.Parameters.Add(new NpgsqlParameter("createdAt", NpgsqlTypes.NpgsqlDbType.TimestampTz)
        {
            Value = createdAt?.ToUniversalTime() ?? (object)DBNull.Value,
        });

        await command.ExecuteNonQueryAsync();
    }
}
