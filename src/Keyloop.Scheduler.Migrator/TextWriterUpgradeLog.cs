using System.Globalization;
using DbUp.Engine.Output;

namespace Keyloop.Scheduler.Migrator;

// DbUp ships console, trace and Microsoft.Extensions.Logging loggers but none for a TextWriter.
// MigrationRunner takes a TextWriter so the process and the test fixture can send the output
// to different places.
internal sealed class TextWriterUpgradeLog(TextWriter writer) : IUpgradeLog
{
    public void LogTrace(string format, params object[] args) => Write("TRACE", format, args);

    public void LogDebug(string format, params object[] args) => Write("DEBUG", format, args);

    public void LogInformation(string format, params object[] args) => Write("INFO", format, args);

    public void LogWarning(string format, params object[] args) => Write("WARN", format, args);

    public void LogError(string format, params object[] args) => Write("ERROR", format, args);

    public void LogError(Exception ex, string format, params object[] args)
    {
        Write("ERROR", format, args);
        Write("ERROR", "{0}", ex.Message);
    }

    // DbUp passes script text and messages as the format string, so a message without arguments
    // is written as it is. Treating it as a format would fail on a "{" in the text.
    private void Write(string level, string format, params object[] args)
    {
        var message = args.Length == 0 ? format : string.Format(CultureInfo.InvariantCulture, format, args);
        writer.WriteLine($"{level}: {message}");
    }
}
