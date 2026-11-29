using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Keyloop.Scheduler.TestSupport;

[Trait("Category", "Unit")]
public class CapturingLoggerProviderTests
{
    private static readonly Action<ILogger, Guid, Exception?> LogBooked =
        LoggerMessage.Define<Guid>(LogLevel.Warning, new EventId(1000, "BookingOutcome"), "booked at {DealershipId}");

    [Fact]
    public void Log__StructuredMessageInsideAnActivity__CapturesLevelEventStateAndTraceId()
    {
        using var provider = new CapturingLoggerProvider();
        var logger = provider.CreateLogger("test");
        var dealershipId = Guid.NewGuid();
        using var activity = new Activity("request").Start();

        LogBooked(logger, dealershipId, null);

        var entry = Assert.Single(provider.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal(new EventId(1000, "BookingOutcome"), entry.EventId);
        Assert.Equal($"booked at {dealershipId}", entry.Message);
        Assert.Equal(dealershipId, entry.State["DealershipId"]);
        Assert.Equal(activity.TraceId.ToString(), entry.TraceId);
    }

    [Fact]
    public void Log__NoActivity__TraceIdIsNull()
    {
        using var provider = new CapturingLoggerProvider();
        Activity.Current = null;

        LogBooked(provider.CreateLogger("test"), Guid.Empty, null);

        Assert.Null(Assert.Single(provider.Entries).TraceId);
    }
}
