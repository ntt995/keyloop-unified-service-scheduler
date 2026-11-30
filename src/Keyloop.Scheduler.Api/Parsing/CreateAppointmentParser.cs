using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Keyloop.Scheduler.Api.Problems;
using Keyloop.Scheduler.Application;

namespace Keyloop.Scheduler.Api.Parsing;

/// <summary>
/// Stage 1 of contract §2.3: the header and the body shape, with every invalid field reported at
/// once. The body is read by hand, never bound to a model, because the default binding stops at the
/// first error and may read a time that has no offset as server-local (A-9).
/// </summary>
internal static partial class CreateAppointmentParser
{
    private const int MaxEchoedNameLength = 64;

    private const string CustomerId = "customerId";
    private const string VehicleId = "vehicleId";
    private const string ServiceTypeId = "serviceTypeId";
    private const string DealershipId = "dealershipId";
    private const string StartAt = "startAt";
    private const string KeyHeader = "Idempotency-Key";

    private const string InvalidJson = "INVALID_JSON";
    private const string UnknownProperty = "UNKNOWN_PROPERTY";
    private const string Required = "REQUIRED";
    private const string InvalidUuid = "INVALID_UUID";
    private const string InvalidDateTime = "INVALID_DATE_TIME";
    private const string StartNotWholeMinute = "START_NOT_WHOLE_MINUTE";
    private const string InvalidIdempotencyKey = "INVALID_IDEMPOTENCY_KEY";

    // Contract §5.1: entries are sorted by code in this order, then by field in the next one.
    private static readonly string[] CodeOrder =
    [
        InvalidJson, UnknownProperty, Required, InvalidUuid, InvalidDateTime, StartNotWholeMinute,
        InvalidIdempotencyKey,
    ];

    private static readonly string[] FieldOrder =
        [CustomerId, VehicleId, ServiceTypeId, DealershipId, StartAt, KeyHeader];

    // RFC 3339 with the offset spelled out. The framework's "K" would also accept no offset at all.
    private const string WithNumericOffset = "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz";
    private const string WithZulu = "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'";

    public static ParseResult Parse(ReadOnlySpan<byte> body, string? idempotencyKeyHeader)
    {
        var errors = new List<FieldError>();
        Guid? customerId = null, vehicleId = null, serviceTypeId = null, dealershipId = null;
        DateTimeOffset? startAt = null;

        if (ReadObject(body) is { } properties)
        {
            foreach (var property in properties)
            {
                if (!FieldOrder.AsSpan(0, FieldOrder.Length - 1).Contains(property.Name))
                {
                    errors.Add(new FieldError(UnknownProperty, Echo(property.Name)));
                }
            }

            customerId = ReadId(properties, CustomerId, errors);
            vehicleId = ReadId(properties, VehicleId, errors);
            serviceTypeId = ReadId(properties, ServiceTypeId, errors);
            dealershipId = ReadId(properties, DealershipId, errors);
            startAt = ReadStartAt(properties, errors);
        }
        else
        {
            errors.Add(new FieldError(InvalidJson, Field: null));
        }

        string? key = null;
        if (IdempotencyKeyParser.TryParse(idempotencyKeyHeader, out var normalisedKey))
        {
            key = normalisedKey;
        }
        else
        {
            errors.Add(new FieldError(idempotencyKeyHeader is null ? Required : InvalidIdempotencyKey, KeyHeader));
        }

        if (errors.Count > 0)
        {
            return new ParseResult.Invalid(Sorted(errors), key, dealershipId, serviceTypeId, startAt);
        }

        // With no error, every value above was read.
        var request = new CreateAppointmentRequest(
            customerId!.Value, vehicleId!.Value, serviceTypeId!.Value, dealershipId!.Value, startAt!.Value);
        return new ParseResult.Ok(new CreateAppointmentCommand(
            key!,
            request.CustomerId,
            request.VehicleId,
            request.ServiceTypeId,
            request.DealershipId,
            request.StartAt));
    }

