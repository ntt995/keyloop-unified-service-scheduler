using Keyloop.Scheduler.Application.Tests.Fakes;
using Xunit;

namespace Keyloop.Scheduler.Application.Tests;

// A client that gives up is normal traffic and is recorded as Cancelled, so that it doesn't read as
// a system error. The request token also fires on the Api's request timeout, which is a system
// error (contract §4), so only the second token says the client went away.
[Trait("Category", "Unit")]
public class CancellationRecordingTests
{
    [Theory]
    [InlineData("FindByKey")]
    [InlineData("Load")]
    [InlineData("GetOpeningHours")]
    [InlineData("LoadResources")]
    // T5-16
    public async Task Create__ClientDisconnectsDuringARead__RethrownAndRecordedAsCancelled(string failingCall)
    {
        var harness = new BookingHarness();
        using var client = new CancellationTokenSource();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(client.Token);
        await client.CancelAsync();
        var failure = new OperationCanceledException(request.Token);
        harness.FailOn(failingCall, failure);

        var thrown = await Assert.ThrowsAsync<OperationCanceledException>(
            () => harness.Service.CreateAsync(TestBookings.Command(), request.Token, client.Token));

        Assert.Same(failure, thrown);
        Assert.Equal(failingCall, harness.Calls[^1]);
        var facts = Assert.Single(harness.Outcomes.Records);
        Assert.Equal(BookingOutcomeKind.Cancelled, facts.Outcome);
        Assert.Equal(TimeSpan.Zero, facts.LockWait);
    }

    [Theory]
    [InlineData(true)] // the Api's request timeout fired
    [InlineData(false)] // something else gave up, such as a library's own timeout
    // T5-17
    public async Task Create__CancelledButNotByTheClient__RecordedAsError(bool requestTimedOut)
    {
        var harness = new BookingHarness();
        using var client = new CancellationTokenSource();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(client.Token);
        if (requestTimedOut)
        {
            await request.CancelAsync();
        }

        harness.FailOn("Load", new OperationCanceledException());

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => harness.Service.CreateAsync(TestBookings.Command(), request.Token, client.Token));

        Assert.Equal(BookingOutcomeKind.Error, Assert.Single(harness.Outcomes.Records).Outcome);
    }

    [Fact]
    // T5-18: a real failure doesn't become harmless because the client has also gone.
    public async Task Create__ReadFailsAfterTheClientDisconnected__RecordedAsError()
    {
        var harness = new BookingHarness();
        using var client = new CancellationTokenSource();
        await client.CancelAsync();
        harness.FailOn("Load", new TimeoutException("scripted"));

        await Assert.ThrowsAsync<TimeoutException>(
            () => harness.Service.CreateAsync(TestBookings.Command(), client.Token, client.Token));

        Assert.Equal(BookingOutcomeKind.Error, Assert.Single(harness.Outcomes.Records).Outcome);
    }

    [Fact]
    // T5-19: the transaction takes no token, so no cancellation inside it is the client's.
    public async Task Create__TransactionThrowsCancellationAfterTheClientDisconnected__RecordedAsError()
    {
        var harness = new BookingHarness();
        using var client = new CancellationTokenSource();
        await client.CancelAsync();
        harness.FailOn("Execute", new OperationCanceledException());

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => harness.Service.CreateAsync(TestBookings.Command(), client.Token, client.Token));

        Assert.Equal(BookingOutcomeKind.Error, Assert.Single(harness.Outcomes.Records).Outcome);
    }
}
