using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Keyloop.Scheduler.TestSupport;
using Npgsql;
using Xunit;

namespace Keyloop.Scheduler.Api.Tests.Verification;

/// <summary>
/// NFR-2: a <c>201</c> means the appointment is committed. This is the only test that restarts the
/// database server, so it starts a server of its own instead of using the assembly's shared one,
/// with the durability settings of the Compose server rather than the test containers' fast ones.
/// </summary>
[Trait("Category", "Integration")]
public sealed class DurabilityTests : IAsyncLifetime
{
    private readonly PostgresFixture _database = PostgresFixture.WithDurableSettings();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => _database.InitializeAsync();

    public ValueTask DisposeAsync() => _database.DisposeAsync();

    [Fact(DisplayName = "T9-01 Confirmed booking survives a database and application restart")]
    public async Task Get__AfterTheDatabaseAndTheAppRestart__ReturnsTheConfirmedAppointmentUnchanged()
    {
        var startedBefore = await ServerStartedAtAsync();
        // A graceful stop writes everything out, so it can't tell a durable commit from one that
        // isn't. What makes a 201 durable is these settings, as the app's own sessions see them.
        Assert.Equal("on", await AppSettingAsync("fsync"));
        Assert.Equal("on", await AppSettingAsync("synchronous_commit"));
        string created;
        string id;
        await using (var before = new KeyloopApiFactory(_database.AppConnectionString))
        {
            using var client = before.CreateClient();
            using var response = await client.SendAsync(Booking(), Cancellation);
            created = await response.Content.ReadAsStringAsync(Cancellation);
            Assert.True(response.StatusCode == HttpStatusCode.Created, $"{(int)response.StatusCode}: {created}");
            id = JsonDocument.Parse(created).RootElement.GetProperty("id").GetString()!;
        }

        await _database.RestartAsync();

        // Proves the server really went down and came back, rather than the restart being skipped.
        Assert.True(await ServerStartedAtAsync() > startedBefore, "The PostgreSQL server didn't restart.");
        await using var after = new KeyloopApiFactory(_database.AppConnectionString);
        using var afterClient = after.CreateClient();
        using var fetched = await afterClient.GetAsync(new Uri($"/appointments/{id}", UriKind.Relative), Cancellation);
        var body = await fetched.Content.ReadAsStringAsync(Cancellation);

        Assert.True(fetched.StatusCode == HttpStatusCode.OK, $"{(int)fetched.StatusCode}: {body}");
        Assert.True(
            JsonNode.DeepEquals(JsonNode.Parse(created), JsonNode.Parse(body)),
            $"Created {created}\nFetched after the restart {body}");
    }

    // AC-1's booking: C1's V1, an Oil Change at D1 at 09:00 on the test clock's Monday.
    private static HttpRequestMessage Booking()
    {
        var body = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["customerId"] = SeedIds.C1.ToString(),
            ["vehicleId"] = SeedIds.V1.ToString(),
            ["serviceTypeId"] = SeedIds.OilChange.ToString(),
            ["dealershipId"] = SeedIds.D1.ToString(),
            ["startAt"] = "2027-01-11T09:00:00Z",
        });
        var request = new HttpRequestMessage(HttpMethod.Post, "/appointments")
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body)),
        };
        request.Content.Headers.TryAddWithoutValidation("Content-Type", "application/json");
        request.Headers.TryAddWithoutValidation("Idempotency-Key", Guid.NewGuid().ToString());
        return request;
    }

    private async Task<string?> AppSettingAsync(string name)
    {
        await using var connection = new NpgsqlConnection(_database.AppConnectionString);
        return await connection.ExecuteScalarAsync<string>("SELECT current_setting(@name)", new { name });
    }

    private async Task<DateTime> ServerStartedAtAsync()
    {
        await using var connection = new NpgsqlConnection(_database.OwnerConnectionString);
        return await connection.ExecuteScalarAsync<DateTime>("SELECT pg_postmaster_start_time()");
    }
}
