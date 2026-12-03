using Keyloop.Scheduler.Application.Tests.Fakes;
using Keyloop.Scheduler.Domain;
using Keyloop.Scheduler.TestSupport;
using Xunit;

namespace Keyloop.Scheduler.Application.Tests;

// Booking order of architecture.md §3.1, items 2 to 7.
[Trait("Category", "Unit")]
public class BookingOrderTests
{
    [Fact]
    // T5-01
    public async Task Create__NothingStoredAndReferencesValid__CreatedFromTheTransaction()
    {
        var harness = new BookingHarness();
        var command = TestBookings.Command();

        var outcome = await harness.CreateAsync(command);

        var created = Assert.IsType<BookingOutcome.Created>(outcome);
        var request = Assert.Single(harness.Transaction.Requests);
        Assert.Equal(request.NewAppointmentId, created.Appointment.Id);
        Assert.Equal(command, request.Command);
        Assert.Equal(TestBookings.OilChange, request.ServiceType);
        Assert.Equal(
            new ServiceInterval(
                TestBookings.At("2027-01-11T09:00:00Z").UtcDateTime,
                TestBookings.At("2027-01-11T10:00:00Z").UtcDateTime),
            request.Interval);
        Assert.Equal(DateTimeKind.Utc, request.Interval.StartUtc.Kind);
        Assert.Equal(
            RequestFingerprint.Compute(SeedIds.C1, SeedIds.V1, SeedIds.OilChange, SeedIds.D1, command.StartAt),
            request.Fingerprint);
        Assert.Same(harness.ReferenceData.Resources, request.Resources);
        Assert.Equal((SeedIds.D1, SeedIds.OilChange), Assert.Single(harness.ReferenceData.ResourcesCalls));
    }

    [Fact]
    // T5-01, AC 1: the ports are called in the booking order.
    public async Task Create__NewBooking__PortsAreCalledInBookingOrder()
    {
        var harness = new BookingHarness();

        await harness.CreateAsync(TestBookings.Command());

        Assert.Equal(["FindByKey", "Load", "GetOpeningHours", "LoadResources", "Execute"], harness.Calls);
    }

    [Fact]
    // T5-02
    public async Task Create__KeyStoredWithSameFingerprint__CreatedWithoutReadingReferencesOrClock()
    {
        var harness = new BookingHarness();
        var command = TestBookings.Command();
        var stored = TestBookings.StoredFor(command);
        harness.Appointments.Store(command.IdempotencyKey, stored);

        var outcome = await harness.CreateAsync(command);

        Assert.Equal(new BookingOutcome.Created(stored.Appointment), outcome);
        Assert.Equal(1, harness.Appointments.FindByKeyCalls);
        Assert.Equal(0, harness.ReferenceData.LoadCalls);
        Assert.Empty(harness.ReferenceData.OpeningHoursCalls);
        Assert.Empty(harness.ReferenceData.ResourcesCalls);
        Assert.Empty(harness.Transaction.Requests);
        Assert.Equal(0, harness.Clock.UtcNowCalls);
    }

    [Fact]
    // T5-03
    public async Task Create__KeyStoredWithDifferentFingerprint__KeyReusedWithoutTransaction()
    {
        var harness = new BookingHarness();
        var command = TestBookings.Command();
        harness.Appointments.Store(command.IdempotencyKey, TestBookings.StoredFor(command));

        var outcome = await harness.CreateAsync(command with { VehicleId = SeedIds.V2 });

        Assert.IsType<BookingOutcome.KeyReused>(outcome);
        Assert.Equal(["FindByKey"], harness.Calls);
        Assert.Equal(0, harness.Clock.UtcNowCalls);
    }

    [Fact]
    // T5-04, V-03: the retry arrives after the start time, and still gets the original.
    public async Task Create__RetryAfterStartTime__CreatedWithTheOriginalAppointment()
    {
        var harness = new BookingHarness();
        var command = TestBookings.Command("2027-01-11T14:00:00Z");
        harness.Clock.Set(TestBookings.At("2027-01-11T13:59:00Z"));

        var first = Assert.IsType<BookingOutcome.Created>(await harness.CreateAsync(command));

        var committed = Assert.Single(harness.Transaction.Requests);
        harness.Appointments.Store(command.IdempotencyKey, new StoredBooking(first.Appointment, committed.Fingerprint));
        harness.Clock.Set(TestBookings.At("2027-01-11T14:01:00Z"));

        var retry = Assert.IsType<BookingOutcome.Created>(await harness.CreateAsync(command));

        Assert.Equal(first.Appointment.Id, retry.Appointment.Id);
        Assert.Single(harness.Transaction.Requests);
    }

