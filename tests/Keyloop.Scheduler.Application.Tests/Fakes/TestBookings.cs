using System.Globalization;
using Keyloop.Scheduler.Domain;
using Keyloop.Scheduler.TestSupport;

namespace Keyloop.Scheduler.Application.Tests.Fakes;

internal static class TestBookings
{
    // Not a seed value: it only has to look like a normalised key.
    public const string Key = "8e03978e-40d5-43e8-bc93-6894a57f9324";

    // The shared clock baseline (plan README): a Monday in GMT, so London local time equals UTC.
    public static readonly DateTimeOffset Now = At("2027-01-11T06:00:00Z");

    public static readonly TimeSpan LockWait = TimeSpan.FromMilliseconds(12);

    public static readonly ServiceTypeFacts OilChange = new(SeedIds.OilChange, "OIL_CHANGE", "Oil Change", 60);

    public static readonly DealershipFacts D1 = new(SeedIds.D1, "Europe/London");

    public static readonly BookingReferenceData ValidReferenceData = new(
        CustomerExists: true,
        VehicleExists: true,
        VehicleOwnedByCustomer: true,
        ServiceType: OilChange,
        Dealership: D1);

    public static readonly BookingResources Resources = new(
        Bays: [new Resource(SeedIds.D1_B1, "B1"), new Resource(SeedIds.D1_B2, "B2")],
        QualifiedTechnicians: [new Resource(SeedIds.D1_T1, "T1"), new Resource(SeedIds.D1_T3, "T3")]);

    public static DateTimeOffset At(string rfc3339) => DateTimeOffset.Parse(rfc3339, CultureInfo.InvariantCulture);

    public static CreateAppointmentCommand Command(string startAt = "2027-01-11T09:00:00Z") =>
        new(Key, SeedIds.C1, SeedIds.V1, SeedIds.OilChange, SeedIds.D1, At(startAt));

    public static AppointmentView ViewFor(BookingTransactionRequest request) => new(
        request.NewAppointmentId,
        "Confirmed",
        request.Command.CustomerId,
        request.Command.VehicleId,
        request.Command.DealershipId,
        new ServiceTypeRef(request.ServiceType.Id, request.ServiceType.Code, request.ServiceType.Name),
        new ResourceRef(SeedIds.D1_B1, "B1"),
        new ResourceRef(SeedIds.D1_T1, "T1"),
        request.Interval.StartUtc,
        request.Interval.EndUtc);

    // An appointment already committed for the command: what a key lookup would return.
    public static StoredBooking StoredFor(CreateAppointmentCommand command)
    {
        var interval = ServiceInterval.From(command.StartAt, OilChange.DurationMinutes);
        var fingerprint = RequestFingerprint.Compute(
            command.CustomerId, command.VehicleId, command.ServiceTypeId, command.DealershipId, command.StartAt);
        var request = new BookingTransactionRequest(
            command, OilChange, interval, fingerprint, Resources, Guid.CreateVersion7());

        return new StoredBooking(ViewFor(request), fingerprint);
    }
}
