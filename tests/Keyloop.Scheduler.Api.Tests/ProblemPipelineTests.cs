using System.Net;
using Keyloop.Scheduler.Api.Problems;
using Keyloop.Scheduler.TestSupport;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Keyloop.Scheduler.Api.Tests;

// The problem pipeline alone, on a small app with its own routes: no database. The real app's routes
// are covered over HTTP with PostgreSQL.
[Trait("Category", "Unit")]
public sealed class ProblemPipelineTests : IDisposable
{
    private const string Secret =
        "Npgsql: SELECT * FROM scheduler.appointment broke appointment_bay_no_overlap";

    private readonly CapturingLoggerProvider _logs = new();
    private readonly TextWriter _originalError = Console.Error;
    private readonly StringWriter _error = new();

    public ProblemPipelineTests() => Console.SetError(_error);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        Console.SetError(_originalError);
        _error.Dispose();
    }

    [Theory]
    // In Development the framework adds its developer exception page, which would show everything.
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Throw__AnyException__InternalErrorLoggedOnceWithTheTraceId(string environment)
    {
        await using var app = await StartAsync(environment);

        using var response = await app.GetTestClient().GetAsync(new Uri("/throws", UriKind.Relative), Cancellation);

        var body = await ProblemAssert.IsProblemAsync(
            _logs, response, HttpStatusCode.InternalServerError, "INTERNAL_ERROR");
        var logged = Assert.Single(_logs.Entries, entry => entry.Level >= LogLevel.Error);
        Assert.Equal(Secret, logged.Exception?.Message);
        Assert.Equal(body.GetProperty("traceId").GetString()!.Split('-')[1], logged.TraceId);
    }

    [Fact]
    // The open point from the T5 review: telemetry never changes the response (code-layout §4).
    public async Task Throw__LoggerThrows__StillInternalErrorAndStandardErrorSaysSo()
    {
        await using var app = await StartAsync("Production", new ThrowsOnError());

        using var response = await app.GetTestClient().GetAsync(new Uri("/throws", UriKind.Relative), Cancellation);

        await ProblemAssert.IsProblemAsync(_logs, response, HttpStatusCode.InternalServerError, "INTERNAL_ERROR");
        var report = _error.ToString();
        Assert.Contains("scripted logger failure", report, StringComparison.Ordinal);
        Assert.Contains("InvalidOperationException", report, StringComparison.Ordinal);
    }

    [Theory]
    // T6-12 (contract §1). A client that doesn't accept JSON still gets the problem.
    [InlineData("GET", "/nope", HttpStatusCode.NotFound, "application/json")]
    [InlineData("GET", "/nope", HttpStatusCode.NotFound, "text/html")]
    [InlineData("DELETE", "/throws", HttpStatusCode.MethodNotAllowed, "text/html")]
    public async Task Status__RoutingRejectsTheRequest__FrameworkProblemWithoutACode(
        string method, string path, HttpStatusCode status, string accept)
    {
        await using var app = await StartAsync("Production");
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        request.Headers.Add("Accept", accept);

        using var response = await app.GetTestClient().SendAsync(request, Cancellation);

        await ProblemAssert.IsFrameworkProblemAsync(_logs, response, status);
    }

    [Fact]
    // The routing path to 415, which T7's Accepts metadata opens in the real app.
    public async Task Status__RoutingRejectsTheContentType__UnsupportedMediaType()
    {
        await using var app = await StartAsync("Production");
        using var content = new StringContent("{}", System.Text.Encoding.UTF8, "text/plain");

        using var response = await app.GetTestClient()
            .PostAsync(new Uri("/json-only", UriKind.Relative), content, Cancellation);

        await ProblemAssert.IsProblemAsync(
            _logs, response, HttpStatusCode.UnsupportedMediaType, "UNSUPPORTED_MEDIA_TYPE");
    }

    [Fact]
    // An invalid traceparent starts a new trace (contract §7) rather than being echoed.
    public async Task Status__InvalidTraceParent__NewW3cTraceId()
    {
        await using var app = await StartAsync("Production");
        using var request = new HttpRequestMessage(HttpMethod.Get, "/nope");
        request.Headers.Add("traceparent", "not-a-trace-parent");

        using var response = await app.GetTestClient().SendAsync(request, Cancellation);

        await ProblemAssert.IsFrameworkProblemAsync(_logs, response, HttpStatusCode.NotFound);
    }

    [Fact]
    // The framework's own bad-request failures keep their status: the 16 KB limit is a 413.
    public async Task Throw__BadHttpRequest__ItsStatusAndNoErrorLog()
    {
        await using var app = await StartAsync("Production");

        using var response = await app.GetTestClient()
            .GetAsync(new Uri("/too-large", UriKind.Relative), Cancellation);

        await ProblemAssert.IsFrameworkProblemAsync(_logs, response, HttpStatusCode.RequestEntityTooLarge);
        Assert.DoesNotContain(_logs.Entries, entry => entry.Level >= LogLevel.Error);
    }

    private async Task<WebApplication> StartAsync(string environment, ILoggerProvider? alsoLogTo = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders().AddProvider(_logs);
        if (alsoLogTo is not null)
        {
            builder.Logging.AddProvider(alsoLogTo);
        }

        builder.Services.AddKeyloopProblems();
        var app = builder.Build();
        app.UseKeyloopProblems();
        app.UseRouting();
        app.MapGet("/throws", IResult () => throw new InvalidOperationException(Secret));
        app.MapGet(
            "/too-large",
            IResult () => throw new BadHttpRequestException(Secret, StatusCodes.Status413PayloadTooLarge));
        app.MapPost("/json-only", (SomeBody body) => Results.Ok(body)).Accepts<SomeBody>("application/json");
        await app.StartAsync(Cancellation);
        return app;
    }

    private sealed record SomeBody(string? Value);

    private sealed class ThrowsOnError : ILoggerProvider, ILogger
    {
        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error)
            {
                throw new IOException("scripted logger failure");
            }
        }

        public void Dispose()
        {
        }
    }
}
