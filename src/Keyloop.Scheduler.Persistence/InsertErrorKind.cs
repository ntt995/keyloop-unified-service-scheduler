namespace Keyloop.Scheduler.Persistence;

/// <summary>What a database error inside the booking transaction means (data-model §6).</summary>
internal enum InsertErrorKind
{
    IdempotencyKeyUnique,
    VehicleOverlap,
    InsertDeadlock,
    BayOrTechnicianOverlap,
    LockTimeout,
    OtherConstraint,
    Unexpected,
}
