using Keyloop.Scheduler.TestSupport;
using Npgsql;
using Xunit;

namespace Keyloop.Scheduler.Persistence.Tests.Schema;

// The foreign keys and checks that back invariants I-3, I-4 and I-6 (data-model section 4). The
// API validates all of these first, so each one is a bug guard that only a direct insert reaches.
[Trait("Category", "Integration")]
public class ConstraintTests(PostgresFixture fixture)
{
    public enum Violation
    {
        BayOfAnotherDealership,
        TechnicianOfAnotherDealership,
        UnqualifiedTechnician,
        VehicleOfAnotherCustomer,
        DuplicateIdempotencyKey,
        StartEqualsEnd,
    }

    private static DateTimeOffset At(int hour) => new(2027, 1, 11, hour, 0, 0, TimeSpan.Zero);

    [Theory(DisplayName = "T2-10 DirectInsert__ViolatesOneRule__NamedConstraintAndSqlState")]
    [InlineData(Violation.BayOfAnotherDealership, "23503", "appointment_bay_of_dealership_fk")]
    [InlineData(Violation.TechnicianOfAnotherDealership, "23503", "appointment_technician_of_dealership_fk")]
    [InlineData(Violation.UnqualifiedTechnician, "23503", "appointment_technician_qualified_fk")]
    [InlineData(Violation.VehicleOfAnotherCustomer, "23503", "appointment_vehicle_of_customer_fk")]
    [InlineData(Violation.DuplicateIdempotencyKey, "23505", "appointment_idempotency_key_uq")]
    [InlineData(Violation.StartEqualsEnd, "23514", "appointment_interval_ck")]
    public async Task DirectInsert__ViolatesOneRule__NamedConstraintAndSqlState(
        Violation violation, string expectedSqlState, string expectedConstraint)
    {
        await fixture.ResetAsync();
        var owner = fixture.OwnerConnectionString;

        // A valid booking at D1: B1, T1 (Oil Change and Brake Service), V1 of C1. Each case below
        // changes one thing in it. The duplicate-key case needs the first row to exist.
        var key = Guid.NewGuid().ToString();
        if (violation == Violation.DuplicateIdempotencyKey)
        {
            await TestData.InsertAppointmentAsync(
                owner, Guid.CreateVersion7(), SeedIds.C1, SeedIds.V1, SeedIds.OilChange,
                SeedIds.D1, SeedIds.D1_B1, SeedIds.D1_T1, At(9), At(10), idempotencyKey: key);
        }

        Task Insert(
            Guid? customer = null, Guid? serviceType = null, Guid? dealership = null,
            Guid? bay = null, Guid? technician = null, DateTimeOffset? start = null, DateTimeOffset? end = null) =>
            TestData.InsertAppointmentAsync(
                owner,
                Guid.CreateVersion7(),
                customer ?? SeedIds.C1,
                SeedIds.V1,
                serviceType ?? SeedIds.OilChange,
                dealership ?? SeedIds.D1,
                bay ?? SeedIds.D1_B1,
                technician ?? SeedIds.D1_T1,
                start ?? At(9),
                end ?? At(10),
                idempotencyKey: violation == Violation.DuplicateIdempotencyKey ? key : null);

        var attempt = violation switch
        {
            Violation.BayOfAnotherDealership => Insert(bay: SeedIds.D2_B1),
            Violation.TechnicianOfAnotherDealership => Insert(technician: SeedIds.D2_T1),
            Violation.UnqualifiedTechnician => Insert(serviceType: SeedIds.BrakeService, technician: SeedIds.D1_T2),
            Violation.VehicleOfAnotherCustomer => Insert(customer: SeedIds.C2),
            Violation.DuplicateIdempotencyKey => Insert(start: At(11), end: At(12)),
            Violation.StartEqualsEnd => Insert(start: At(9), end: At(9)),
            _ => throw new ArgumentOutOfRangeException(nameof(violation)),
        };

        var error = await Assert.ThrowsAsync<PostgresException>(() => attempt);

        Assert.Equal(expectedSqlState, error.SqlState);
        Assert.Equal(expectedConstraint, error.ConstraintName);
    }
}
