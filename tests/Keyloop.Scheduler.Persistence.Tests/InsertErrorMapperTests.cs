using Keyloop.Scheduler.Application;
using Keyloop.Scheduler.Domain;
using Npgsql;
using Xunit;

namespace Keyloop.Scheduler.Persistence.Tests;

// ADR 0007 rule 4 and data-model §6, in one pure place so that every row can be unit tested.
[Trait("Category", "Unit")]
public class InsertErrorMapperTests
{
    private static readonly TimeSpan LockWait = TimeSpan.FromMilliseconds(42);
    private static readonly byte[] RequestFingerprint = [1, 2, 3];

    // InsertErrorKind is internal, so the expected kind travels as its name.
    [Theory]
    // T4-19
    [InlineData("55P03", null, nameof(InsertErrorKind.LockTimeout))]
    [InlineData("23505", "appointment_idempotency_key_uq", nameof(InsertErrorKind.IdempotencyKeyUnique))]
    [InlineData("23P01", "appointment_vehicle_no_overlap", nameof(InsertErrorKind.VehicleOverlap))]
    [InlineData("23P01", "appointment_bay_no_overlap", nameof(InsertErrorKind.BayOrTechnicianOverlap))]
    [InlineData("23P01", "appointment_technician_no_overlap", nameof(InsertErrorKind.BayOrTechnicianOverlap))]
    [InlineData("23503", "appointment_technician_qualified_fk", nameof(InsertErrorKind.OtherConstraint))]
    [InlineData("23514", "appointment_interval_ck", nameof(InsertErrorKind.OtherConstraint))]
    // The SQLSTATE and the constraint must both match.
    [InlineData("23505", "appointment_pkey", nameof(InsertErrorKind.Unexpected))]
    [InlineData("23505", "appointment_vehicle_no_overlap", nameof(InsertErrorKind.Unexpected))]
    [InlineData("23P01", "appointment_idempotency_key_uq", nameof(InsertErrorKind.Unexpected))]
    [InlineData("23P01", null, nameof(InsertErrorKind.Unexpected))]
    [InlineData("40001", null, nameof(InsertErrorKind.Unexpected))]
    [InlineData("57014", null, nameof(InsertErrorKind.Unexpected))]
    public void Classify__SqlStateAndConstraint__Kind(string sqlState, string? constraint, string expected)
    {
        var error = new PostgresException(
            messageText: "test",
            severity: "ERROR",
            invariantSeverity: "ERROR",
            sqlState: sqlState,
            constraintName: constraint);

        Assert.Equal(expected, InsertErrorMapper.Classify(error, raisedByInsert: true).ToString());
    }

    [Theory]
    // ADR 0011 rule 1: a deadlock is a vehicle conflict only if the insert raised it.
    [InlineData(true, nameof(InsertErrorKind.InsertDeadlock))]
    [InlineData(false, nameof(InsertErrorKind.Unexpected))]
    public void Classify__DeadlockDetected__ConflictOnlyFromTheInsert(bool raisedByInsert, string expected)
    {
        var error = new PostgresException(
            messageText: "deadlock detected",
            severity: "ERROR",
            invariantSeverity: "ERROR",
            sqlState: "40P01");

        Assert.Equal(expected, InsertErrorMapper.Classify(error, raisedByInsert).ToString());
    }

    [Theory]
    // T4-20
    [InlineData(nameof(InsertErrorKind.IdempotencyKeyUnique))]
    [InlineData(nameof(InsertErrorKind.VehicleOverlap))]
    [InlineData(nameof(InsertErrorKind.InsertDeadlock))]
    public void MapAfterRelookup__StoredWithTheSameFingerprint__Replayed(string kind)
    {
        var stored = Stored([1, 2, 3]);

        var result = Map(kind, stored);

        Assert.Equal(new BookingTransactionResult.Replayed(stored.Appointment, LockWait), result);
    }

    [Theory]
    // T4-20
    [InlineData(nameof(InsertErrorKind.IdempotencyKeyUnique))]
    [InlineData(nameof(InsertErrorKind.VehicleOverlap))]
    [InlineData(nameof(InsertErrorKind.InsertDeadlock))]
    public void MapAfterRelookup__StoredWithADifferentFingerprint__KeyReused(string kind)
    {
        var result = Map(kind, Stored([1, 2, 4]));

        Assert.Equal(new BookingTransactionResult.KeyReused(LockWait), result);
    }

    [Fact]
    // T4-20. No request can reach this: a unique violation means the key is committed and visible.
    public void MapAfterRelookup__UniqueKeyViolationButNotStored__NullForUnexpected()
    {
        Assert.Null(Map(nameof(InsertErrorKind.IdempotencyKeyUnique), stored: null));
    }

    [Theory]
    // T4-20, and ADR 0011 rule 2 for a deadlock on the insert.
    [InlineData(nameof(InsertErrorKind.VehicleOverlap))]
    [InlineData(nameof(InsertErrorKind.InsertDeadlock))]
    public void MapAfterRelookup__VehicleConflictAndNotStored__VehicleAlreadyBooked(string kind)
    {
        var result = Map(kind, stored: null);

        var unavailable = Assert.IsType<BookingTransactionResult.Unavailable>(result);
        Assert.Equal([AvailabilityReason.VehicleAlreadyBooked], unavailable.Reasons);
        Assert.Equal(LockWait, unavailable.LockWait);
    }

    [Theory]
    // Only the two kinds above are looked up again. Any other would turn a bug into a replay.
    [InlineData(nameof(InsertErrorKind.BayOrTechnicianOverlap))]
    [InlineData(nameof(InsertErrorKind.LockTimeout))]
    [InlineData(nameof(InsertErrorKind.OtherConstraint))]
    [InlineData(nameof(InsertErrorKind.Unexpected))]
    public void MapAfterRelookup__KindThatIsNeverLookedUp__Throws(string kind)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Map(kind, Stored([1, 2, 3])));
    }

    private static BookingTransactionResult? Map(string kind, StoredBooking? stored) =>
        InsertErrorMapper.MapAfterRelookup(Enum.Parse<InsertErrorKind>(kind), stored, RequestFingerprint, LockWait);

    private static StoredBooking Stored(byte[] fingerprint) => new(
        new AppointmentView(
            Guid.NewGuid(),
            "Confirmed",
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            new ServiceTypeRef(Guid.NewGuid(), "OIL_CHANGE", "Oil Change"),
            new ResourceRef(Guid.NewGuid(), "B1"),
            new ResourceRef(Guid.NewGuid(), "T1"),
            new DateTime(2027, 1, 11, 9, 0, 0, DateTimeKind.Utc),
            new DateTime(2027, 1, 11, 10, 0, 0, DateTimeKind.Utc)),
        fingerprint);
}
