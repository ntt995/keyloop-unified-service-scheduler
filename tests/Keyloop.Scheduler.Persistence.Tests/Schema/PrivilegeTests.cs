using Keyloop.Scheduler.TestSupport;
using Npgsql;
using Xunit;

namespace Keyloop.Scheduler.Persistence.Tests.Schema;

// Least privilege (NFR-6, data-model section 7): scheduler_app is the role the API uses.
[Trait("Category", "Integration")]
public class PrivilegeTests(PostgresFixture fixture)
{
    // 42501 is insufficient_privilege. A null SQLSTATE means the statement must succeed.
    [Theory(DisplayName = "T2-07 AppRole__Statement__ExpectedOutcome")]
    [InlineData("CREATE TABLE scheduler.scratch (id int)", "42501")]
    [InlineData("CREATE TABLE public.scratch (id int)", "42501")]
    [InlineData("CREATE TEMPORARY TABLE scratch (id int)", "42501")]
    [InlineData("DROP TABLE scheduler.vehicle", "42501")]
    [InlineData("UPDATE appointment SET status = status", "42501")]
    [InlineData("DELETE FROM appointment", "42501")]
    [InlineData("UPDATE dealership SET name = name", "42501")]
    [InlineData("SELECT 1 FROM dealership FOR UPDATE", "42501")]
    [InlineData("SELECT 1 FROM dealership_booking_lock FOR UPDATE", null)]
    [InlineData("SELECT count(*) FROM appointment", null)]
    [InlineData("SELECT count(*) FROM dealership", null)]
    [InlineData("SELECT count(*) FROM dealership_opening_hours", null)]
    [InlineData("SELECT count(*) FROM service_bay", null)]
    [InlineData("SELECT count(*) FROM technician", null)]
    [InlineData("SELECT count(*) FROM service_type", null)]
    [InlineData("SELECT count(*) FROM technician_qualification", null)]
    [InlineData("SELECT count(*) FROM customer", null)]
    [InlineData("SELECT count(*) FROM vehicle", null)]
    public async Task AppRole__Statement__ExpectedOutcome(string sql, string? expectedSqlState)
    {
        var sqlState = await Db.SqlStateOfAsync(fixture.AppConnectionString, sql);

        Assert.Equal(expectedSqlState, sqlState);
    }

    [Fact(DisplayName = "T2-07 AppRole__InsertAppointment__Allowed")]
    public async Task AppRole__InsertAppointment__Allowed()
    {
        await fixture.ResetAsync();
        var start = new DateTimeOffset(2027, 1, 11, 9, 0, 0, TimeSpan.Zero);

        await using var connection = new NpgsqlConnection(fixture.AppConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO appointment
              (id, customer_id, vehicle_id, service_type_id, dealership_id, service_bay_id, technician_id,
               start_at, end_at, status, idempotency_key, request_fingerprint)
            VALUES
              (@id, @customer, @vehicle, @serviceType, @dealership, @bay, @technician,
               @startAt, @endAt, 'Confirmed', @key, @fingerprint)
            """,
            connection);
        command.Parameters.AddWithValue("id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("customer", SeedIds.C1);
        command.Parameters.AddWithValue("vehicle", SeedIds.V1);
        command.Parameters.AddWithValue("serviceType", SeedIds.OilChange);
        command.Parameters.AddWithValue("dealership", SeedIds.D1);
        command.Parameters.AddWithValue("bay", SeedIds.D1_B1);
        command.Parameters.AddWithValue("technician", SeedIds.D1_T1);
        command.Parameters.AddWithValue("startAt", start);
        command.Parameters.AddWithValue("endAt", start.AddHours(1));
        command.Parameters.AddWithValue("key", Guid.NewGuid().ToString());
        command.Parameters.AddWithValue("fingerprint", new byte[32]);

        var inserted = await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, inserted);
        var stored = await Db.ScalarAsync<long>(fixture.AppConnectionString, "SELECT count(*) FROM appointment");
        Assert.Equal(1, stored);
    }
}
