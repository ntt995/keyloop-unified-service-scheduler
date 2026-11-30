using System.Diagnostics;
using System.Net;
using System.Text;
using Keyloop.Scheduler.TestSupport;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Keyloop.Scheduler.Api.Tests;

// The rows of contract §4 that need a second session, a fault or a particular request.
[Trait("Category", "Integration")]
public sealed class ContractRowTests(PostgresFixture fixture) : ApiTest(fixture)
{
    private string App => Fixture.AppConnectionString;

    [Fact]
    // T6-34: the lock timeout is "busy", with a retry hint.
    public async Task Book__DealershipLockHeldPastTheTimeout__BusyWithRetryAfter()
    {
        Use(new KeyloopApiFactory(App).WithSettings(("Persistence:LockTimeoutMs", "500")));
        // The first request of a new app pays for its start-up. This one isn't the one timed.
        await BookedAsync(Body(dealershipId: SeedIds.D2, startAt: At("15:00")));
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await holder.LockDealershipAsync(SeedIds.D1);
        var key = Guid.NewGuid().ToString();

        var clock = Stopwatch.StartNew();
        using var response = await PostAsync(Body(), key);
        var took = clock.Elapsed;

        await IsProblemAsync(response, HttpStatusCode.ServiceUnavailable, "BUSY");
        Assert.Equal("1", Assert.Single(response.Headers.GetValues("Retry-After")));
        Assert.InRange(took, TimeSpan.FromMilliseconds(500), TimeSpan.FromMilliseconds(1500));
        Assert.Equal(0, await CountForKeyAsync(key));
        var outcome = OutcomeEvents()[^1];
        Assert.Equal("Busy", outcome.State["Outcome"]);
        Assert.True((long)outcome.State["LockWaitMs"]! >= 500, $"LockWaitMs: {outcome.State["LockWaitMs"]}");
    }

    [Fact]
    // T6-35: the vehicle is being booked at D2, under another lock, and that booking wins.
    public async Task Book__VehicleBookedElsewhereInFlight__VehicleAlreadyBooked()
    {
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await holder.InsertAsync(SeedIds.D2, SeedIds.D2_B1, SeedIds.D2_T1, (SeedIds.C1, SeedIds.V1));

        using var response = await holder.CommitOnceBlockedAsync(PostAsync(Body()), App);

        await IsProblemAsync(
            response, HttpStatusCode.Conflict, "SLOT_UNAVAILABLE", ("VEHICLE_ALREADY_BOOKED", "vehicleId"));
    }

    [Fact]
    // T6-36: the same key is being used at D2 for another request.
    public async Task Book__KeyTakenElsewhereInFlight__KeyReused()
    {
        var key = Guid.NewGuid().ToString();
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await holder.InsertAsync(
            SeedIds.D2, SeedIds.D2_B1, SeedIds.D2_T1, await TestData.AddCustomerWithVehicleAsync(Owner), key);

        using var response = await holder.CommitOnceBlockedAsync(PostAsync(Body(), key), App);

        await IsProblemAsync(
            response,
            HttpStatusCode.UnprocessableEntity,
            "IDEMPOTENCY_KEY_REUSED",
            ("IDEMPOTENCY_KEY_REUSED", "Idempotency-Key"));
    }

    [Fact]
    // T6-37: a bay overlap means a writer skipped the lock. That's a bug, not a taken slot.
    public async Task Book__OverlapThatBypassedTheLock__InternalError()
    {
        await using var holder = await HeldTransaction.BeginAsync(Owner);
        await holder.InsertAsync(
            SeedIds.D1, SeedIds.D1_B1, SeedIds.D1_T3, await TestData.AddCustomerWithVehicleAsync(Owner));

        using var response = await holder.CommitOnceBlockedAsync(PostAsync(Body()), App);

        await IsProblemAsync(response, HttpStatusCode.InternalServerError, "INTERNAL_ERROR");
        Assert.Equal("Error", Assert.Single(OutcomeEvents()).State["Outcome"]);
    }

