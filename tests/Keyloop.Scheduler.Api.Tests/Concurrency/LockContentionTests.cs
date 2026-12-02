using System.Diagnostics;
using System.Net;
using Keyloop.Scheduler.TestSupport;
using Xunit;

namespace Keyloop.Scheduler.Api.Tests.Concurrency;

// The contention suite of ADR 0007 Verification, parts 1 to 5 (V-15): a short lock timeout, and a
// pool small enough that exhaustion would show. An owner transaction holds D1's lock.
[Trait("Category", "Concurrency")]
public sealed class LockContentionTests(PostgresFixture fixture) : ConcurrencyTest(fixture)
{
    private const int LockTimeoutMs = 500;
    private const int MaxPoolSize = 5;

    // More than the pool has connections.
    private const int BurstSize = 8;

    [Fact]
    // T8-07 (AC 6, part 1): the lock is released after half the timeout.
    public async Task Book__LockReleasedWithinTheTimeout__ConfirmedAfterWaiting()
    {
        await UseContentionApiAsync();
        var booking = await NewBookingAsync();

        await using var held = await HeldTransaction.BeginAsync(Owner);
        await held.LockDealershipAsync(SeedIds.D1);
        var request = PostAsync(booking.Body, booking.Key);
        // The hold is counted from when the booking is really waiting, not from when it was sent.
        await WaitForBlockedApiSessionsAsync(1);
        await Task.Delay(TimeSpan.FromMilliseconds(LockTimeoutMs / 2), Cancellation);
        await held.DisposeAsync();
        using var response = await request;

        var lockWaitMs = LockWaitMs(booking.Key);
        await VerificationArtifact.WriteAsync("T8-07", new
        {
            Status = (int)response.StatusCode,
            LockWaitMs = lockWaitMs,
            LockTimeoutMs,
        });
        // 201 shows the wait ended inside the timeout. The wait itself is only recorded.
        await IsCreatedAsync(response);
        Assert.True(lockWaitMs >= 1, "The booking didn't wait for the lock.");
    }

    [Fact]
    // T8-08 (AC 6, part 2): the lock is held for longer than the timeout.
    public async Task Book__LockHeldPastTheTimeout__BusyAfterTheTimeoutAndNothingStored()
    {
        await UseContentionApiAsync();
        var booking = await NewBookingAsync();

        var (response, took) = await PostWhileD1IsHeldAsync(booking, TimeSpan.FromMilliseconds(2000));
        using var busy = response;

        await VerificationArtifact.WriteAsync("T8-08", new
        {
            Status = (int)busy.StatusCode,
            LatencyMs = Timings.Round(took.TotalMilliseconds),
            LockWaitMs = LockWaitMs(booking.Key),
            LockTimeoutMs,
        });
        await IsBusyAsync(busy);
        // Only the lower bound: it was the timeout that ended the wait, not an early release. The
        // hold is 2 s, so a missing timeout shows as a 201 above.
        Assert.True(took >= TimeSpan.FromMilliseconds(LockTimeoutMs), $"Busy after {took.TotalMilliseconds} ms.");
        Assert.Equal("Busy", Assert.Single(OutcomesFor(booking.Key)).State["Outcome"]);
        Assert.Equal(0, await CountForKeyAsync(booking.Key));
    }

    [Fact]
    // T8-09 (AC 6, part 3): a burst larger than the pool at D1, and one booking at D2 once the whole
    // pool is waiting for D1's lock. D2 may wait for a connection, but never for a lock.
    public async Task Book__BurstLargerThanThePoolAtAHeldD1__AllBusyAndD2Confirmed()
    {
        await UseContentionApiAsync();

        var burst = await RunBurstAtAHeldD1Async();

        await VerificationArtifact.WriteAsync("T8-09", burst.Measurements());
        Assert.Equal(BurstSize, burst.AtD1.Count);
        foreach (var reply in burst.AtD1)
        {
            await IsBusyAsync(reply.Response);
        }

        Assert.True(burst.D2SentDuringTheBurst, "The D1 burst was over before the D2 booking was sent.");
        // 201 while D1's lock is held means D2 didn't wait for it: that wait would have ended in
        // "busy". D2's lock wait and latency are recorded, not asserted.
        await IsCreatedAsync(burst.AtD2.Response);
        Assert.Equal(1, await CountAsync());
    }

