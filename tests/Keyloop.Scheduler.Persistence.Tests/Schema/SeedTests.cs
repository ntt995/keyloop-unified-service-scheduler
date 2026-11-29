using Keyloop.Scheduler.TestSupport;
using Xunit;

namespace Keyloop.Scheduler.Persistence.Tests.Schema;

[Trait("Category", "Integration")]
public class SeedTests(PostgresFixture fixture)
{
    [Fact(DisplayName = "T2-04 BookingLock__EveryDealership__ExactlyOneRow")]
    public async Task BookingLock__EveryDealership__ExactlyOneRow()
    {
        // LEFT JOIN, so a dealership without a lock row shows up with a count of 0.
        var counts = await Db.QueryAsync(
            fixture.OwnerConnectionString,
            """
            SELECT d.id, count(l.dealership_id)
            FROM dealership AS d
            LEFT JOIN dealership_booking_lock AS l ON l.dealership_id = d.id
            GROUP BY d.id
            """,
            reader => (DealershipId: reader.GetGuid(0), Locks: reader.GetInt64(1)));

        Assert.Equal(new[] { SeedIds.D1, SeedIds.D2 }, counts.Select(c => c.DealershipId).Order());
        Assert.All(counts, c => Assert.Equal(1, c.Locks));
    }

    [Fact(DisplayName = "T2-05 Dealership__TimeZone__ResolvesInDotNet")]
    public async Task Dealership__TimeZone__ResolvesInDotNet()
    {
        var zones = await Db.QueryAsync(fixture.OwnerConnectionString, "SELECT time_zone FROM dealership", reader => reader.GetString(0));

        Assert.NotEmpty(zones);
        Assert.All(zones, zone => Assert.NotNull(TimeZoneInfo.FindSystemTimeZoneById(zone)));
    }

    [Fact(DisplayName = "T2-06 Seed__Dealerships__MatchSeedIds")]
    public async Task Seed__Dealerships__MatchSeedIds()
    {
        var dealerships = await Db.QueryAsync(
            fixture.OwnerConnectionString,
            "SELECT id, time_zone FROM dealership ORDER BY id",
            reader => (Id: reader.GetGuid(0), Zone: reader.GetString(1)));

        Assert.Equal(
            [(SeedIds.D1, "Europe/London"), (SeedIds.D2, "Europe/London")],
            dealerships);
    }

    [Fact(DisplayName = "T2-06 Seed__OpeningHours__MondayToSaturdayEightToSixAndNoSunday")]
    public async Task Seed__OpeningHours__MondayToSaturdayEightToSixAndNoSunday()
    {
        var hours = await Db.QueryAsync(
            fixture.OwnerConnectionString,
            "SELECT dealership_id, iso_day_of_week, opens_at, closes_at FROM dealership_opening_hours ORDER BY dealership_id, iso_day_of_week",
            reader => (
                Dealership: reader.GetGuid(0),
                Day: (int)reader.GetInt16(1),
                Opens: reader.GetFieldValue<TimeOnly>(2),
                Closes: reader.GetFieldValue<TimeOnly>(3)));

        foreach (var dealership in new[] { SeedIds.D1, SeedIds.D2 })
        {
            var days = hours.Where(h => h.Dealership == dealership).ToList();

            // Monday to Saturday are ISO 1 to 6. Sunday is 7 and has no row, so it is closed.
            Assert.Equal(Enumerable.Range(1, 6), days.Select(h => h.Day));
            Assert.All(days, h =>
            {
                Assert.Equal(new TimeOnly(8, 0), h.Opens);
                Assert.Equal(new TimeOnly(18, 0), h.Closes);
            });
        }

        Assert.Equal(12, hours.Count);
    }

