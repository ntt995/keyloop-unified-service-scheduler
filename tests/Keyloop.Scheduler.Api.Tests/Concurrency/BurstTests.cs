using System.Diagnostics;
using System.Net;
using Keyloop.Scheduler.TestSupport;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Keyloop.Scheduler.Api.Tests.Concurrency;

// AC-7: a burst for the last bay and technician, over HTTP (ADR 0005 Verification, V-06, V-07).
[Trait("Category", "Concurrency")]
public sealed class BurstTests(PostgresFixture fixture) : ConcurrencyTest(fixture)
{
    // The burst size of capacity C-16.
    private const int BurstSize = 50;

    // The data-model §10.2 value, which is also KeyloopApiFactory's default.
    private const int LockTimeoutMs = 3000;

    // The contract's Retry-After on a busy response (api-contract §4). T8-08 checks the header.
    private const int RetryAfterSeconds = 1;

    private static readonly string[] AvailabilityCodes = ["NO_BAY_AVAILABLE", "NO_QUALIFIED_TECHNICIAN_AVAILABLE"];

    [Fact]
    // T8-01 (AC 1, AC 10, V-06, NFR-1, NFR-4) and T8-16 (AC 10, V-46), which is worked out from
    // this burst's numbers.
    public async Task Burst__FiftyForTheLastBayAndTechnician__OneConfirmedAndTheRestUnavailable()
    {
        UseApi();
        await WarmUpAsync();

        var burst = await RunBurstAsync();

        await VerificationArtifact.WriteAsync("T8-01", burst.Measurements());
        await VerificationArtifact.WriteAsync("T8-16", RetryAndTimeoutVerdict(burst));
        AssertOneWinner(burst);
        AssertNoErrorWasLogged();
    }

    [Fact]
    // T8-02 (AC 1): the same result every time. Only the first round meets a cold pool.
    public async Task Burst__ThreeTimesInARow__TheSameResultEachTime()
    {
        UseApi();
        await WarmUpAsync();

        var rounds = new List<Burst>();
        for (var round = 0; round < 3; round++)
        {
            await Fixture.ResetAsync();
            rounds.Add(await RunBurstAsync());
        }

        await VerificationArtifact.WriteAsync("T8-02", new { Rounds = rounds.Select(burst => burst.Measurements()) });
        Assert.All(rounds, AssertOneWinner);
        AssertNoErrorWasLogged();
    }

    [Fact]
    // T8-03 (AC 2, V-07, RF-4): a D1 booking is really waiting for D1's lock while D2 books.
    public async Task Book__AtD2WhileD1IsHeld__ConfirmedWithoutWaiting()
    {
        UseApi();
        await WarmUpAsync();
        var atD1 = await NewBookingAsync(SeedIds.D1);
        var atD2 = await NewBookingAsync(SeedIds.D2);

        await using var held = await HeldTransaction.BeginAsync(Owner);
        await held.LockDealershipAsync(SeedIds.D1);
        var waiting = PostAsync(atD1.Body, atD1.Key);
        await WaitForBlockedApiSessionsAsync(1);

        var clock = Stopwatch.StartNew();
        using var response = await PostAsync(atD2.Body, atD2.Key);
        var took = clock.Elapsed;
        var d1StillWaiting = !waiting.IsCompleted;

        // Frees the D1 booking.
        await held.DisposeAsync();
        using var d1Response = await waiting;

        await VerificationArtifact.WriteAsync("T8-03", new
        {
            D2Status = (int)response.StatusCode,
            D2LatencyMs = Timings.Round(took.TotalMilliseconds),
            D2LockWaitMs = LockWaitMs(atD2.Key),
            D1StillWaitingWhenD2Answered = d1StillWaiting,
            D1LockWaitMs = LockWaitMs(atD1.Key),
        });
        await IsCreatedAsync(response);
        // Not asserted: how long D2 took or waited. Had it waited for D1's lock, which is held until
        // D2 has answered, it would have ended in "busy" after the lock timeout, not 201.
        Assert.True(d1StillWaiting, "The D1 booking finished while D1's lock was held.");
        await IsCreatedAsync(d1Response);
    }

