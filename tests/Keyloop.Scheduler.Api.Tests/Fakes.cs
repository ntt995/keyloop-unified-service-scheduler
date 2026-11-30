using Keyloop.Scheduler.Application;
using Keyloop.Scheduler.Domain;

namespace Keyloop.Scheduler.Api.Tests;

/// <summary>Reference data whose <c>LoadAsync</c> does what the test says. The start-up check passes.</summary>
internal sealed class ScriptedReferenceData(Func<CancellationToken, Task<BookingReferenceData>> load)
    : IReferenceDataReader
{
    public Task<BookingReferenceData> LoadAsync(CreateAppointmentCommand command, CancellationToken ct) => load(ct);

    public Task<OpeningHours?> GetOpeningHoursAsync(Guid dealershipId, int isoDayOfWeek, CancellationToken ct) =>
        throw new NotSupportedException();

    public Task<BookingResources> LoadResourcesAsync(Guid dealershipId, Guid serviceTypeId, CancellationToken ct) =>
        throw new NotSupportedException();

    public Task<IReadOnlyList<DealershipFacts>> ListDealershipTimeZonesAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<DealershipFacts>>([]);
}

internal sealed class ScriptedTransaction(Func<Task<BookingTransactionResult>> execute) : IBookingTransaction
{
    public Task<BookingTransactionResult> ExecuteAsync(BookingTransactionRequest request) => execute();
}
