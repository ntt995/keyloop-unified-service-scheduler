using Xunit;
using static Keyloop.Scheduler.Domain.AvailabilityReason;

namespace Keyloop.Scheduler.Domain.Tests;

// The setup of requirements §4: D1 has bays B1 and B2 and technicians T1, T2 and T3.
// The lists are deliberately out of code order, so "take the first one" can't pass.
[Trait("Category", "Unit")]
public class AllocationTests
{
    private static readonly Resource B1 = new(Id(0xb1), "B1");
    private static readonly Resource B2 = new(Id(0xb2), "B2");
    private static readonly Resource T1 = new(Id(0xf1), "T1");
    private static readonly Resource T2 = new(Id(0xf2), "T2");
    private static readonly Resource T3 = new(Id(0xf3), "T3");

    private static readonly Resource[] Bays = [B2, B1];
    private static readonly Resource[] OilChangeTechnicians = [T3, T1, T2];
    private static readonly Resource[] BrakeServiceTechnicians = [T1];

    private static readonly Guid RequestedVehicle = Id(0xe1);
    private static readonly Guid OtherVehicle = Id(0xe2);
    private static readonly Guid ThirdVehicle = Id(0xe3);

    [Fact]
    // T3-20 (AC-1)
    public void Pick__NothingBooked__TakesLowestBayAndTechnicianCodes()
    {
        var result = Allocation.Pick(Bays, OilChangeTechnicians, [], RequestedVehicle);

        Assert.Equal<AllocationResult>(new Allocated(B1, T1), result);
    }

    [Fact]
    // T3-21 (AC-3)
    public void Pick__FirstBayAndTechnicianBusy__TakesTheNextFreeOnes()
    {
        var result = Allocation.Pick(Bays, OilChangeTechnicians, [Busy(B1, T1, OtherVehicle)], RequestedVehicle);

        Assert.Equal<AllocationResult>(new Allocated(B2, T2), result);
    }

    [Fact]
    // T3-22 (AC-4). T3 is free, but there's no bay.
    public void Pick__EveryBayBusy__ReportsNoBay()
    {
        var result = Allocation.Pick(
            Bays,
            OilChangeTechnicians,
            [Busy(B1, T1, OtherVehicle), Busy(B2, T2, ThirdVehicle)],
            RequestedVehicle);

        AssertNotAvailable(result, NoBayAvailable);
    }

    [Fact]
    // T3-23 (AC-5). B2 is free, but only T1 is qualified.
    public void Pick__OnlyQualifiedTechnicianBusy__ReportsNoTechnician()
    {
        var result = Allocation.Pick(
            Bays, BrakeServiceTechnicians, [Busy(B1, T1, OtherVehicle)], RequestedVehicle);

        AssertNotAvailable(result, NoQualifiedTechnicianAvailable);
    }

    [Fact]
    // T3-24 (AC-9). The row is from another dealership, so its bay and technician match nothing here,
    // and this dealership's only bay and technician stay free.
    public void Pick__VehicleBookedAtAnotherDealership__ReportsOnlyTheVehicle()
    {
        var elsewhere = new BusyAppointment(Id(0xb9), Id(0xf9), RequestedVehicle);

        var result = Allocation.Pick([B1], [T1], [elsewhere], RequestedVehicle);

        AssertNotAvailable(result, VehicleAlreadyBooked);
    }

    [Fact]
    // AC-9. B2 and T2 are free here, but the vehicle is already in B1: free resources don't allow it.
    public void Pick__VehicleBusyHereWithABayAndTechnicianFree__ReportsOnlyTheVehicle()
    {
        var result = Allocation.Pick(
            Bays, OilChangeTechnicians, [Busy(B1, T1, RequestedVehicle)], RequestedVehicle);

        AssertNotAvailable(result, VehicleAlreadyBooked);
    }

    [Fact]
    // T3-25 (FR-4)
    public void Pick__NothingFreeAndVehicleBusy__ReportsEveryReasonInCatalogueOrder()
    {
        var result = Allocation.Pick([B1], [T1], [Busy(B1, T1, RequestedVehicle)], RequestedVehicle);

        AssertNotAvailable(result, NoBayAvailable, NoQualifiedTechnicianAvailable, VehicleAlreadyBooked);
    }

    [Theory]
    // T3-26. Ordinal order puts B10 before B2, and an upper-case B2 before a lower-case b1.
    // A culture-aware sort would put b1 first.
    [InlineData("B2", "B10", "B10")]
    [InlineData("b1", "B2", "B2")]
    public void Pick__CodeOrder__IsOrdinal(string firstCode, string secondCode, string expectedCode)
    {
        Resource[] bays = [new(Id(1), firstCode), new(Id(2), secondCode)];
        Resource[] technicians = [new(Id(3), firstCode), new(Id(4), secondCode)];

        var allocated = Assert.IsType<Allocated>(Allocation.Pick(bays, technicians, [], RequestedVehicle));

        Assert.Equal(expectedCode, allocated.Bay.Code);
        Assert.Equal(expectedCode, allocated.Technician.Code);
    }

    [Fact]
    // T3-26. Codes are unique within a dealership, so this tie shouldn't happen in real data.
    public void Pick__EqualCodes__TakesTheLowerId()
    {
        Resource[] bays = [new(Id(2), "B1"), new(Id(1), "B1")];
        Resource[] technicians = [new(Id(4), "T1"), new(Id(3), "T1")];

        var allocated = Assert.IsType<Allocated>(Allocation.Pick(bays, technicians, [], RequestedVehicle));

        Assert.Equal(Id(1), allocated.Bay.Id);
        Assert.Equal(Id(3), allocated.Technician.Id);
    }

    [Fact]
    // T3-27
    public void Pick__NoBaysAtAll__ReportsNoBay()
    {
        var result = Allocation.Pick([], OilChangeTechnicians, [], RequestedVehicle);

        AssertNotAvailable(result, NoBayAvailable);
    }

    private static Guid Id(int number) => new(number, 0, 0, new byte[8]);

    private static BusyAppointment Busy(Resource bay, Resource technician, Guid vehicleId) =>
        new(bay.Id, technician.Id, vehicleId);

    private static void AssertNotAvailable(AllocationResult result, params AvailabilityReason[] expected)
    {
        var notAvailable = Assert.IsType<NotAvailable>(result);

        Assert.Equal(expected, notAvailable.Reasons.ToArray());
    }
}
