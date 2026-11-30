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

    // A client that stays connected. Cancellation tests call the service with their own tokens.
    public Task<BookingOutcome> CreateAsync(CreateAppointmentCommand command) =>
        Service.CreateAsync(command, TestContext.Current.CancellationToken, CancellationToken.None);

    // Makes one port call throw. The name is the one the call adds to Calls.
    public void FailOn(string call, Exception failure)
    {
        switch (call)
        {
            case "FindByKey":
                Appointments.Failure = failure;
                break;
            case "Load":
                ReferenceData.LoadFailure = failure;
                break;
            case "GetOpeningHours":
                ReferenceData.OpeningHoursFailure = failure;
                break;
            case "LoadResources":
                ReferenceData.ResourcesFailure = failure;
                break;
            case "Execute":
                Transaction.OnExecute = _ => Task.FromException<BookingTransactionResult>(failure);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(call), call, message: null);
        }
    }
}
