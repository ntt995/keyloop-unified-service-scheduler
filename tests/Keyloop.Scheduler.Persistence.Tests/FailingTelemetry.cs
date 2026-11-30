using System.Text;
using Microsoft.Extensions.Logging;

namespace Keyloop.Scheduler.Persistence.Tests;

/// <summary>A logging provider that is broken: every write throws.</summary>
internal sealed class ThrowingLoggerProvider : ILoggerProvider, ILogger
{
    public const string Failure = "scripted logging failure";

    private int _writes;

    /// <summary>How many writes were attempted, so a test can show one was.</summary>
    public int Writes => Volatile.Read(ref _writes);

    public ILogger CreateLogger(string categoryName) => this;

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        Interlocked.Increment(ref _writes);
        throw new IOException(Failure);
    }

    public void Dispose()
    {
    }
}

/// <summary>
/// Takes over standard error until disposed. The console is shared by the process, which is safe
/// here because this assembly runs one test at a time.
/// </summary>
internal sealed class CapturedStandardError : IDisposable
{
    private readonly TextWriter _original = Console.Error;
    private readonly StringWriter _text = new();

    public CapturedStandardError() => Console.SetError(_text);

    public string Text => _text.ToString();

    public void Dispose()
    {
        Console.SetError(_original);
        _text.Dispose();
    }
}

/// <summary>A standard error that is broken too.</summary>
internal sealed class FailingWriter : TextWriter
{
    public bool WasWrittenTo { get; private set; }

    public override Encoding Encoding => Encoding.UTF8;

    public override void WriteLine(string? value)
    {
        WasWrittenTo = true;
        throw new IOException("scripted standard error failure");
    }
}
