using System.Text;
using Keyloop.Scheduler.Api.Parsing;
using Keyloop.Scheduler.Api.Problems;
using Keyloop.Scheduler.Application;
using Xunit;

namespace Keyloop.Scheduler.Api.Tests;

// Contract §2.1, §2.2 and the order of §5.1.
[Trait("Category", "Unit")]
public class CreateAppointmentParserTests
{
    private const string Key = "8e03978e-40d5-43e8-bc93-6894a57f9324";
    private const string Customer = "00000000-0000-7000-8000-000000000c01";
    private const string Vehicle = "00000000-0000-7000-8000-000000000e01";
    private const string ServiceType = "00000000-0000-7000-8000-0000000005e1";
    private const string Dealership = "00000000-0000-7000-8000-000000000d01";

    private static readonly string[] IdFields = ["customerId", "vehicleId", "serviceTypeId", "dealershipId"];

    public static TheoryData<string> RequiredFields => [.. IdFields, "startAt"];

    public static TheoryData<string, string> BadIds()
    {
        var data = new TheoryData<string, string>();
        foreach (var field in IdFields)
        {
            data.Add(field, "\"abc\"");
            data.Add(field, "123");
        }

        // A UUID is written 8-4-4-4-12 (contract §1). Other forms Guid.Parse takes aren't.
        data.Add("customerId", "\"00000000000070008000000000000c01\"");
        data.Add("customerId", "\"{00000000-0000-7000-8000-000000000c01}\"");
        data.Add("customerId", "true");
        data.Add("customerId", "{}");
        data.Add("customerId", "[\"00000000-0000-7000-8000-000000000c01\"]");
        data.Add("customerId", "\"\"");
        return data;
    }

    [Fact]
    // T6-01
    public void Parse__ValidBodyAndKey__OkWithTheCommandInUtc()
    {
        var result = Parse(
            Body(("startAt", "\"2027-01-11T10:00:00+01:00\""), ("customerId", Quoted(Customer.ToUpperInvariant()))),
            Key.ToUpperInvariant());

        var ok = Assert.IsType<ParseResult.Ok>(result);
        var expected = new CreateAppointmentCommand(
            Key,
            Guid.Parse(Customer),
            Guid.Parse(Vehicle),
            Guid.Parse(ServiceType),
            Guid.Parse(Dealership),
            new DateTimeOffset(2027, 1, 11, 9, 0, 0, TimeSpan.Zero));
        Assert.Equal(expected, ok.Command);
        // DateTimeOffset equality ignores the offset, so it is checked on its own.
        Assert.Equal(TimeSpan.Zero, ok.Command.StartAt.Offset);
    }

    [Theory]
    // T6-01: other spellings RFC 3339 allows.
    [InlineData("2027-01-11T09:00:00Z")]
    [InlineData("2027-01-11t09:00:00z")]
    [InlineData("2027-01-11T09:00:00+00:00")]
    [InlineData("2027-01-11T09:00:00-00:00")]
    [InlineData("2027-01-11T14:30:00+05:30")]
    [InlineData("2027-01-11T04:00:00-05:00")]
    [InlineData("2027-01-11T09:00:00.000Z")]
    [InlineData("2027-01-11T09:00:00.0000000+00:00")]
    public void Parse__Rfc3339WithAnOffset__SameInstant(string startAt)
    {
        var ok = Assert.IsType<ParseResult.Ok>(Parse(Body(("startAt", Quoted(startAt)))));

        Assert.Equal(new DateTimeOffset(2027, 1, 11, 9, 0, 0, TimeSpan.Zero), ok.Command.StartAt);
        Assert.Equal(TimeSpan.Zero, ok.Command.StartAt.Offset);
    }

    [Theory]
    // T6-02
    [MemberData(nameof(RequiredFields))]
    public void Parse__RequiredFieldMissing__RequiredOnThatField(string field)
    {
        var result = Parse(Body((field, null)));

        AssertErrors(result, new FieldError("REQUIRED", field));
    }

    [Fact]
    // T6-02
    public void Parse__KeyHeaderMissing__RequiredOnTheHeader()
    {
        var result = Parse(Body(), header: null);

        AssertErrors(result, new FieldError("REQUIRED", "Idempotency-Key"));
    }

    [Theory]
    // T6-03
    [MemberData(nameof(BadIds))]
    public void Parse__IdNotAUuid__InvalidUuidOnThatField(string field, string json)
    {
        var result = Parse(Body((field, json)));

        AssertErrors(result, new FieldError("INVALID_UUID", field));
    }

