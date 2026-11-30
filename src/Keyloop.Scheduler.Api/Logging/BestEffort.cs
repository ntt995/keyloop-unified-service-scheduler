namespace Keyloop.Scheduler.Api.Logging;

// Telemetry never changes what the caller gets (code-layout §4). The Api uses this for its two
// telemetry calls: the exception log and the ValidationFailed outcome.
internal static class BestEffort
{
    public static void Run(string what, Action telemetry)
    {
        try
        {
            telemetry();
        }
        catch (Exception telemetryFailure)
        {
            try
            {
                // Standard error doesn't depend on the logging pipeline, which may be what failed.
                Console.Error.WriteLine($"{what} may not have been recorded: {telemetryFailure}");
            }
            catch (Exception)
            {
                // Silent, an exception to AGENTS.md §6 (code-layout §4): the telemetry and the
                // fallback have both failed, and throwing would change the response.
            }
        }
    }
}
