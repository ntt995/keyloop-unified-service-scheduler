namespace Keyloop.Scheduler.Api.Problems;

/// <summary>The one problem schema of the contract (§5.1, ADR 0008 rule 4).</summary>
internal sealed record KeyloopProblem(
    string Type,
    string Title,
    int Status,
    string Detail,
    string Code,
    IReadOnlyList<FieldError> Errors,
    string TraceId);