    [Theory]
    // T6-04 (V-44): without an offset, a time must never be read as server-local time. The other
    // rows are forms a lenient date parser takes and RFC 3339 doesn't.
    [InlineData("\"2027-01-11T09:00:00\"")]
    [InlineData("\"2027-01-11\"")]
    [InlineData("\"tomorrow\"")]
    [InlineData("\"\"")]
    [InlineData("1800000000")]
    [InlineData("\"2027-01-11T09:00Z\"")]
    [InlineData("\"2027-01-11 09:00:00Z\"")]
    [InlineData("\" 2027-01-11T09:00:00Z\"")]
    [InlineData("\"2027-01-11T09:00:00Z \"")]
    [InlineData("\"2027-01-11T09:00:00Z\\n\"")]
    [InlineData("\"2027-01-11T09:00:00+0100\"")]
    [InlineData("\"2027-01-11T09:00:00+01\"")]
    [InlineData("\"2027-01-11T09:00:00+1:00\"")]
    [InlineData("\"2027-01-11T09:00:00 +01:00\"")]
    [InlineData("\"2027-01-11T09:00:00.Z\"")]
    [InlineData("\"2027-01-11T09:00:00+15:00\"")]
    [InlineData("\"2027-01-11T24:00:00Z\"")]
    [InlineData("\"2027-02-29T09:00:00Z\"")]
    [InlineData("\"0001-01-01T00:00:00+01:00\"")]
    [InlineData("\"11/01/2027 09:00:00Z\"")]
    public void Parse__StartAtNotRfc3339WithOffset__InvalidDateTime(string json)
    {
        var result = Parse(Body(("startAt", json)));

        AssertErrors(result, new FieldError("INVALID_DATE_TIME", "startAt"));
    }

    [Theory]
    // T6-05
    [InlineData("2027-01-11T09:00:30Z")]
    [InlineData("2027-01-11T09:00:00.5Z")]
    [InlineData("2027-01-11T09:00:00.0000001Z")]
    [InlineData("2027-01-11T10:00:01+01:00")]
    public void Parse__StartAtNotAWholeMinute__StartNotWholeMinute(string startAt)
    {
        var result = Parse(Body(("startAt", Quoted(startAt))));

        AssertErrors(result, new FieldError("START_NOT_WHOLE_MINUTE", "startAt"));
    }

    [Theory]
    // T6-06: property names are case-sensitive, and a value that nests known names is skipped whole.
    [InlineData("notes", "\"x\"")]
    [InlineData("CustomerId", "\"x\"")]
    [InlineData("notes", "{\"customerId\":1,\"customerId\":2,\"a\":[{\"vehicleId\":3}]}")]
    [InlineData("notes", "null")]
    public void Parse__UnknownProperty__NamedInTheError(string name, string value)
    {
        var result = Parse(Body((name, value)));

        AssertErrors(result, new FieldError("UNKNOWN_PROPERTY", name));
    }

    [Fact]
    // T6-06
    public void Parse__UnknownPropertyOf100Characters__CutTo64()
    {
        var result = Parse(Body((new string('a', 100), "1")));

        AssertErrors(result, new FieldError("UNKNOWN_PROPERTY", new string('a', 64)));
    }

    [Fact]
    // T6-06: the cut never leaves half of a surrogate pair behind.
    public void Parse__CutWouldSplitACharacter__CutBeforeIt()
    {
        var name = new string('a', 63) + "\U0001F697" + "tail";

        var result = Parse(Body((name, "1")));

        AssertErrors(result, new FieldError("UNKNOWN_PROPERTY", new string('a', 63)));
    }

