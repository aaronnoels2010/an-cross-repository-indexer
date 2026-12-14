using DepIndex.Core.Model;

namespace DepIndex.Core.Graph;

/// <summary>Read access to the linked graph. Every store implements it, so queries work on any store.</summary>
public interface IGraphReader
{
    Task<Node?> GetNodeAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>Nodes with exactly this kind and name. Case is ignored. One per defining repo, plus an unresolved node if any.</summary>
    Task<IReadOnlyList<Node>> FindNodesAsync(NodeKind kind, string name, CancellationToken cancellationToken = default);

    /// <summary>Nodes of a kind (optional) whose name contains the text. Case is ignored.</summary>
    Task<IReadOnlyList<Node>> SearchNodesAsync(string text, NodeKind? kind = null, int limit = 50, CancellationToken cancellationToken = default);

    /// <summary>Edges that point to the node: the users of the node.</summary>
    Task<IReadOnlyList<Edge>> GetIncomingEdgesAsync(string nodeId, CancellationToken cancellationToken = default);

    /// <summary>Edges that start at the node: what the node uses.</summary>
    Task<IReadOnlyList<Edge>> GetOutgoingEdgesAsync(string nodeId, CancellationToken cancellationToken = default);

    /// <summary>Unresolved nodes and edges with a weak confidence or a stale flag, for the gaps report.</summary>
    Task<IReadOnlyList<Edge>> GetWeakEdgesAsync(string? repo = null, int limit = 500, CancellationToken cancellationToken = default);
}
