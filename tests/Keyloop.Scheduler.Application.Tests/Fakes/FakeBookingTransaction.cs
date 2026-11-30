namespace Keyloop.Scheduler.Application.Tests.Fakes;

internal sealed class FakeBookingTransaction : IBookingTransaction
{
    private readonly List<string> _calls;

    public FakeBookingTransaction(List<string> calls)
    {
        _calls = calls;
        OnExecute = request => Task.FromResult<BookingTransactionResult>(
            new BookingTransactionResult.Confirmed(TestBookings.ViewFor(request), TestBookings.LockWait));
    }

    // Replace to script another result, a failure, or something that happens mid-transaction.
    public Func<BookingTransactionRequest, Task<BookingTransactionResult>> OnExecute { get; set; }

    public List<BookingTransactionRequest> Requests { get; } = [];

    public Task<BookingTransactionResult> ExecuteAsync(BookingTransactionRequest request)
    {
        _calls.Add("Execute");
        Requests.Add(request);

        return OnExecute(request);
    }
}