    // The top-level properties in body order, or null if the body isn't one JSON object with each
    // property at most once (contract §2.2). Rejecting a duplicate stops the last value winning.
    private static List<Property>? ReadObject(ReadOnlySpan<byte> body)
    {
        var properties = new List<Property>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var reader = new Utf8JsonReader(body);
        try
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return null;
            }

            while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
            {
                var name = reader.GetString()!;
                if (!names.Add(name))
                {
                    return null;
                }

                reader.Read();
                var type = reader.TokenType;
                var text = type == JsonTokenType.String ? reader.GetString() : null;
                reader.Skip();
                properties.Add(new Property(name, type, text));
            }

            // Past the closing brace there may only be white space. Anything else throws.
            reader.Read();
            return properties;
        }
        catch (JsonException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            // GetString: bytes that aren't UTF-8, or half of a surrogate pair.
            return null;
        }
    }

    private static Property? Find(List<Property> properties, string name, List<FieldError> errors)
    {
        foreach (var property in properties)
        {
            if (property.Name == name && property.Type != JsonTokenType.Null)
            {
                return property;
            }
        }

        errors.Add(new FieldError(Required, name));
        return null;
    }

    private static Guid? ReadId(List<Property> properties, string name, List<FieldError> errors)
    {
        if (Find(properties, name, errors) is not { } property)
        {
            return null;
        }

        if (UuidText.TryParse(property.Text, out var id))
        {
            return id;
        }

        errors.Add(new FieldError(InvalidUuid, name));
        return null;
    }

    private static DateTimeOffset? ReadStartAt(List<Property> properties, List<FieldError> errors)
    {
        if (Find(properties, StartAt, errors) is not { } property)
        {
            return null;
        }

        if (!TryParseRfc3339(property.Text, out var instant))
        {
            errors.Add(new FieldError(InvalidDateTime, StartAt));
            return null;
        }

        // Whole minutes only (contract §2.2): PostgreSQL and .NET would round a fraction differently.
        if (instant.Ticks % TimeSpan.TicksPerMinute != 0)
        {
            errors.Add(new FieldError(StartNotWholeMinute, StartAt));
            return null;
        }

        return instant;
    }

    private static bool TryParseRfc3339(string? text, out DateTimeOffset instant)
    {
        instant = default;
        if (text is null)
        {
            return false;
        }

        // RFC 3339 allows a lower-case "t" and "z". Nothing else in a valid value has a case.
        var upper = text.ToUpperInvariant();
        if (!Rfc3339Shape().IsMatch(upper))
        {
            return false;
        }

        var parsed = upper.EndsWith('Z')
            ? DateTimeOffset.TryParseExact(
                upper, WithZulu, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var value)
            : DateTimeOffset.TryParseExact(
                upper, WithNumericOffset, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
        if (parsed)
        {
            instant = value.ToUniversalTime();
        }

        return parsed;
    }

    // The format strings above check the values, not the spelling: "zzz" also takes "+0100" and
    // "+1:00", and ".FFFFFFF" a point with no digits. Seven fraction digits are all .NET can hold.
    [GeneratedRegex(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(\.[0-9]{1,7})?(Z|[+-][0-9]{2}:[0-9]{2})\z")]
    private static partial Regex Rfc3339Shape();

    // The name as sent, cut short, and never in the middle of a surrogate pair.
    private static string Echo(string name)
    {
        if (name.Length <= MaxEchoedNameLength)
        {
            return name;
        }

        var length = char.IsHighSurrogate(name[MaxEchoedNameLength - 1])
            ? MaxEchoedNameLength - 1
            : MaxEchoedNameLength;
        return name[..length];
    }

    // OrderBy is stable, so unknown properties, which all rank alike, keep the body's order.
    private static FieldError[] Sorted(List<FieldError> errors) =>
    [
        .. errors
            .OrderBy(error => Array.IndexOf(CodeOrder, error.Code))
            .ThenBy(error => error.Code == UnknownProperty ? 0 : Array.IndexOf(FieldOrder, error.Field)),
    ];

    private readonly record struct Property(string Name, JsonTokenType Type, string? Text);
}