    // The AC-7 arrangement: B1 and T2 are taken from 14:00 to 15:00, which leaves bay B2 and T1,
    // the only technician at D1 who does brakes. Fifty different cars and keys ask for that slot,
    // so no vehicle or key conflict can hide the contention for the bay and the technician.
    private async Task<Burst> RunBurstAsync()
    {
        var (customer, vehicle) = await TestData.AddCustomerWithVehicleAsync(Owner);
        var start = new DateTimeOffset(2027, 1, 11, 14, 0, 0, TimeSpan.Zero);
        await TestData.InsertAppointmentAsync(
            Owner, Guid.CreateVersion7(), customer, vehicle, SeedIds.OilChange, SeedIds.D1, SeedIds.D1_B1,
            SeedIds.D1_T2, start, start.AddHours(1));
        var bookings = await NewBookingsAsync(BurstSize, SeedIds.D1, SeedIds.BrakeService, "14:00");

        var replies = await SendAtOnceAsync(bookings);

        return new Burst(
            replies,
            replies.ToDictionary(reply => reply.Key, reply => LockWaitMs(reply.Key)),
            await CountOverlapsAsync(),
            await CountAsync());
    }

    private static void AssertOneWinner(Burst burst)
    {
        Assert.Equal(BurstSize, burst.Replies.Count);

        var winner = Assert.Single(burst.Replies, reply => reply.Status == HttpStatusCode.Created);
        AssertAssigned(winner.Json(), "B2", "T1");

        // A loser that gets anything else, a 500 or a busy response, means the lock protocol broke
        // or the lock timeout is too short.
        var losers = burst.Replies.Where(reply => reply != winner).ToArray();
        Assert.All(losers, reply =>
        {
            Assert.True(reply.Status == HttpStatusCode.Conflict, $"{(int)reply.Status}: {reply.Body}");
            Assert.Equal("SLOT_UNAVAILABLE", reply.Code);
            Assert.NotEmpty(reply.ErrorCodes);
            Assert.All(reply.ErrorCodes, code => Assert.Contains(code, AvailabilityCodes));
            ProblemAssert.HasNoLeak(reply.Body);
        });

        // The arranged appointment and the winner's.
        Assert.Equal(2, burst.Rows);
        Assert.Equal(0, burst.Overlaps);
    }

    private void AssertNoErrorWasLogged() =>
        Assert.DoesNotContain(Factory.Logs.Entries, entry => entry.Level >= LogLevel.Error);

    // Recorded, not asserted: whether the two numbers the design chose still fit the measurements.
    private static object RetryAndTimeoutVerdict(Burst burst)
    {
        var maxLockWaitMs = burst.LockWaits.Values.Max();
        double? headroom = maxLockWaitMs > 0 ? Math.Round((double)LockTimeoutMs / maxLockWaitMs, 1) : null;
        return new
        {
            Source = "The T8-01 burst",
            BurstClearMs = Timings.Round(burst.ClearTime.TotalMilliseconds),
            MaxLockWaitMs = maxLockWaitMs,
            LockTimeoutMs,
            LockTimeoutHeadroom = headroom,
            LockTimeoutHasThreeTimesHeadroom = maxLockWaitMs * 3 <= LockTimeoutMs,
            RetryAfterSeconds,
            BurstClearedWithinRetryAfter = burst.ClearTime <= TimeSpan.FromSeconds(RetryAfterSeconds),
        };
    }

    private sealed record Burst(
        IReadOnlyList<SentReply> Replies, IReadOnlyDictionary<string, long> LockWaits, long Overlaps, long Rows)
    {
        // From the first request's start to the last response.
        public TimeSpan ClearTime => Replies.Max(reply => reply.End) - Replies.Min(reply => reply.Start);

        public object Measurements() => new
        {
            Requests = Replies.Count,
            Statuses = Replies.CountBy(reply => (int)reply.Status)
                .OrderBy(pair => pair.Key)
                .ToDictionary(pair => pair.Key.ToString(System.Globalization.CultureInfo.InvariantCulture), pair => pair.Value),
            OverlappingPairs = Overlaps,
            Rows,
            BurstClearMs = Timings.Round(ClearTime.TotalMilliseconds),
            Latency = Timings.Of(Replies.Select(reply => reply.Latency.TotalMilliseconds)),
            LockWait = Timings.Of(LockWaits.Values.Select(wait => (double)wait)),
            // The time per turn, T (capacity C-18). The request that waited longest had at most 49
            // turns ahead of it, so T on average was at least its wait / 49. The 50 turns happen one
            // after another within the burst, so T on average was at most the clear time / 50.
            TurnTimeAtLeastMs = Math.Round((double)LockWaits.Values.Max() / (BurstSize - 1), 2),
            TurnTimeAtMostMs = Math.Round(ClearTime.TotalMilliseconds / BurstSize, 2),
            RequestTimings = Replies.Select(reply => new { LockWaitMs = LockWaits[reply.Key], Timing = reply.Timing() }),
        };
    }
}
