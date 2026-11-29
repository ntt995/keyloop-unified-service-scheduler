using Keyloop.Scheduler.TestSupport;
using Npgsql;
using Xunit;

namespace Keyloop.Scheduler.Persistence.Tests.Schema;

// Least privilege (NFR-6, data-model section 7): scheduler_app is the role the API uses.
[Trait("Category", "Integration")]
public class PrivilegeTests(PostgresFixture fixture)
{
    // data-model section 7: what scheduler_app holds on each relation in the schema, and nothing
    // else. Every relation is listed, so a new one fails the test until someone decides its access.
    private static readonly string[] AppPrivilegeMatrix =
    [
        "appointment: INSERT, SELECT",
        "customer: SELECT",
        "dealership: SELECT",
        "dealership_booking_lock: SELECT, UPDATE",
        "dealership_opening_hours: SELECT",
        "schemaversions: none",
        "schemaversions_schemaversionsid_seq: none",
        "service_bay: SELECT",
        "service_type: SELECT",
        "technician: SELECT",
        "technician_qualification: SELECT",
        "vehicle: SELECT",
    ];

    // Effective privileges, so a grant to PUBLIC or through a role membership counts too.
    private const string EffectiveAppPrivilegesSql =
        """
        WITH relation AS (
          SELECT c.oid, c.relname, c.relkind
          FROM pg_class AS c
          JOIN pg_namespace AS n ON n.oid = c.relnamespace
          WHERE n.nspname = 'scheduler' AND c.relkind IN ('r', 'p', 'v', 'm', 'f', 'S')
        ),
        held AS (
          -- On the whole relation.
          SELECT r.oid, p.name AS privilege
          FROM relation AS r
          CROSS JOIN unnest(ARRAY['SELECT', 'INSERT', 'UPDATE', 'DELETE', 'TRUNCATE',
                                  'REFERENCES', 'TRIGGER', 'MAINTAIN']) AS p(name)
          WHERE has_table_privilege('scheduler_app', r.oid, p.name)
          UNION ALL
          -- On single columns, where the same privilege isn't held on the whole relation.
          SELECT r.oid, format('%s(%s)', p.name, a.attname)
          FROM relation AS r
          JOIN pg_attribute AS a ON a.attrelid = r.oid AND a.attnum > 0 AND NOT a.attisdropped
          CROSS JOIN unnest(ARRAY['SELECT', 'INSERT', 'UPDATE', 'REFERENCES']) AS p(name)
          WHERE has_column_privilege('scheduler_app', r.oid, a.attnum, p.name)
            AND NOT has_table_privilege('scheduler_app', r.oid, p.name)
          UNION ALL
          -- USAGE exists for sequences only, and the function rejects anything else.
          SELECT r.oid, 'USAGE'
          FROM relation AS r
          WHERE CASE WHEN r.relkind = 'S' THEN has_sequence_privilege('scheduler_app', r.oid, 'USAGE') ELSE false END
        )
        SELECT r.relname || ': ' || coalesce(string_agg(h.privilege, ', ' ORDER BY h.privilege COLLATE "C"), 'none')
        FROM relation AS r
        LEFT JOIN held AS h ON h.oid = r.oid
        GROUP BY r.relname
        ORDER BY r.relname COLLATE "C"
        """;

    [Fact(DisplayName = "T2-07 AppRole__EveryRelationInTheSchema__HoldsExactlyTheDataModelPrivileges")]
    public async Task AppRole__EveryRelationInTheSchema__HoldsExactlyTheDataModelPrivileges()
    {
        var actual = await Db.QueryAsync(
            fixture.OwnerConnectionString, EffectiveAppPrivilegesSql, reader => reader.GetString(0));

        Assert.Equal(AppPrivilegeMatrix, actual);
    }

    [Fact(DisplayName = "AC 3 Roles__OwnerAndApp__HaveNoSuperuserCreateDbCreateRoleOrBypassRls")]
    public async Task Roles__OwnerAndApp__HaveNoSuperuserCreateDbCreateRoleOrBypassRls()
    {
        var roles = await Db.QueryAsync(
            fixture.OwnerConnectionString,
            """
            SELECT rolname, rolsuper, rolcreatedb, rolcreaterole, rolbypassrls
            FROM pg_roles
            WHERE rolname IN ('scheduler_owner', 'scheduler_app')
            ORDER BY rolname
            """,
            reader => (
                Name: reader.GetString(0),
                Superuser: reader.GetBoolean(1),
                CreateDb: reader.GetBoolean(2),
                CreateRole: reader.GetBoolean(3),
                BypassRls: reader.GetBoolean(4)));

        Assert.Equal(
            [("scheduler_app", false, false, false, false), ("scheduler_owner", false, false, false, false)],
            roles);
    }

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
