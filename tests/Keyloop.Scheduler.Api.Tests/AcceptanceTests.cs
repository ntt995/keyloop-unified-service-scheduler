using System.Net;
using System.Text.Json;
using Keyloop.Scheduler.TestSupport;
using Xunit;

namespace Keyloop.Scheduler.Api.Tests;

// The acceptance examples of requirements §4, with the responses of contract §9.
[Trait("Category", "Integration")]
public sealed class AcceptanceTests(PostgresFixture fixture) : ApiTest(fixture)
{
    [Fact]
    // T6-19: AC-1 (V-30). IDs are sent in upper case and come back in lower case.
    public async Task Book__OilChangeAt0900NothingBooked__Confirmed_B1_T1()
    {
        var response = await PostAsync(Body().ToUpperInvariant()
            .Replace("CUSTOMERID", "customerId", StringComparison.Ordinal)
            .Replace("VEHICLEID", "vehicleId", StringComparison.Ordinal)
            .Replace("SERVICETYPEID", "serviceTypeId", StringComparison.Ordinal)
            .Replace("DEALERSHIPID", "dealershipId", StringComparison.Ordinal)
            .Replace("STARTAT", "startAt", StringComparison.Ordinal));

        var appointment = await IsCreatedAsync(response);

        var id = appointment.GetProperty("id").GetString()!;
        Assert.Equal(Guid.Parse(id).ToString("D"), id);
        var expected = $$"""
            {"id":"{{id}}","status":"Confirmed",
             "customerId":"00000000-0000-7000-8000-000000000c01",
             "vehicleId":"00000000-0000-7000-8000-000000000e01",
             "dealershipId":"00000000-0000-7000-8000-000000000d01",
             "serviceType":{"id":"00000000-0000-7000-8000-0000000005e1","code":"OIL_CHANGE","name":"Oil Change"},
             "serviceBay":{"id":"00000000-0000-7000-8000-000000000b11","code":"B1"},
             "technician":{"id":"00000000-0000-7000-8000-000000000a11","code":"T1"},
             "startAt":"2027-01-11T09:00:00Z","endAt":"2027-01-11T10:00:00Z"}
            """;
        AssertSameJson(expected, appointment.GetRawText());
    }

    [Fact]
    // T6-20: AC-2, intervals are half-open.
    public async Task Book__StartingWhenAnotherEnds__ReusesB1AndT1()
    {
        await BookedAsync(Body());

        var second = await BookedAsync(await OtherVehicleBodyAsync(At("10:00")));

        AssertAssigned(second, "B1", "T1");
    }

    [Fact]
    // T6-21 (RF-1, V-31): a service may end exactly at closing time.
    public async Task Book__BrakeServiceEndingAtClosing__Confirmed()
    {
        var booked = await BookedAsync(Body(serviceTypeId: SeedIds.BrakeService, startAt: At("16:00")));

        Assert.Equal("2027-01-11T18:00:00Z", booked.GetProperty("endAt").GetString());
    }

    [Theory]
    // T6-21: AC-11, one minute over, and a closed day (2027-01-17 is a Sunday, in the future).
    [InlineData("2027-01-11T17:01:00Z", false)]
    [InlineData("2027-01-11T17:00:00Z", true)]
    [InlineData("2027-01-17T09:00:00Z", false)]
    public async Task Book__OutsideOpeningHours__Rejected(string startAt, bool brakeService)
    {
        await PostIsProblemAsync(
            Body(serviceTypeId: brakeService ? SeedIds.BrakeService : SeedIds.OilChange, startAt: startAt),
            HttpStatusCode.UnprocessableEntity,
            "BOOKING_REJECTED",
            ("OUTSIDE_OPENING_HOURS", "startAt"));
    }

    [Fact]
    // T6-22: AC-3 (V-30).
    public async Task Book__OverlappingTheFirst__ConfirmedOnB2WithT2()
    {
        await BookedAsync(Body());

        var second = await BookedAsync(await OtherVehicleBodyAsync(At("09:30")));

        AssertAssigned(second, "B2", "T2");
    }

    [Fact]
    // T6-23: AC-4. T3 is free, so only the bays are missing.
    public async Task Book__BothBaysTaken__SlotUnavailableNoBay()
    {
        AssertAssigned(await BookedAsync(await OtherVehicleBodyAsync(At("09:00"))), "B1", "T1");
        AssertAssigned(await BookedAsync(await OtherVehicleBodyAsync(At("09:00"))), "B2", "T2");

        await PostIsProblemAsync(
            await OtherVehicleBodyAsync(At("09:30")),
            HttpStatusCode.Conflict,
            "SLOT_UNAVAILABLE",
            ("NO_BAY_AVAILABLE", null));

        Assert.Equal(2, await CountAsync());
    }

