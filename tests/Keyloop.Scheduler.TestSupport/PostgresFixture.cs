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

    private readonly string _image;
    private readonly bool _durable;

    private PostgreSqlContainer? _container;
    private Exception? _startFailure;
    private string? _ownerConnectionString;
    private string? _appConnectionString;

    public PostgresFixture()
        : this(Image)
    {
    }

    // Lets a test give an image that can't be started, to exercise the start-up failure path.
    internal PostgresFixture(string image, bool durable = false)
    {
        _image = image;
        _durable = durable;
    }

    /// <summary>
    /// A server that writes commits to disk as the Compose one does. Testcontainers starts
    /// PostgreSQL with <c>fsync</c>, <c>full_page_writes</c> and <c>synchronous_commit</c> off, for
    /// speed; this turns them back on, for a test about durability (NFR-2).
    /// </summary>
    public static PostgresFixture WithDurableSettings() => new(Image, durable: true);

    /// <summary>Connects as <c>scheduler_owner</c>, for arranging data and faults. Never the code under test.</summary>
    public string OwnerConnectionString => _ownerConnectionString ?? throw NotAvailable();

    /// <summary>Connects as <c>scheduler_app</c>, the role the API uses.</summary>
    public string AppConnectionString => _appConnectionString ?? throw NotAvailable();

    public async ValueTask InitializeAsync()
    {
        try
        {
            await StartAsync();
        }
        catch (Exception ex)
        {
            // Not thrown here. xUnit creates an assembly fixture even when the test filter selects
            // no test that uses it, so anything thrown here would fail this assembly's unit tests
            // too, and they need no database. It isn't lost: each member that needs the database
            // throws, with this as the cause.
            _startFailure = ex;
            await RemovePartialContainerAsync();
        }
    }

    public async ValueTask DisposeAsync()
    {
        // Cleared first, so a container whose disposal failed isn't disposed a second time.
        var container = _container;
        _container = null;
        if (container is not null)
        {
            await container.DisposeAsync();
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
    /// Stops the server and starts it again in the same container, which keeps its data directory.
    /// Docker may map a different host port afterwards, so read the connection strings again. Every
    /// connection to the server is lost, so use it only on a fixture of the test's own.
    /// </summary>
    public async Task RestartAsync()
    {
        var container = Started();
        string[] before = [OwnerConnectionString, AppConnectionString];
        _ownerConnectionString = null;
        _appConnectionString = null;

        await container.StopAsync();
        foreach (var connectionString in before)
        {
            // The pooled connections died with the server.
            await using var connection = new NpgsqlConnection(connectionString);
            NpgsqlConnection.ClearPool(connection);
        }

        // Testcontainers waits until the server accepts connections again.
        await container.StartAsync();
        _ownerConnectionString = ConnectionString(DatabaseName, OwnerRole, _ownerPassword);
        _appConnectionString = ConnectionString(DatabaseName, AppRole, _appPassword);
    }

    /// <summary>
    /// Lets <c>scheduler_owner</c> change a superuser-only server setting for its own session, such
    /// as <c>deadlock_timeout</c>. The owner is not a superuser (<c>01-roles.sh</c>), and the code
    /// under test never uses it, so a test can tune its second session without touching the app's.
    /// </summary>
    public Task AllowOwnerToSetAsync(string parameter) =>
        ExecuteAsSuperuserAsync($"GRANT SET ON PARAMETER {QuoteIdentifier(parameter)} TO {OwnerRole}");

    /// <summary>
    /// Everything the PostgreSQL server has logged since it started, every error it raised included.
    /// It covers every database on the server, so compare two reads to see what happened between them.
    /// </summary>
    public async Task<string> ReadServerLogAsync()
    {
        var (stdout, stderr) = await Started().GetLogsAsync();
        return stdout + stderr;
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

    private async Task StartAsync()
    {
        _container = new PostgreSqlBuilder(_image)
            .WithDatabase(DatabaseName)
            .WithUsername(SuperuserName)
            .WithPassword(_superuserPassword)
            .WithEnvironment("SCHEDULER_OWNER_PASSWORD", _ownerPassword)
            .WithEnvironment("SCHEDULER_APP_PASSWORD", _appPassword)
            .WithResourceMapping(FilePath.Of(FindInitScript().FullName), DirectoryPath.Of(InitScriptDirectory), fileMode: ExecutableByAll)
            // Appended to the module's own arguments; for a repeated -c, PostgreSQL takes the last.
            .WithCommand(_durable
                ? ["-c", "fsync=on", "-c", "full_page_writes=on", "-c", "synchronous_commit=on"]
                : [])
            .Build();

        await _container.StartAsync();

        var owner = ConnectionString(DatabaseName, OwnerRole, _ownerPassword);
        Migrate(owner);

        // Set last: a non-null connection string means the database is ready to use.
        _ownerConnectionString = owner;
        _appConnectionString = ConnectionString(DatabaseName, AppRole, _appPassword);
    }

    private async Task RemovePartialContainerAsync()
    {
        try
        {
            await DisposeAsync();
        }
        catch (Exception cleanupFailure)
        {
            // Throwing would take the unit tests down again, so both causes travel together.
            _startFailure = new AggregateException(_startFailure!, cleanupFailure);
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

    private PostgreSqlContainer Started() => _startFailure is null && _container is not null
        ? _container
        : throw NotAvailable();

    private InvalidOperationException NotAvailable() => _startFailure switch
    {
        null => new("PostgresFixture has not been initialised."),
        DockerUnavailableException => new(
            "Integration tests need Docker, and Testcontainers could not reach it. "
            + "Start Docker, or run only the unit tests: VERIFY_SKIP_INTEGRATION=1 scripts/verify.sh.",
            _startFailure),
        _ => new(
            $"PostgresFixture could not start PostgreSQL. {_startFailure.GetType().Name}: {_startFailure.Message}",
            _startFailure),
    };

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
