namespace Keyloop.Scheduler.Api.Parsing;

internal static class IdempotencyKeyParser
{
    // A Structured Field string, as the IETF Idempotency-Key draft writes it, or a bare UUID, in
    // either case (contract §2.1). One spelling is stored, so the comparison ignores case.
    public static bool TryParse(string? header, out string normalisedKey)
    {
        var text = header is ['"', .., '"'] ? header[1..^1] : header;
        var parsed = UuidText.TryParse(text, out var key);
        normalisedKey = parsed ? key.ToString("D") : string.Empty;
        return parsed;
    }
}
