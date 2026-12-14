namespace DepIndex.Core.Model;

/// <summary>Where an edge comes from: the proof in the source.</summary>
public sealed record Evidence(string Repo, string Path, int Line, string Commit);

/// <summary>A node in the dependency graph.</summary>
/// <param name="Id">Stable id: "kind:NAME@repo" for repo-scoped nodes, "kind:NAME" for global nodes, "kind:NAME@?" for unresolved nodes.</param>
public sealed record Node(string Id, NodeKind Kind, string Name, string? Repo, string? Path, bool Resolved);

/// <summary>A directed dependency: <see cref="FromId"/> uses <see cref="ToId"/>.</summary>
public sealed record Edge(
    string FromId,
    string ToId,
    EdgeKind Kind,
    Evidence Evidence,
    Confidence Confidence,
    bool Stale,
    IReadOnlyDictionary<string, string> Attributes);

public static class NodeIds
{
    public static string Scoped(NodeKind kind, string name, string repo) => $"{kind}:{name}@{repo}";
    public static string Global(NodeKind kind, string name) => $"{kind}:{name}";
    public static string Unresolved(NodeKind kind, string name) => $"{kind}:{name}@?";
}
