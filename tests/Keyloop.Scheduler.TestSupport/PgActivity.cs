using System.Diagnostics;
using Npgsql;

namespace Keyloop.Scheduler.TestSupport;

/// <summary>
/// Reads <c>pg_stat_activity</c> for the <c>scheduler_app</c> sessions of one database, so that
/// two-session tests coordinate on real blocking instead of sleeping.
/// </summary>
public static class PgActivity
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(20);

    /// <summary>Returns once a <c>scheduler_app</c> session is waiting for a lock.</summary>
    /// <exception cref="TimeoutException">None waited within <paramref name="timeout"/>.</exception>
    public static async Task WaitForBlockedAppSessionAsync(string appConnectionString, TimeSpan timeout)
    {
        await using var connection = new NpgsqlConnection(appConnectionString);
        await connection.OpenAsync();

        var waited = Stopwatch.StartNew();
        while (await CountAppSessionsAsync(connection, "wait_event_type = 'Lock'") == 0)
        {
            if (waited.Elapsed >= timeout)
            {
                throw new TimeoutException($"No scheduler_app session waited for a lock within {timeout}.");
            }

            await Task.Delay(PollInterval);
        }
    }

    /// <summary>Counts <c>scheduler_app</c> sessions that are idle inside a transaction, aborted or not.</summary>
    public static async Task<int> CountIdleInTransactionAsync(string appConnectionString)
    {
        await using var connection = new NpgsqlConnection(appConnectionString);
        await connection.OpenAsync();
        return await CountAppSessionsAsync(connection, "state LIKE 'idle in transaction%'");
    }

    // The condition is one of the two constants above, never input.
    private static async Task<int> CountAppSessionsAsync(NpgsqlConnection connection, string condition)
    {
        await using var command = new NpgsqlCommand(
            $"""
            SELECT count(*)::int FROM pg_stat_activity
            WHERE usename = 'scheduler_app' AND datname = current_database()
              AND pid <> pg_backend_pid() AND {condition}
            """,
            connection);
        return (int)(await command.ExecuteScalarAsync())!;
    }
}
