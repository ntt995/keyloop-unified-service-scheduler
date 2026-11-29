using Keyloop.Scheduler.Migrator;
using Keyloop.Scheduler.TestSupport;
using Npgsql;
using Xunit;

namespace Keyloop.Scheduler.Persistence.Tests.Schema;

[Trait("Category", "Integration")]
public class MigrationTests(PostgresFixture fixture)
{
    private static readonly string[] ExpectedScripts =
    [
        "0001_schema.sql",
        "0002_grants.sql",
        "0003_seed_reference_data.sql",
    ];

    private const string JournalSql = "SELECT scriptname FROM scheduler.schemaversions ORDER BY schemaversionsid";

    [Fact(DisplayName = "T2-01 Migrate__EmptyDatabase__JournalListsThreeScripts")]
    public async Task Migrate__EmptyDatabase__JournalListsThreeScripts()
    {
        var applied = await Db.QueryAsync(fixture.OwnerConnectionString, JournalSql, reader => reader.GetString(0));

        Assert.Equal(ExpectedScripts, applied);
    }

    [Fact(DisplayName = "T2-02 Run__AlreadyMigrated__AppliesNothingAndReturnsZero")]
    public async Task Run__AlreadyMigrated__AppliesNothingAndReturnsZero()
    {
        using var log = new StringWriter();

        var exitCode = MigrationRunner.Run(fixture.OwnerConnectionString, log);

        Assert.Equal(0, exitCode);
        Assert.Contains("No new scripts need to be executed", log.ToString());
        var applied = await Db.QueryAsync(fixture.OwnerConnectionString, JournalSql, reader => reader.GetString(0));
        Assert.Equal(ExpectedScripts, applied);
    }

    [Fact(DisplayName = "T2-03 Run__UnreachableHost__ReturnsNonZeroWithoutThrowing")]
    public void Run__UnreachableHost__ReturnsNonZeroWithoutThrowing()
    {
        // Port 1 on the loopback address refuses at once, so the test doesn't wait for a timeout.
        // The password is generated and must stay out of the log.
        var password = Guid.NewGuid().ToString("N");
        var connectionString = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1",
            Port = 1,
            Database = "scheduler",
            Username = "scheduler_owner",
            Password = password,
            Timeout = 2,
        }.ConnectionString;
        using var log = new StringWriter();

        var exitCode = MigrationRunner.Run(connectionString, log);

        Assert.NotEqual(0, exitCode);
        Assert.Contains("ERROR", log.ToString());
        Assert.DoesNotContain(password, log.ToString());
    }

    [Fact(DisplayName = "ADR 0007 Part 2 Run__ScriptFailsPartway__NothingOfThatScriptRemains")]
    public async Task Run__ScriptFailsPartway__NothingOfThatScriptRemains()
    {
        await using var isolated = await fixture.CreateIsolatedDatabaseAsync();
        var owner = isolated.OwnerConnectionString;

        // Back to an empty schema, with a table in the way of the last CREATE TABLE in 0001. The
        // statements before it succeed, so only a transaction round the whole script undoes them.
        Assert.Null(await Db.SqlStateOfAsync(
            owner,
            "DROP SCHEMA scheduler CASCADE; CREATE SCHEMA scheduler; CREATE TABLE scheduler.appointment (id integer)"));
        using var log = new StringWriter();

        var exitCode = MigrationRunner.Run(owner, log);

        Assert.NotEqual(0, exitCode);
        // 42P07, duplicate table: it failed where intended. A failure to connect would also leave
        // no dealership table, and would prove nothing.
        Assert.Contains("42P07", log.ToString());
        Assert.True(
            await Db.ScalarAsync<bool>(owner, "SELECT to_regclass('scheduler.dealership') IS NULL"),
            "0001 failed, but a table it had already created is still there.");

        // Nothing is left half done, so once the cause is gone a plain re-run succeeds.
        Assert.Null(await Db.SqlStateOfAsync(owner, "DROP TABLE scheduler.appointment"));
        Assert.Equal(0, MigrationRunner.Run(owner, TextWriter.Null));
    }

    [Fact(DisplayName = "Fixture CreateIsolatedDatabase__NewDatabase__MigratedGrantedAndDroppedOnDispose")]
    public async Task CreateIsolatedDatabase__NewDatabase__MigratedGrantedAndDroppedOnDispose()
    {
        var isolated = await fixture.CreateIsolatedDatabaseAsync();
        var name = isolated.Name;
        try
        {
            Assert.NotEqual("scheduler", name);
            var applied = await Db.QueryAsync(isolated.OwnerConnectionString, JournalSql, reader => reader.GetString(0));
            Assert.Equal(ExpectedScripts, applied);

            // The database-level part of the init script ran for it: the app role can read
            // reference data, and has no temporary-table right.
            var dealerships = await Db.ScalarAsync<long>(isolated.AppConnectionString, "SELECT count(*) FROM dealership");
            Assert.Equal(2, dealerships);
            Assert.Equal("42501", await Db.SqlStateOfAsync(isolated.AppConnectionString, "CREATE TEMPORARY TABLE scratch (id int)"));
        }
        finally
        {
            await isolated.DisposeAsync();
        }

        var remaining = await Db.ScalarAsync<long>(
            fixture.OwnerConnectionString, "SELECT count(*) FROM pg_database WHERE datname = @name", ("name", name));
        Assert.Equal(0, remaining);
    }
}
