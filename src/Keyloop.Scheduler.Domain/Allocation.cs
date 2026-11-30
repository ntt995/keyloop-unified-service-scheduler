namespace Keyloop.Scheduler.Domain;

public static class Allocation
{
    // The overlap query returns the dealership's overlapping appointments plus the vehicle's own,
    // wherever they are. Another dealership's bay and technician IDs match nothing here.
    public static AllocationResult Pick(
        IReadOnlyList<Resource> bays,
        IReadOnlyList<Resource> qualifiedTechnicians,
        IReadOnlyList<BusyAppointment> overlapping,
        Guid vehicleId)
    {
        var bay = FirstFree(bays, overlapping.Select(busy => busy.ServiceBayId));
        var technician = FirstFree(qualifiedTechnicians, overlapping.Select(busy => busy.TechnicianId));
        var vehicleIsBusy = overlapping.Any(busy => busy.VehicleId == vehicleId);

        if (bay is not null && technician is not null && !vehicleIsBusy)
        {
            return new Allocated(bay, technician);
        }

        // FR-4: every failed constraint is reported, not only the first one.
        var reasons = new List<AvailabilityReason>();

        if (bay is null)
        {
            reasons.Add(AvailabilityReason.NoBayAvailable);
        }

        if (technician is null)
        {
            reasons.Add(AvailabilityReason.NoQualifiedTechnicianAvailable);
        }

        if (vehicleIsBusy)
        {
            reasons.Add(AvailabilityReason.VehicleAlreadyBooked);
        }

        return new NotAvailable(reasons);
    }

    // data-model §10.4: lowest code, compared ordinally so no culture or collation changes the pick.
    private static Resource? FirstFree(IReadOnlyList<Resource> resources, IEnumerable<Guid> busyIds)
    {
        var busy = busyIds.ToHashSet();

        return resources
            .Where(resource => !busy.Contains(resource.Id))
            .OrderBy(resource => resource.Code, StringComparer.Ordinal)
            .ThenBy(resource => resource.Id)
            .FirstOrDefault();
    }
}
