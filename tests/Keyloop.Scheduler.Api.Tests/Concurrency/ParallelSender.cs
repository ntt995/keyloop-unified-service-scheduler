using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Xunit;

namespace Keyloop.Scheduler.Api.Tests.Concurrency;

/// <summary>One response. <c>Start</c> and <c>End</c> are measured from the moment the gate opened.</summary>
internal sealed record SentReply(
    string Key, HttpResponseMessage Response, string Body, TimeSpan Start, TimeSpan End)
{
    public HttpStatusCode Status => Response.StatusCode;

    public TimeSpan Latency => End - Start;

    /// <summary>The Problem Details <c>code</c>, or <c>null</c> for a body that has none.</summary>
    public string? Code => Json().TryGetProperty("code", out var code) ? code.GetString() : null;

    public IReadOnlyList<string> ErrorCodes =>
        [.. Json().GetProperty("errors").EnumerateArray().Select(entry => entry.GetProperty("code").GetString()!)];

    public JsonElement Json() => JsonDocument.Parse(Body).RootElement;

    /// <summary>The raw timing of this request, for an artifact.</summary>
    public object Timing() => new
    {
        Key,
        Status = (int)Status,
        StartMs = Timings.Round(Start.TotalMilliseconds),
        EndMs = Timings.Round(End.TotalMilliseconds),
        LatencyMs = Timings.Round(Latency.TotalMilliseconds),
    };
}

/// <summary>
/// Takes requests that are already built and releases them all through one gate, so that they are
/// in the app at the same time.
/// </summary>
internal static class ParallelSender
{
    public static async Task<IReadOnlyList<SentReply>> SendAsync(
        HttpClient client, IReadOnlyList<(string Key, HttpRequestMessage Request)> requests)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        long released = 0;

        var sends = requests.Select(item => SendOneAsync(item.Key, item.Request)).ToArray();
        released = Stopwatch.GetTimestamp();
        gate.SetResult();
        return await Task.WhenAll(sends);

        async Task<SentReply> SendOneAsync(string key, HttpRequestMessage request)
        {
            await gate.Task;
            var start = Stopwatch.GetElapsedTime(released);
            using (request)
            {
                var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
                var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
                return new SentReply(key, response, body, start, Stopwatch.GetElapsedTime(released));
            }
        }
    }
}
