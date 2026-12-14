using DepIndex.Core.Graph;
using DepIndex.Core.Model;
using DepIndex.Core.Modules;
using DepIndex.Core.Storage;

namespace DepIndex.Core.Queries;

/// <summary>A file the index could not use, or a repo that failed.</summary>
public sealed record ScanGap(string Repo, string? Path, string Status, string? Message);

public sealed record GapReport(IReadOnlyList<Edge> WeakEdges, IReadOnlyList<ScanGap> ScanGaps);

public enum EdgeDirection
{
    /// <summary>Who uses the node.</summary>
    Incoming,

    /// <summary>What the node uses.</summary>
    Outgoing,
}

/// <summary>
/// The one query API of the index. The CLI uses it now; the web API and the MCP tools for Copilot use it later,
/// so all front ends give the same answers.
/// </summary>
public sealed class IndexQueries(IIndexStore store, ModuleCatalog catalog)
{
    public ModuleCatalog Catalog => catalog;

    public bool IsKnownKind(NodeKind kind) => catalog.NodeKinds.Any(k => k.Kind == kind);

    public Task<IReadOnlyList<Node>> SearchAsync(string text, NodeKind? kind = null, int limit = 50, CancellationToken cancellationToken = default) =>
        store.SearchNodesAsync(text, kind, limit, cancellationToken);

    public async Task<IReadOnlyList<Node>> FindAsync(NodeKind kind, string name, string? repo = null, CancellationToken cancellationToken = default) =>
        (await store.FindNodesAsync(kind, name, cancellationToken)).Where(n => repo is null || n.Repo == repo).ToList();

    /// <summary>Direct edges of all nodes with this kind and name.</summary>
    public async Task<IReadOnlyList<Edge>> EdgesAsync(NodeKind kind, string name, EdgeDirection direction, string? repo = null,
        CancellationToken cancellationToken = default)
    {
        var edges = new List<Edge>();
        foreach (var node in await FindAsync(kind, name, repo, cancellationToken))
        {
            edges.AddRange(direction == EdgeDirection.Incoming
                ? await store.GetIncomingEdgesAsync(node.Id, cancellationToken)
                : await store.GetOutgoingEdgesAsync(node.Id, cancellationToken));
        }

        return edges;
    }

    /// <summary>One report per matching node. A copybook defined in three repos gives three reports.</summary>
    public async Task<IReadOnlyList<ImpactReport>> ImpactAsync(NodeKind kind, string name, string? repo = null, int maxDepth = 10,
        CancellationToken cancellationToken = default)
    {
        var reports = new List<ImpactReport>();
        foreach (var node in await FindAsync(kind, name, repo, cancellationToken))
        {
            reports.Add(await ImpactAnalyzer.AnalyzeAsync(store, catalog, node.Id, maxDepth, cancellationToken));
        }

        return reports;
    }

    /// <summary>The versions in use of a node (for example a NuGet package), newest first (D29).</summary>
    public async Task<IReadOnlyList<VersionGroup>> VersionsAsync(NodeKind kind, string name, string? repo = null,
        CancellationToken cancellationToken = default) =>
        VersionGroups.From(await EdgesAsync(kind, name, EdgeDirection.Incoming, repo, cancellationToken));

    public async Task<GapReport> GapsAsync(string? repo = null, int limit = 500, CancellationToken cancellationToken = default)
    {
        var weak = await store.GetWeakEdgesAsync(repo, limit, cancellationToken);
        var repoGaps = (await store.GetReposAsync(cancellationToken: cancellationToken))
            .Where(r => r.Status != RepoStatus.Ok && (repo is null || r.Id == repo))
            .Select(r => new ScanGap(r.Id, null, r.Status.ToLabel(), r.Error));
        var fileGaps = (await store.GetUnparsedFilesAsync(repo, cancellationToken))
            .Select(f => new ScanGap(f.Repo, f.Path, f.Status.ToLabel(), f.Message));
        return new GapReport(weak, repoGaps.Concat(fileGaps).ToList());
    }

    public Task<IReadOnlyList<RepoState>> ReposAsync(CancellationToken cancellationToken = default) =>
        store.GetReposAsync(cancellationToken: cancellationToken);
}
