using System.Net;
using System.Text.Json.Nodes;
using Keyloop.Scheduler.Application;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Keyloop.Scheduler.Api.Tests;

// The committed OpenAPI document agrees with api-contract.md (ADR 0008, contract §8). Unit: the
// document is a file, and the served copy comes from an app that never reaches a database.
[Trait("Category", "Unit")]
public sealed class OpenApiDocumentTests
{
    private const string Problem = "#/components/schemas/KeyloopProblem";

    private static readonly JsonNode Document = JsonNode.Parse(File.ReadAllText(CommittedPath()))!;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    // T7-01 (AC 1, 3): OpenAPI 3.1, and only the two operations of the contract.
    public void Document__Committed__IsOpenApi31WithTheTwoContractOperations()
    {
        Assert.StartsWith("3.1", (string?)Document["openapi"], StringComparison.Ordinal);
        Assert.Equal(["/appointments", "/appointments/{id}"], Keys(Document["paths"]));
        Assert.Equal(["post"], Keys(Document["paths"]!["/appointments"]));
        Assert.Equal(["get"], Keys(Document["paths"]!["/appointments/{id}"]));
    }

    [Fact]
    // T7-02 (AC 3, contract §4): exactly the statuses of the contract, per operation.
    public void Operations__Committed__ListExactlyTheContractStatuses()
    {
        Assert.Equal(["201", "400", "409", "415", "422", "500", "503"], Keys(Post()["responses"]));
        Assert.Equal(["200", "400", "404", "500"], Keys(Get()["responses"]));
    }

    [Fact]
    // T7-03 (AC 3, contract §2.1, §2.2): the request is parsed by hand, so the header and the body
    // are declared, not inferred.
    public void Post__Committed__RequiresTheIdempotencyKeyAndTheContractBody()
    {
        var key = Assert.Single(
            Post()["parameters"]!.AsArray(), parameter => (string?)parameter!["name"] == "Idempotency-Key")!;
        Assert.Equal("header", (string?)key["in"]);
        Assert.True((bool?)key["required"]);

        var body = Post()["requestBody"]!;
        Assert.True((bool?)body["required"]);
        Assert.Equal(["application/json"], Keys(body["content"]));
        var schema = Resolve(body["content"]!["application/json"]!["schema"]);
        string[] fields = ["customerId", "dealershipId", "serviceTypeId", "startAt", "vehicleId"];
        Assert.Equal(fields, Keys(schema["properties"]));
        Assert.Equal(fields, Values(schema["required"]));
    }

    [Fact]
    // T7-04 (AC 3, contract §3.2): the appointment has exactly the contract's fields, all present.
    public void Appointment__Committed__HasExactlyTheContractFields()
    {
        var created = Success(Post(), "201");
        Assert.Equal(created.ToJsonString(), Success(Get(), "200").ToJsonString());

        string[] fields =
        [
            "customerId", "dealershipId", "endAt", "id", "serviceBay", "serviceType", "startAt", "status",
            "technician", "vehicleId",
        ];
        Assert.Equal(fields, Keys(created["properties"]));
        Assert.Equal(fields, Values(created["required"]));
        Assert.Equal(["code", "id", "name"], Keys(Resolve(created["properties"]!["serviceType"])["properties"]));
        Assert.Equal(["code", "id"], Keys(Resolve(created["properties"]!["serviceBay"])["properties"]));
        Assert.Equal(["code", "id"], Keys(Resolve(created["properties"]!["technician"])["properties"]));
    }

    [Fact]
    // T7-04 (AC 3, contract §5.1, §8): every error refers to the one problem schema, and the
    // framework's generic Problem Details schema never appears.
    public void Errors__Committed__AllReferToTheKeyloopProblemSchema()
    {
        var errors = new[] { Post(), Get() }
            .SelectMany(operation => operation["responses"]!.AsObject())
            .Where(response => response.Key[0] is '4' or '5')
            .ToList();
        Assert.Equal(9, errors.Count);
        Assert.All(errors, response =>
        {
            var content = response.Value!["content"]!;
            Assert.Equal(["application/problem+json"], Keys(content));
            Assert.Equal(Problem, (string?)content["application/problem+json"]!["schema"]!["$ref"]);
        });

        var problem = Resolve(JsonValue.Create(Problem));
        string[] members = ["code", "detail", "errors", "status", "title", "traceId", "type"];
        Assert.Equal(members, Keys(problem["properties"]));
        Assert.Equal(members, Values(problem["required"]));
        // The HTTP status, always written as a number (contract §5.1).
        Assert.Equal("\"integer\"", problem["properties"]!["status"]!["type"]!.ToJsonString());
        var entry = Resolve(problem["properties"]!["errors"]!["items"]);
        Assert.Equal(["code", "field"], Keys(entry["properties"]));
        Assert.Equal(["code"], Values(entry["required"]));

        Assert.DoesNotContain(
            Keys(Document["components"]!["schemas"]), name => name.Contains("ProblemDetails", StringComparison.Ordinal));
    }

    [Fact]
    // T7-05 (AC 4, V-25): the build-time launch skips the database, so its document must still be
    // the one the running app serves.
    public async Task Served__RunningApp__EqualsTheCommittedDocument()
    {
        await using var factory = new KeyloopApiFactory("Host=no-database.invalid;Database=unused;Username=unused")
            .WithServices(services => services.AddSingleton<IReferenceDataReader>(
                new ScriptedReferenceData(_ => throw new NotSupportedException())));
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/openapi/v1.json", UriKind.Relative), Cancellation);
        var served = await response.Content.ReadAsStringAsync(Cancellation);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(JsonNode.DeepEquals(Document, JsonNode.Parse(served)), $"Served document differs:\n{served}");
    }

    private static JsonNode Post() => Document["paths"]!["/appointments"]!["post"]!;

    private static JsonNode Get() => Document["paths"]!["/appointments/{id}"]!["get"]!;

    private static JsonNode Success(JsonNode operation, string status)
    {
        var content = operation["responses"]![status]!["content"]!;
        Assert.Equal(["application/json"], Keys(content));
        return Resolve(content["application/json"]!["schema"]);
    }

    // Follows a local "$ref" (either the node itself or an object holding one) to its schema.
    private static JsonNode Resolve(JsonNode? node)
    {
        var reference = node is JsonValue value ? (string?)value : (string?)node?["$ref"];
        if (reference is null)
        {
            return node!;
        }

        Assert.StartsWith("#/components/schemas/", reference, StringComparison.Ordinal);
        return Document["components"]!["schemas"]![reference["#/components/schemas/".Length..]]!;
    }

    private static string[] Keys(JsonNode? node) =>
        [.. node!.AsObject().Select(member => member.Key).Order(StringComparer.Ordinal)];

    private static string[] Values(JsonNode? node) =>
        [.. node!.AsArray().Select(item => (string)item!).Order(StringComparer.Ordinal)];

    // The repository root is the directory holding the solution file.
    private static string CommittedPath()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Keyloop.Scheduler.slnx")))
            {
                return Path.Combine(dir.FullName, "docs", "api", "openapi.json");
            }
        }

        throw new InvalidOperationException("Keyloop.Scheduler.slnx not found above " + AppContext.BaseDirectory);
    }
}
