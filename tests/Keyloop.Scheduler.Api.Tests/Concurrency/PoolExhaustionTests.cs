using System.Globalization;
using System.Net;
using Keyloop.Scheduler.TestSupport;
using Npgsql;
using Xunit;

namespace Keyloop.Scheduler.Api.Tests.Concurrency;

// What callers see when the connection pool runs out (data-model §10.2 and §12, DM-1, V-32, V-48).
[Trait("Category", "Concurrency")]
public sealed class PoolExhaustionTests(PostgresFixture fixture) : ConcurrencyTest(fixture)
{
    private static readonly TimeSpan HttpTimeout = TimeSpan.FromSeconds(15);

    [Fact]
    // T8-13 (AC 7, V-32, V-48): the design's shape at a smaller size. Two bursts at once need more
    // connections than the pool has, and the lock timeout stays well under the connect timeout, so
    // every holder lets go before a waiter for a connection gives up. A 500 here is a DM-1 case.
    public async Task Book__TwoHeldDealershipsAndMoreRequestsThanThePool__OnlyConfirmedOrBusyInTime()
    {
        UseApi(("Persistence:LockTimeoutMs", "500"), ("Persistence:MaxPoolSize", "10"));
        await WarmUpAsync();
        IReadOnlyList<(string Body, string Key)> bookings =
        [
            .. await NewBookingsAsync(15, SeedIds.D1),
            .. await NewBookingsAsync(15, SeedIds.D2),
        ];

        await using var held = await HeldTransaction.BeginAsync(Owner);
        await held.LockDealershipAsync(SeedIds.D1);
        await held.LockDealershipAsync(SeedIds.D2);
        var replies = await SendAtOnceAsync(bookings);

        await VerificationArtifact.WriteAsync("T8-13", new
        {
            MaxPoolSize = 10,
            LockTimeoutMs = 500,
            ConnectTimeoutSeconds = 5,
            Requests = replies.Count,
            Statuses = Distribution(replies),
            SlowestMs = Timings.Round(replies.Max(reply => reply.Latency.TotalMilliseconds)),
            Latency = Timings.Of(replies.Select(reply => reply.Latency.TotalMilliseconds)),
            MaxLockWaitMs = LockWaitsMs(bookings.Select(booking => booking.Key)).Max(),
            RequestTimings = replies.Select(reply => reply.Timing()),
        });
        Assert.Equal(30, replies.Count);
        Assert.All(replies, reply =>
        {
            Assert.True(
                reply.Status is HttpStatusCode.Created or HttpStatusCode.ServiceUnavailable,
                $"{(int)reply.Status} (a 500 is the DM-1 question, for the human): {reply.Body}");
            Assert.True(reply.Latency < HttpTimeout, $"A response took {reply.Latency.TotalMilliseconds} ms.");
        });
    }

    [Fact]
    // T8-15 (AC 7a, V-48): two bookings hold both connections while they wait for D1's lock, and the
    // other two can't get a connection. This settles whether Npgsql's Timeout bounds that wait,
    // which its documentation doesn't say. Under the current DM-1 answer the result is a 500.
    public async Task Book__NoPooledConnectionWithinTheConnectTimeout__InternalErrorAfterAboutThatTimeout()
    {
        // The command timeout is 6 s, not the ticket's 5 s. lock_timeout bounds each lock
        // acquisition, and the second booking in the queue for D1 makes two: first behind the
        // booking ahead of it, then for the holder. So it can wait up to 2 x 2500 ms, and a 5 s
        // command timeout races with that, ending in a 500 instead of "busy"
        // (docs/verification/test-results.md, finding F-1).
        UseApi(
            ("Persistence:MaxPoolSize", "2"),
            ("Persistence:ConnectTimeoutSeconds", "1"),
            ("Persistence:LockTimeoutMs", "2500"),
            ("Persistence:CommandTimeoutSeconds", "6"),
            ("Http:RequestTimeoutSeconds", "15"));
        await WarmUpAsync();
        var bookings = await NewBookingsAsync(4);

        await using var held = await HeldTransaction.BeginAsync(Owner);
        await held.LockDealershipAsync(SeedIds.D1);
        var replies = await SendAtOnceAsync(bookings);

        var holders = replies.Where(reply => reply.Status == HttpStatusCode.ServiceUnavailable).ToArray();
        var queued = replies.Except(holders).ToArray();
        var failures = Factory.Logs.Entries
            .Where(entry => entry.EventId.Name == "UnhandledException")
            .Select(entry => entry.Exception!)
            .ToArray();
        await VerificationArtifact.WriteAsync("T8-15", new
        {
            MaxPoolSize = 2,
            ConnectTimeoutSeconds = 1,
            LockTimeoutMs = 2500,
            Statuses = Distribution(replies),
            HolderLatenciesMs = holders.Select(reply => Timings.Round(reply.Latency.TotalMilliseconds)),
            QueuedStatuses = queued.Select(reply => (int)reply.Status),
            QueuedCodes = queued.Select(reply => reply.Code),
            QueuedLatenciesMs = queued.Select(reply => Timings.Round(reply.Latency.TotalMilliseconds)),
            LoggedExceptions = failures.Select(failure => new
            {
                Type = failure.GetType().FullName,
                InnerType = failure.InnerException?.GetType().FullName,
                failure.Message,
            }),
            RequestTimings = replies.Select(reply => reply.Timing()),
        });

        Assert.Equal(2, holders.Length);
        Assert.All(holders, reply =>
        {
            Assert.Equal("BUSY", reply.Code);
            // At least one lock timeout. The upper bound (two, plus a margin) is recorded in the
            // artifact, not asserted; the command timeout already turns a longer wait into a 500.
            Assert.True(reply.Latency >= TimeSpan.FromMilliseconds(2500), $"Busy after {reply.Latency.TotalMilliseconds} ms.");
        });
        Assert.Equal(2, queued.Length);
        foreach (var reply in queued)
        {
            await IsProblemAsync(reply.Response, HttpStatusCode.InternalServerError, "INTERNAL_ERROR");
            // At least about the connect timeout. How far above it is recorded, not asserted.
            Assert.True(reply.Latency >= TimeSpan.FromMilliseconds(900), $"500 after {reply.Latency.TotalMilliseconds} ms.");
        }

        Assert.Equal(2, failures.Length);
        Assert.All(failures, failure =>
        {
            Assert.IsType<NpgsqlException>(failure);
            Assert.IsType<TimeoutException>(failure.InnerException);
        });
        Assert.Equal(0, await CountAsync());
    }

    private static Dictionary<string, int> Distribution(IEnumerable<SentReply> replies) => replies
        .CountBy(reply => (int)reply.Status)
        .OrderBy(pair => pair.Key)
        .ToDictionary(pair => pair.Key.ToString(CultureInfo.InvariantCulture), pair => pair.Value);
}
