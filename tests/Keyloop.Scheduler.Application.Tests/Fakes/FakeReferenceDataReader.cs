using Keyloop.Scheduler.Domain;

namespace Keyloop.Scheduler.Application.Tests.Fakes;

internal sealed class FakeReferenceDataReader(List<string> calls) : IReferenceDataReader
{
    public BookingReferenceData ReferenceData { get; set; } = TestBookings.ValidReferenceData;

    public BookingResources Resources { get; set; } = TestBookings.Resources;

    public Exception? LoadFailure { get; set; }

    public Exception? OpeningHoursFailure { get; set; }

    public Exception? ResourcesFailure { get; set; }

    public int LoadCalls { get; private set; }

    public List<(Guid DealershipId, int IsoDayOfWeek)> OpeningHoursCalls { get; } = [];

    public List<(Guid DealershipId, Guid ServiceTypeId)> ResourcesCalls { get; } = [];

    public Task<BookingReferenceData> LoadAsync(CreateAppointmentCommand command, CancellationToken ct)
    {
        calls.Add("Load");
        LoadCalls++;

        return LoadFailure is null
            ? Task.FromResult(ReferenceData)
            : Task.FromException<BookingReferenceData>(LoadFailure);
    }

    // The seed pattern: Monday to Saturday 08:00–18:00, closed on Sunday (data-model §8).
    public Task<OpeningHours?> GetOpeningHoursAsync(Guid dealershipId, int isoDayOfWeek, CancellationToken ct)
    {
        calls.Add("GetOpeningHours");
        OpeningHoursCalls.Add((dealershipId, isoDayOfWeek));

        if (OpeningHoursFailure is not null)
        {
            return Task.FromException<OpeningHours?>(OpeningHoursFailure);
        }

        return Task.FromResult(isoDayOfWeek == 7
            ? null
            : new OpeningHours(isoDayOfWeek, new TimeOnly(8, 0), new TimeOnly(18, 0)));
    }

    public Task<BookingResources> LoadResourcesAsync(Guid dealershipId, Guid serviceTypeId, CancellationToken ct)
    {
        calls.Add("LoadResources");
        ResourcesCalls.Add((dealershipId, serviceTypeId));

        return ResourcesFailure is null
            ? Task.FromResult(Resources)
            : Task.FromException<BookingResources>(ResourcesFailure);
    }

    public Task<IReadOnlyList<DealershipFacts>> ListDealershipTimeZonesAsync(CancellationToken ct) =>
        throw new NotSupportedException("The booking path doesn't list time zones.");
}
