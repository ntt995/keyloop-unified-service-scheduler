using DbUp;

namespace Keyloop.Scheduler.Migrator;

public static class MigrationRunner
{
    private const string JournalSchema = "scheduler";
    private const string JournalTable = "schemaversions";

    /// <summary>
    /// Applies every embedded script that the journal doesn't list yet, one transaction per script
    /// (ADR 0007 Part 2). Returns 0 on success, including "nothing to do", and 1 if the upgrade
    /// failed. DbUp catches upgrade failures (an unreachable server, a bad connection string, a
    /// failing script), writes them to <paramref name="log"/> and reports them in its result, so
    /// the exit code is the only signal a caller needs.
    /// </summary>
    public static int Run(string ownerConnectionString, TextWriter log)
    {
        var upgrader = DeployChanges.To
            .PostgresqlDatabase(ownerConnectionString)
            .WithScriptsEmbeddedInAssembly(
                typeof(MigrationRunner).Assembly,
                resourceName => resourceName.EndsWith(".sql", StringComparison.Ordinal))
            .WithTransactionPerScript()
            .JournalToPostgresqlTable(JournalSchema, JournalTable)
            .LogTo(new TextWriterUpgradeLog(log))
            .Build();

        return upgrader.PerformUpgrade().Successful ? 0 : 1;
    }
}