    [Fact]
    // T5-05, V-37: every failed rule, and availability is never looked at.
    public async Task Create__UnknownServiceTypeAndStartInPast__RejectedWithBothAndNoAvailabilityCheck()
    {
        var harness = new BookingHarness();
        harness.ReferenceData.ReferenceData = TestBookings.ValidReferenceData with { ServiceType = null };

        var outcome = await harness.CreateAsync(TestBookings.Command("2027-01-11T05:00:00Z"));

        var rejected = Assert.IsType<BookingOutcome.Rejected>(outcome);
        Assert.Equal([BookingRuleCode.ServiceTypeNotFound, BookingRuleCode.StartInPast], rejected.Rules);
        Assert.Empty(harness.ReferenceData.OpeningHoursCalls);
        Assert.Empty(harness.ReferenceData.ResourcesCalls);
        Assert.Empty(harness.Transaction.Requests);
    }

    [Fact]
    // T5-05: the other half of "the interval needs both" (an unknown dealership has no zone).
    public async Task Create__UnknownDealership__RejectedWithoutReadingOpeningHours()
    {
        var harness = new BookingHarness();
        harness.ReferenceData.ReferenceData = TestBookings.ValidReferenceData with { Dealership = null };

        var outcome = await harness.CreateAsync(TestBookings.Command());

        var rejected = Assert.IsType<BookingOutcome.Rejected>(outcome);
        Assert.Equal([BookingRuleCode.DealershipNotFound], rejected.Rules);
        Assert.Empty(harness.ReferenceData.OpeningHoursCalls);
        Assert.Empty(harness.ReferenceData.ResourcesCalls);
        Assert.Empty(harness.Transaction.Requests);
    }

    [Fact]
    // T5-06: 23:30 UTC on Saturday is 00:30 on Sunday in London (BST).
    public async Task Create__UtcDayDiffersFromLocalDay__OpeningHoursReadForTheLocalDay()
    {
        var harness = new BookingHarness();

        await harness.CreateAsync(TestBookings.Command("2026-06-06T23:30:00Z"));

        Assert.Equal((SeedIds.D1, 7), Assert.Single(harness.ReferenceData.OpeningHoursCalls));
    }

    [Fact]
    // Not in the ticket: this end doesn't fit in a DateTime. Stage 3 lists every rule it can check, so
    // the start reaches the opening-hours rule even though it is past the horizon (requirements A-12).
    // BookingRules already rejects it, so the service mustn't fail while computing it.
    public async Task Create__EndBeyondTheLastRepresentableTime__RejectedNotThrown()
    {
        var harness = new BookingHarness();

        var outcome = await harness.CreateAsync(TestBookings.Command("9999-12-31T23:30:00Z"));

        var rejected = Assert.IsType<BookingOutcome.Rejected>(outcome);
        Assert.Equal([BookingRuleCode.StartTooFarAhead, BookingRuleCode.OutsideOpeningHours], rejected.Rules);
        Assert.Empty(harness.ReferenceData.OpeningHoursCalls);
    }

    public static TheoryData<string> TransactionResults() => new("Confirmed", "Replayed", "KeyReused", "Unavailable", "Busy");

    [Theory]
    [MemberData(nameof(TransactionResults))]
    // T5-07
    public async Task Create__EachTransactionResult__MapsToTheMatchingOutcome(string resultName)
    {
        var harness = new BookingHarness();
        var command = TestBookings.Command();
        var appointment = TestBookings.StoredFor(command).Appointment;
        IReadOnlyList<AvailabilityReason> reasons =
            [AvailabilityReason.NoBayAvailable, AvailabilityReason.NoQualifiedTechnicianAvailable];

        (BookingTransactionResult Result, BookingOutcome Expected) mapping = resultName switch
        {
            "Confirmed" => (
                new BookingTransactionResult.Confirmed(appointment, TestBookings.LockWait),
                new BookingOutcome.Created(appointment)),
            "Replayed" => (
                new BookingTransactionResult.Replayed(appointment, TestBookings.LockWait),
                new BookingOutcome.Created(appointment)),
            "KeyReused" => (
                new BookingTransactionResult.KeyReused(TestBookings.LockWait),
                new BookingOutcome.KeyReused()),
            "Unavailable" => (
                new BookingTransactionResult.Unavailable(reasons, TestBookings.LockWait),
                new BookingOutcome.Unavailable(reasons)),
            "Busy" => (
                new BookingTransactionResult.Busy(TestBookings.LockWait),
                new BookingOutcome.Busy()),
            _ => throw new ArgumentOutOfRangeException(nameof(resultName), resultName, message: null),
        };
        harness.Transaction.OnExecute = _ => Task.FromResult(mapping.Result);

        var outcome = await harness.CreateAsync(command);

        Assert.Equal(mapping.Expected, outcome);
    }

    [Fact]
    // T5-13, data-model §1
    public async Task Create__NewBooking__AppointmentIdIsUuidVersion7()
    {
        var harness = new BookingHarness();

        await harness.CreateAsync(TestBookings.Command());

        Assert.Equal(7, Assert.Single(harness.Transaction.Requests).NewAppointmentId.Version);
    }
}
