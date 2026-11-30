using Keyloop.Scheduler.Persistence;

namespace Keyloop.Scheduler.Api.Startup;

internal static class DatabaseRegistration
{
    // Everything that needs the database or its settings is here, in one place, because T7 has to
    // skip it while the OpenAPI document is generated (ADR 0008 rule 3).
    public static void AddDatabase(this WebApplicationBuilder builder, HttpOptions http)
    {
        var persistence = builder.Configuration.GetSection("Persistence").Get<PersistenceOptions>()
            ?? new PersistenceOptions();

        // Now, not with ValidateOnStart: AddPersistence checks its own settings as it registers,
        // so a later check would never be reached.
        StartupValidation.ValidateTimeouts(persistence, http);

        builder.Services.AddPersistence(persistence);
        builder.Services.AddHostedService<TimeZoneStartupCheck>();
    }
}
