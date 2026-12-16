using DepIndex.Core.Model;
using DepIndex.Core.Parsing;

namespace DepIndex.Core.Modules;

/// <summary>Metadata of a node kind.</summary>
/// <param name="IsGlobal">True when the name is unique in the organisation (a DB2 table, a dataset, a NuGet package).
/// A global node has no definition in a repo; references create it. False when a repo defines the symbol.</param>
/// <param name="RepoLocal">True when a reference can only point into its own repo (for example a .NET ProjectReference).
/// The linker then does not look in shared repos or elsewhere: a missing target stays unresolved (D31).</param>
public sealed record NodeKindInfo(NodeKind Kind, bool IsGlobal, string Description, bool RepoLocal = false);

/// <summary>How a change to a node of <see cref="Target"/> kind spreads through the graph.</summary>
/// <param name="Follow">Incoming edge kinds to follow. An empty list follows all edge kinds.</param>
/// <param name="WalkThrough">Node kinds where the walk continues. At other kinds the walk stops.</param>
public sealed record ImpactRule(NodeKind Target, IReadOnlyCollection<EdgeKind> Follow, IReadOnlyCollection<NodeKind> WalkThrough)
{
    public bool Follows(EdgeKind edge) => Follow.Count == 0 || Follow.Contains(edge);
}

/// <summary>
/// A language or technology plug-in: its parsers, its node kinds and its impact rules.
/// Add a module to support a new language without a change in Core.
/// </summary>
public interface IIndexModule
{
    string Name { get; }

    IReadOnlyList<IDependencyParser> Parsers { get; }

    /// <summary>
    /// Parsers that read a file in addition to the first matching entry of <see cref="Parsers"/> (D35). They can
    /// only add to the result of the file, never replace it.
    /// </summary>
    IReadOnlyList<IDependencyParser> SupplementaryParsers => [];

    IReadOnlyList<NodeKindInfo> NodeKinds { get; }

    IReadOnlyList<ImpactRule> ImpactRules { get; }
}
