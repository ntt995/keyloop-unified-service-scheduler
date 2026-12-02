using System.Diagnostics;
using Keyloop.Scheduler.TestSupport;
using Xunit;

namespace Keyloop.Scheduler.Api.Tests.Concurrency;

// RF-5: the client goes away in the middle of a booking.
[Trait("Category", "Concurrency")]
public sealed class ClientDisconnectTests(PostgresFixture fixture) : ConcurrencyTest(fixture)
{
    [Fact]
    // T8-12 (AC 9, RF-5). The client gives up while its booking waits for D1's lock, and retries as
    // soon as the lock is free, without knowing what became of the first attempt.
    public async Task Disconnect__ClientGoesAwayWhileItsBookingWaits__OneRowAndTheRetryGetsIt()
    {
        UseApi();
        await WarmUpAsync();
        var booking = await NewBookingAsync();
        using var client = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);

        await using var held = await HeldTransaction.BeginAsync(Owner);
        await held.LockDealershipAsync(SeedIds.D1);
        var abandoned = PostAsync(booking.Body, booking.Key, cancellation: client.Token);
        // Cancelled only now, so that the disconnect is certainly mid-booking.
        await WaitForBlockedApiSessionsAsync(1);
        await client.CancelAsync();

        // Time for a cancellation to reach the database, if one were passed on. The booking must
        // still be waiting afterwards.
        await Task.Delay(TimeSpan.FromMilliseconds(300), Cancellation);
        var stillWaiting = (await ApiSessionsAsync()).Count(session => session.IsWaitingForALock);
        await held.DisposeAsync();
        using var retried = await PostAsync(booking.Body, booking.Key);
        // Awaited only after the lock is free: the in-process server doesn't complete a cancelled
        // client call until its own request has ended.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => abandoned);

        var outcomes = await OutcomesWhenThereAreAsync(booking.Key, 2);
        var rows = await CountForKeyAsync(booking.Key);
        await VerificationArtifact.WriteAsync("T8-12", new
        {
            BookingsStillWaitingAfterTheDisconnect = stillWaiting,
            RetryStatus = (int)retried.StatusCode,
            Outcomes = outcomes,
            RowsForTheKey = rows,
        });
        Assert.Equal(1, stillWaiting);
        await IsCreatedAsync(retried);
        Assert.Equal(1, rows);
        // The abandoned booking and the retry race for the lock. Whichever gets it first books,
        // and the other one finds that booking.
        Assert.Equal(["Confirmed", "Replayed"], outcomes.Order(StringComparer.Ordinal));
    }

    // The abandoned request records its outcome after the client has gone, so there is nothing to await.
    private async Task<IReadOnlyList<string>> OutcomesWhenThereAreAsync(string key, int count)
    {
        var waited = Stopwatch.StartNew();
        while (OutcomesFor(key).Count < count && waited.Elapsed < TimeSpan.FromSeconds(10))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), Cancellation);
        }

        return [.. OutcomesFor(key).Select(entry => (string)entry.State["Outcome"]!)];
    }
}