    [Fact]
    // T6-24: AC-5.
    public async Task Book__TheOnlyBrakeTechnicianBooked__SlotUnavailableNoTechnician()
    {
        AssertAssigned(
            await BookedAsync(await OtherVehicleBodyAsync(At("09:00"), SeedIds.BrakeService)), "B1", "T1");

        await PostIsProblemAsync(
            await OtherVehicleBodyAsync(At("09:00"), SeedIds.BrakeService),
            HttpStatusCode.Conflict,
            "SLOT_UNAVAILABLE",
            ("NO_QUALIFIED_TECHNICIAN_AVAILABLE", null));
    }

    [Fact]
    // T6-25: AC-6. B1 is free at 09:00 but not for the whole two hours.
    public async Task Book__NoBayFreeForTheWholeDuration__SlotUnavailableNoBay()
    {
        await ArrangeAsync(SeedIds.D1_B1, SeedIds.D1_T2, 10);
        await ArrangeAsync(SeedIds.D1_B2, SeedIds.D1_T3, 9);
        await ArrangeAsync(SeedIds.D1_B2, SeedIds.D1_T3, 10);

        await PostIsProblemAsync(
            Body(serviceTypeId: SeedIds.BrakeService),
            HttpStatusCode.Conflict,
            "SLOT_UNAVAILABLE",
            ("NO_BAY_AVAILABLE", null));
    }

    [Fact]
    // T6-26: AC-9.
    public async Task Book__VehicleAlreadyBooked__SlotUnavailableOnVehicleId()
    {
        await BookedAsync(Body());

        await PostIsProblemAsync(
            Body(startAt: At("09:30")),
            HttpStatusCode.Conflict,
            "SLOT_UNAVAILABLE",
            ("VEHICLE_ALREADY_BOOKED", "vehicleId"));
    }

    [Theory]
    // T6-27: AC-10, and the field of every reference rule (contract §5.1).
    [InlineData("customerId", "CUSTOMER_NOT_FOUND", "customerId")]
    [InlineData("vehicleId", "VEHICLE_NOT_FOUND", "vehicleId")]
    [InlineData("serviceTypeId", "SERVICE_TYPE_NOT_FOUND", "serviceTypeId")]
    [InlineData("dealershipId", "DEALERSHIP_NOT_FOUND", "dealershipId")]
    public async Task Book__UnknownReference__Rejected(string unknown, string code, string field)
    {
        var id = Guid.CreateVersion7();

        await PostIsProblemAsync(
            Body(
                customerId: unknown == "customerId" ? id : null,
                vehicleId: unknown == "vehicleId" ? id : null,
                serviceTypeId: unknown == "serviceTypeId" ? id : null,
                dealershipId: unknown == "dealershipId" ? id : null),
            HttpStatusCode.UnprocessableEntity,
            "BOOKING_REJECTED",
            (code, field));
    }

    [Fact]
    // T6-27: AC-10. 09:00 is inside opening hours, so only the past rule fails.
    public async Task Book__StartInPast__Rejected()
    {
        Factory.Clock.Set(new DateTimeOffset(2027, 1, 11, 10, 0, 0, TimeSpan.Zero));

        await PostIsProblemAsync(
            Body(), HttpStatusCode.UnprocessableEntity, "BOOKING_REJECTED", ("START_IN_PAST", "startAt"));
    }

    [Fact]
    // T6-27: AC-10.
    public async Task Book__VehicleOfAnotherCustomer__Rejected()
    {
        await PostIsProblemAsync(
            Body(customerId: SeedIds.C1, vehicleId: SeedIds.V2),
            HttpStatusCode.UnprocessableEntity,
            "BOOKING_REJECTED",
            ("VEHICLE_NOT_OWNED_BY_CUSTOMER", "vehicleId"));
    }

    [Fact]
    // T6-28 (V-37): every rule that can be checked, in catalogue order. Without a service type there
    // is no end time, so opening hours aren't judged.
    public async Task Book__UnknownServiceTypeInThePast__BothRulesAndNoOpeningHours()
    {
        await PostIsProblemAsync(
            Body(serviceTypeId: Guid.CreateVersion7(), startAt: "2027-01-10T03:00:00Z"),
            HttpStatusCode.UnprocessableEntity,
            "BOOKING_REJECTED",
            ("SERVICE_TYPE_NOT_FOUND", "serviceTypeId"),
            ("START_IN_PAST", "startAt"));
    }

