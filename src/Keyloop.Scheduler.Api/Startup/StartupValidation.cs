using Keyloop.Scheduler.Application;
using Keyloop.Scheduler.Persistence;
using Microsoft.Extensions.Options;

namespace Keyloop.Scheduler.Api.Startup;

internal static class StartupValidation
{
    /// <summary>
    /// Lock timeout &lt; command timeout &lt; request timeout (ADR 0007 rule 2a), so that the database
    /// limits fire first and a busy lock is answered as "busy".
    /// </summary>
    /// <exception cref="OptionsValidationException">A limit is missing or out of order.</exception>
    public static void ValidateTimeouts(PersistenceOptions p, HttpOptions h)
    {
        var failures = new List<string>();
        if (p.LockTimeoutMs <= 0)
        {
            failures.Add("Persistence:LockTimeoutMs is required and must be greater than 0.");
        }
        else if (p.LockTimeoutMs >= p.CommandTimeoutSeconds * 1000L)
        {
            failures.Add("Persistence:LockTimeoutMs must be less than Persistence:CommandTimeoutSeconds x 1000.");
        }

        if (p.CommandTimeoutSeconds >= h.RequestTimeoutSeconds)
        {
            failures.Add("Persistence:CommandTimeoutSeconds must be less than Http:RequestTimeoutSeconds.");
        }

        if (failures.Count > 0)
        {
            throw new OptionsValidationException("Timeouts", typeof(HttpOptions), failures);
        }
    }

    /// <summary>Every dealership's time zone must resolve on this system (data-model §9).</summary>
    /// <exception cref="InvalidOperationException">One doesn't; the message names the dealership.</exception>
    public static async Task ValidateTimeZonesAsync(IReferenceDataReader reader, CancellationToken ct)
    {
        foreach (var dealership in await reader.ListDealershipTimeZonesAsync(ct))
        {
            if (!TimeZoneInfo.TryFindSystemTimeZoneById(dealership.TimeZoneId, out _))
            {
                throw new InvalidOperationException(
                    $"Dealership {dealership.Id} has the time zone '{dealership.TimeZoneId}', which this system doesn't know.");
            }
        }
    }
}
