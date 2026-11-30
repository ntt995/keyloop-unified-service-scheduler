using System.Text.Json.Serialization;

namespace Keyloop.Scheduler.Api.Problems;

/// <summary>The one problem schema of the contract (§5.1, ADR 0008 rule 4).</summary>
internal sealed record KeyloopProblem(
    string Type,
    string Title,
    // Strict, so the OpenAPI schema says "integer". The web defaults would also allow a string,
    // which is only about reading, and this is only written.
    [property: JsonNumberHandling(JsonNumberHandling.Strict)] int Status,
    string Detail,
    string Code,
    IReadOnlyList<FieldError> Errors,
    string TraceId);
