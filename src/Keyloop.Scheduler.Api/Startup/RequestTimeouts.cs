using Keyloop.Scheduler.Api.Problems;
using Microsoft.AspNetCore.Http.Timeouts;

namespace Keyloop.Scheduler.Api.Startup;

/// <summary>The request's token as it was before the timeouts: it fires only if the client goes away.</summary>
internal sealed record ClientAbortedFeature(CancellationToken Token);

internal static class RequestTimeouts
{
    public static IServiceCollection AddKeyloopRequestTimeouts(this IServiceCollection services, HttpOptions http) =>
        services.AddRequestTimeouts(options => options.DefaultPolicy = new RequestTimeoutPolicy
        {
            Timeout = TimeSpan.FromSeconds(http.RequestTimeoutSeconds),
            // Not the default 504: the database limits fire first, so this one means something
            // unplanned happened (contract §4).
            TimeoutStatusCode = StatusCodes.Status500InternalServerError,
            WriteTimeoutResponse = WriteTimeoutAsync,
        });

    // Must come before UseRequestTimeouts, which replaces RequestAborted with a token that also
    // fires on a timeout. Application needs to tell the two apart (code-layout §4).
    public static IApplicationBuilder UseClientAbortedToken(this IApplicationBuilder app) =>
        app.Use((ctx, next) =>
        {
            ctx.Features.Set(new ClientAbortedFeature(ctx.RequestAborted));
            return next(ctx);
        });

    public static CancellationToken ClientAborted(this HttpContext ctx) =>
        ctx.Features.Get<ClientAbortedFeature>()!.Token;

    private static Task WriteTimeoutAsync(HttpContext ctx)
    {
        // Here RequestAborted is still the token that has just timed out. A body written with a
        // cancelled token can arrive cut short (seen with a large one; this one is small enough to
        // survive, so no test tells the difference). Write with the client's own token.
        ctx.RequestAborted = ctx.ClientAborted();
        return UnhandledExceptionHandler.InternalError(ctx).ExecuteAsync(ctx);
    }
}
