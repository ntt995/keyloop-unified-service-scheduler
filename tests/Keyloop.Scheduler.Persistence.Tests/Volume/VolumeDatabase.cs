using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using Keyloop.Scheduler.TestSupport;
using Npgsql;
using Xunit;

namespace Keyloop.Scheduler.Persistence.Tests.Volume;

/// <summary>
/// A database of its own, filled with appointments at capacity scale (ADR 0009 decision 7,
/// data-model §12). It is built on first use, not when xUnit creates the fixture, so a run that
/// leaves the explicit Volume tests out never pays for it.
/// </summary>
/// <remarks>
/// <para>
/// Size: capacity §2.5's hot set, 1.3 M appointments, with each dealership as busy as capacity §2.1
/// says (50 a day, 10 bays, 12 technicians, 2,400 vehicles), spread over C-12's 3 years of 312
/// operating days. 28 dealerships × 936 days × 50 = 1,310,400 rows. The full 3-year table
/// (46.8 M rows, ~48 GB) is too big for a test; per-dealership density is what the plans depend on.
/// </para>
/// <para>
/// No constraint fires, by construction. Each bay has 5 one-hour slots a day. In one slot the 10
/// bays get 10 different technicians, (bay + slot) mod 12, and 10 consecutive vehicles of the
/// dealership's 2,400. IDs are derived from md5 of a readable name, so tests can name rows.
/// </para>
/// </remarks>
public sealed class VolumeDatabase(PostgresFixture fixture) : IAsyncDisposable
{
    public const int Dealerships = 28;
    public const int OperatingDays = 3 * 312;
    public const int SlotsPerBayDay = 5;
    public const int BaysPerDealership = 10;
    public const int TechniciansPerDealership = 12;
    public const int CustomersPerDealership = 2_000;
    public const int VehiclesPerDealership = 2_400;
    public const long TargetRows = (long)Dealerships * OperatingDays * SlotsPerBayDay * BaysPerDealership;

    /// <summary>A Monday: operating day 0. Days run Monday to Saturday.</summary>
    public static readonly DateTime FirstDay = new(2026, 1, 5, 0, 0, 0, DateTimeKind.Utc);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private IsolatedDatabase? _database;

    public TimeSpan LoadTime { get; private set; }

    public static Guid DealershipId(int dealership) => Md5Uuid($"volume-d{dealership}");

    public static Guid VehicleId(int dealership, int vehicle) => Md5Uuid($"volume-v{dealership}-{vehicle}");

    /// <summary>The key of the appointment in <paramref name="bay"/> at <paramref name="slot"/> on <paramref name="day"/>.</summary>
    public static string Key(int dealership, int day, int slot, int bay) =>
        Md5Uuid($"volume-k{dealership}-{(day * SlotsPerBayDay * BaysPerDealership) + (slot * BaysPerDealership) + bay}").ToString();

    /// <summary>The start of a slot: 08:00, 10:00, 12:00, 14:00 or 16:00 UTC.</summary>
    public static DateTime SlotStart(int day, int slot) =>
        FirstDay.AddDays((day / 6 * 7) + (day % 6)).AddHours(8 + (2 * slot));

    public async Task<IsolatedDatabase> GetAsync()
    {
        await _gate.WaitAsync(TestContext.Current.CancellationToken);
        try
        {
            if (_database is null)
            {
                var database = await fixture.CreateIsolatedDatabaseAsync();
                try
                {
                    var clock = Stopwatch.StartNew();
                    await LoadAsync(database.OwnerConnectionString);
                    LoadTime = clock.Elapsed;
                }
                catch
                {
                    await database.DisposeAsync();
                    throw;
                }

                _database = database;
            }

            return _database;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_database is not null)
        {
            await _database.DisposeAsync();
        }

        _gate.Dispose();
    }

