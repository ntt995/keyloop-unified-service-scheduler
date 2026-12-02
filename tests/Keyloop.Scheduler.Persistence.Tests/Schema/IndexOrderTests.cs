using Keyloop.Scheduler.TestSupport;
using Xunit;

namespace Keyloop.Scheduler.Persistence.Tests.Schema;

// ADR 0011 rule 3. PostgreSQL fills a table's indexes in OID order, and a unique index checks
// while it inserts, so a same-key booking waits at the key index before it has a row in an
// exclusion index that another booking could find. If a migration rebuilt the key index, it
// would get a higher OID, and a key reuse could be reported as a vehicle conflict.
[Trait("Category", "Integration")]
public class IndexOrderTests(PostgresFixture fixture)
{
    [Fact(DisplayName = "T4-25 AppointmentIndexes__InOidOrder__KeyBeforeExclusionConstraints")]
    public async Task AppointmentIndexes__InOidOrder__KeyBeforeExclusionConstraints()
    {
        var order = await Db.QueryAsync(
            fixture.OwnerConnectionString,
            """
            SELECT c.relname
            FROM pg_index i
            JOIN pg_class c ON c.oid = i.indexrelid
            WHERE i.indrelid = 'appointment'::regclass
            ORDER BY c.oid
            """,
            reader => reader.GetString(0));

        var key = order.IndexOf("appointment_idempotency_key_uq");
        Assert.True(key >= 0, "The key index is missing.");
        foreach (var exclusion in new[]
                 {
                     "appointment_bay_no_overlap",
                     "appointment_technician_no_overlap",
                     "appointment_vehicle_no_overlap",
                 })
        {
            var position = order.IndexOf(exclusion);
            Assert.True(position > key, $"{exclusion} must come after the key index, but the order is: {string.Join(", ", order)}");
        }
    }
}
