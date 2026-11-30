namespace Keyloop.Scheduler.Persistence;

/// <summary>
/// The <c>Persistence</c> configuration section. The defaults are the data-model §10.2 values. The
/// lock timeout has none: it is required (ADR 0007 rule 2a).
/// </summary>
public sealed record PersistenceOptions
{
    public string ConnectionString { get; init; } = string.Empty;

    public int LockTimeoutMs { get; init; }

    public int CommandTimeoutSeconds { get; init; } = 10;

    public int MaxPoolSize { get; init; } = 80;

    public int ConnectTimeoutSeconds { get; init; } = 5;

    // The compiler's version would print the connection string, password included.
    public override string ToString() => nameof(PersistenceOptions);

    /// <summary>What is wrong with these options, or nothing. No message repeats the connection string.</summary>
    internal IReadOnlyList<string> FindErrors()
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(ConnectionString))
        {
            errors.Add("ConnectionString is required.");
        }

        if (LockTimeoutMs <= 0)
        {
            errors.Add("LockTimeoutMs is required and must be greater than 0.");
        }
        else if (LockTimeoutMs >= CommandTimeoutSeconds * 1000L)
        {
            // Otherwise the command timeout would fire first, and the caller would not get "busy".
            errors.Add("LockTimeoutMs must be less than CommandTimeoutSeconds x 1000.");
        }

        if (MaxPoolSize <= 0)
        {
            errors.Add("MaxPoolSize must be greater than 0.");
        }

        // Npgsql itself accepts 0.
        if (ConnectTimeoutSeconds <= 0)
        {
            errors.Add("ConnectTimeoutSeconds must be greater than 0.");
        }

        return errors;
    }
}
