using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Keyloop.Scheduler.TestSupport;
using Npgsql;
using Xunit;

namespace Keyloop.Scheduler.Api.Tests;

/// <summary>
/// One app per test, over an empty <c>appointment</c> table, with the clock at the baseline.
/// Times such as "09:00" mean that Monday, 2027-01-11, in UTC, which is London local time.
/// </summary>
public abstract class ApiTest(PostgresFixture fixture) : IAsyncLifetime
{
    private KeyloopApiFactory? _factory;
    private HttpClient? _client;

    protected PostgresFixture Fixture => fixture;

    protected KeyloopApiFactory Factory => _factory ??= new KeyloopApiFactory(fixture.AppConnectionString);

    protected HttpClient Client => _client ??= Factory.CreateClient();

    protected string Owner => fixture.OwnerConnectionString;

    protected static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await fixture.ResetAsync();

    public async ValueTask DisposeAsync()
    {
        _client?.Dispose();
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        GC.SuppressFinalize(this);
    }

    /// <summary>A factory built differently from the default. Call it before <see cref="Client"/>.</summary>
    protected KeyloopApiFactory Use(KeyloopApiFactory factory)
    {
        Assert.Null(_factory);
        return _factory = factory;
    }

    protected static string At(string time) => $"2027-01-11T{time}:00Z";

    /// <summary>A booking body: by default C1's V1, an Oil Change at D1 at 09:00.</summary>
    protected static string Body(
        Guid? customerId = null,
        Guid? vehicleId = null,
        Guid? serviceTypeId = null,
        Guid? dealershipId = null,
        string? startAt = null) => JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["customerId"] = (customerId ?? SeedIds.C1).ToString(),
            ["vehicleId"] = (vehicleId ?? SeedIds.V1).ToString(),
            ["serviceTypeId"] = (serviceTypeId ?? SeedIds.OilChange).ToString(),
            ["dealershipId"] = (dealershipId ?? SeedIds.D1).ToString(),
            ["startAt"] = startAt ?? At("09:00"),
        });

    /// <summary>The same for a customer and vehicle that nothing else has booked.</summary>
    protected async Task<string> OtherVehicleBodyAsync(string startAt, Guid? serviceTypeId = null)
    {
        var (customer, vehicle) = await TestData.AddCustomerWithVehicleAsync(Owner);
        return Body(customer, vehicle, serviceTypeId, startAt: startAt);
    }

    protected Task<HttpResponseMessage> PostAsync(string body) => PostAsync(body, Guid.NewGuid().ToString());

    /// <param name="key">The <c>Idempotency-Key</c> header, or <c>null</c> to send none.</param>
    protected async Task<HttpResponseMessage> PostAsync(
        string body, string? key, string contentType = "application/json", CancellationToken? cancellation = null)
    {
        using var request = PostRequest(body, key, contentType);
        return await Client.SendAsync(request, cancellation ?? Cancellation);
    }

    protected static HttpRequestMessage PostRequest(string body, string? key, string contentType = "application/json")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/appointments")
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body)),
        };
        request.Content.Headers.TryAddWithoutValidation("Content-Type", contentType);
        if (key is not null)
        {
            request.Headers.TryAddWithoutValidation("Idempotency-Key", key);
        }

        return request;
    }

    protected Task<HttpResponseMessage> GetAsync(string path) =>
        Client.GetAsync(new Uri(path, UriKind.Relative), Cancellation);

    protected static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation)).RootElement;

    /// <summary>Books and expects <c>201</c>; returns the appointment.</summary>
    protected async Task<JsonElement> BookedAsync(string body, string? key = null)
    {
        using var response = await PostAsync(body, key ?? Guid.NewGuid().ToString());
        return await IsCreatedAsync(response);
    }

    protected static async Task<JsonElement> IsCreatedAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Cancellation);
        Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode}: {text}");
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var appointment = JsonDocument.Parse(text).RootElement;
        Assert.Equal(
            $"/appointments/{appointment.GetProperty("id").GetString()}",
            response.Headers.Location?.OriginalString);
        return appointment;
    }

    protected static void AssertSameJson(string expected, string actual) => Assert.True(
        JsonNode.DeepEquals(JsonNode.Parse(expected), JsonNode.Parse(actual)),
        $"Expected {expected}\nActual {actual}");

    protected static void AssertAssigned(JsonElement appointment, string bay, string technician)
    {
        Assert.Equal(bay, appointment.GetProperty("serviceBay").GetProperty("code").GetString());
        Assert.Equal(technician, appointment.GetProperty("technician").GetProperty("code").GetString());
    }

    protected Task<JsonElement> IsProblemAsync(
        HttpResponseMessage response, HttpStatusCode status, string code, params (string Code, string? Field)[] errors) =>
        ProblemAssert.IsProblemAsync(Factory.Logs, response, status, code, errors);

    protected async Task PostIsProblemAsync(
        string body, HttpStatusCode status, string code, params (string Code, string? Field)[] errors)
    {
        using var response = await PostAsync(body);
        await IsProblemAsync(response, status, code, errors);
    }

    protected IReadOnlyList<CapturedLog> OutcomeEvents() =>
        [.. Factory.Logs.Entries.Where(entry => entry.EventId.Name == "BookingOutcome")];

    protected async Task<long> CountAsync(string? connectionString = null, string where = "true", object? args = null)
    {
        await using var connection = new NpgsqlConnection(connectionString ?? Owner);
        return await connection.ExecuteScalarAsync<long>($"SELECT count(*) FROM appointment WHERE {where}", args);
    }

    protected Task<long> CountForKeyAsync(string key) =>
        CountAsync(where: "idempotency_key = @key", args: new { key });
}
