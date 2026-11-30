namespace Keyloop.Scheduler.Api.Startup;

/// <summary>The <c>Http</c> configuration section. The default is the data-model §10.2 value.</summary>
internal sealed record HttpOptions
{
    public int RequestTimeoutSeconds { get; init; } = 15;
}