    [Fact]
    // T8-10 (AC 6, part 4). ADR 0007 asks for SHOW lock_timeout inside the transaction; observing
    // that would need a test hook in production code, so it is proven by behaviour, as in T4: on a
    // connection that has been used before, a held lock still ends in "busy".
    public async Task Pool__AfterTheBurst__NothingLeftOpenAndTheTimeoutAppliesOnReusedConnections()
    {
        await UseContentionApiAsync();
        var connectionsBefore = (await ApiSessionsAsync()).Count;
        await RunBurstAtAHeldD1Async();

        var idleInTransaction = await PgActivity.CountIdleInTransactionAsync(Fixture.AppConnectionString);
        var pooled = (await ApiSessionsAsync()).Select(session => session.Pid).ToHashSet();
        var next = await NewBookingAsync();
        using var confirmed = await PostAsync(next.Body, next.Key);
        var afterNext = (await ApiSessionsAsync()).Select(session => session.Pid).ToArray();
        var blocked = await NewBookingAsync(startAt: "11:00");
        var (response, took) = await PostWhileD1IsHeldAsync(blocked, TimeSpan.FromMilliseconds(1000));
        using var busy = response;
        var afterBusy = (await ApiSessionsAsync()).Select(session => session.Pid).ToArray();

        await VerificationArtifact.WriteAsync("T8-10", new
        {
            ConnectionsBeforeTheBurst = connectionsBefore,
            ConnectionsAfterTheBurst = pooled.Count,
            MaxPoolSize,
            IdleInTransactionAfterTheBurst = idleInTransaction,
            NextBookingStatus = (int)confirmed.StatusCode,
            HeldAgainStatus = (int)busy.StatusCode,
            HeldAgainLatencyMs = Timings.Round(took.TotalMilliseconds),
        });
        Assert.Equal(0, idleInTransaction);
        Assert.InRange(pooled.Count, 1, Math.Max(connectionsBefore, MaxPoolSize));
        await IsCreatedAsync(confirmed);
        // No new connection was opened for either request, so both ran on reused ones.
        Assert.All(afterNext, pid => Assert.Contains(pid, pooled));
        Assert.All(afterBusy, pid => Assert.Contains(pid, pooled));
        await IsBusyAsync(busy);
    }

    [Fact]
    // T8-11 (AC 6, part 5): nothing was stored for the busy attempt, so the retry is a new booking.
    public async Task Book__RetryOfABusyRequestAfterTheHold__Confirmed()
    {
        await UseContentionApiAsync();
        var booking = await NewBookingAsync();
        var (response, _) = await PostWhileD1IsHeldAsync(booking, TimeSpan.FromMilliseconds(2000));
        using var busy = response;
        await IsBusyAsync(busy);

        using var retried = await PostAsync(booking.Body, booking.Key);

        var outcomes = OutcomesFor(booking.Key).Select(entry => (string)entry.State["Outcome"]!).ToArray();
        var rows = await CountForKeyAsync(booking.Key);
        await VerificationArtifact.WriteAsync("T8-11", new
        {
            FirstStatus = (int)busy.StatusCode,
            RetryStatus = (int)retried.StatusCode,
            Outcomes = outcomes,
            RowsForTheKey = rows,
        });
        await IsCreatedAsync(retried);
        Assert.Equal(["Busy", "Confirmed"], outcomes);
        Assert.Equal(1, rows);
    }

    private async Task UseContentionApiAsync()
    {
        UseApi(
            ("Persistence:LockTimeoutMs", $"{LockTimeoutMs}"),
            ("Persistence:MaxPoolSize", $"{MaxPoolSize}"));
        await WarmUpAsync();
    }

    // The hold ends after "hold" even if the booking is still waiting then. A missing lock timeout
    // therefore fails the test, with a 201, instead of hanging it.
    private async Task<(HttpResponseMessage Response, TimeSpan Took)> PostWhileD1IsHeldAsync(
        (string Body, string Key) booking, TimeSpan hold)
    {
        await using var held = await HeldTransaction.BeginAsync(Owner);
        await held.LockDealershipAsync(SeedIds.D1);

        var clock = Stopwatch.StartNew();
        var request = PostAsync(booking.Body, booking.Key);
        if (await Task.WhenAny(request, Task.Delay(hold, Cancellation)) != request)
        {
            await held.DisposeAsync();
        }

        var response = await request;
        return (response, clock.Elapsed);
    }

    private async Task<HeldBurst> RunBurstAtAHeldD1Async()
    {
        var atD1 = await NewBookingsAsync(BurstSize, SeedIds.D1);
        var atD2 = await NewBookingAsync(SeedIds.D2);

        await using var held = await HeldTransaction.BeginAsync(Owner);
        await held.LockDealershipAsync(SeedIds.D1);
        var burst = SendAtOnceAsync(atD1);
        await WaitForBlockedApiSessionsAsync(MaxPoolSize);

        var sentDuringTheBurst = !burst.IsCompleted;
        var d2 = await SendAtOnceAsync([atD2]);

        // The lock stays held until every D1 booking has its answer.
        var d1 = await burst;
        return new HeldBurst(d1, d2[0], sentDuringTheBurst, LockWaitsMs(atD1.Select(booking => booking.Key)),
            LockWaitMs(atD2.Key));
    }

    private async Task IsBusyAsync(HttpResponseMessage response)
    {
        await IsProblemAsync(response, HttpStatusCode.ServiceUnavailable, "BUSY");
        Assert.Equal(TimeSpan.FromSeconds(1), response.Headers.RetryAfter?.Delta);
    }

    private sealed record HeldBurst(
        IReadOnlyList<SentReply> AtD1,
        SentReply AtD2,
        bool D2SentDuringTheBurst,
        IReadOnlyList<long> D1LockWaitsMs,
        long D2LockWaitMs)
    {
        public object Measurements() => new
        {
            LockTimeoutMs,
            MaxPoolSize,
            D1Statuses = AtD1.Select(reply => (int)reply.Status),
            D1Latency = Timings.Of(AtD1.Select(reply => reply.Latency.TotalMilliseconds)),
            D1LockWaitsMs,
            D2SentDuringTheBurst,
            D2Status = (int)AtD2.Status,
            // Includes the wait for a pooled connection, which D2 shares with the D1 burst.
            D2LatencyMs = Timings.Round(AtD2.Latency.TotalMilliseconds),
            D2LockWaitMs,
            RequestTimings = AtD1.Select(reply => reply.Timing()),
        };
    }
}