    [Fact(DisplayName = "T2-06 Seed__BaysAndTechnicians__MatchSeedIds")]
    public async Task Seed__BaysAndTechnicians__MatchSeedIds()
    {
        var bays = await Db.QueryAsync(
            fixture.OwnerConnectionString,
            "SELECT id, dealership_id, code FROM service_bay ORDER BY id",
            reader => (Id: reader.GetGuid(0), Dealership: reader.GetGuid(1), Code: reader.GetString(2)));
        var technicians = await Db.QueryAsync(
            fixture.OwnerConnectionString,
            "SELECT id, dealership_id, code FROM technician ORDER BY id",
            reader => (Id: reader.GetGuid(0), Dealership: reader.GetGuid(1), Code: reader.GetString(2)));

        Assert.Equal(
            [
                (SeedIds.D1_B1, SeedIds.D1, "B1"),
                (SeedIds.D1_B2, SeedIds.D1, "B2"),
                (SeedIds.D2_B1, SeedIds.D2, "B1"),
            ],
            bays);
        Assert.Equal(
            [
                (SeedIds.D1_T1, SeedIds.D1, "T1"),
                (SeedIds.D1_T2, SeedIds.D1, "T2"),
                (SeedIds.D1_T3, SeedIds.D1, "T3"),
                (SeedIds.D2_T1, SeedIds.D2, "T1"),
            ],
            technicians);
    }

    [Fact(DisplayName = "T2-06 Seed__ServiceTypesAndQualifications__MatchSeedIds")]
    public async Task Seed__ServiceTypesAndQualifications__MatchSeedIds()
    {
        var serviceTypes = await Db.QueryAsync(
            fixture.OwnerConnectionString,
            "SELECT id, code, name, duration_minutes FROM service_type ORDER BY id",
            reader => (Id: reader.GetGuid(0), Code: reader.GetString(1), Name: reader.GetString(2), Minutes: reader.GetInt32(3)));
        var qualifications = await Db.QueryAsync(
            fixture.OwnerConnectionString,
            "SELECT technician_id, service_type_id FROM technician_qualification",
            reader => (Technician: reader.GetGuid(0), ServiceType: reader.GetGuid(1)));

        Assert.Equal(
            [
                (SeedIds.OilChange, "OIL_CHANGE", "Oil Change", 60),
                (SeedIds.BrakeService, "BRAKE_SERVICE", "Brake Service", 120),
            ],
            serviceTypes);

        // T1 does both services at both dealerships. T2 and T3 at D1 do Oil Change only.
        Assert.Equal(
            new[]
            {
                (SeedIds.D1_T1, SeedIds.OilChange),
                (SeedIds.D1_T1, SeedIds.BrakeService),
                (SeedIds.D1_T2, SeedIds.OilChange),
                (SeedIds.D1_T3, SeedIds.OilChange),
                (SeedIds.D2_T1, SeedIds.OilChange),
                (SeedIds.D2_T1, SeedIds.BrakeService),
            }.OrderBy(q => q.Item1).ThenBy(q => q.Item2),
            qualifications.OrderBy(q => q.Technician).ThenBy(q => q.ServiceType));
    }

    [Fact(DisplayName = "T2-06 Seed__CustomersAndVehicles__ContainSeedIds")]
    public async Task Seed__CustomersAndVehicles__ContainSeedIds()
    {
        var customers = await Db.QueryAsync(
            fixture.OwnerConnectionString, "SELECT id FROM customer", reader => reader.GetGuid(0));
        var vehicles = await Db.QueryAsync(
            fixture.OwnerConnectionString,
            "SELECT id, customer_id FROM vehicle",
            reader => (Id: reader.GetGuid(0), Customer: reader.GetGuid(1)));

        // Contain, not equal: other tests add customers with TestData.AddCustomerWithVehicleAsync,
        // and nothing removes them. Every other seeded table is never written by a test.
        Assert.Contains(SeedIds.C1, customers);
        Assert.Contains(SeedIds.C2, customers);
        Assert.Contains((SeedIds.V1, SeedIds.C1), vehicles);
        Assert.Contains((SeedIds.V2, SeedIds.C2), vehicles);
    }
}
