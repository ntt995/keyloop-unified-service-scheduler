using Keyloop.Scheduler.Domain;

namespace Keyloop.Scheduler.Application;

/// <summary>
/// Reads reference data, which doesn't change at runtime (requirements A-10), so it may be read
/// before the dealership lock (ADR 0005 rule 4).
/// </summary>
public interface IReferenceDataReader
{
    Task<BookingReferenceData> LoadAsync(CreateAppointmentCommand command, CancellationToken ct);

    /// <summary>The dealership's window for one ISO day (Monday 1), or <c>null</c> if it is closed.</summary>
    Task<OpeningHours?> GetOpeningHoursAsync(Guid dealershipId, int isoDayOfWeek, CancellationToken ct);

    Task<BookingResources> LoadResourcesAsync(Guid dealershipId, Guid serviceTypeId, CancellationToken ct);

    /// <summary>Every dealership's time zone, for the start-up check (data-model §9).</summary>
    Task<IReadOnlyList<DealershipFacts>> ListDealershipTimeZonesAsync(CancellationToken ct);
}
