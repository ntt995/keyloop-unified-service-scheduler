using System.Diagnostics;

namespace Keyloop.Scheduler.Api.Problems;

// The only place an error body is built, so none can carry internals (NFR-6). Both results write
// the problem whatever the request's Accept header says: an error is always a Problem Details.
internal static class ProblemWriter
{
    private const string ContentType = "application/problem+json";

    public static IResult Problem(HttpContext ctx, string code, IReadOnlyList<FieldError> errors, string detail)
    {
        var spec = ProblemCatalogue.For(code);
        return Results.Json(
            new KeyloopProblem(spec.Type, spec.Title, spec.Status, detail, code, errors, TraceId(ctx)),
            contentType: ContentType,
            statusCode: spec.Status);
    }

    /// <summary>A status the framework produced, such as 404. It isn't in the contract and has no code (§1).</summary>
    public static IResult FrameworkProblem(HttpContext ctx, int status) => Results.Problem(
        statusCode: status,
        extensions: new Dictionary<string, object?> { ["traceId"] = TraceId(ctx) });

    // The request's W3C trace context, the same one its log entries carry (contract §7).
    public static string TraceId(HttpContext ctx) => Activity.Current?.Id ?? ctx.TraceIdentifier;
}
