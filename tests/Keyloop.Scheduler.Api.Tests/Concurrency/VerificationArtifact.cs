using System.Text.Json;
using Xunit;

namespace Keyloop.Scheduler.Api.Tests.Concurrency;

/// <summary>
/// Writes <c>artifacts/verification/&lt;test&gt;.json</c> under the repository root (git-ignored). A
/// test writes it before it asserts, so a failed run leaves its numbers behind too.
/// </summary>
internal static class VerificationArtifact
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static async Task WriteAsync(string testId, object measurements)
    {
        var directory = Directory.CreateDirectory(Path.Combine(RepositoryRoot(), "artifacts", "verification"));
        var artifact = new
        {
            Test = testId,
            RecordedAtUtc = TimeProvider.System.GetUtcNow(),
            BuildConfiguration = BuildConfiguration(),
            Measurements = measurements,
        };

        await File.WriteAllTextAsync(
            Path.Combine(directory.FullName, testId + ".json"),
            JsonSerializer.Serialize(artifact, Options),
            TestContext.Current.CancellationToken);
    }

    private static string BuildConfiguration() =>
#if DEBUG
        "Debug";
#else
        "Release";
#endif

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (directory.GetFiles("Keyloop.Scheduler.slnx").Length > 0)
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException(
            $"Keyloop.Scheduler.slnx was not found above {AppContext.BaseDirectory}.");
    }
}
