using Keyloop.Scheduler.TestSupport;
using Xunit;

namespace Keyloop.Scheduler.Application.Tests.Fakes;

// The service wired to fakes. By default nothing is stored, every reference is valid and the
// transaction confirms.
internal sealed class BookingHarness
{
    public BookingHarness()
    {
        Appointments = new FakeAppointmentReader(Calls);
        ReferenceData = new FakeReferenceDataReader(Calls);
        Transaction = new FakeBookingTransaction(Calls);
        Service = new BookingService(Appointments, ReferenceData, Transaction, Outcomes, Clock);
    }

    // Port calls in the order they were made.
    public List<string> Calls { get; } = [];

    public FakeAppointmentReader Appointments { get; }

    public FakeReferenceDataReader ReferenceData { get; }

    public FakeBookingTransaction Transaction { get; }

    public RecordingBookingOutcomeSink Outcomes { get; } = new();

    public FakeClock Clock { get; } = new(TestBookings.Now);

    public BookingService Service { get; }

    public Task<BookingOutcome> CreateAsync(CreateAppointmentCommand command) =>
        Service.CreateAsync(command, TestContext.Current.CancellationToken);
}