    [Theory]
    // T6-07
    [InlineData("[]")]
    [InlineData("\"x\"")]
    [InlineData("null")]
    [InlineData("42")]
    [InlineData("{")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{}{}")]
    [InlineData("{} x")]
    [InlineData("{\"customerId\":\"abc\",}")]
    [InlineData("{/*c*/}")]
    // Half a surrogate pair can't be read as text, in a value or in a name.
    [InlineData("{\"customerId\":\"\\uD800\"}")]
    [InlineData("{\"startAt\":\"\\uDC00\"}")]
    [InlineData("{\"\\uD800\":1}")]
    // Broken after fields that already failed: only the body as a whole is reported.
    [InlineData("{\"customerId\":\"abc\",\"zzz\":1,")]
    public void Parse__BodyNotAJsonObject__InvalidJsonWithoutAField(string body)
    {
        var result = Parse(body);

        AssertErrors(result, new FieldError("INVALID_JSON", null));
    }

    [Fact]
    // T6-07: bytes that aren't UTF-8 are bad input, not a server error.
    public void Parse__BodyNotUtf8__InvalidJson()
    {
        byte[] body = [.. "{\"customerId\":\""u8, 0xC3, 0x28, .. "\"}"u8];

        var result = CreateAppointmentParser.Parse(body, Key);

        AssertErrors(result, new FieldError("INVALID_JSON", null));
    }

    [Theory]
    // T6-15 (RF-3): the last value must not silently win.
    [InlineData("vehicleId", "\"00000000-0000-7000-8000-000000000e02\"")]
    [InlineData("startAt", "null")]
    [InlineData("vehicle\\u0049d", "\"00000000-0000-7000-8000-000000000e02\"")]
    public void Parse__DuplicateProperty__InvalidJson(string name, string value)
    {
        var body = Body();

        var result = Parse($"{body[..^1]},\"{name}\":{value}}}");

        AssertErrors(result, new FieldError("INVALID_JSON", null));
    }

    [Fact]
    // T6-15
    public void Parse__DuplicateUnknownProperty__InvalidJson()
    {
        var result = Parse("{\"notes\":1,\"notes\":2}");

        AssertErrors(result, new FieldError("INVALID_JSON", null));
    }

    [Fact]
    // T6-10
    public void Parse__NullValue__CountsAsMissing()
    {
        var result = Parse(Body(("customerId", "null")));

        AssertErrors(result, new FieldError("REQUIRED", "customerId"));
    }

    [Fact]
    // T6-09: codes in catalogue order, then fields in field order; unknown properties keep the body's order.
    public void Parse__SeveralErrors__SortedAsTheContractSays()
    {
        const string body = """
            {"zzz":1,"startAt":"2027-01-11T09:00:00","vehicleId":"abc",
             "serviceTypeId":"00000000-0000-7000-8000-0000000005e1","aaa":2,
             "dealershipId":"00000000-0000-7000-8000-000000000d01"}
            """;

        var result = Parse(body, header: null);

        AssertErrors(
            result,
            new FieldError("UNKNOWN_PROPERTY", "zzz"),
            new FieldError("UNKNOWN_PROPERTY", "aaa"),
            new FieldError("REQUIRED", "customerId"),
            new FieldError("REQUIRED", "Idempotency-Key"),
            new FieldError("INVALID_UUID", "vehicleId"),
            new FieldError("INVALID_DATE_TIME", "startAt"));
    }

    [Fact]
    // T6-09: an unknown property keeps its body position, even one named like the header.
    public void Parse__UnknownPropertyNamedLikeTheHeader__KeepsTheBodyOrder()
    {
        var body = Body(("Idempotency-Key", "1"), ("zzz", "2"));

        var result = Parse(body);

        AssertErrors(
            result,
            new FieldError("UNKNOWN_PROPERTY", "Idempotency-Key"),
            new FieldError("UNKNOWN_PROPERTY", "zzz"));
    }

    [Fact]
    // T6-09: the order is the contract's, whatever order the body uses.
    public void Parse__SameCodeOnEveryField__FieldOrderThenKey()
    {
        const string body = """
            {"dealershipId":"d","serviceTypeId":"s","vehicleId":"v","customerId":"c","startAt":"2027-01-11T09:00:30Z"}
            """;

        var result = Parse(body, header: "abc");

        AssertErrors(
            result,
            new FieldError("INVALID_UUID", "customerId"),
            new FieldError("INVALID_UUID", "vehicleId"),
            new FieldError("INVALID_UUID", "serviceTypeId"),
            new FieldError("INVALID_UUID", "dealershipId"),
            new FieldError("START_NOT_WHOLE_MINUTE", "startAt"),
            new FieldError("INVALID_IDEMPOTENCY_KEY", "Idempotency-Key"));
    }

    [Fact]
    // T6-09: stage 1 covers headers and body, so a broken body doesn't hide a broken header.
    public void Parse__BrokenBodyAndNoKey__BothReported()
    {
        var result = Parse("{", header: null);

        AssertErrors(result, new FieldError("INVALID_JSON", null), new FieldError("REQUIRED", "Idempotency-Key"));
    }

    [Theory]
    // T6-08 (contract §2.1)
    [InlineData("\"8e03978e-40d5-43e8-bc93-6894a57f9324\"")]
    [InlineData("\"8E03978E-40D5-43E8-BC93-6894A57F9324\"")]
    [InlineData("8e03978e-40d5-43e8-bc93-6894a57f9324")]
    [InlineData("8E03978E-40D5-43E8-BC93-6894A57F9324")]
    public void Parse__KeyQuotedBareOrUpperCase__SameNormalisedKey(string header)
    {
        var ok = Assert.IsType<ParseResult.Ok>(Parse(Body(), header));

        Assert.Equal(Key, ok.Command.IdempotencyKey);
    }

    [Theory]
    // T6-08
    [InlineData("abc")]
    [InlineData("\"abc\"")]
    [InlineData("\"8e03978e-40d5-43e8-bc93-6894a57f9324")]
    [InlineData("8e03978e-40d5-43e8-bc93-6894a57f9324\"")]
    [InlineData("\"")]
    [InlineData("\"\"")]
    [InlineData("\"\"8e03978e-40d5-43e8-bc93-6894a57f9324\"\"")]
    [InlineData("8e03978e40d543e8bc936894a57f9324")]
    [InlineData("{8e03978e-40d5-43e8-bc93-6894a57f9324}")]
    // Two headers arrive joined by a comma.
    [InlineData("8e03978e-40d5-43e8-bc93-6894a57f9324,8e03978e-40d5-43e8-bc93-6894a57f9324")]
    [InlineData("")]
    public void Parse__KeyNotAUuid__InvalidIdempotencyKey(string header)
    {
        var result = Parse(Body(), header);

        AssertErrors(result, new FieldError("INVALID_IDEMPOTENCY_KEY", "Idempotency-Key"));
    }

    [Fact]
    // T6-44's other half: what the ValidationFailed event can still say (code-layout §5).
    public void Parse__OneFieldInvalid__KeepsTheValuesThatParsed()
    {
        var invalid = Assert.IsType<ParseResult.Invalid>(Parse(Body(("vehicleId", "\"abc\""))));

        Assert.Equal(Key, invalid.IdempotencyKey);
        Assert.Equal(Guid.Parse(Dealership), invalid.DealershipId);
        Assert.Equal(Guid.Parse(ServiceType), invalid.ServiceTypeId);
        Assert.Equal(new DateTimeOffset(2027, 1, 11, 9, 0, 0, TimeSpan.Zero), invalid.StartAt);
    }

    [Fact]
    public void Parse__LoggedFieldsInvalid__LeftEmpty()
    {
        var invalid = Assert.IsType<ParseResult.Invalid>(Parse(
            Body(("dealershipId", "\"d\""), ("serviceTypeId", null), ("startAt", "\"2027-01-11T09:00:30Z\"")),
            header: "abc"));

        Assert.Null(invalid.IdempotencyKey);
        Assert.Null(invalid.DealershipId);
        Assert.Null(invalid.ServiceTypeId);
        Assert.Null(invalid.StartAt);
    }

    [Fact]
    // A body that can't be read has no values, but the header still does.
    public void Parse__DuplicateProperty__KeepsOnlyTheKey()
    {
        var body = Body();

        var invalid = Assert.IsType<ParseResult.Invalid>(Parse($"{body[..^1]},\"vehicleId\":null}}"));

        Assert.Equal(Key, invalid.IdempotencyKey);
        Assert.Null(invalid.DealershipId);
        Assert.Null(invalid.ServiceTypeId);
        Assert.Null(invalid.StartAt);
    }

    private static string Quoted(string value) => $"\"{value}\"";

    // The valid body, with each named property replaced by raw JSON, added, or removed (null).
    private static string Body(params (string Name, string? Json)[] changes)
    {
        var properties = new List<(string Name, string? Json)>
        {
            ("customerId", Quoted(Customer)),
            ("vehicleId", Quoted(Vehicle)),
            ("serviceTypeId", Quoted(ServiceType)),
            ("dealershipId", Quoted(Dealership)),
            ("startAt", Quoted("2027-01-11T09:00:00Z")),
        };
        foreach (var change in changes)
        {
            var index = properties.FindIndex(property => property.Name == change.Name);
            if (index < 0)
            {
                properties.Add(change);
            }
            else
            {
                properties[index] = change;
            }
        }

        return "{" + string.Join(
            ',', properties.Where(p => p.Json is not null).Select(p => $"\"{p.Name}\":{p.Json}")) + "}";
    }

    private static ParseResult Parse(string body, string? header = Key) =>
        CreateAppointmentParser.Parse(Encoding.UTF8.GetBytes(body), header);

    private static void AssertErrors(ParseResult result, params FieldError[] expected)
    {
        var invalid = Assert.IsType<ParseResult.Invalid>(result);
        Assert.Equal(expected, invalid.Errors);
    }
}
