using Keyloop.Scheduler.Api.Logging;
using Microsoft.AspNetCore.Diagnostics;

namespace Keyloop.Scheduler.Api.Problems;

internal static partial class UnhandledExceptionHandler
{
    private const string Detail =
        "The request could not be completed. Quote the traceId when reporting this.";

    public static Task HandleAsync(HttpContext ctx)
    {
        var failure = ctx.Features.Get<IExceptionHandlerFeature>()!.Error;

        // The framework's own refusals, such as a body over the size limit (413), keep their status.
        if (failure is BadHttpRequestException refused)
        {
            return ProblemWriter.FrameworkProblem(ctx, refused.StatusCode).ExecuteAsync(ctx);
        }

        var traceId = ProblemWriter.TraceId(ctx);
        BestEffort.Run(
            $"The {failure.GetType().Name} of request {traceId}",
            () => LogUnhandled(
                ctx.RequestServices.GetRequiredService<ILoggerFactory>()
                    .CreateLogger(typeof(UnhandledExceptionHandler).FullName!),
                failure));

        return InternalError(ctx).ExecuteAsync(ctx);
    }

    public static IResult InternalError(HttpContext ctx) =>
        ProblemWriter.Problem(ctx, ProblemCodes.InternalError, [], Detail);

    // The trace ID isn't a property: the logging scope carries it, as on every entry of the request.
    [LoggerMessage(
        EventId = 1001,
        EventName = "UnhandledException",
        Level = LogLevel.Error,
        Message = "The request failed with an unhandled exception.")]
    private static partial void LogUnhandled(ILogger logger, Exception failure);
}
