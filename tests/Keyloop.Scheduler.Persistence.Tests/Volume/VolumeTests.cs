using System.Text.Json;
using Dapper;
using Keyloop.Scheduler.TestSupport;
using Npgsql;
using Xunit;

namespace Keyloop.Scheduler.Persistence.Tests.Volume;

/// <summary>
/// Query plans and storage at capacity scale (data-model §12, V-33 and V-34). The tests are explicit
/// because loading the data takes minutes: run them with
/// <c>dotnet test --project tests/Keyloop.Scheduler.Persistence.Tests --filter-trait "Category=Volume" --explicit only</c>.
/// Each writes its plan or sizes to <c>artifacts/verification/</c>.
/// </summary>
[Trait("Category", "Volume")]
public sealed class VolumeTests(VolumeDatabase volume) : IClassFixture<VolumeDatabase>
{
    // A dealership, a day and a vehicle in the middle of the data. The slot is a busy one, so the
    // dealership branch finds the 10 appointments a real booking at that time would see.
    private const int Dealership = 14;
    private const int Day = (VolumeDatabase.OperatingDays / 2) + 2;
    private const int Slot = 1;
    private const int Vehicle = 7;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact(DisplayName = "T9-02 Statement 8 at volume uses the dealership index and no Seq Scan on appointment", Explicit = true)]
    public async Task Overlapping__AtCapacityVolume__UsesTheIntendedIndexes()
    {
        var database = await volume.GetAsync();
        var start = VolumeDatabase.SlotStart(Day, Slot);
        var parameters = new
        {
            DealershipId = VolumeDatabase.DealershipId(Dealership),
            VehicleId = VolumeDatabase.VehicleId(Dealership, Vehicle),
            StartUtc = start,
            EndUtc = start.AddHours(1),
        };

        var plan = await ExplainAsync("T9-02", database.AppConnectionString, Sql.Overlapping, parameters);

        var append = PlanNode.Find(plan.Root, node => node.Type == "Append")
            ?? throw new Xunit.Sdk.XunitException($"No Append node for the UNION ALL:\n{plan.Text}");
        Assert.Equal(2, append.Children.Count);
        var dealershipBranch = append.Children[0].Descendants().ToList();
        var vehicleBranch = append.Children[1].Descendants().ToList();
        Assert.Contains(dealershipBranch, node => node.Index == "appointment_dealership_period_ix");
        Assert.Contains(vehicleBranch, node => node.Index is not null);
        AssertNoSeqScanOnAppointment(plan);
        Assert.Equal(10, plan.Root.ActualRows);
    }

    [Fact(DisplayName = "T9-03 Replay lookup at volume uses the idempotency key index", Explicit = true)]
    public async Task FindByKey__AtCapacityVolume__UsesTheKeyIndex()
    {
        var database = await volume.GetAsync();
        var key = VolumeDatabase.Key(Dealership, Day, Slot, bay: 3);

        var plan = await ExplainAsync("T9-03", database.AppConnectionString, Sql.FindByKey, new { Key = key });

        Assert.Contains(plan.Root.Descendants(), node => node.Index == "appointment_idempotency_key_uq");
        AssertNoSeqScanOnAppointment(plan);
        Assert.Equal(1, plan.Root.ActualRows);
    }

    [Fact(DisplayName = "T9-04 Storage per appointment at volume, compared with C-11 (recorded)", Explicit = true)]
    public async Task Storage__AtCapacityVolume__IsRecordedAgainstC11()
    {
        var database = await volume.GetAsync();
        await using var connection = new NpgsqlConnection(database.OwnerConnectionString);

        var rows = await connection.ExecuteScalarAsync<long>("SELECT count(*) FROM appointment");
        var total = await connection.ExecuteScalarAsync<long>("SELECT pg_total_relation_size('scheduler.appointment')");
        var table = await connection.ExecuteScalarAsync<long>("SELECT pg_table_size('scheduler.appointment')");
        var indexes = (await connection.QueryAsync<(string Name, long Bytes)>(
            """
            SELECT c.relname, pg_relation_size(c.oid)
            FROM pg_index i JOIN pg_class c ON c.oid = i.indexrelid
            WHERE i.indrelid = 'scheduler.appointment'::regclass
            ORDER BY c.relname
            """)).ToList();
        var bytesPerRow = (double)total / rows;
        const int C11Bytes = 1024;

        await VerificationArtifact.WriteAsync("T9-04", new
        {
            Rows = rows,
            LoadSeconds = Math.Round(volume.LoadTime.TotalSeconds, 1),
            TotalBytes = total,
            TableBytes = table,
            IndexBytes = indexes.ToDictionary(index => index.Name, index => index.Bytes),
            BytesPerRow = Math.Round(bytesPerRow),
            TableBytesPerRow = Math.Round((double)table / rows),
            IndexBytesPerRow = Math.Round((double)indexes.Sum(index => index.Bytes) / rows),
            C11Bytes,
            Verdict = bytesPerRow <= C11Bytes ? "within C-11" : "above C-11",
        });

        // A measurement, not a limit: the verdict is recorded and reported (T9 AC 3).
        Assert.Equal(VolumeDatabase.TargetRows, rows);
        Assert.Equal(6, indexes.Count);
    }

    private static void AssertNoSeqScanOnAppointment(Plan plan) => Assert.DoesNotContain(
        plan.Root.Descendants(), node => node.Type == "Seq Scan" && node.Relation == "appointment");

    private static async Task<Plan> ExplainAsync(string testId, string connectionString, string sql, object parameters)
    {
        // The app's role and the app's parameters, so the planner sees what a booking sends.
        await using var connection = new NpgsqlConnection(connectionString);
        var json = await connection.ExecuteScalarAsync<string>(
            new CommandDefinition("EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON) " + sql, parameters, cancellationToken: Cancellation));
        var text = string.Join('\n', await connection.QueryAsync<string>(
            new CommandDefinition("EXPLAIN (ANALYZE, BUFFERS) " + sql, parameters, cancellationToken: Cancellation)));
        var plan = new Plan(PlanNode.Parse(JsonDocument.Parse(json!).RootElement[0].GetProperty("Plan")), text);

        await VerificationArtifact.WriteAsync(
            testId,
            new { Parameters = parameters, Plan = text.Split('\n'), PlanJson = JsonDocument.Parse(json!).RootElement });
        TestContext.Current.SendDiagnosticMessage(text);
        return plan;
    }

    private sealed record Plan(PlanNode Root, string Text);
}
