using Keyloop.Scheduler.Application;
using Keyloop.Scheduler.Domain;
using Keyloop.Scheduler.TestSupport;
using Xunit;
using static Keyloop.Scheduler.Persistence.Tests.BookingHarness;

namespace Keyloop.Scheduler.Persistence.Tests;

// Statements 4 to 10 with nothing running beside them.
[Trait("Category", "Integration")]
public sealed class BookingTransactionTests(PostgresFixture fixture) : IAsyncLifetime
{
    private readonly BookingHarness _harness = new(fixture.AppConnectionString);

    private string Owner => fixture.OwnerConnectionString;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await fixture.ResetAsync();

    public ValueTask DisposeAsync() => _harness.DisposeAsync();

    [Fact]
    // T4-06
    public async Task Execute__OilChangeAt0900NothingBooked__ConfirmedWithB1AndT1()
    {
        var request = await _harness.RequestAsync();

        var result = await _harness.ExecuteAsync(request);

        var confirmed = Assert.IsType<BookingTransactionResult.Confirmed>(result);
        var expected = new AppointmentView(
            request.NewAppointmentId,
            "Confirmed",
            SeedIds.C1,
            SeedIds.V1,
            SeedIds.D1,
            new ServiceTypeRef(SeedIds.OilChange, "OIL_CHANGE", "Oil Change"),
            new ResourceRef(SeedIds.D1_B1, "B1"),
            new ResourceRef(SeedIds.D1_T1, "T1"),
            Nine.UtcDateTime,
            Nine.UtcDateTime.AddHours(1));
        Assert.Equal(expected, confirmed.Appointment);

        // What the caller was told is what was committed.
        var stored = await _harness.Appointments.FindByIdempotencyKeyAsync(request.Command.IdempotencyKey, Cancellation);
        Assert.NotNull(stored);
        Assert.Equal(expected, stored.Appointment);
        Assert.Equal(request.Fingerprint, stored.Fingerprint);
        Assert.Equal(1, await CountAsync(Owner));
    }

    [Fact]
    // T4-07. The original also occupies the vehicle, so a key check made after the availability
    // check, or not at all, would answer "unavailable".
    public async Task Execute__StoredKeySameRequest__ReplayedAndNothingAdded()
    {
        var first = await _harness.RequestAsync();
        var original = Assert.IsType<BookingTransactionResult.Confirmed>(await _harness.ExecuteAsync(first));

        var result = await _harness.ExecuteAsync(first with { NewAppointmentId = Guid.CreateVersion7() });

        var replayed = Assert.IsType<BookingTransactionResult.Replayed>(result);
        Assert.Equal(original.Appointment, replayed.Appointment);
        Assert.Equal(1, await CountAsync(Owner));
        Assert.Equal(0, await PgActivity.CountIdleInTransactionAsync(fixture.AppConnectionString));
    }

    [Fact]
    // T4-07
    public async Task Execute__StoredKeyDifferentRequest__KeyReusedAndNothingAdded()
    {
        var first = await _harness.RequestAsync();
        await _harness.ExecuteAsync(first);
        var other = await _harness.RequestAsync(startAt: Nine.AddHours(2), key: first.Command.IdempotencyKey);

        var result = await _harness.ExecuteAsync(other);

        Assert.IsType<BookingTransactionResult.KeyReused>(result);
        Assert.Equal(1, await CountAsync(Owner));
    }

    [Fact]
    // T4-08. T3 is free, so only the bays are missing.
    public async Task Execute__BothBaysTaken__UnavailableNoBayAndNoRow()
    {
        await BookOtherVehicleAsync(Owner, SeedIds.D1_B1, SeedIds.D1_T1, Nine);
        await BookOtherVehicleAsync(Owner, SeedIds.D1_B2, SeedIds.D1_T2, Nine);
        var request = await _harness.RequestAsync(startAt: Nine.AddMinutes(30));

        var result = await _harness.ExecuteAsync(request);

        var unavailable = Assert.IsType<BookingTransactionResult.Unavailable>(result);
        Assert.Equal([AvailabilityReason.NoBayAvailable], unavailable.Reasons);
        Assert.Equal(0, await CountForKeyAsync(Owner, request.Command.IdempotencyKey));
        Assert.Equal(0, await PgActivity.CountIdleInTransactionAsync(fixture.AppConnectionString));
    }

    [Fact]
    // FR-4: every reason. The vehicle's other booking is at D2, which only the vehicle branch of
    // the overlap query can see.
    public async Task Execute__BaysTakenAndVehicleBookedAtAnotherDealership__BothReasons()
    {
        await BookOtherVehicleAsync(Owner, SeedIds.D1_B1, SeedIds.D1_T1, Nine);
        await BookOtherVehicleAsync(Owner, SeedIds.D1_B2, SeedIds.D1_T2, Nine);
        await TestData.InsertAppointmentAsync(
            Owner, Guid.CreateVersion7(), SeedIds.C1, SeedIds.V1, SeedIds.OilChange,
            SeedIds.D2, SeedIds.D2_B1, SeedIds.D2_T1, Nine, Nine.AddHours(1));

        var result = await _harness.ExecuteAsync(await _harness.RequestAsync());

        var unavailable = Assert.IsType<BookingTransactionResult.Unavailable>(result);
        Assert.Equal(
            [AvailabilityReason.NoBayAvailable, AvailabilityReason.VehicleAlreadyBooked], unavailable.Reasons);
    }

    [Theory]
    // FR-2, AC-2: intervals are half-open, so bookings that only touch don't overlap.
    [InlineData(0, 60)]
    [InlineData(60, 0)]
    public async Task Execute__BackToBackWithAnotherBooking__ReusesB1AndT1(int otherMinutes, int requestedMinutes)
    {
        await BookOtherVehicleAsync(Owner, SeedIds.D1_B1, SeedIds.D1_T1, Nine.AddMinutes(otherMinutes));

        var result = await _harness.ExecuteAsync(
            await _harness.RequestAsync(startAt: Nine.AddMinutes(requestedMinutes)));

        var confirmed = Assert.IsType<BookingTransactionResult.Confirmed>(result);
        Assert.Equal(SeedIds.D1_B1, confirmed.Appointment.ServiceBay.Id);
        Assert.Equal(SeedIds.D1_T1, confirmed.Appointment.Technician.Id);
    }
}
