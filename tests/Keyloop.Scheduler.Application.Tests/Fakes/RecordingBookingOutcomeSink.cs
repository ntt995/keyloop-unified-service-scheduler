namespace Keyloop.Scheduler.Application.Tests.Fakes;

// Keeps every record, so a test can prove there was exactly one. It can then throw, like a sink
// whose logging pipeline is broken.
internal sealed class RecordingBookingOutcomeSink : IBookingOutcomeSink
{
    public List<BookingOutcomeFacts> Records { get; } = [];

    public Exception? Failure { get; set; }

    public void Record(BookingOutcomeFacts facts)
    {
        Records.Add(facts);
        if (Failure is not null)
        {
            throw Failure;
        }
    }
}
