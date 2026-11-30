namespace Keyloop.Scheduler.Application.Tests.Fakes;

internal sealed class FakeAppointmentReader(List<string> calls) : IAppointmentReader
{
    private readonly Dictionary<string, StoredBooking> _byKey = [];

    public Exception? Failure { get; set; }

    public int FindByKeyCalls { get; private set; }

    public void Store(string key, StoredBooking booking) => _byKey[key] = booking;

    public Task<AppointmentView?> GetByIdAsync(Guid id, CancellationToken ct) =>
        Task.FromResult(_byKey.Values.Select(booking => booking.Appointment).SingleOrDefault(a => a.Id == id));

    public Task<StoredBooking?> FindByIdempotencyKeyAsync(string key, CancellationToken ct)
    {
        calls.Add("FindByKey");
        FindByKeyCalls++;

        return Failure is null
            ? Task.FromResult(_byKey.GetValueOrDefault(key))
            : Task.FromException<StoredBooking?>(Failure);
    }
}
