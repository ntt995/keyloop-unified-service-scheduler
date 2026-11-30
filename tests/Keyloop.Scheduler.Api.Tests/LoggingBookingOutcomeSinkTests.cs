using System.Diagnostics;
using Keyloop.Scheduler.Api.Logging;
using Keyloop.Scheduler.Application;
using Keyloop.Scheduler.TestSupport;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Keyloop.Scheduler.Api.Tests;

// The one booking log event of code-layout §5, built from Application's facts. No host.
[Trait("Category", "Unit")]
public sealed class LoggingBookingOutcomeSinkTests : IDisposable
{
    private static readonly string[] Properties =
    [
        "Outcome", "IdempotencyKey", "DealershipId", "ServiceTypeId", "StartAtUtc", "EndAtUtc",
        "Reasons", "ServiceBayId", "TechnicianId", "LockWaitMs",
    ];

    private readonly CapturingLoggerProvider _logs = new();
    private readonly ILoggerFactory _loggers;
    private readonly LoggingBookingOutcomeSink _sink;

    public LoggingBookingOutcomeSinkTests()
    {
        _loggers = LoggerFactory.Create(logging => logging.AddProvider(_logs));
        _sink = new LoggingBookingOutcomeSink(_loggers.CreateLogger<LoggingBookingOutcomeSink>());
    }

    public static TheoryData<BookingOutcomeKind> EveryKind => [.. Enum.GetValues<BookingOutcomeKind>()];

    public void Dispose() => _loggers.Dispose();

    [Theory]
    // T6-40 (V-43)
    [MemberData(nameof(EveryKind))]
    public void Record__AnyOutcome__OneBookingOutcomeEvent(BookingOutcomeKind kind)
    {
        _sink.Record(Empty(kind));

        var entry = Assert.Single(_logs.Entries);
        Assert.Equal(1000, entry.EventId.Id);
        Assert.Equal("BookingOutcome", entry.EventId.Name);
        Assert.Equal(kind.ToString(), entry.State["Outcome"]);
        Assert.Equal(kind == BookingOutcomeKind.Error ? LogLevel.Error : LogLevel.Information, entry.Level);
        Assert.Null(entry.Exception);
    }

    [Fact]
    // T6-41 (V-43)
    public void Record__EveryFactSet__PropertiesEqualTheFacts()
    {
        var start = new DateTime(2027, 1, 11, 9, 0, 0, DateTimeKind.Utc);
        var facts = new BookingOutcomeFacts(
            BookingOutcomeKind.Rejected,
            "8e03978e-40d5-43e8-bc93-6894a57f9324",
            SeedIds.D1,
            SeedIds.OilChange,
            start,
            start.AddHours(1),
            ["SERVICE_TYPE_NOT_FOUND", "START_IN_PAST"],
            SeedIds.D1_B1,
            SeedIds.D1_T1,
            TimeSpan.FromMilliseconds(1234));

        _sink.Record(facts);

        var entry = Assert.Single(_logs.Entries);
        Assert.Equal("Rejected", entry.State["Outcome"]);
        Assert.Equal("8e03978e-40d5-43e8-bc93-6894a57f9324", entry.State["IdempotencyKey"]);
        Assert.Equal(SeedIds.D1, entry.State["DealershipId"]);
        Assert.Equal(SeedIds.OilChange, entry.State["ServiceTypeId"]);
        // Text with its zone: the JSON console would print a DateTime as "01/11/2027 09:00:00".
        Assert.Equal("2027-01-11T09:00:00Z", entry.State["StartAtUtc"]);
        Assert.Equal("2027-01-11T10:00:00Z", entry.State["EndAtUtc"]);
        Assert.Contains("StartAtUtc: 2027-01-11T09:00:00Z", entry.Message, StringComparison.Ordinal);
        Assert.Equal("SERVICE_TYPE_NOT_FOUND,START_IN_PAST", entry.State["Reasons"]);
        Assert.Equal(SeedIds.D1_B1, entry.State["ServiceBayId"]);
        Assert.Equal(SeedIds.D1_T1, entry.State["TechnicianId"]);
        Assert.Equal(1234L, entry.State["LockWaitMs"]);
        // The default console formatter prints only the message, so it carries every value too.
        Assert.Contains("SERVICE_TYPE_NOT_FOUND,START_IN_PAST", entry.Message, StringComparison.Ordinal);
        Assert.Contains("1234", entry.Message, StringComparison.Ordinal);
    }

    [Theory]
    // T6-41: zero says the lock was never asked for; null says nobody knows. They stay apart.
    [InlineData(0, 0L)]
    [InlineData(null, null)]
    public void Record__LockWaitZeroOrUnknown__KeptApart(int? milliseconds, long? expected)
    {
        var lockWait = milliseconds is { } value ? TimeSpan.FromMilliseconds(value) : (TimeSpan?)null;

        _sink.Record(Empty(BookingOutcomeKind.Error) with { LockWait = lockWait });

        var entry = Assert.Single(_logs.Entries);
        Assert.Equal((object?)expected, entry.State["LockWaitMs"]);
    }

    [Fact]
    // T6-42: only the §5 properties, so nothing personal or internal can slip in, and a 400 with
    // nothing parsed is still one event.
    public void Record__ValidationFailedWithNothingParsed__OnlyTheDesignedPropertiesEmpty()
    {
        _sink.Record(Empty(BookingOutcomeKind.ValidationFailed));

        var entry = Assert.Single(_logs.Entries);
        Assert.Subset(Properties.Append("{OriginalFormat}").ToHashSet(), entry.State.Keys.ToHashSet());
        Assert.Superset(Properties.ToHashSet(), entry.State.Keys.ToHashSet());
        Assert.All(
            Properties.Except(["Outcome", "Reasons", "LockWaitMs"]),
            property => Assert.Null(entry.State[property]));
        Assert.Equal(string.Empty, entry.State["Reasons"]);
        Assert.Equal(0L, entry.State["LockWaitMs"]);
    }

    [Fact]
    // T6-43 (NFR-7): the trace ID comes from the request's activity, not from a property.
    public void Record__InsideAnActivity__CarriesItsTraceId()
    {
        using var activity = new Activity("request").Start();

        _sink.Record(Empty(BookingOutcomeKind.Confirmed));

        var entry = Assert.Single(_logs.Entries);
        Assert.Equal(activity.TraceId.ToString(), entry.TraceId);
        Assert.DoesNotContain("TraceId", entry.State.Keys);
    }

    private static BookingOutcomeFacts Empty(BookingOutcomeKind kind) => new(
        kind,
        IdempotencyKey: null,
        DealershipId: null,
        ServiceTypeId: null,
        StartAtUtc: null,
        EndAtUtc: null,
        Reasons: [],
        ServiceBayId: null,
        TechnicianId: null,
        LockWait: TimeSpan.Zero);
}
