namespace Keyloop.Scheduler.Application;

// FR-5: fetch by ID. A read, so it may honour the request's token (contract §4).
public sealed class AppointmentQueries(IAppointmentReader appointments)
{
    public Task<AppointmentView?> GetAsync(Guid id, CancellationToken ct) => appointments.GetByIdAsync(id, ct);
}
