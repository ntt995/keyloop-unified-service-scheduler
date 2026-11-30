using System.Net;
using Keyloop.Scheduler.TestSupport;
using Xunit;

namespace Keyloop.Scheduler.Api.Tests;

// The booking-outcome event over HTTP: the adapter is registered, and there is one event path.
[Trait("Category", "Integration")]
public sealed class OutcomeEventTests(PostgresFixture fixture) : ApiTest(fixture)
{
    private const string TraceId = "4bf92f3577b34da6a3ce929d0e0e4736";

    [Fact]
    // T6-44 (V-43, NFR-7): the client's trace continues into the event.
    public async Task Event__ConfirmedBookingWithATraceParent__OneEventOnThatTrace()
    {
        using var request = PostRequest(Body(), Guid.NewGuid().ToString());
        request.Headers.Add("traceparent", $"00-{TraceId}-00f067aa0ba902b7-01");

        using var response = await Client.SendAsync(request, Cancellation);

        await IsCreatedAsync(response);
        var outcome = Assert.Single(OutcomeEvents());
        Assert.Equal(1000, outcome.EventId.Id);
        Assert.Equal("Confirmed", outcome.State["Outcome"]);
        Assert.Equal(SeedIds.D1_B1, outcome.State["ServiceBayId"]);
        Assert.Equal(SeedIds.D1_T1, outcome.State["TechnicianId"]);
        Assert.True((long)outcome.State["LockWaitMs"]! >= 0);
        Assert.Equal(TraceId, outcome.TraceId);
    }

    [Fact]
    // T6-44: stage 1 runs in the Api, and its outcome goes through the same sink. What parsed is
    // kept; the rest, the end time included, is unknown.
    public async Task Event__NoKeyHeader__OneValidationFailedEvent()
    {
        using var request = PostRequest(Body(), key: null);
        request.Headers.Add("traceparent", $"00-{TraceId}-00f067aa0ba902b7-01");

        using var response = await Client.SendAsync(request, Cancellation);

        var problem = await IsProblemAsync(
            response, HttpStatusCode.BadRequest, "VALIDATION_FAILED", ("REQUIRED", "Idempotency-Key"));
        Assert.Contains(TraceId, problem.GetProperty("traceId").GetString(), StringComparison.Ordinal);
        var outcome = Assert.Single(OutcomeEvents());
        Assert.Equal("ValidationFailed", outcome.State["Outcome"]);
        Assert.Null(outcome.State["IdempotencyKey"]);
        Assert.Equal(SeedIds.D1, outcome.State["DealershipId"]);
        Assert.Equal(SeedIds.OilChange, outcome.State["ServiceTypeId"]);
        Assert.Equal(new DateTime(2027, 1, 11, 9, 0, 0, DateTimeKind.Utc), outcome.State["StartAtUtc"]);
        Assert.Equal(DateTimeKind.Utc, ((DateTime)outcome.State["StartAtUtc"]!).Kind);
        Assert.Null(outcome.State["EndAtUtc"]);
        Assert.Equal(string.Empty, outcome.State["Reasons"]);
        Assert.Equal(0L, outcome.State["LockWaitMs"]);
        Assert.Equal(TraceId, outcome.TraceId);
    }
}
