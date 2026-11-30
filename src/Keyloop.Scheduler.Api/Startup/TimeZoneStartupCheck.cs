using Keyloop.Scheduler.Application;

namespace Keyloop.Scheduler.Api.Startup;

// A hosted service, so that a bad zone stops the host before it serves a request.
internal sealed class TimeZoneStartupCheck(IReferenceDataReader reader) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) =>
        StartupValidation.ValidateTimeZonesAsync(reader, cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
