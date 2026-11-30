using System.Reflection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Keyloop.Scheduler.Persistence.Tests;

// Every Persistence log call is telemetry, so none may throw into the booking. The log methods are
// found by reflection, whatever their visibility, so one added later is exercised by both theories.
// The count test then fails until it's updated.
[Trait("Category", "Unit")]
public sealed class BookingTransactionLogTests
{
    private static readonly Guid Dealership = new("22222222-2222-7222-8222-222222222222");

    public static TheoryData<string> LogMethods() => [.. Methods().Select(method => method.Name)];

    [Fact]
    public void LogMethods__Found__AllEight() => Assert.Equal(8, Methods().Length);

    [Theory]
    [MemberData(nameof(LogMethods))]
    public void LogMethod__LoggerThrows__ReturnsAndReportsToStandardError(string name)
    {
        var broken = new ThrowingLoggerProvider();
        using var error = new CapturedStandardError();

        Invoke(name, broken);

        Assert.Equal(1, broken.Writes);
        Assert.Contains(name, error.Text, StringComparison.Ordinal);
        Assert.Contains(Dealership.ToString(), error.Text, StringComparison.Ordinal);
        Assert.Contains(ThrowingLoggerProvider.Failure, error.Text, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(LogMethods))]
    // The fallback is telemetry too.
    public void LogMethod__LoggerAndStandardErrorBothThrow__Returns(string name)
    {
        using var restore = new CapturedStandardError();
        using var brokenError = new FailingWriter();
        Console.SetError(brokenError);

        Invoke(name, new ThrowingLoggerProvider());

        Assert.True(brokenError.WasWrittenTo);
    }

    // Every static method but the guard itself.
    private static MethodInfo[] Methods() =>
    [
        .. typeof(BookingTransactionLog)
            .GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(method => method.Name != "Write"),
    ];

    private static void Invoke(string name, ILogger logger)
    {
        var method = Methods().Single(candidate => candidate.Name == name);
        var arguments = method.GetParameters().Select(parameter => Argument(parameter.ParameterType, logger));
        method.Invoke(obj: null, BindingFlags.DoNotWrapExceptions, binder: null, [.. arguments], culture: null);
    }

    private static object Argument(Type type, ILogger logger) => type switch
    {
        _ when type == typeof(ILogger) => logger,
        _ when type == typeof(Guid) => Dealership,
        _ when type == typeof(TimeSpan) => TimeSpan.FromMilliseconds(5),
        _ when type == typeof(string) => "scripted",
        _ when type == typeof(Exception) => new InvalidOperationException("scripted database failure"),
        _ => throw new NotSupportedException($"No test argument for {type.Name}."),
    };
}
