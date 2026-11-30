using Keyloop.Scheduler.Domain;

namespace Keyloop.Scheduler.Application;

/// <summary>A dealership's bays and the technicians qualified for one service type (statement 3).</summary>
public sealed record BookingResources(
    IReadOnlyList<Resource> Bays,
    IReadOnlyList<Resource> QualifiedTechnicians);
