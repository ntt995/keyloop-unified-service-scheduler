namespace Keyloop.Scheduler.TestSupport;

/// <summary>
/// A database of its own on the fixture's server, created, migrated and granted like the shared one.
/// Disposing it drops the database. Tests that change the schema, a constraint or a role setting use
/// one of these and never touch the shared database (ADR 0009 decision 3).
/// </summary>
public sealed record IsolatedDatabase(string Name, string OwnerConnectionString, string AppConnectionString)
    : IAsyncDisposable
{
    private readonly Func<Task>? _drop;
    private int _disposed;

    internal IsolatedDatabase(string name, string ownerConnectionString, string appConnectionString, Func<Task> drop)
        : this(name, ownerConnectionString, appConnectionString) => _drop = drop;

    public async ValueTask DisposeAsync()
    {
        if (_drop is not null && Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            await _drop();
        }
    }
}
