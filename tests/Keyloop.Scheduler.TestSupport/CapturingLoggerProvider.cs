using System.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Keyloop.Scheduler.TestSupport;

/// <summary>
/// One log call, with the structured state that NFR-7 assertions read. <c>Category</c> is the name
/// the logger was created with, so a test can assert on, say, a Persistence entry (code-layout section 4).
/// </summary>
public sealed record CapturedLog(
    LogLevel Level,
    EventId EventId,
    string Message,
    IReadOnlyDictionary<string, object?> State,
    string? TraceId,
    string Category,
    Exception? Exception);

/// <summary>
/// An <see cref="ILoggerProvider"/> that keeps every entry in memory (ADR 0009 decision 5). The
/// trace ID is the one of <see cref="Activity.Current"/> when the entry was written.
/// </summary>
public sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly object _gate = new();
    private readonly List<CapturedLog> _entries = [];

    /// <summary>A snapshot: entries written later don't appear in a list already returned.</summary>
    public IReadOnlyList<CapturedLog> Entries
    {
        get
        {
            lock (_gate)
            {
                return [.. _entries];
            }
        }
    }

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(this, categoryName);

    public void Dispose()
    {
    }

    private void Add(CapturedLog entry)
    {
        lock (_gate)
        {
            _entries.Add(entry);
        }
    }

    private sealed class CapturingLogger(CapturingLoggerProvider owner, string category) : ILogger
    {
        // Scopes are not captured: the trace ID comes from Activity.Current.
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);

            var properties = new Dictionary<string, object?>();
            if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
            {
                foreach (var (key, value) in pairs)
                {
                    properties[key] = value;
                }
            }

            owner.Add(new CapturedLog(
                logLevel,
                eventId,
                formatter(state, exception),
                properties,
                Activity.Current?.TraceId.ToString(),
                category,
                exception));
        }
    }
}
