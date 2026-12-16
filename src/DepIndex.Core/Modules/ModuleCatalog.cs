using DepIndex.Core.Model;
using DepIndex.Core.Parsing;

namespace DepIndex.Core.Modules;

/// <summary>
/// All loaded modules, combined. The first parser that accepts a path wins; the supplementary parsers that accept
/// it read the file too (D35).
/// </summary>
public sealed class ModuleCatalog
{
    private readonly Dictionary<NodeKind, NodeKindInfo> _kinds = [];
    private readonly Dictionary<NodeKind, ImpactRule> _rules = [];

    public ModuleCatalog(IEnumerable<IIndexModule> modules)
    {
        Modules = modules.ToList();
        Parsers = Modules.SelectMany(m => m.Parsers).ToList();
        SupplementaryParsers = Modules.SelectMany(m => m.SupplementaryParsers).ToList();
        foreach (var info in Modules.SelectMany(m => m.NodeKinds))
        {
            _kinds[info.Kind] = info;
        }

        foreach (var rule in Modules.SelectMany(m => m.ImpactRules))
        {
            _rules[rule.Target] = rule;
        }
    }

    public IReadOnlyList<IIndexModule> Modules { get; }

    public IReadOnlyList<IDependencyParser> Parsers { get; }

    public IReadOnlyList<IDependencyParser> SupplementaryParsers { get; }

    public IEnumerable<NodeKindInfo> NodeKinds => _kinds.Values;

    /// <summary>One parser for the file, or null when nothing reads it. Several matches give a combined parser.</summary>
    public IDependencyParser? ParserFor(string path)
    {
        List<IDependencyParser> matches = [];
        if (Parsers.FirstOrDefault(p => p.CanParse(path)) is { } primary)
        {
            matches.Add(primary);
        }

        matches.AddRange(SupplementaryParsers.Where(p => p.CanParse(path)));
        return matches.Count switch
        {
            0 => null,
            1 => matches[0],
            _ => new CompositeParser(matches),
        };
    }

    public bool IsGlobal(NodeKind kind) => _kinds.TryGetValue(kind, out var info) && info.IsGlobal;

    public bool IsRepoLocal(NodeKind kind) => _kinds.TryGetValue(kind, out var info) && info.RepoLocal;

    /// <summary>The rule for a kind. A kind without a rule follows all incoming edges, one level deep.</summary>
    public ImpactRule RuleFor(NodeKind kind) => _rules.TryGetValue(kind, out var rule) ? rule : new ImpactRule(kind, [], []);
}
