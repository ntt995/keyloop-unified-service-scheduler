using Keyloop.Scheduler.Application;
using Keyloop.Scheduler.Domain;
using Keyloop.Scheduler.TestSupport;
using Microsoft.Extensions.Logging;
using Npgsql;
using Xunit;

namespace Keyloop.Scheduler.Persistence.Tests;

// BUG-1, found by T8-04 (docs/verification/test-results.md). An exclusion constraint is checked
// after the row is in the index, so two bookings of one vehicle at two dealerships can each find
// the other's uncommitted row and wait for each other. PostgreSQL then aborts one with 40P01,
// not 23P01, and the error mapping has no row for it.
[Trait("Category", "Integration")]
public sealed class BookingDeadlockTests(PostgresFixture fixture) : IAsyncLifetime
{
    private readonly BookingHarness _harness = new(fixture.AppConnectionString);

    private string Owner => fixture.OwnerConnectionString;

    private string App => fixture.AppConnectionString;

    public async ValueTask InitializeAsync() => await fixture.ResetAsync();

    public ValueTask DisposeAsync() => _harness.DisposeAsync();

    [Fact]
    // What the contract promises the loser of this race (AC-9 variant, V-08).
    public async Task Execute__DeadlockWithAnotherBookingOfTheVehicle__VehicleAlreadyBooked()
    {
        var (request, result) = await ForceDeadlockAsync();

        var unavailable = Assert.IsType<BookingTransactionResult.Unavailable>(result);
        Assert.Equal([AvailabilityReason.VehicleAlreadyBooked], unavailable.Reasons);
        Assert.Equal(0, await BookingHarness.CountForKeyAsync(Owner, request.Command.IdempotencyKey));
    }

    [Fact]
    // ADR 0011 rule 4: the answer is inferred, so each one is logged and can be counted.
    public async Task Execute__DeadlockWithAnotherBookingOfTheVehicle__WarningNamesDealershipAndSqlState()
    {
        await ForceDeadlockAsync();

        var logged = Assert.Single(
            _harness.Logs.Entries,
            entry => entry.EventId.Name == "BookingInsertDeadlock");
        Assert.Equal(LogLevel.Warning, logged.Level);
        Assert.Equal(SeedIds.D2, logged.State["DealershipId"]);
        Assert.Equal("40P01", logged.State["SqlState"]);
    }

    [Fact]
    // ADR 0011 rule 1. A deadlock that the insert didn't raise says nothing about the vehicle. Here
    // statement 7 raises it: a row-level-security policy on appointment, for the app role only,
    // calls a function that raises 40P01, and one stored row at D1 makes the policy run.
    public async Task Execute__DeadlockOutsideTheInsert__StaysUnexpected()
    {
        var request = await _harness.RequestAsync();
        await TestData.InsertAppointmentAsync(
            Owner, Guid.CreateVersion7(), SeedIds.C1, SeedIds.V1, SeedIds.OilChange,
            SeedIds.D1, SeedIds.D1_B1, SeedIds.D1_T1, BookingHarness.Nine.AddHours(4), BookingHarness.Nine.AddHours(5));
        await OwnerAsync(
            """
            CREATE FUNCTION scheduler.forced_deadlock() RETURNS boolean LANGUAGE plpgsql AS
            $$ BEGIN RAISE EXCEPTION 'forced' USING ERRCODE = '40P01'; END $$;
            ALTER TABLE scheduler.appointment ENABLE ROW LEVEL SECURITY;
            CREATE POLICY forced_deadlock ON scheduler.appointment FOR SELECT TO scheduler_app
                USING (scheduler.forced_deadlock());
            """);

        PostgresException failure;
        try
        {
            failure = await Assert.ThrowsAsync<PostgresException>(() => _harness.ExecuteAsync(request));
        }
        finally
        {
            await OwnerAsync(
                """
                DROP POLICY forced_deadlock ON scheduler.appointment;
                ALTER TABLE scheduler.appointment DISABLE ROW LEVEL SECURITY;
                DROP FUNCTION scheduler.forced_deadlock();
                """);
        }

        Assert.Equal("40P01", failure.SqlState);
        Assert.DoesNotContain(_harness.Logs.Entries, entry => entry.EventId.Name == "BookingInsertDeadlock");
        var logged = Assert.Single(_harness.Logs.Entries, entry => entry.EventId.Name == "BookingDatabaseError");
        Assert.Equal(LogLevel.Error, logged.Level);
        Assert.Equal(0, await PgActivity.CountIdleInTransactionAsync(App));
    }

    // The same cycle, forced. The other session books the vehicle at D1 and stays open. The booking
    // at D2 inserts and waits for it. The other session then asks for the bay the booking has just
    // inserted, so each waits for the other. Each session checks for a deadlock once, when its own
    // deadlock_timeout expires, and PostgreSQL aborts the session that finds the cycle (ADR 0011
    // Context). The other session's timeout is therefore set far above the booking's 1 s default,
    // so it never checks first: the booking is aborted as long as the cycle is closed within the
    // booking's 1 s, and the cycle is closed straight after the booking is seen to be blocked. No
    // sleep decides the order, but one timing assumption is left: less than 1 s passes between the
    // booking blocking and the other session's insert arriving. If a stalled machine breaks it, the
    // booking's only check finds no cycle and the test fails loudly (Busy at the harness's lock
    // timeout); it can't pass wrongly. The other session's insert goes through once the booking has
    // been aborted.
    private async Task<(BookingTransactionRequest Request, BookingTransactionResult Result)> ForceDeadlockAsync()
    {
        await fixture.AllowOwnerToSetAsync("deadlock_timeout");
        var request = await _harness.RequestAsync(dealershipId: SeedIds.D2);
        var otherCar = await TestData.AddCustomerWithVehicleAsync(Owner);
        await using var other = await HeldTransaction.BeginAsync(Owner);
        // LOCAL, so the setting ends with this transaction and never reaches a pooled connection.
        await other.ExecuteAsync("SET LOCAL deadlock_timeout = '30s'");
        await other.InsertAsync(SeedIds.D1, SeedIds.D1_B1, SeedIds.D1_T1, (SeedIds.C1, SeedIds.V1));

        var booking = _harness.ExecuteAsync(request);
        await PgActivity.WaitForBlockedAppSessionAsync(App, TimeSpan.FromSeconds(5));
        var closesTheCycle = other.InsertAsync(SeedIds.D2, SeedIds.D2_B1, SeedIds.D2_T1, otherCar);

        var result = await booking;
        await closesTheCycle;
        await other.CommitAsync();
        return (request, result);
    }

    private async Task OwnerAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(Owner);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }
}