    [Fact]
    // T6-28
    public async Task Book__EveryReferenceUnknownInThePast__AllListedInOrder()
    {
        await PostIsProblemAsync(
            Body(
                Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(),
                "2027-01-10T09:00:00Z"),
            HttpStatusCode.UnprocessableEntity,
            "BOOKING_REJECTED",
            ("CUSTOMER_NOT_FOUND", "customerId"),
            ("VEHICLE_NOT_FOUND", "vehicleId"),
            ("SERVICE_TYPE_NOT_FOUND", "serviceTypeId"),
            ("DEALERSHIP_NOT_FOUND", "dealershipId"),
            ("START_IN_PAST", "startAt"));
    }

    [Fact]
    // T6-28: a stage-3 failure never reports availability.
    public async Task Book__SlotFullAndStartInPast__RejectedNeverUnavailable()
    {
        await BookedAsync(await OtherVehicleBodyAsync(At("09:00")));
        await BookedAsync(await OtherVehicleBodyAsync(At("09:00")));
        Factory.Clock.Set(new DateTimeOffset(2027, 1, 11, 9, 30, 0, TimeSpan.Zero));

        await PostIsProblemAsync(
            Body(), HttpStatusCode.UnprocessableEntity, "BOOKING_REJECTED", ("START_IN_PAST", "startAt"));
    }

