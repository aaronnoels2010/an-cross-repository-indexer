using DepIndex.Core.Modules;
using DepIndex.Core.Parsing;

namespace DepIndex.Keywords;

/// <summary>
/// Finds configured words, such as service names, repo names and method names, in the files of all repos (decision D35).
/// Add terms in the "keywords" section of depindex.json.
/// </summary>
public sealed class KeywordsModule(KeywordOptions? options = null) : IIndexModule
{
    public string Name => "keywords";

    public IReadOnlyList<IDependencyParser> Parsers { get; } = [];

    public IReadOnlyList<IDependencyParser> SupplementaryParsers { get; } = [new KeywordParser(options)];

    public IReadOnlyList<NodeKindInfo> NodeKinds { get; } =
    [
        new(KeywordKinds.Keyword, IsGlobal: true, "Configured term (word, name or phrase) that files mention"),
        new(KeywordKinds.SourceFile, IsGlobal: false, "File that mentions a configured term, named by its path"),
    ];

    /// <summary>A keyword reaches the files that mention it. Those files are the end of the walk.</summary>
    public IReadOnlyList<ImpactRule> ImpactRules { get; } = [new(KeywordKinds.Keyword, Follow: [KeywordKinds.Mentions], WalkThrough: [])];
}
