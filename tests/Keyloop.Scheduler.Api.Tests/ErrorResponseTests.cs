using System.Net;
using Keyloop.Scheduler.Application;
using Keyloop.Scheduler.Domain;
using Keyloop.Scheduler.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Keyloop.Scheduler.Api.Tests;

// Every error status the real app can send. ProblemAssert checks each body for leaks, its media
// type and its trace ID, here and in every other test that expects an error (T6-11, T6-14).
[Trait("Category", "Integration")]
public sealed class ErrorResponseTests(PostgresFixture fixture) : ApiTest(fixture)
{
    private const string Leaky =
        "Npgsql.PostgresException: SELECT * FROM scheduler.appointment broke appointment_bay_no_overlap";

    [Theory]
    // T6-12 (contract §1)
    [InlineData("GET", "/nope", HttpStatusCode.NotFound)]
    [InlineData("DELETE", "/appointments/0193a5e2-7c1b-7d4e-9f3a-2b6c8d0e1f24", HttpStatusCode.MethodNotAllowed)]
    [InlineData("GET", "/appointments", HttpStatusCode.MethodNotAllowed)]
    public async Task Request__NoSuchRouteOrMethod__FrameworkProblemWithoutACode(
        string method, string path, HttpStatusCode status)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);

        using var response = await Client.SendAsync(request, Cancellation);

        await ProblemAssert.IsFrameworkProblemAsync(Factory.Logs, response, status);
    }

    [Theory]
    // T6-13: a request without a JSON content type isn't read, so it isn't a booking request.
    [InlineData("text/plain")]
    [InlineData("application/xml")]
    [InlineData("")]
    public async Task Book__ContentTypeNotJson__UnsupportedMediaType(string contentType)
    {
        using var response = await PostAsync(Body(), Guid.NewGuid().ToString(), contentType);

        await IsProblemAsync(response, HttpStatusCode.UnsupportedMediaType, "UNSUPPORTED_MEDIA_TYPE");
        Assert.Empty(OutcomeEvents());
        Assert.Equal(0, await CountAsync());
    }

    [Theory]
    // T6-14: one request per error status that no other arrangement is needed for.
    [InlineData("POST", "/appointments", "{}", HttpStatusCode.BadRequest)]
    [InlineData("GET", "/appointments/0193a5e2-7c1b-7d4e-9f3a-2b6c8d0e1f24", null, HttpStatusCode.NotFound)]
    [InlineData("PUT", "/appointments", "{}", HttpStatusCode.MethodNotAllowed)]
    public async Task Error__AnyStatus__NoLeakAndATraceId(
        string method, string path, string? body, HttpStatusCode status)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = body is null ? null : new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
        };

        using var response = await Client.SendAsync(request, Cancellation);

        var text = await response.Content.ReadAsStringAsync(Cancellation);
        Assert.Equal(status, response.StatusCode);
        Assert.Contains("\"traceId\":\"00-", text, StringComparison.Ordinal);
        ProblemAssert.HasNoLeak(text);
    }

    [Theory]
    // T6-14: the forced 500s, from a read before the transaction and from the transaction itself,
    // each with the text that must not get out.
    [InlineData(true)]
    [InlineData(false)]
    public async Task Error__DependencyThrowsWithInternalDetail__InternalErrorWithoutIt(bool fromTheRead)
    {
        Factory.WithServices(services =>
        {
            if (fromTheRead)
            {
                services.AddSingleton<IReferenceDataReader>(
                    new ScriptedReferenceData(_ => throw new InvalidOperationException(Leaky)));
            }
            else
            {
                services.AddSingleton<IBookingTransaction>(
                    new ScriptedTransaction(() => throw new InvalidOperationException(Leaky)));
            }
        });

        await PostIsProblemAsync(Body(), HttpStatusCode.InternalServerError, "INTERNAL_ERROR");

        // The detail the client doesn't get is in the log, under the same trace ID.
        Assert.Contains(Factory.Logs.Entries, entry => entry.Exception?.Message == Leaky);
    }

    [Fact]
    // T6-14: fetch failures go the same way.
    public async Task Error__FetchThrows__InternalError()
    {
        Factory.WithServices(services => services.AddSingleton<IAppointmentReader>(new ThrowingAppointments(Leaky)));

        using var response = await GetAsync($"/appointments/{Guid.CreateVersion7()}");

        await IsProblemAsync(response, HttpStatusCode.InternalServerError, "INTERNAL_ERROR");
    }

    private sealed class ThrowingAppointments(string message) : IAppointmentReader
    {
        public Task<AppointmentView?> GetByIdAsync(Guid id, CancellationToken ct) =>
            throw new InvalidOperationException(message);

        public Task<StoredBooking?> FindByIdempotencyKeyAsync(string key, CancellationToken ct) =>
            throw new InvalidOperationException(message);
    }
}
