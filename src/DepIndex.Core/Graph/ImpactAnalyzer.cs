using DepIndex.Core.Model;
using DepIndex.Core.Modules;

namespace DepIndex.Core.Graph;

/// <summary>One node that a change reaches.</summary>
/// <param name="Edges">The edges from this node to the previous node on the path (the proof).</param>
/// <param name="Path">Node ids from the changed node to this node.</param>
/// <param name="Confidence">The weakest confidence on the path.</param>
/// <param name="Stale">True when any edge on the path is stale.</param>
public sealed record ImpactItem(Node Node, int Distance, IReadOnlyList<Edge> Edges, IReadOnlyList<string> Path, Confidence Confidence, bool Stale);

public sealed record ImpactReport(Node Target, ImpactRule Rule, IReadOnlyList<ImpactItem> Items);

/// <summary>
/// Walks the incoming edges from a changed node, breadth first, with the impact rule of the changed node's kind.
/// The first (shortest) path to a node wins; each node appears one time.
/// </summary>
public static class ImpactAnalyzer
{
    public static async Task<ImpactReport> AnalyzeAsync(IGraphReader graph, ModuleCatalog catalog, string nodeId,
        int maxDepth = 10, CancellationToken cancellationToken = default)
    {
        var target = await graph.GetNodeAsync(nodeId, cancellationToken)
            ?? throw new KeyNotFoundException($"Node '{nodeId}' is not in the index.");
        var rule = catalog.RuleFor(target.Kind);

        var items = new List<ImpactItem>();
        var visited = new HashSet<string> { target.Id };
        var queue = new Queue<(Node Node, int Depth, IReadOnlyList<string> Path, Confidence Confidence, bool Stale)>();
        queue.Enqueue((target, 0, [target.Id], Confidence.Exact, false));

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            var incoming = await graph.GetIncomingEdgesAsync(current.Node.Id, cancellationToken);

            foreach (var group in incoming.Where(e => rule.Follows(e.Kind)).GroupBy(e => e.FromId))
            {
                if (!visited.Add(group.Key) || await graph.GetNodeAsync(group.Key, cancellationToken) is not { } source)
                {
                    continue;
                }

                var edges = group.ToList();
                var confidence = (Confidence)Math.Max((int)current.Confidence, edges.Min(e => (int)e.Confidence));
                var stale = current.Stale || edges.All(e => e.Stale);
                var path = current.Path.Append(source.Id).ToList();
                var item = new ImpactItem(source, current.Depth + 1, edges, path, confidence, stale);
                items.Add(item);

                if (rule.WalkThrough.Contains(source.Kind) && item.Distance < maxDepth)
                {
                    queue.Enqueue((source, item.Distance, path, confidence, stale));
                }
            }
        }

        return new ImpactReport(target, rule, items);
    }
}
