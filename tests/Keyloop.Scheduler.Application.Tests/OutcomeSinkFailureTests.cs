using Keyloop.Scheduler.Application.Tests.Fakes;
using Xunit;

namespace Keyloop.Scheduler.Application.Tests;

// Reporting an outcome is telemetry: a sink that fails must not change what the caller gets.
// Console.Error is shared by the whole process. Only this class makes a sink throw, and xUnit runs
// the tests of one class one at a time.
[Trait("Category", "Unit")]
public sealed class OutcomeSinkFailureTests : IDisposable
{
    private readonly TextWriter _originalError = Console.Error;
    private readonly StringWriter _error = new();

    public OutcomeSinkFailureTests() => Console.SetError(_error);

    public void Dispose()
    {
        Console.SetError(_originalError);
        _error.Dispose();
    }

    [Fact]
    // T5-20: the booking is committed, so an error here would tell the client it wasn't.
    public async Task Create__SinkThrowsAfterConfirmation__StillCreatedAndTheFailureIsReported()
    {
        var harness = new BookingHarness();
        harness.Outcomes.Failure = new InvalidOperationException("scripted sink failure");

        var outcome = await harness.CreateAsync(TestBookings.Command());

        var created = Assert.IsType<BookingOutcome.Created>(outcome);
        Assert.Equal(Assert.Single(harness.Transaction.Requests).NewAppointmentId, created.Appointment.Id);
        Assert.Single(harness.Outcomes.Records);

        // Not swallowed: stderr says which record was lost, and why.
        var report = _error.ToString();
        Assert.Contains("Confirmed", report, StringComparison.Ordinal);
        Assert.Contains(TestBookings.Key, report, StringComparison.Ordinal);
        Assert.Contains("scripted sink failure", report, StringComparison.Ordinal);
    }

    [Fact]
    // T5-24: the report is telemetry too. Standard error can be closed, read-only or full.
    public async Task Create__SinkThrowsAndStandardErrorFails__StillCreated()
    {
        var harness = new BookingHarness();
        harness.Outcomes.Failure = new InvalidOperationException("scripted sink failure");
        using var brokenError = new FailingWriter();
        Console.SetError(brokenError);

        var outcome = await harness.CreateAsync(TestBookings.Command());

        Assert.IsType<BookingOutcome.Created>(outcome);
        Assert.True(brokenError.WasWrittenTo);
    }

    [Fact]
    // T5-25: formatting the sink's exception runs code that Application doesn't own.
    public async Task Create__SinkFailureCannotBeFormatted__StillCreated()
    {
        var harness = new BookingHarness();
        harness.Outcomes.Failure = new UnprintableException();

        var outcome = await harness.CreateAsync(TestBookings.Command());

        Assert.IsType<BookingOutcome.Created>(outcome);
    }

    [Fact]
    // T5-21
    public async Task Create__SinkThrowsAfterAPortFailure__ThrowsThePortFailure()
    {
        var harness = new BookingHarness();
        var failure = new TimeoutException("scripted");
        harness.FailOn("Execute", failure);
        harness.Outcomes.Failure = new InvalidOperationException("scripted sink failure");

        var thrown = await Assert.ThrowsAsync<TimeoutException>(() => harness.CreateAsync(TestBookings.Command()));

        Assert.Same(failure, thrown);
        Assert.Contains("scripted sink failure", _error.ToString(), StringComparison.Ordinal);
    }

    private sealed class FailingWriter : TextWriter
    {
        public bool WasWrittenTo { get; private set; }

        public override System.Text.Encoding Encoding => System.Text.Encoding.UTF8;

        public override void WriteLine(string? value)
        {
            WasWrittenTo = true;
            throw new IOException("scripted standard error failure");
        }
    }

    private sealed class UnprintableException : Exception
    {
        public override string ToString() => throw new NotSupportedException("scripted formatting failure");
    }
}
