using System.Security.Cryptography;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using Keyloop.Scheduler.Migrator;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace Keyloop.Scheduler.TestSupport;

/// <summary>
/// One throwaway <c>postgres:18</c> per test assembly (ADR 0009 decision 3). It is built the way
/// production is: the real <c>deploy/postgres/01-roles.sh</c> creates the roles, and the real
/// embedded migration scripts run as <c>scheduler_owner</c>. Register it with
/// <c>[assembly: AssemblyFixture(typeof(PostgresFixture))]</c>.
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private const string Image = "postgres:18";
    private const string DatabaseName = "scheduler";
    private const string SuperuserName = "postgres";
    private const string OwnerRole = "scheduler_owner";
    private const string AppRole = "scheduler_app";
    private const string InitScriptName = "01-roles.sh";
    private const string InitScriptDirectory = "/docker-entrypoint-initdb.d/";

    // The passwords are generated per fixture, so no password literal exists in the repo.
    private readonly string _superuserPassword = NewPassword();
    private readonly string _ownerPassword = NewPassword();
    private readonly string _appPassword = NewPassword();

    private PostgreSqlContainer? _container;
    private DockerUnavailableException? _dockerUnavailable;
    private string? _ownerConnectionString;
    private string? _appConnectionString;

    /// <summary>Connects as <c>scheduler_owner</c>, for arranging data and faults. Never the code under test.</summary>
    public string OwnerConnectionString => _ownerConnectionString ?? throw NotAvailable();

    /// <summary>Connects as <c>scheduler_app</c>, the role the API uses.</summary>
    public string AppConnectionString => _appConnectionString ?? throw NotAvailable();

    public async ValueTask InitializeAsync()
    {
        var initScript = FindInitScript();

        try
        {
            _container = new PostgreSqlBuilder(Image)
                .WithDatabase(DatabaseName)
                .WithUsername(SuperuserName)
                .WithPassword(_superuserPassword)
                .WithEnvironment("SCHEDULER_OWNER_PASSWORD", _ownerPassword)
                .WithEnvironment("SCHEDULER_APP_PASSWORD", _appPassword)
                .WithResourceMapping(FilePath.Of(initScript.FullName), DirectoryPath.Of(InitScriptDirectory), fileMode: ExecutableByAll)
                .Build();

            await _container.StartAsync();
        }
        catch (DockerUnavailableException ex)
        {
            // Not thrown here. xUnit creates an assembly fixture even when the test filter selects
            // no test that uses it, so throwing would fail this assembly's unit tests too, and
            // they must run without Docker. The first test that asks for the database gets the error.
            _dockerUnavailable = ex;
            return;
        }

        try
        {
            var owner = ConnectionString(DatabaseName, OwnerRole, _ownerPassword);
            Migrate(owner);

            _ownerConnectionString = owner;
            _appConnectionString = ConnectionString(DatabaseName, AppRole, _appPassword);
        }
        catch
        {
            await DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_container is not null)
        {
            await _container.DisposeAsync();
            _container = null;
        }

        // Pooled connections to the container that just went away are of no use to anyone.
        NpgsqlConnection.ClearAllPools();
    }

    /// <summary>
    /// Empties <c>appointment</c>. Reference data is read-only (requirements A-10), so this is all
    /// a test needs to start from a known state.
    /// </summary>
    public async Task ResetAsync()
    {
        await using var connection = new NpgsqlConnection(OwnerConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("TRUNCATE scheduler.appointment", connection);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Creates a database on the same server and prepares it like the shared one: the database-level
    /// part of the init script, then the migrations. Dispose the result to drop it.
    /// </summary>
    public async Task<IsolatedDatabase> CreateIsolatedDatabaseAsync()
    {
        var container = Started();
        var name = $"scheduler_iso_{Guid.NewGuid():N}";

        await ExecuteAsSuperuserAsync($"CREATE DATABASE {QuoteIdentifier(name)}");
        try
        {
            // The same script as at server start. It is safe to repeat: the roles exist already, so
            // only the database-level statements take effect.
            var init = await container.ExecAsync(["env", $"POSTGRES_DB={name}", "bash", InitScriptDirectory + InitScriptName]);
            if (init.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"{InitScriptName} failed for database {name} (exit {init.ExitCode}):{Environment.NewLine}{init.Stderr}");
            }

            var owner = ConnectionString(name, OwnerRole, _ownerPassword);
            var app = ConnectionString(name, AppRole, _appPassword);
            Migrate(owner);

            return new IsolatedDatabase(name, owner, app, () => DropAsync(name, owner, app));
        }
        catch
        {
            await DropAsync(name);
            throw;
        }
    }

    private static UnixFileModes ExecutableByAll =>
        UnixFileModes.UserRead | UnixFileModes.UserWrite | UnixFileModes.UserExecute
        | UnixFileModes.GroupRead | UnixFileModes.GroupExecute
        | UnixFileModes.OtherRead | UnixFileModes.OtherExecute;

    private static string NewPassword() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    private static string QuoteIdentifier(string identifier) => new NpgsqlCommandBuilder().QuoteIdentifier(identifier);

    private static void Migrate(string ownerConnectionString)
    {
        using var log = new StringWriter();
        var exitCode = MigrationRunner.Run(ownerConnectionString, log);
        if (exitCode != 0)
        {
            throw new InvalidOperationException(
                $"MigrationRunner.Run returned {exitCode}, not 0:{Environment.NewLine}{log}");
        }
    }

    private static FileInfo FindInitScript()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (directory.GetFiles("Keyloop.Scheduler.slnx").Length == 0)
            {
                continue;
            }

            var script = new FileInfo(Path.Combine(directory.FullName, "deploy", "postgres", InitScriptName));
            return script.Exists
                ? script
                : throw new FileNotFoundException($"The repository root {directory.FullName} has no deploy/postgres/{InitScriptName}.");
        }

        throw new FileNotFoundException(
            $"Keyloop.Scheduler.slnx was not found above {AppContext.BaseDirectory}, so {InitScriptName} can't be located.");
    }

    private PostgreSqlContainer Started() => _container is not null && _dockerUnavailable is null
        ? _container
        : throw NotAvailable();

    private InvalidOperationException NotAvailable() => _dockerUnavailable is null
        ? new InvalidOperationException("PostgresFixture has not been initialised.")
        : new InvalidOperationException(
            "Integration tests need Docker, and Testcontainers could not reach it. "
            + "Start Docker, or run only the tests that need none: VERIFY_SKIP_INTEGRATION=1 scripts/verify.sh.",
            _dockerUnavailable);

    private string ConnectionString(string database, string username, string password)
    {
        var container = Started();
        return new NpgsqlConnectionStringBuilder
        {
            Host = container.Hostname,
            Port = container.GetMappedPublicPort(PostgreSqlBuilder.PostgreSqlPort),
            Database = database,
            Username = username,
            Password = password,
        }.ConnectionString;
    }

    private async Task ExecuteAsSuperuserAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionString("postgres", SuperuserName, _superuserPassword));
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private async Task DropAsync(string name, params string[] clientConnectionStrings)
    {
        foreach (var connectionString in clientConnectionStrings)
        {
            await using var connection = new NpgsqlConnection(connectionString);
            NpgsqlConnection.ClearPool(connection);
        }

        // FORCE ends the sessions a test left open, so one failing test can't block the drop.
        await ExecuteAsSuperuserAsync($"DROP DATABASE IF EXISTS {QuoteIdentifier(name)} WITH (FORCE)");
    }
}
