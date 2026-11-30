using System.Diagnostics;
using System.Net;
using Keyloop.Scheduler.Application;
using Keyloop.Scheduler.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Keyloop.Scheduler.Api.Tests;

// What ends a request early: the request timeout, the client going away, and failing telemetry.
[Trait("Category", "Integration")]
public sealed class RequestLifetimeTests(PostgresFixture fixture) : ApiTest(fixture)
{
    // The limits keep their order (ADR 0007 rule 2a): lock 500 ms < command 1 s < request 2 s.
    private static readonly (string, string?)[] ShortTimeouts =
    [
        ("Persistence:LockTimeoutMs", "500"),
        ("Persistence:CommandTimeoutSeconds", "1"),
        ("Http:RequestTimeoutSeconds", "2"),
    ];

    private readonly TaskCompletionSource _reading =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    [Fact]
    // T6-18 (AC 10, AC 12): not the default 504, and a server timeout isn't "the client gave up".
    public async Task Timeout__ReadSlowerThanTheRequestLimit__InternalErrorRecordedAsError()
    {
        UseSlowRead(ShortTimeouts);

        var clock = Stopwatch.StartNew();
        await PostIsProblemAsync(Body(), HttpStatusCode.InternalServerError, "INTERNAL_ERROR");
        var took = clock.Elapsed;

        Assert.InRange(took, TimeSpan.FromMilliseconds(1900), TimeSpan.FromMilliseconds(4500));
        var outcome = Assert.Single(OutcomeEvents());
        Assert.Equal("Error", outcome.State["Outcome"]);
        Assert.Equal(LogLevel.Error, outcome.Level);
    }

    [Fact]
    // The transaction takes no token, so the timeout can't stop it (contract §4). The client still
    // gets one whole response, the contract's 500, and a retry finds whatever was committed.
    public async Task Timeout__FiresWhileTheTransactionRuns__WholeInternalErrorAndTheOutcomeAsItHappened()
    {
        Use(new KeyloopApiFactory(Fixture.AppConnectionString)
            .WithSettings(ShortTimeouts)
            .WithServices(services => services.AddSingleton<IBookingTransaction>(new ScriptedTransaction(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(3));
                return new BookingTransactionResult.Busy(TimeSpan.Zero);
            }))));

        await PostIsProblemAsync(Body(), HttpStatusCode.InternalServerError, "INTERNAL_ERROR");

        Assert.Equal("Busy", Assert.Single(OutcomeEvents()).State["Outcome"]);
    }

    [Fact]
    // T6-45 (AC 12)
    public async Task Disconnect__ClientCancelsDuringARead__RecordedAsCancelled()
    {
        UseSlowRead();
        using var client = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);

        var request = PostAsync(Body(), Guid.NewGuid().ToString(), cancellation: client.Token);
        await _reading.Task.WaitAsync(TimeSpan.FromSeconds(10), Cancellation);
        await client.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);

        var outcome = await FirstOutcomeEventAsync();
        Assert.Equal("Cancelled", outcome.State["Outcome"]);
        Assert.Equal(LogLevel.Information, outcome.Level);
        Assert.Single(OutcomeEvents());
        Assert.DoesNotContain(Factory.Logs.Entries, entry => entry.Level >= LogLevel.Error);
    }

    [Theory]
    // T6-46 (AC 13): the Api guards its own record, as BookingService guards Application's.
    [InlineData(false)]
    [InlineData(true)]
    public async Task Telemetry__SinkThrowsForAnInvalidRequest__StillValidationFailed(bool standardErrorFailsToo)
    {
        Factory.WithServices(services => services.AddSingleton<IBookingOutcomeSink, ThrowingSink>());
        var originalError = Console.Error;
        using var error = new StringWriter();
        using var broken = new BrokenWriter();
        Console.SetError(standardErrorFailsToo ? broken : error);
        try
        {
            using var response = await PostAsync(Body(), key: null);

            await IsProblemAsync(
                response, HttpStatusCode.BadRequest, "VALIDATION_FAILED", ("REQUIRED", "Idempotency-Key"));
        }
        finally
        {
            Console.SetError(originalError);
        }

        if (!standardErrorFailsToo)
        {
            Assert.Contains("scripted sink failure", error.ToString(), StringComparison.Ordinal);
            Assert.Contains("ValidationFailed", error.ToString(), StringComparison.Ordinal);
        }
    }

    private void UseSlowRead(params (string, string?)[] settings) =>
        Use(new KeyloopApiFactory(Fixture.AppConnectionString)
            .WithSettings(settings)
            .WithServices(services => services.AddSingleton<IReferenceDataReader>(
                new ScriptedReferenceData(async ct =>
                {
                    _reading.TrySetResult();
                    await Task.Delay(TimeSpan.FromSeconds(5), ct);
                    throw new TimeoutException("The read was never cancelled.");
                }))));

    // The server records after the client has already given up, so there is nothing to await.
    private async Task<CapturedLog> FirstOutcomeEventAsync()
    {
        var waited = Stopwatch.StartNew();
        while (OutcomeEvents().Count == 0)
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(10), "No outcome was recorded.");
            await Task.Delay(TimeSpan.FromMilliseconds(20), Cancellation);
        }

        return OutcomeEvents()[0];
    }

    private sealed class ThrowingSink : IBookingOutcomeSink
    {
        public void Record(BookingOutcomeFacts facts) =>
            throw new InvalidOperationException("scripted sink failure");
    }

    private sealed class BrokenWriter : StringWriter
    {
        public override void WriteLine(string? value) => throw new IOException("scripted standard error failure");
    }
}
