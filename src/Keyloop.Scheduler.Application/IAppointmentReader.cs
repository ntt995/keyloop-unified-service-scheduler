namespace Keyloop.Scheduler.Application;

/// <summary>Reads committed appointments, with no lock and no transaction.</summary>
public interface IAppointmentReader
{
    Task<AppointmentView?> GetByIdAsync(Guid id, CancellationToken ct);

    Task<StoredBooking?> FindByIdempotencyKeyAsync(string key, CancellationToken ct);
}
