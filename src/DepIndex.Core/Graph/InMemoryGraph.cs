using DepIndex.Core.Linking;
using DepIndex.Core.Model;

namespace DepIndex.Core.Graph;

/// <summary>A graph in memory. Used in tests and for small indexes.</summary>
public sealed class InMemoryGraph : IGraphReader
{
    private readonly Dictionary<string, Node> _nodes;
    private readonly ILookup<string, Edge> _incoming;
    private readonly ILookup<string, Edge> _outgoing;
    private readonly IReadOnlyList<Edge> _edges;

    public InMemoryGraph(LinkedGraph graph)
    {
        _nodes = graph.Nodes.ToDictionary(n => n.Id);
        _edges = graph.Edges;
        _incoming = graph.Edges.ToLookup(e => e.ToId);
        _outgoing = graph.Edges.ToLookup(e => e.FromId);
    }

    public Task<Node?> GetNodeAsync(string id, CancellationToken cancellationToken = default) =>
        Task.FromResult(_nodes.GetValueOrDefault(id));

    public Task<IReadOnlyList<Node>> FindNodesAsync(NodeKind kind, string name, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Node>>(_nodes.Values
            .Where(n => n.Kind == kind && n.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList());

    public Task<IReadOnlyList<Node>> SearchNodesAsync(string text, NodeKind? kind = null, int limit = 50, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Node>>(_nodes.Values
            .Where(n => (kind is null || n.Kind == kind) && n.Name.Contains(text, StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n.Name, StringComparer.Ordinal).ThenBy(n => n.Id, StringComparer.Ordinal)
            .Take(limit).ToList());

    public Task<IReadOnlyList<Edge>> GetIncomingEdgesAsync(string nodeId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Edge>>(_incoming[nodeId].ToList());

    public Task<IReadOnlyList<Edge>> GetOutgoingEdgesAsync(string nodeId, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Edge>>(_outgoing[nodeId].ToList());

    public Task<IReadOnlyList<Edge>> GetWeakEdgesAsync(string? repo = null, int limit = 500, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Edge>>(_edges
            .Where(e => (e.Confidence >= Confidence.Ambiguous || e.Stale) && (repo is null || e.Evidence.Repo == repo))
            .Take(limit).ToList());
}
