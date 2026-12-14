using DepIndex.Core.Model;
using DepIndex.Core.Modules;
using DepIndex.Core.Parsing;
using DepIndex.Core.Storage;

namespace DepIndex.Core.Linking;

/// <summary>The stored parse result of one file.</summary>
/// <param name="Stale">True when the latest version of the file did not parse and this is the result of an older version.</param>
public sealed record FileParse(string Repo, string Path, string Commit, bool Stale, ParseResult Result);

public sealed class LinkOptions
{
    /// <summary>Repos that hold shared copybooks or programs, in order of preference.</summary>
    public List<string> SharedRepos { get; set; } = [];
}

public sealed record LinkedGraph(IReadOnlyList<Node> Nodes, IReadOnlyList<Edge> Edges);

/// <summary>
/// Turns the parse results of all files into one graph. Resolution order for a repo-scoped name:
/// same repo (exact) → shared repos (exact) → one match elsewhere (inferred) → several matches (ambiguous, link to all)
/// → no match (unresolved node).
/// </summary>
public static class Linker
{
    /// <summary>Rebuilds all nodes and edges in the store from its stored parse results.</summary>
    public static async Task<LinkedGraph> RebuildAsync(IIndexStore store, ModuleCatalog catalog, LinkOptions options,
        CancellationToken cancellationToken = default)
    {
        var graph = Link(await store.GetAllParsesAsync(cancellationToken), catalog, options);
        await store.ReplaceGraphAsync(graph, cancellationToken);
        return graph;
    }

    public static LinkedGraph Link(IEnumerable<FileParse> files, ModuleCatalog catalog, LinkOptions options)
    {
        var fileList = files.ToList();
        var nodes = new Dictionary<string, Node>();
        var definitions = new Dictionary<SymbolKey, List<Node>>(IgnoreCase.Instance);

        foreach (var file in fileList)
        {
            foreach (var definition in file.Result.Definitions)
            {
                var node = DefinedNode(definition.Key, file, catalog);
                if (nodes.TryAdd(node.Id, node))
                {
                    if (!definitions.TryGetValue(definition.Key, out var list))
                    {
                        definitions[definition.Key] = list = [];
                    }

                    list.Add(node);
                }
            }
        }

        var edges = new List<Edge>();
        foreach (var file in fileList)
        {
            foreach (var reference in file.Result.References)
            {
                var from = DefinedNode(reference.From, file, catalog);
                nodes.TryAdd(from.Id, from);

                var evidence = new Evidence(file.Repo, file.Path, reference.Line, file.Commit);
                foreach (var (target, resolution) in Resolve(reference, file.Repo, definitions, catalog, options))
                {
                    nodes.TryAdd(target.Id, target);
                    var confidence = (Confidence)Math.Max((int)reference.Confidence, (int)resolution);
                    edges.Add(new Edge(from.Id, target.Id, reference.Edge, evidence, confidence, file.Stale, reference.Attributes));
                }
            }
        }

        return new LinkedGraph(nodes.Values.ToList(), edges);
    }

    private static Node GlobalNode(SymbolKey key) =>
        new(NodeIds.Global(key.Kind, key.Name), key.Kind, key.Name, null, null, Resolved: true);

    private static Node DefinedNode(SymbolKey key, FileParse file, ModuleCatalog catalog) =>
        catalog.IsGlobal(key.Kind)
            ? GlobalNode(key)
            : new Node(NodeIds.Scoped(key.Kind, key.Name, file.Repo), key.Kind, key.Name, file.Repo, file.Path, Resolved: true);

    private static IEnumerable<(Node Node, Confidence Resolution)> Resolve(SymbolReference reference, string repo,
        Dictionary<SymbolKey, List<Node>> definitions, ModuleCatalog catalog, LinkOptions options)
    {
        var target = reference.Target;
        if (reference.Confidence == Confidence.Unresolved)
        {
            return [(UnresolvedNode(target), Confidence.Unresolved)];
        }

        if (catalog.IsGlobal(target.Kind))
        {
            return [(GlobalNode(target), Confidence.Exact)];
        }

        var candidates = definitions.GetValueOrDefault(target) ?? [];
        var sameRepo = candidates.Where(n => n.Repo == repo).ToList();
        if (sameRepo.Count > 0)
        {
            return sameRepo.Select(n => (n, Confidence.Exact));
        }

        if (catalog.IsRepoLocal(target.Kind))
        {
            return [(UnresolvedNode(target), Confidence.Unresolved)];
        }

        foreach (var shared in options.SharedRepos)
        {
            var match = candidates.FirstOrDefault(n => n.Repo == shared);
            if (match is not null)
            {
                return [(match, Confidence.Exact)];
            }
        }

        return candidates.Count switch
        {
            0 => [(UnresolvedNode(target), Confidence.Unresolved)],
            1 => [(candidates[0], Confidence.Inferred)],
            _ => candidates.Select(n => (n, Confidence.Ambiguous)),
        };
    }

    /// <summary>Names match without case, as queries do (D30): "Lib" and "lib" are one folder on Windows.</summary>
    private sealed class IgnoreCase : IEqualityComparer<SymbolKey>
    {
        public static readonly IgnoreCase Instance = new();

        public bool Equals(SymbolKey x, SymbolKey y) => x.Kind == y.Kind && string.Equals(x.Name, y.Name, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode(SymbolKey key) => HashCode.Combine(key.Kind, StringComparer.OrdinalIgnoreCase.GetHashCode(key.Name));
    }

    private static Node UnresolvedNode(SymbolKey target) =>
        new(NodeIds.Unresolved(target.Kind, target.Name), target.Kind, target.Name, null, null, Resolved: false);
}
