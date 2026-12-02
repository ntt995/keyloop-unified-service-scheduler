using System.Text.Json;

namespace Keyloop.Scheduler.Persistence.Tests.Volume;

/// <summary>One node of an <c>EXPLAIN (FORMAT JSON)</c> plan, with the fields the volume tests check.</summary>
internal sealed record PlanNode(string Type, string? Relation, string? Index, double? ActualRows, IReadOnlyList<PlanNode> Children)
{
    public static PlanNode Parse(JsonElement node) => new(
        node.GetProperty("Node Type").GetString()!,
        node.TryGetProperty("Relation Name", out var relation) ? relation.GetString() : null,
        node.TryGetProperty("Index Name", out var index) ? index.GetString() : null,
        node.TryGetProperty("Actual Rows", out var rows) ? rows.GetDouble() : null,
        node.TryGetProperty("Plans", out var plans) ? [.. plans.EnumerateArray().Select(Parse)] : []);

    public static PlanNode? Find(PlanNode root, Func<PlanNode, bool> match) => root.Descendants().FirstOrDefault(match);

    /// <summary>This node and every node below it, parents first.</summary>
    public IEnumerable<PlanNode> Descendants() => Children.SelectMany(child => child.Descendants()).Prepend(this);
}
