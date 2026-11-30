using Dapper;
using Keyloop.Scheduler.Application;
using Keyloop.Scheduler.Domain;
using Npgsql;

namespace Keyloop.Scheduler.Persistence;

internal sealed class ReferenceDataReader(NpgsqlDataSource dataSource) : IReferenceDataReader
{
    public async Task<BookingReferenceData> LoadAsync(CreateAppointmentCommand command, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        var links = await connection.QuerySingleAsync<ReferenceLinks>(new CommandDefinition(
            Sql.ReferenceLinks, new { command.CustomerId, command.VehicleId }, cancellationToken: ct));
        var serviceType = await connection.QuerySingleOrDefaultAsync<ServiceTypeFacts>(new CommandDefinition(
            Sql.ServiceTypeById, new { command.ServiceTypeId }, cancellationToken: ct));
        var dealership = await connection.QuerySingleOrDefaultAsync<DealershipFacts>(new CommandDefinition(
            Sql.DealershipById, new { command.DealershipId }, cancellationToken: ct));

        return new BookingReferenceData(
            links.CustomerExists, links.VehicleExists, links.VehicleOwnedByCustomer, serviceType, dealership);
    }

    public async Task<OpeningHours?> GetOpeningHoursAsync(Guid dealershipId, int isoDayOfWeek, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        return await connection.QuerySingleOrDefaultAsync<OpeningHours>(new CommandDefinition(
            Sql.OpeningHoursForDay,
            new { DealershipId = dealershipId, IsoDayOfWeek = isoDayOfWeek },
            cancellationToken: ct));
    }

    public async Task<BookingResources> LoadResourcesAsync(Guid dealershipId, Guid serviceTypeId, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);

        var bays = await connection.QueryAsync<Resource>(new CommandDefinition(
            Sql.Bays, new { DealershipId = dealershipId }, cancellationToken: ct));
        var technicians = await connection.QueryAsync<Resource>(new CommandDefinition(
            Sql.QualifiedTechnicians,
            new { DealershipId = dealershipId, ServiceTypeId = serviceTypeId },
            cancellationToken: ct));

        // No ORDER BY: Allocation.Pick sorts, so the result doesn't depend on database collation.
        return new BookingResources(bays.AsList(), technicians.AsList());
    }

    public async Task<IReadOnlyList<DealershipFacts>> ListDealershipTimeZonesAsync(CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        var dealerships = await connection.QueryAsync<DealershipFacts>(new CommandDefinition(
            Sql.DealershipTimeZones, cancellationToken: ct));
        return dealerships.AsList();
    }

    private sealed record ReferenceLinks(bool CustomerExists, bool VehicleExists, bool VehicleOwnedByCustomer);
}