    // The same as PostgreSQL's md5(name)::uuid in LoadSql, so tests can name the rows it made.
    [SuppressMessage("Security", "CA5351", Justification = "Not security: MD5 only derives test row IDs, as the SQL does.")]
    private static Guid Md5Uuid(string name) => new(Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(name))));

    private static async Task LoadAsync(string ownerConnectionString)
    {
        await using var connection = new NpgsqlConnection(ownerConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(LoadSql, connection)
        {
            // The load takes minutes; the default 30 s would cancel it.
            CommandTimeout = 0,
        };
        command.Parameters.AddWithValue("dealerships", Dealerships);
        command.Parameters.AddWithValue("days", OperatingDays);
        command.Parameters.AddWithValue("slots", SlotsPerBayDay);
        command.Parameters.AddWithValue("bays", BaysPerDealership);
        command.Parameters.AddWithValue("technicians", TechniciansPerDealership);
        command.Parameters.AddWithValue("customers", CustomersPerDealership);
        command.Parameters.AddWithValue("vehicles", VehiclesPerDealership);
        command.Parameters.AddWithValue("firstDay", FirstDay);
        command.Parameters.AddWithValue("oilChange", SeedIds.OilChange);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);

        // Statistics as autovacuum would leave them, so the planner sees the real table.
        await using var analyze = new NpgsqlCommand("ANALYZE", connection) { CommandTimeout = 0 };
        await analyze.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    // One statement per table, in foreign-key order. md5(text)::uuid must give the same IDs as
    // Md5Uuid above: both read the 32 hex digits of the hash in order.
    private const string LoadSql = """
        -- Slot times are UTC wall-clock times, as SlotStart computes them. Adding an interval to a
        -- timestamptz follows the session's time zone across DST, so fix it.
        SET TIME ZONE 'UTC';

        INSERT INTO dealership (id, name, time_zone)
        SELECT md5('volume-d' || d)::uuid, 'Volume dealership ' || d, 'Europe/London'
        FROM generate_series(1, @dealerships) AS d;

        INSERT INTO service_bay (id, dealership_id, code)
        SELECT md5('volume-b' || d || '-' || b)::uuid, md5('volume-d' || d)::uuid, 'B' || b
        FROM generate_series(1, @dealerships) AS d, generate_series(0, @bays - 1) AS b;

        INSERT INTO technician (id, dealership_id, code)
        SELECT md5('volume-t' || d || '-' || t)::uuid, md5('volume-d' || d)::uuid, 'T' || t
        FROM generate_series(1, @dealerships) AS d, generate_series(0, @technicians - 1) AS t;

        INSERT INTO technician_qualification (technician_id, service_type_id)
        SELECT md5('volume-t' || d || '-' || t)::uuid, @oilChange
        FROM generate_series(1, @dealerships) AS d, generate_series(0, @technicians - 1) AS t;

        INSERT INTO customer (id)
        SELECT md5('volume-c' || d || '-' || c)::uuid
        FROM generate_series(1, @dealerships) AS d, generate_series(0, @customers - 1) AS c;

        INSERT INTO vehicle (id, customer_id)
        SELECT md5('volume-v' || d || '-' || v)::uuid, md5('volume-c' || d || '-' || (v % @customers))::uuid
        FROM generate_series(1, @dealerships) AS d, generate_series(0, @vehicles - 1) AS v;

        -- Day by day, as bookings would arrive. n numbers a dealership's appointments.
        INSERT INTO appointment
          (id, customer_id, vehicle_id, service_type_id, dealership_id, service_bay_id, technician_id,
           start_at, end_at, status, idempotency_key, request_fingerprint)
        SELECT uuidv7(),
               md5('volume-c' || d || '-' || (n % @vehicles % @customers))::uuid,
               md5('volume-v' || d || '-' || (n % @vehicles))::uuid,
               @oilChange,
               md5('volume-d' || d)::uuid,
               md5('volume-b' || d || '-' || b)::uuid,
               md5('volume-t' || d || '-' || ((b + s) % @technicians))::uuid,
               start_at,
               start_at + interval '1 hour',
               'Confirmed',
               k.key,
               sha256(convert_to(k.key, 'UTF8'))
        FROM generate_series(0, @days - 1) AS day
        CROSS JOIN generate_series(1, @dealerships) AS d
        CROSS JOIN generate_series(0, @slots - 1) AS s
        CROSS JOIN generate_series(0, @bays - 1) AS b
        CROSS JOIN LATERAL (SELECT (day * @slots * @bays) + (s * @bays) + b AS n) AS num
        CROSS JOIN LATERAL (SELECT md5('volume-k' || d || '-' || num.n)::uuid::text AS key) AS k
        CROSS JOIN LATERAL (
          SELECT (@firstDay::timestamptz + make_interval(days => (day / 6 * 7) + (day % 6), hours => 8 + (2 * s)))
                 AS start_at) AS t
        ORDER BY day, d, s, b;
        """;
}
