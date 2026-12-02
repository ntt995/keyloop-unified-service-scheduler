using System.Diagnostics;
using Dapper;
using Keyloop.Scheduler.TestSupport;
using Npgsql;
using Xunit;

namespace Keyloop.Scheduler.Api.Tests.Concurrency;

/// <summary>One connection of the API's own pool, as <c>pg_stat_activity</c> shows it.</summary>
internal sealed record ApiSession(int Pid, string? State, string? WaitEventType)
{
    public bool IsWaitingForALock => WaitEventType == "Lock";
}

/// <summary>
/// What the T8 tests share. The app connects under its own application name, so that its pool can
/// be told apart from every other <c>scheduler_app</c> session in the database.
/// </summary>
public abstract class ConcurrencyTest(PostgresFixture fixture) : ApiTest(fixture)
{
    private readonly string _applicationName = $"t8-api-{Guid.NewGuid():N}";

    /// <summary>Builds the app. Call it once, before the first request.</summary>
    protected KeyloopApiFactory UseApi(params (string Key, string? Value)[] settings)
    {
        var connectionString = new NpgsqlConnectionStringBuilder(Fixture.AppConnectionString)
        {
            ApplicationName = _applicationName,
        }.ConnectionString;

        return Use(new KeyloopApiFactory(connectionString).WithSettings(settings));
    }

    /// <summary>
    /// One booking through the whole stack, then an empty table again. It takes compilation and the
    /// driver's first-connection work out of the timings. It leaves the pool almost cold.
    /// </summary>
    protected async Task WarmUpAsync()
    {
        await BookedAsync(Body(dealershipId: SeedIds.D2));
        await Fixture.ResetAsync();
    }

    /// <summary>A body and a new key for a customer and vehicle that nothing else has booked.</summary>
    protected async Task<(string Body, string Key)> NewBookingAsync(
        Guid? dealershipId = null, Guid? serviceTypeId = null, string startAt = "09:00")
    {
        var (customer, vehicle) = await TestData.AddCustomerWithVehicleAsync(Owner);
        var body = Body(customer, vehicle, serviceTypeId, dealershipId, At(startAt));
        return (body, Guid.NewGuid().ToString());
    }

    protected async Task<IReadOnlyList<(string Body, string Key)>> NewBookingsAsync(
        int count, Guid? dealershipId = null, Guid? serviceTypeId = null, string startAt = "09:00")
    {
        var bookings = new List<(string Body, string Key)>(count);
        for (var i = 0; i < count; i++)
        {
            bookings.Add(await NewBookingAsync(dealershipId, serviceTypeId, startAt));
        }

        return bookings;
    }

    /// <summary>Sends these bookings at the same moment. The replies are in the order given.</summary>
    private protected Task<IReadOnlyList<SentReply>> SendAtOnceAsync(
        IEnumerable<(string Body, string Key)> bookings) => ParallelSender.SendAsync(
            Client, [.. bookings.Select(booking => (booking.Key, PostRequest(booking.Body, booking.Key)))]);

    /// <summary>The booking-outcome events of one idempotency key, oldest first.</summary>
    protected IReadOnlyList<CapturedLog> OutcomesFor(string key) =>
        [.. OutcomeEvents().Where(entry => (string?)entry.State["IdempotencyKey"] == key)];

    /// <summary>The lock wait of every outcome recorded for these keys.</summary>
    protected IReadOnlyList<long> LockWaitsMs(IEnumerable<string> keys)
    {
        var wanted = keys.ToHashSet(StringComparer.Ordinal);
        return
        [
            .. OutcomeEvents()
                .Where(entry => wanted.Contains((string?)entry.State["IdempotencyKey"] ?? string.Empty))
                .Select(entry => Assert.IsType<long>(entry.State["LockWaitMs"])),
        ];
    }

    protected long LockWaitMs(string key) => Assert.Single(LockWaitsMs([key]));

    /// <summary>Pairs of rows that share a bay, a technician or a vehicle at overlapping times.</summary>
    protected async Task<long> CountOverlapsAsync()
    {
        await using var connection = new NpgsqlConnection(Owner);
        return await connection.ExecuteScalarAsync<long>(
            """
            SELECT count(*)
            FROM appointment a
            JOIN appointment b ON a.id < b.id
              AND (a.service_bay_id = b.service_bay_id
                   OR a.technician_id = b.technician_id
                   OR a.vehicle_id = b.vehicle_id)
              AND tstzrange(a.start_at, a.end_at, '[)') && tstzrange(b.start_at, b.end_at, '[)')
            """);
    }

    // As scheduler_app, which sees the state of its own role's sessions. This connection has no
    // application name, so it isn't counted.
    private protected async Task<IReadOnlyList<ApiSession>> ApiSessionsAsync()
    {
        await using var connection = new NpgsqlConnection(Fixture.AppConnectionString);
        var sessions = await connection.QueryAsync<ApiSession>(
            """
            SELECT pid AS Pid, state AS State, wait_event_type AS WaitEventType
            FROM pg_stat_activity
            WHERE application_name = @Name AND datname = current_database()
            """,
            new { Name = _applicationName });
        return [.. sessions];
    }

    /// <summary>Returns once exactly this many of the app's connections wait for a lock.</summary>
    protected async Task WaitForBlockedApiSessionsAsync(int count)
    {
        var waited = Stopwatch.StartNew();
        int blocked;
        while ((blocked = (await ApiSessionsAsync()).Count(session => session.IsWaitingForALock)) != count)
        {
            Assert.True(
                waited.Elapsed < TimeSpan.FromSeconds(10),
                $"Expected {count} connections waiting for a lock; last saw {blocked}.");
            await Task.Delay(TimeSpan.FromMilliseconds(10), Cancellation);
        }
    }
}
