using System.Text.Json.Serialization;

namespace Keyloop.Scheduler.Api.Problems;

/// <summary>One <c>errors[]</c> entry (contract §5.1). <c>field</c> is left out when there is none.</summary>
internal sealed record FieldError(
    string Code,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Field);
