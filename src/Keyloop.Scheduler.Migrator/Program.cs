using Keyloop.Scheduler.Migrator;

// The one place that reads the environment (code-layout section 6). Compose passes the owner's
// connection string; the API container never gets it.
var ownerConnectionString = Environment.GetEnvironmentVariable("SCHEDULER_OWNER_CONNECTION");
if (string.IsNullOrWhiteSpace(ownerConnectionString))
{
    Console.Error.WriteLine("SCHEDULER_OWNER_CONNECTION is not set.");
    return 2;
}

return MigrationRunner.Run(ownerConnectionString, Console.Out);
