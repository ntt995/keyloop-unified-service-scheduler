using Keyloop.Scheduler.Api.Problems;
using Keyloop.Scheduler.Application;

namespace Keyloop.Scheduler.Api.Parsing;

internal abstract record ParseResult
{
    public sealed record Ok(CreateAppointmentCommand Command) : ParseResult;

    // Besides the errors, the values that did parse, for the ValidationFailed log event: only the
    // fields that failed are left empty (code-layout §5).
    public sealed record Invalid(
        IReadOnlyList<FieldError> Errors,
        string? IdempotencyKey,
        Guid? DealershipId,
        Guid? ServiceTypeId,
        DateTimeOffset? StartAt) : ParseResult;
}
