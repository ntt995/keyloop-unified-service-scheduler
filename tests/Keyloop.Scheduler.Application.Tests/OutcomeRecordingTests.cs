using System.Reflection;
using Keyloop.Scheduler.Application.Tests.Fakes;
using Keyloop.Scheduler.Domain;
using Keyloop.Scheduler.TestSupport;
using Xunit;

namespace Keyloop.Scheduler.Application.Tests;

// One IBookingOutcomeSink record per booking request, with the facts of code-layout §5 (NFR-7).
[Trait("Category", "Unit")]
public class OutcomeRecordingTests
{
    private static readonly DateTime Start = TestBookings.At("2027-01-11T09:00:00Z").UtcDateTime;
    private static readonly DateTime End = TestBookings.At("2027-01-11T10:00:00Z").UtcDateTime;

    [Fact]
    // T5-08
    public async Task Create__TransactionThrows__RethrownUnchangedAndRecordedOnceAsError()
    {
        var harness = new BookingHarness();
        var failure = new InvalidOperationException("scripted");
        harness.Transaction.OnExecute = _ => Task.FromException<BookingTransactionResult>(failure);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => harness.CreateAsync(TestBookings.Command()));

        Assert.Same(failure, thrown);
        Assert.Equal(BookingOutcomeKind.Error, Assert.Single(harness.Outcomes.Records).Outcome);
    }

    [Theory]
    [InlineData("FindByKey", false)]
    [InlineData("Load", false)]
    [InlineData("GetOpeningHours", true)]
    [InlineData("LoadResources", true)]
    [InlineData("Execute", true)]
    // AC 7: any port, with whatever facts are known by then.
    public async Task Create__AnyPortThrows__RethrownAndRecordedOnceWithTheKnownFacts(
        string failingCall, bool endIsKnown)
    {
        var harness = new BookingHarness();
        var failure = new TimeoutException("scripted");
        harness.FailOn(failingCall, failure);

        var thrown = await Assert.ThrowsAsync<TimeoutException>(() => harness.CreateAsync(TestBookings.Command()));

        Assert.Same(failure, thrown);
        Assert.Equal(failingCall, harness.Calls[^1]);
        // A failed transaction that reports no lock wait leaves it unknown. Before it, no lock was asked for.
        var expected = Facts(BookingOutcomeKind.Error, endIsKnown ? End : null);
        AssertFacts(
            failingCall == "Execute" ? expected with { LockWait = null } : expected,
            Assert.Single(harness.Outcomes.Records));
    }

    [Theory]
    [InlineData(40)]
    [InlineData(0)]
    // T5-14: only Persistence can measure the wait, so a transaction that throws sends it back on
    // the exception. Zero means it failed before it asked for the lock.
    public async Task Create__TransactionThrowsWithItsLockWait__RecordsThatWait(int milliseconds)
    {
        var harness = new BookingHarness();
        var failure = new InvalidOperationException("scripted");
        FailedTransactionLockWait.Attach(failure, TimeSpan.FromMilliseconds(milliseconds));
        harness.Transaction.OnExecute = _ => Task.FromException<BookingTransactionResult>(failure);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(
            () => harness.CreateAsync(TestBookings.Command()));

        Assert.Same(failure, thrown);
        Assert.Equal(TimeSpan.FromMilliseconds(milliseconds), Assert.Single(harness.Outcomes.Records).LockWait);
    }

    [Fact]
    // T5-15: an unknown wait must not look like a booking that never waited.
    public async Task Create__TransactionThrowsWithoutALockWait__RecordsItAsUnknown()
    {
        var harness = new BookingHarness();
        harness.Transaction.OnExecute =
            _ => Task.FromException<BookingTransactionResult>(new InvalidOperationException("scripted"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => harness.CreateAsync(TestBookings.Command()));

        Assert.Null(Assert.Single(harness.Outcomes.Records).LockWait);
    }

    [Fact]
    // T5-09, RF-5: a client that goes away mid-transaction doesn't change the booking's outcome.
    public async Task Create__RequestCancelledDuringTransaction__StillCreated()
    {
        var harness = new BookingHarness();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var transaction = new TaskCompletionSource<BookingTransactionResult>();
        harness.Transaction.OnExecute = _ => transaction.Task;

        // The other fakes complete synchronously, so this returns with the transaction in flight.
        var booking = harness.Service.CreateAsync(TestBookings.Command(), request.Token, request.Token);
        var inFlight = Assert.Single(harness.Transaction.Requests);

        // The transaction can't finish before the cancel, so code that awaits it with the token fails.
        await request.CancelAsync();
        transaction.SetResult(
            new BookingTransactionResult.Confirmed(TestBookings.ViewFor(inFlight), TestBookings.LockWait));
        var outcome = await booking;

        Assert.IsType<BookingOutcome.Created>(outcome);
        Assert.Equal(BookingOutcomeKind.Confirmed, Assert.Single(harness.Outcomes.Records).Outcome);
    }

    [Fact]
    // T5-26: the transaction reported its wait, so a failure while mapping the result keeps it.
    public async Task Create__ResultCannotBeMapped__RecordsTheResultsLockWait()
    {
        var harness = new BookingHarness();
        Script(harness, new BookingTransactionResult.Unavailable([(AvailabilityReason)99], TestBookings.LockWait));

        var failure = await Record.ExceptionAsync(() => harness.CreateAsync(TestBookings.Command()));

        Assert.NotNull(failure);
        var facts = Assert.Single(harness.Outcomes.Records);
        Assert.Equal(BookingOutcomeKind.Error, facts.Outcome);
        Assert.Equal(TestBookings.LockWait, facts.LockWait);
    }

    [Fact]
    // T5-27: a broken port that returns nothing ran, perhaps under the lock, and reported no wait.
    public async Task Create__TransactionReturnsNoResult__RecordsTheLockWaitAsUnknown()
    {
        var harness = new BookingHarness();
        Script(harness, null!);

        var failure = await Record.ExceptionAsync(() => harness.CreateAsync(TestBookings.Command()));

        Assert.NotNull(failure);
        Assert.Null(Assert.Single(harness.Outcomes.Records).LockWait);
    }

    public static TheoryData<string> Scenarios() => new(
        "Confirmed",
        "Replayed at the lookup",
        "Replayed under the lock",
        "KeyReused at the lookup",
        "KeyReused under the lock",
        "Rejected, interval unknown",
        "Rejected, interval known",
        "Unavailable",
        "Busy",
        "Error");

    [Theory]
    [MemberData(nameof(Scenarios))]
    // T5-10, V-43 (Application half)
    public async Task Create__EachOutcome__RecordsExactlyOneSetOfFacts(string scenario)
    {
        var harness = new BookingHarness();
        var command = TestBookings.Command();
        var stored = TestBookings.StoredFor(command);
        var lockWait = TestBookings.LockWait;
        BookingOutcomeFacts expected;

        switch (scenario)
        {
            case "Confirmed":
                expected = Facts(BookingOutcomeKind.Confirmed, End) with
                {
                    ServiceBayId = SeedIds.D1_B1,
                    TechnicianId = SeedIds.D1_T1,
                    LockWait = lockWait,
                };
                break;
            case "Replayed at the lookup":
                harness.Appointments.Store(command.IdempotencyKey, stored);
                expected = Facts(BookingOutcomeKind.Replayed, End) with
                {
                    ServiceBayId = SeedIds.D1_B1,
                    TechnicianId = SeedIds.D1_T1,
                };
                break;
            case "Replayed under the lock":
                Script(harness, new BookingTransactionResult.Replayed(stored.Appointment, lockWait));
                expected = Facts(BookingOutcomeKind.Replayed, End) with
                {
                    ServiceBayId = SeedIds.D1_B1,
                    TechnicianId = SeedIds.D1_T1,
                    LockWait = lockWait,
                };
                break;
            case "KeyReused at the lookup":
                // The stored appointment is another request's, so its times aren't this one's.
                harness.Appointments.Store(
                    command.IdempotencyKey, TestBookings.StoredFor(command with { VehicleId = SeedIds.V2 }));
                expected = Facts(BookingOutcomeKind.KeyReused, end: null);
                break;
            case "KeyReused under the lock":
                Script(harness, new BookingTransactionResult.KeyReused(lockWait));
                expected = Facts(BookingOutcomeKind.KeyReused, End) with { LockWait = lockWait };
                break;
            case "Rejected, interval unknown":
                harness.ReferenceData.ReferenceData = TestBookings.ValidReferenceData with { ServiceType = null };
                harness.Clock.Set(TestBookings.At("2027-01-11T09:30:00Z"));
                expected = Facts(BookingOutcomeKind.Rejected, end: null) with
                {
                    Reasons = ["SERVICE_TYPE_NOT_FOUND", "START_IN_PAST"],
                };
                break;
            case "Rejected, interval known":
                harness.Clock.Set(TestBookings.At("2027-01-11T09:30:00Z"));
                expected = Facts(BookingOutcomeKind.Rejected, End) with { Reasons = ["START_IN_PAST"] };
                break;
            case "Unavailable":
                Script(harness, new BookingTransactionResult.Unavailable(
                    [AvailabilityReason.NoBayAvailable, AvailabilityReason.VehicleAlreadyBooked], lockWait));
                expected = Facts(BookingOutcomeKind.Unavailable, End) with
                {
                    Reasons = ["NO_BAY_AVAILABLE", "VEHICLE_ALREADY_BOOKED"],
                    LockWait = lockWait,
                };
                break;
            case "Busy":
                Script(harness, new BookingTransactionResult.Busy(lockWait));
                expected = Facts(BookingOutcomeKind.Busy, End) with { LockWait = lockWait };
                break;
            case "Error":
                harness.Transaction.OnExecute =
                    _ => Task.FromException<BookingTransactionResult>(new InvalidOperationException("scripted"));
                expected = Facts(BookingOutcomeKind.Error, End) with { LockWait = null };
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(scenario), scenario, message: null);
        }

        var failure = await Record.ExceptionAsync(() => harness.CreateAsync(command));

        Assert.Equal(scenario == "Error", failure is not null);
        AssertFacts(expected, Assert.Single(harness.Outcomes.Records));
    }

    [Fact]
    // RF-2, V-43: the recorded times are the UTC instants, not the caller's clock reading.
    public async Task Create__StartWithNonUtcOffset__RecordsUtcTimes()
    {
        var harness = new BookingHarness();

        await harness.CreateAsync(TestBookings.Command("2027-01-11T10:00:00+01:00"));

        var facts = Assert.Single(harness.Outcomes.Records);
        Assert.Equal(Start, facts.StartAtUtc);
        Assert.Equal(End, facts.EndAtUtc);

        // DateTime equality ignores Kind, so it's checked on its own.
        Assert.Equal(DateTimeKind.Utc, facts.StartAtUtc?.Kind);
        Assert.Equal(DateTimeKind.Utc, facts.EndAtUtc?.Kind);
    }

    [Fact]
    // T5-11: an allow-list, so a new member (a name, free text, an exception) fails here.
    public void BookingOutcomeFacts__PublicMembers__AreExactlyTheListedFactsWithNoException()
    {
        const BindingFlags declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
        var properties = typeof(BookingOutcomeFacts).GetProperties(declared);

        Assert.Equal(
            [
                "DealershipId", "EndAtUtc", "IdempotencyKey", "LockWait", "Outcome", "Reasons",
                "ServiceBayId", "ServiceTypeId", "StartAtUtc", "TechnicianId",
            ],
            properties.Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.Empty(typeof(BookingOutcomeFacts).GetFields(declared));
        Assert.DoesNotContain(properties, property => typeof(Exception).IsAssignableFrom(property.PropertyType));
    }

    // The facts every record takes from the command. The default command books D1 at 09:00.
    private static BookingOutcomeFacts Facts(BookingOutcomeKind outcome, DateTime? end) => new(
        outcome,
        TestBookings.Key,
        SeedIds.D1,
        SeedIds.OilChange,
        Start,
        end,
        Reasons: [],
        ServiceBayId: null,
        TechnicianId: null,
        LockWait: TimeSpan.Zero);

    private static void AssertFacts(BookingOutcomeFacts expected, BookingOutcomeFacts actual)
    {
        // Record equality compares lists by reference, so the reasons are compared on their own.
        Assert.Equal(expected.Reasons, actual.Reasons);
        Assert.Equal(expected with { Reasons = actual.Reasons }, actual);
    }

    private static void Script(BookingHarness harness, BookingTransactionResult result) =>
        harness.Transaction.OnExecute = _ => Task.FromResult(result);
}
