using System.Globalization;
using Xunit;
using static Keyloop.Scheduler.Domain.Tests.TestTimes;

namespace Keyloop.Scheduler.Domain.Tests;

// The test vectors of contract §6. The expected values come from the contract, not from this code.
[Trait("Category", "Unit")]
public class RequestFingerprintTests
{
    private const string Customer = "00000000-0000-7000-8000-000000000c01";
    private const string Vehicle = "00000000-0000-7000-8000-0000000000e1";
    private const string OtherVehicle = "00000000-0000-7000-8000-0000000000e2";
    private const string ServiceType = "00000000-0000-7000-8000-0000000005a1";
    private const string Dealership = "00000000-0000-7000-8000-000000000d01";

    private const string SameRequestHash = "e4c0b2ca893afab20a9bc4404736c28eebb41d20f0b159858ff3fab49a01581e";
    private const string OtherVehicleHash = "b08652420028b00a91213bb4d1f4286a100b0930f1f3f865a8e081f5fd58c516";

    [Fact]
    // T3-14, vector 1
    public void Compute__ContractRequestWithOffset__MatchesVector1()
    {
        var actual = Hex(Customer, Vehicle, ServiceType, Dealership, "2026-06-01T09:00:00+01:00");

        Assert.Equal(SameRequestHash, actual);
    }

    [Fact]
    // T3-14, vector 2, RF-2
    public void Compute__UpperCaseIdsAndUtcStart__MatchesVector1()
    {
        var actual = Hex(
            Customer.ToUpperInvariant(),
            Vehicle.ToUpperInvariant(),
            ServiceType.ToUpperInvariant(),
            Dealership.ToUpperInvariant(),
            "2026-06-01T08:00:00Z");

        Assert.Equal(SameRequestHash, actual);
    }

    [Fact]
    // T3-14, vector 3
    public void Compute__DifferentVehicle__MatchesVector3()
    {
        var actual = Hex(Customer, OtherVehicle, ServiceType, Dealership, "2026-06-01T08:00:00Z");

        Assert.Equal(OtherVehicleHash, actual);
    }

    [Fact]
    // T3-14. th-TH uses the Buddhist calendar, where 2026 is written as 2569.
    public void Compute__NonGregorianCurrentCulture__MatchesVector1()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("th-TH");
        try
        {
            var actual = Hex(Customer, Vehicle, ServiceType, Dealership, "2026-06-01T09:00:00+01:00");

            Assert.Equal(SameRequestHash, actual);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Fact]
    // T3-14, RF-2
    public void From__SameInstantWithDifferentOffsets__GivesEqualIntervals()
    {
        var withOffset = ServiceInterval.From(At("2026-06-01T09:00:00+01:00"), 60);
        var inUtc = ServiceInterval.From(At("2026-06-01T08:00:00Z"), 60);

        Assert.Equal(inUtc, withOffset);
    }

    private static string Hex(
        string customerId, string vehicleId, string serviceTypeId, string dealershipId, string startAt) =>
        Convert.ToHexStringLower(RequestFingerprint.Compute(
            Guid.Parse(customerId),
            Guid.Parse(vehicleId),
            Guid.Parse(serviceTypeId),
            Guid.Parse(dealershipId),
            At(startAt)));
}
