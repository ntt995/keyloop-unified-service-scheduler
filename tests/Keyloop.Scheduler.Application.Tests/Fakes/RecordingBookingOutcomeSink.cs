namespace Keyloop.Scheduler.Application.Tests.Fakes;

// Keeps every record, so a test can prove there was exactly one.
internal sealed class RecordingBookingOutcomeSink : IBookingOutcomeSink
{
    public List<BookingOutcomeFacts> Records { get; } = [];

    public void Record(BookingOutcomeFacts facts) => Records.Add(facts);
}
