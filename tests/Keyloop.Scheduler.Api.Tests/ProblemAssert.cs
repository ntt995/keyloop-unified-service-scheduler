using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Keyloop.Scheduler.TestSupport;
using Xunit;

namespace Keyloop.Scheduler.Api.Tests;

/// <summary>
/// Every error assertion in this project goes through here, so every error body is also checked for
/// leaks, its media type and its trace ID as it's produced (T6-11, T6-14).
/// </summary>
internal static partial class ProblemAssert
{
    // Contract §5.2, written out again on purpose: the test mustn't read the catalogue it checks.
    private static readonly Dictionary<string, (string Type, string Title)> Catalogue = new()
    {
        ["VALIDATION_FAILED"] = ("/problems/validation-failed", "The request is not valid"),
        ["UNSUPPORTED_MEDIA_TYPE"] = ("/problems/unsupported-media-type", "The request body must be JSON"),
        ["BOOKING_REJECTED"] = ("/problems/booking-rejected", "The booking breaks one or more booking rules"),
        ["IDEMPOTENCY_KEY_REUSED"] =
            ("/problems/idempotency-key-reused", "The idempotency key was already used for a different request"),
        ["SLOT_UNAVAILABLE"] = ("/problems/slot-unavailable", "The requested time is not available"),
        ["BUSY"] = ("/problems/busy", "The dealership is busy; retry shortly"),
        ["APPOINTMENT_NOT_FOUND"] = ("/problems/appointment-not-found", "The appointment does not exist"),
        ["INTERNAL_ERROR"] = ("/problems/internal-error", "An unexpected error occurred"),
    };

    // SQL, constraint names, exception and stack-trace text, and internal identifiers (NFR-6).
    // Matched with their case: the contract's own IDEMPOTENCY_KEY_REUSED isn't the column's name.
    private static readonly string[] Forbidden =
    [
        "SELECT", "INSERT", "_no_overlap", "_fk", "_uq", "_ck", "Exception", "Npgsql", "   at ",
        "scheduler.", "scheduler_app", "scheduler_owner", "idempotency_key", "request_fingerprint",
        "dealership_booking_lock",
    ];

    private static readonly string[] EntryMembers = ["code", "field"];

    private static readonly string[] ProblemMembers =
        ["code", "detail", "errors", "status", "title", "traceId", "type"];

    /// <summary>One of the contract's problems, with exactly these <c>errors</c> in this order.</summary>
    public static async Task<JsonElement> IsProblemAsync(
        CapturingLoggerProvider logs,
        HttpResponseMessage response,
        HttpStatusCode status,
        string code,
        params (string Code, string? Field)[] errors)
    {
        var body = await IsAnyProblemAsync(logs, response, status);

        Assert.Equal(ProblemMembers, body.EnumerateObject().Select(member => member.Name).Order(StringComparer.Ordinal));
        Assert.Equal(code, body.GetProperty("code").GetString());
        Assert.Equal(Catalogue[code].Type, body.GetProperty("type").GetString());
        Assert.Equal(Catalogue[code].Title, body.GetProperty("title").GetString());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("detail").GetString()));
        Assert.Equal(errors, body.GetProperty("errors").EnumerateArray().Select(Entry));
        return body;
    }

    /// <summary>A framework <c>404</c>, <c>405</c> or <c>413</c>: a problem with no <c>code</c> (contract §1).</summary>
    public static async Task IsFrameworkProblemAsync(
        CapturingLoggerProvider logs, HttpResponseMessage response, HttpStatusCode status)
    {
        var body = await IsAnyProblemAsync(logs, response, status);

        Assert.False(body.TryGetProperty("code", out _));
    }

    public static void HasNoLeak(string body) => Assert.All(
        Forbidden, text => Assert.DoesNotContain(text, body, StringComparison.Ordinal));

    private static async Task<JsonElement> IsAnyProblemAsync(
        CapturingLoggerProvider logs, HttpResponseMessage response, HttpStatusCode status)
    {
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.True(status == response.StatusCode, $"Expected {(int)status}, got {(int)response.StatusCode}: {text}");
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        HasNoLeak(text);

        var body = JsonDocument.Parse(text).RootElement;
        Assert.Equal((int)status, body.GetProperty("status").GetInt32());

        // W3C format, and the same trace as the request's log entries (V-45, NFR-7). Every request
        // has its own trace ID, so entries that carry it are this request's.
        var traceId = body.GetProperty("traceId").GetString()!;
        Assert.Matches(W3cTraceParent(), traceId);
        Assert.Contains(logs.Entries, entry => entry.TraceId == traceId.Split('-')[1]);
        return body;
    }

    private static (string Code, string? Field) Entry(JsonElement entry)
    {
        Assert.All(entry.EnumerateObject(), member => Assert.Contains(member.Name, EntryMembers));
        var field = entry.TryGetProperty("field", out var value) ? value.GetString() : null;
        // Left out, not written as null.
        Assert.Equal(field is not null, entry.TryGetProperty("field", out _));
        return (entry.GetProperty("code").GetString()!, field);
    }

    [GeneratedRegex(@"^00-[0-9a-f]{32}-[0-9a-f]{16}-[0-9a-f]{2}\z")]
    private static partial Regex W3cTraceParent();
}
