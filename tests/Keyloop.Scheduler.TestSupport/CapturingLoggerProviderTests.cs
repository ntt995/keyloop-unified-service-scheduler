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
    public void Log__LoggersOfTwoCategories__EachEntryKeepsTheCategoryOfItsLogger()
    {
        using var provider = new CapturingLoggerProvider();

        LogBooked(provider.CreateLogger("Keyloop.Scheduler.Persistence.BookingTransaction"), Guid.Empty, null);
        LogBooked(provider.CreateLogger("Keyloop.Scheduler.Api.Other"), Guid.Empty, null);

        Assert.Collection(
            provider.Entries,
            first => Assert.Equal("Keyloop.Scheduler.Persistence.BookingTransaction", first.Category),
            second => Assert.Equal("Keyloop.Scheduler.Api.Other", second.Category));
    }

    [Fact]
    public void Log__WithAnException__CapturesThatException()
    {
        using var provider = new CapturingLoggerProvider();
        var failure = new InvalidOperationException("boom");

        LogBooked(provider.CreateLogger("test"), Guid.Empty, failure);

        Assert.Same(failure, Assert.Single(provider.Entries).Exception);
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
