namespace Keyloop.Scheduler.Api.Parsing;

internal static class UuidText
{
    // The one spelling the contract writes: 8-4-4-4-12, in either case (contract §1). The length
    // check is there because Guid's parser also accepts surrounding white space.
    public static bool TryParse(string? text, out Guid value)
    {
        value = Guid.Empty;
        return text is { Length: 36 } && Guid.TryParseExact(text, "D", out value);
    }
}
