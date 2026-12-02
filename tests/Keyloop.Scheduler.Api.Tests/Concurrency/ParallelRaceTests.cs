using System.Net;
using System.Text.RegularExpressions;
using Keyloop.Scheduler.TestSupport;
using Xunit;

namespace Keyloop.Scheduler.Api.Tests.Concurrency;

// Races that one dealership's lock can't prevent, because they cross dealerships, and the one it
// can: identical copies (ADR 0005 and 0007 Verification, architecture §3.4).
[Trait("Category", "Concurrency")]
public sealed class ParallelRaceTests(PostgresFixture fixture) : ConcurrencyTest(fixture)
{
    private const int Rounds = 20;

    // What PostgreSQL logs for the session it aborts when two inserts wait for each other. ADR 0011
    // maps it to VEHICLE_ALREADY_BOOKED, so a T8-04 round settled this way took that path.
    private const string DeadlockError = "deadlock detected";

    [Fact]
    // T8-04 (AC 3, V-08). When both pass their own checks, the vehicle constraint decides, and its
    // 23P01 has to come back as an availability reason.
    public async Task Book__SameVehicleAtBothDealershipsAtOnce__OneConfirmedAndOneVehicleAlreadyBooked()
    {
        UseApi();
        await WarmUpAsync();

        var run = await RunRoundsAsync("violates exclusion constraint \"appointment_vehicle_no_overlap\"", async () =>
        {
            var (customer, vehicle) = await TestData.AddCustomerWithVehicleAsync(Owner);
            return
            [
                (Body(customer, vehicle, dealershipId: SeedIds.D1), Guid.NewGuid().ToString()),
                (Body(customer, vehicle, dealershipId: SeedIds.D2), Guid.NewGuid().ToString()),
            ];
        });

        await VerificationArtifact.WriteAsync("T8-04", run.Measurements());
        await AssertOneConfirmedPerRoundAsync(
            run, HttpStatusCode.Conflict, "SLOT_UNAVAILABLE", ("VEHICLE_ALREADY_BOOKED", "vehicleId"));
    }

    [Fact]
    // T8-05 (AC 4, V-04). When both pass the key lookups, the unique key decides, and its 23505 has
    // to come back as key reuse.
    public async Task Book__SameKeyAtBothDealershipsAtOnce__OneConfirmedAndOneKeyReused()
    {
        UseApi();
        await WarmUpAsync();

        var run = await RunRoundsAsync("violates unique constraint \"appointment_idempotency_key_uq\"", async () =>
        {
            var key = Guid.NewGuid().ToString();
            var atD1 = await NewBookingAsync(SeedIds.D1);
            var atD2 = await NewBookingAsync(SeedIds.D2);
            return [(atD1.Body, key), (atD2.Body, key)];
        });

        await VerificationArtifact.WriteAsync("T8-05", run.Measurements());
        await AssertOneConfirmedPerRoundAsync(
            run, HttpStatusCode.UnprocessableEntity, "IDEMPOTENCY_KEY_REUSED",
            ("IDEMPOTENCY_KEY_REUSED", "Idempotency-Key"));
    }

    [Fact]
    // T8-06 (AC 5, arch §3.4). Copies share a dealership, so the lock serialises them and every
    // later one finds the first one's row.
    public async Task Book__TenIdenticalCopiesAtOnce__TenTimesTheSameAppointmentAndOneRow()
    {
        UseApi();
        await WarmUpAsync();
        var booking = await NewBookingAsync();

        var replies = await SendAtOnceAsync(Enumerable.Repeat(booking, 10));

        var outcomes = OutcomesFor(booking.Key).CountBy(entry => (string)entry.State["Outcome"]!).ToDictionary();
        var rows = await CountAsync();
        await VerificationArtifact.WriteAsync("T8-06", new
        {
            Statuses = replies.Select(reply => (int)reply.Status),
            Outcomes = outcomes,
            Rows = rows,
            RequestTimings = replies.Select(reply => reply.Timing()),
        });
        Assert.Equal(10, replies.Count);
        foreach (var reply in replies)
        {
            var appointment = await IsCreatedAsync(reply.Response);
            AssertSameJson(replies[0].Body, appointment.GetRawText());
        }

        Assert.Equal(1, rows);
        Assert.Equal(1, await CountForKeyAsync(booking.Key));
        Assert.Equal(1, outcomes["Confirmed"]);
        Assert.Equal(9, outcomes["Replayed"]);
    }

    // Each round starts on an empty table and releases its two requests together.
    private async Task<Run> RunRoundsAsync(
        string constraintError, Func<Task<IReadOnlyList<(string Body, string Key)>>> arrange)
    {
        var constraintErrorsBefore = await CountInServerLogAsync(constraintError);
        var deadlocksBefore = await CountInServerLogAsync(DeadlockError);
        var rounds = new List<Round>();
        for (var round = 0; round < Rounds; round++)
        {
            await Fixture.ResetAsync();
            var replies = await SendAtOnceAsync(await arrange());
            rounds.Add(new Round(replies, await CountAsync(), await CountOverlapsAsync()));
        }

        return new Run(
            rounds,
            await CountInServerLogAsync(constraintError) - constraintErrorsBefore,
            await CountInServerLogAsync(DeadlockError) - deadlocksBefore);
    }

    private async Task<int> CountInServerLogAsync(string text) =>
        Regex.Count(await Fixture.ReadServerLogAsync(), Regex.Escape(text));

    private async Task AssertOneConfirmedPerRoundAsync(
        Run run, HttpStatusCode loserStatus, string loserCode, (string Code, string? Field) loserError)
    {
        Assert.Equal(Rounds, run.Rounds.Count);
        foreach (var round in run.Rounds)
        {
            var winner = Assert.Single(round.Replies, reply => reply.Status == HttpStatusCode.Created);
            var loser = Assert.Single(round.Replies, reply => reply != winner);
            await IsProblemAsync(loser.Response, loserStatus, loserCode, loserError);
            Assert.Equal(1, round.Rows);
            Assert.Equal(0, round.Overlaps);
        }
    }

    private sealed record Round(IReadOnlyList<SentReply> Replies, long Rows, long Overlaps);

    private sealed record Run(IReadOnlyList<Round> Rounds, int RoundsDecidedByTheConstraint, int RoundsEndedInADeadlock)
    {
        public object Measurements() => new
        {
            Rounds = Rounds.Count,
            // From the server log. In the other rounds the loser saw the winner's committed row
            // before it inserted. Recorded, not asserted: which way a round goes is down to timing.
            RoundsDecidedByTheConstraint,
            // Also from the server log: the rounds the two inserts waited for each other and
            // PostgreSQL aborted one (ADR 0011). Recorded, not asserted. T8-05 records it for
            // completeness only: its bookings share no vehicle, bay or technician, so it can't
            // deadlock and can't test ADR 0011's same-key assumption (T4-25 pins that).
            RoundsEndedInADeadlock,
            RoundResults = Rounds.Select(round => new
            {
                round.Rows,
                round.Overlaps,
                RequestTimings = round.Replies.Select(reply => reply.Timing()),
            }),
        };
    }
}