    [Fact]
    // T6-38 (V-28, AC 9): a dealership without a lock row can't be booked, and nothing is left over.
    public async Task Book__DealershipWithoutALockRow__InternalErrorAndCleanRollback()
    {
        await using var isolated = await Fixture.CreateIsolatedDatabaseAsync();
        var (dealership, bay, technician) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await using (var arrange = await HeldTransaction.BeginAsync(isolated.OwnerConnectionString))
        {
            await arrange.ArrangeDealershipWithoutALockRowAsync(dealership, bay, technician);
        }

        // One pooled connection: the D1 booking works only if the failed one came back clean.
        Use(new KeyloopApiFactory(isolated.AppConnectionString).WithSettings(("Persistence:MaxPoolSize", "1")));
        var key = Guid.NewGuid().ToString();

        using var response = await PostAsync(Body(dealershipId: dealership), key);

        await IsProblemAsync(response, HttpStatusCode.InternalServerError, "INTERNAL_ERROR");
        Assert.Equal(0, await PgActivity.CountIdleInTransactionAsync(isolated.AppConnectionString));
        var persistenceError = Assert.Single(
            Factory.Logs.Entries,
            entry => entry.Level == LogLevel.Error
                && entry.Category.StartsWith("Keyloop.Scheduler.Persistence.", StringComparison.Ordinal));
        Assert.Contains(dealership.ToString(), persistenceError.Message, StringComparison.Ordinal);
        var outcome = Assert.Single(OutcomeEvents());
        Assert.Equal("Error", outcome.State["Outcome"]);
        Assert.Equal(LogLevel.Error, outcome.Level);

        await BookedAsync(Body());

        Assert.Equal(
            0,
            await CountAsync(
                isolated.OwnerConnectionString,
                "dealership_id = @dealership OR idempotency_key = @key",
                new { dealership, key }));
    }

    [Theory]
    // T6-39: one 400 of each kind over HTTP.
    [InlineData("\"startAt\":\"2027-01-11T09:00:00\"", "INVALID_DATE_TIME", "startAt")]
    [InlineData("\"startAt\":\"2027-01-11T09:00:30Z\"", "START_NOT_WHOLE_MINUTE", "startAt")]
    [InlineData("\"startAt\":\"2027-01-11T09:00:00Z\",\"notes\":\"x\"", "UNKNOWN_PROPERTY", "notes")]
    [InlineData("\"startAt\":\"2027-01-11T09:00:00Z\",\"startAt\":null", "INVALID_JSON", null)]
    public async Task Book__InvalidBody__ValidationFailedAndOneOutcomeEvent(
        string startAtAndMore, string code, string? field)
    {
        var body = Body().Replace(
            $"\"startAt\":\"{At("09:00")}\"", startAtAndMore, StringComparison.Ordinal);

        await PostIsProblemAsync(body, HttpStatusCode.BadRequest, "VALIDATION_FAILED", (code, field));

        var outcome = Assert.Single(OutcomeEvents());
        Assert.Equal("ValidationFailed", outcome.State["Outcome"]);
        Assert.Equal(0, await CountAsync());
    }

    [Fact]
    // T6-39
    public async Task Book__KeyHeaderMissing__ValidationFailedOnTheHeader()
    {
        using var response = await PostAsync(Body(), key: null);

        await IsProblemAsync(
            response, HttpStatusCode.BadRequest, "VALIDATION_FAILED", ("REQUIRED", "Idempotency-Key"));
        Assert.Equal("ValidationFailed", Assert.Single(OutcomeEvents()).State["Outcome"]);
    }

    [Theory]
    // Contract §1: a body over 16 KB is the framework's 413. Only Kestrel enforces the limit, so
    // this test runs on a real socket, with and without a Content-Length.
    [InlineData(false)]
    [InlineData(true)]
    public async Task Book__BodyOver16Kilobytes__PayloadTooLarge(bool chunked)
    {
        Factory.UseKestrel(0);
        using var request = PostRequest(PaddedTo(16 * 1024 + 1), Guid.NewGuid().ToString());
        request.Headers.TransferEncodingChunked = chunked;

        using var response = await Client.SendAsync(request, Cancellation);

        await ProblemAssert.IsFrameworkProblemAsync(Factory.Logs, response, HttpStatusCode.RequestEntityTooLarge);
        Assert.Empty(OutcomeEvents());
        Assert.DoesNotContain(Factory.Logs.Entries, entry => entry.Level >= LogLevel.Error);
    }

    [Fact]
    public async Task Book__BodyOfExactly16Kilobytes__Accepted()
    {
        Factory.UseKestrel(0);

        using var response = await PostAsync(PaddedTo(16 * 1024));

        await IsCreatedAsync(response);
    }

    // A valid booking, padded with white space to exactly this many bytes.
    private static string PaddedTo(int bytes)
    {
        var body = Body();
        return body + new string(' ', bytes - Encoding.UTF8.GetByteCount(body));
    }
}
