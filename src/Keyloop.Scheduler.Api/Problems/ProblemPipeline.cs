namespace Keyloop.Scheduler.Api.Problems;

internal static class ProblemPipeline
{
    private const string UnsupportedMediaTypeDetail = "Send the request body as application/json.";

    public static IServiceCollection AddKeyloopProblems(this IServiceCollection services) =>
        // For any Problem Details the framework writes by itself.
        services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
            context.ProblemDetails.Extensions["traceId"] = ProblemWriter.TraceId(context.HttpContext));

    // First in the pipeline, so that they see every failure and every bare error status.
    public static IApplicationBuilder UseKeyloopProblems(this IApplicationBuilder app)
    {
        app.UseExceptionHandler(new ExceptionHandlerOptions
        {
            ExceptionHandler = UnhandledExceptionHandler.HandleAsync,
            // The handler logs the exception itself: once, and behind the telemetry guard. The
            // middleware's own log would be a second one, with no guard (code-layout §4).
            SuppressDiagnosticsCallback = _ => true,
        });
        app.UseStatusCodePages(context => WriteStatusAsync(context.HttpContext));
        return app;
    }

    // Reached only by an error status with no body: routing's 404, 405 and 415. The 415 is in the
    // contract, so it gets the contract's shape, like the endpoint's own check.
    private static Task WriteStatusAsync(HttpContext ctx) =>
        ctx.Response.StatusCode == StatusCodes.Status415UnsupportedMediaType
            ? UnsupportedMediaType(ctx).ExecuteAsync(ctx)
            : ProblemWriter.FrameworkProblem(ctx, ctx.Response.StatusCode).ExecuteAsync(ctx);

    public static IResult UnsupportedMediaType(HttpContext ctx) =>
        ProblemWriter.Problem(ctx, ProblemCodes.UnsupportedMediaType, [], UnsupportedMediaTypeDetail);
}