    [Fact]
    // AC-14 (requirements A-12): exactly 6 months ahead is accepted, one minute more is not. The second
    // request is for the same vehicle, but stage 3 fails first, so it is 422, not 409.
    public async Task Book__SixMonthsAheadAndOneMinuteMore__ConfirmedThenRejected()
    {
        Factory.Clock.Set(new DateTimeOffset(2026, 7, 11, 9, 0, 0, TimeSpan.Zero));

        await BookedAsync(Body());
        using var response = await PostAsync(Body(startAt: At("09:01")));

        var problem = await IsProblemAsync(
            response, HttpStatusCode.UnprocessableEntity, "BOOKING_REJECTED", ("START_TOO_FAR_AHEAD", "startAt"));
        Assert.Equal("The start time is more than 6 months ahead.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    // Contract §2.3: a replay is answered before the stage 3 rules, the horizon included. Moving the
    // clock back puts the stored start past the horizon; the retry still gets the original.
    public async Task Replay__StartNowBeyondTheHorizon__OriginalResponse()
    {
        Factory.Clock.Set(new DateTimeOffset(2026, 7, 11, 9, 0, 0, TimeSpan.Zero));
        var key = Guid.NewGuid().ToString();
        var original = await BookedAsync(Body(), key);

        Factory.Clock.Set(new DateTimeOffset(2026, 7, 11, 8, 0, 0, TimeSpan.Zero));
        var retried = await BookedAsync(Body(), key);

        AssertSameJson(original.GetRawText(), retried.GetRawText());
    }

    [Theory]
    // Both ends of the calendar are rejections, not errors: one is in the past, the other beyond the
    // horizon and past the last time a DateTime can hold.
    [InlineData("0001-01-01T00:00:00Z")]
    [InlineData("9999-12-31T23:59:00Z")]
    public async Task Book__StartAtTheEndOfTheCalendar__RejectedNotAnError(string startAt)
    {
        using var response = await PostAsync(Body(startAt: startAt));

        var problem = await JsonAsync(response);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("BOOKING_REJECTED", problem.GetProperty("code").GetString());
    }

    [Fact]
    // T6-29: AC-12 (FR-5).
    public async Task Fetch__ConfirmedAppointment__SameBodyAsTheBooking()
    {
        var booked = await BookedAsync(Body());
        var id = booked.GetProperty("id").GetString()!;

        foreach (var spelling in new[] { id, id.ToUpperInvariant() })
        {
            using var response = await GetAsync($"/appointments/{spelling}");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
            AssertSameJson(booked.GetRawText(), (await JsonAsync(response)).GetRawText());
        }
    }

    [Theory]
    // T6-29: a malformed ID is a 400, not a route that doesn't exist.
    [InlineData("xyz")]
    [InlineData("0193a5e27c1b7d4e9f3a2b6c8d0e1f24")]
    public async Task Fetch__IdNotAUuid__ValidationFailedOnId(string id)
    {
        using var response = await GetAsync($"/appointments/{id}");

        await IsProblemAsync(response, HttpStatusCode.BadRequest, "VALIDATION_FAILED", ("INVALID_UUID", "id"));
        // The outcome event is one per booking request, and this isn't one.
        Assert.Empty(OutcomeEvents());
    }

    [Fact]
    // T6-29
    public async Task Fetch__UnknownId__AppointmentNotFound()
    {
        using var response = await GetAsync($"/appointments/{Guid.CreateVersion7()}");

        await IsProblemAsync(response, HttpStatusCode.NotFound, "APPOINTMENT_NOT_FOUND");
    }

    [Fact]
    // T6-30: AC-8 (V-02, RF-2, V-38). The same instant with another offset is the same request, and
    // so is the key in its other spelling.
    public async Task Replay__SameKeyAndRequest__OriginalResponseAndOneRow()
    {
        var key = Guid.NewGuid().ToString();
        var original = await BookedAsync(Body(), key);

        var copies = new[]
        {
            (Body(), key),
            (Body(startAt: "2027-01-11T10:00:00+01:00"), key),
            (Body(), $"\"{key.ToUpperInvariant()}\""),
        };
        foreach (var (body, spelling) in copies)
        {
            AssertSameJson(original.GetRawText(), (await BookedAsync(body, spelling)).GetRawText());
        }

        Assert.Equal(1, await CountAsync());
        Assert.Equal(
            ["Confirmed", "Replayed", "Replayed", "Replayed"],
            OutcomeEvents().Select(entry => entry.State["Outcome"]));
    }

    [Fact]
    // T6-30: AC-8, the same key for another request.
    public async Task Replay__SameKeyOtherVehicle__KeyReused()
    {
        var key = Guid.NewGuid().ToString();
        await BookedAsync(Body(), key);

        using var response = await PostAsync(await OtherVehicleBodyAsync(At("09:00")), key);

        await IsProblemAsync(
            response,
            HttpStatusCode.UnprocessableEntity,
            "IDEMPOTENCY_KEY_REUSED",
            ("IDEMPOTENCY_KEY_REUSED", "Idempotency-Key"));
        Assert.Equal(1, await CountAsync());
    }

    [Fact]
    // T6-31 (V-03, NFR-3): a retry sent after the start time still gets the original.
    public async Task Replay__RetriedAfterTheStartTime__OriginalResponse()
    {
        Factory.Clock.Set(new DateTimeOffset(2027, 1, 11, 13, 59, 0, TimeSpan.Zero));
        var key = Guid.NewGuid().ToString();
        var original = await BookedAsync(Body(startAt: At("14:00")), key);

        Factory.Clock.Set(new DateTimeOffset(2027, 1, 11, 14, 1, 0, TimeSpan.Zero));
        var retried = await BookedAsync(Body(startAt: At("14:00")), key);

        AssertSameJson(original.GetRawText(), retried.GetRawText());
    }

    [Fact]
    // T6-32: AC-13. A rejection stores nothing, so the retry is judged again.
    public async Task Retry__AfterSlotUnavailable__JudgedAgainAndNothingStored()
    {
        await BookedAsync(await OtherVehicleBodyAsync(At("09:00")));
        await BookedAsync(await OtherVehicleBodyAsync(At("09:00")));
        var body = await OtherVehicleBodyAsync(At("09:00"));
        var key = Guid.NewGuid().ToString();

        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var response = await PostAsync(body, key);
            await IsProblemAsync(
                response, HttpStatusCode.Conflict, "SLOT_UNAVAILABLE", ("NO_BAY_AVAILABLE", null));
        }

        Assert.Equal(0, await CountForKeyAsync(key));
    }

    [Fact]
    // T6-33 (V-39)
    public async Task Book__StartEqualToNow__Confirmed()
    {
        Factory.Clock.Set(new DateTimeOffset(2027, 1, 11, 9, 0, 0, TimeSpan.Zero));

        await BookedAsync(Body());
    }

    private async Task ArrangeAsync(Guid bay, Guid technician, int hour)
    {
        var (customer, vehicle) = await TestData.AddCustomerWithVehicleAsync(Owner);
        var start = new DateTimeOffset(2027, 1, 11, hour, 0, 0, TimeSpan.Zero);
        await TestData.InsertAppointmentAsync(
            Owner, Guid.CreateVersion7(), customer, vehicle, SeedIds.OilChange, SeedIds.D1, bay, technician,
            start, start.AddHours(1));
    }
}
