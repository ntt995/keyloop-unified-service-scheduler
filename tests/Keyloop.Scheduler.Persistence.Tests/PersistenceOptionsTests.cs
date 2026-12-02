using Npgsql;
using Xunit;

namespace Keyloop.Scheduler.Persistence.Tests;

// ADR 0007 rule 2a: the lock timeout is required, and it must run out before the command timeout.
[Trait("Category", "Unit")]
public class PersistenceOptionsTests
{
    // A new value each run, so no password is written in the repository (T2-12).
    private static readonly string PasswordMarker = Guid.NewGuid().ToString("N");

    private static readonly string SecretConnectionString =
        new NpgsqlConnectionStringBuilder { Host = "db", Password = PasswordMarker }.ConnectionString;

    [Fact]
    // T4-21, and the data-model §10.2 values.
    public void Options__OnlyTheRequiredValuesSet__ValidWithTheDesignDefaults()
    {
        var options = new PersistenceOptions { ConnectionString = "Host=db", LockTimeoutMs = 3000 };

        Assert.Empty(options.FindErrors());
        Assert.Equal(10, options.CommandTimeoutSeconds);
        Assert.Equal(80, options.MaxPoolSize);
        Assert.Equal(5, options.ConnectTimeoutSeconds);
    }

    [Fact]
    // T4-21. Left out of configuration, the value stays 0.
    public void Options__LockTimeoutMissing__Error()
    {
        var options = new PersistenceOptions { ConnectionString = "Host=db" };

        AssertSingleError(options, "LockTimeoutMs");
    }

    [Theory]
    // T4-21
    [InlineData(0)]
    [InlineData(-1)]
    public void Options__LockTimeoutNotPositive__Error(int lockTimeoutMs)
    {
        AssertSingleError(Valid() with { LockTimeoutMs = lockTimeoutMs }, "LockTimeoutMs");
    }

    [Theory]
    // T4-21. A command timeout of 0 means "no limit" to Npgsql, so it is rejected by the same rule.
    [InlineData(10000, 10)]
    [InlineData(10001, 10)]
    [InlineData(3000, 3)]
    [InlineData(3000, 0)]
    public void Options__LockTimeoutNotBelowTheCommandTimeout__Error(int lockTimeoutMs, int commandTimeoutSeconds)
    {
        var options = Valid() with { LockTimeoutMs = lockTimeoutMs, CommandTimeoutSeconds = commandTimeoutSeconds };

        AssertSingleError(options, "CommandTimeoutSeconds");
    }

    [Theory]
    [InlineData(9999, 10)]
    // 3,000,000 s is 3,000,000,000 ms, which doesn't fit in an int.
    [InlineData(3000, 3_000_000)]
    public void Options__LockTimeoutBelowTheCommandTimeout__Valid(int lockTimeoutMs, int commandTimeoutSeconds)
    {
        var options = Valid() with { LockTimeoutMs = lockTimeoutMs, CommandTimeoutSeconds = commandTimeoutSeconds };

        Assert.Empty(options.FindErrors());
    }

    [Theory]
    // T4-21
    [InlineData(0)]
    [InlineData(-1)]
    public void Options__PoolSizeNotPositive__Error(int maxPoolSize)
    {
        AssertSingleError(Valid() with { MaxPoolSize = maxPoolSize }, "MaxPoolSize");
    }

    [Theory]
    // data-model §10.2: the values are checked at start-up. Npgsql itself accepts 0.
    [InlineData(0)]
    [InlineData(-1)]
    public void Options__ConnectTimeoutNotPositive__Error(int connectTimeoutSeconds)
    {
        AssertSingleError(
            Valid() with { ConnectTimeoutSeconds = connectTimeoutSeconds }, "ConnectTimeoutSeconds");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Options__NoConnectionString__Error(string connectionString)
    {
        AssertSingleError(Valid() with { ConnectionString = connectionString }, "ConnectionString");
    }

    [Fact]
    // The connection string holds a password, and this text ends up in start-up logs.
    public void Options__PrintedOrInvalid__NeverShowsTheConnectionString()
    {
        var options = new PersistenceOptions { ConnectionString = SecretConnectionString };

        Assert.DoesNotContain(PasswordMarker, options.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(PasswordMarker, string.Join(' ', options.FindErrors()), StringComparison.Ordinal);
    }

    private static PersistenceOptions Valid() => new() { ConnectionString = "Host=db", LockTimeoutMs = 3000 };

    private static void AssertSingleError(PersistenceOptions options, string mentions)
    {
        var error = Assert.Single(options.FindErrors());
        Assert.Contains(mentions, error, StringComparison.Ordinal);
    }
}
