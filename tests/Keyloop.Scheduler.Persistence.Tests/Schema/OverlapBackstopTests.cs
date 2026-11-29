using Keyloop.Scheduler.TestSupport;
using Npgsql;
using Xunit;

namespace Keyloop.Scheduler.Persistence.Tests.Schema;

// The exclusion constraints are the database backstop of ADR 0005: a direct insert that skips the
// per-dealership lock still can't double book a bay, a technician or a vehicle.
[Trait("Category", "Integration")]
public class OverlapBackstopTests(PostgresFixture fixture)
{
    private const string ExclusionViolation = "23P01";

    public enum Overlap
    {
        Bay,
        Technician,
        Vehicle,
    }

    // 2027-01-11 is the Monday of the test-clock baseline (docs/plan/README.md, Shared test conventions).
    private static DateTimeOffset At(int hour, int minute = 0) => new(2027, 1, 11, hour, minute, 0, TimeSpan.Zero);

    [Theory(DisplayName = "T2-08 DirectInsert__OverlapsOnOneResource__ExclusionViolationNamingIt")]
    [InlineData(Overlap.Bay, "appointment_bay_no_overlap")]
    [InlineData(Overlap.Technician, "appointment_technician_no_overlap")]
    [InlineData(Overlap.Vehicle, "appointment_vehicle_no_overlap")]
    public async Task DirectInsert__OverlapsOnOneResource__ExclusionViolationNamingIt(Overlap overlap, string expectedConstraint)
    {
        await fixture.ResetAsync();
        await TestData.InsertAppointmentAsync(
            fixture.OwnerConnectionString, Guid.CreateVersion7(), SeedIds.C1, SeedIds.V1, SeedIds.OilChange,
            SeedIds.D1, SeedIds.D1_B1, SeedIds.D1_T1, At(9), At(10));

        // Each second booking shares exactly one resource with the first one: the same bay, the
        // same technician, or the same vehicle (at the other dealership, ADR 0005).
        var (customer, vehicle) = await TestData.AddCustomerWithVehicleAsync(fixture.OwnerConnectionString);
        (Guid Dealership, Guid Bay, Guid Technician, Guid Customer, Guid Vehicle) second = overlap switch
        {
            Overlap.Bay => (SeedIds.D1, SeedIds.D1_B1, SeedIds.D1_T2, customer, vehicle),
            Overlap.Technician => (SeedIds.D1, SeedIds.D1_B2, SeedIds.D1_T1, customer, vehicle),
            Overlap.Vehicle => (SeedIds.D2, SeedIds.D2_B1, SeedIds.D2_T1, SeedIds.C1, SeedIds.V1),
            _ => throw new ArgumentOutOfRangeException(nameof(overlap)),
        };

        var error = await Assert.ThrowsAsync<PostgresException>(() => TestData.InsertAppointmentAsync(
            fixture.OwnerConnectionString, Guid.CreateVersion7(), second.Customer, second.Vehicle, SeedIds.OilChange,
            second.Dealership, second.Bay, second.Technician, At(9, 30), At(10, 30)));

        Assert.Equal(ExclusionViolation, error.SqlState);
        Assert.Equal(expectedConstraint, error.ConstraintName);
    }

    [Fact(DisplayName = "T2-09 DirectInsert__AdjacentIntervals__BothAccepted")]
    public async Task DirectInsert__AdjacentIntervals__BothAccepted()
    {
        await fixture.ResetAsync();

        // Same bay, technician and vehicle, back to back: 09-10 then 10-11 (AC-2). The end of the
        // first is the start of the second, so the half-open ranges don't overlap.
        await TestData.InsertAppointmentAsync(
            fixture.OwnerConnectionString, Guid.CreateVersion7(), SeedIds.C1, SeedIds.V1, SeedIds.OilChange,
            SeedIds.D1, SeedIds.D1_B1, SeedIds.D1_T1, At(9), At(10));
        await TestData.InsertAppointmentAsync(
            fixture.OwnerConnectionString, Guid.CreateVersion7(), SeedIds.C1, SeedIds.V1, SeedIds.OilChange,
            SeedIds.D1, SeedIds.D1_B1, SeedIds.D1_T1, At(10), At(11));

        var stored = await Db.ScalarAsync<long>(fixture.OwnerConnectionString, "SELECT count(*) FROM appointment");
        Assert.Equal(2, stored);
    }
}
