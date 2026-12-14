using System.Text.Json.Serialization;
using DepIndex.Core.Model;

namespace DepIndex.Core.Parsing;

/// <summary>A source file as text, ready for a parser.</summary>
public sealed record SourceFile(string Repo, string Path, string Text);

/// <summary>A kind plus a name. Names are upper case for mainframe artefacts.</summary>
public readonly record struct SymbolKey(NodeKind Kind, string Name)
{
    public override string ToString() => $"{Kind}:{Name}";
}

/// <summary>A symbol that a file defines, for example a program or a copybook.</summary>
public sealed record SymbolDefinition(NodeKind Kind, string Name, int Line)
{
    [JsonIgnore]
    public SymbolKey Key => new(Kind, Name);
}

/// <summary>A dependency from a symbol in this file to a symbol somewhere in the organisation.</summary>
/// <param name="From">A symbol that the same file defines.</param>
/// <param name="Target">The referenced symbol. The linker resolves it to a node.</param>
public sealed record SymbolReference(
    SymbolKey From,
    EdgeKind Edge,
    SymbolKey Target,
    int Line,
    Confidence Confidence,
    IReadOnlyDictionary<string, string> Attributes)
{
    public static readonly IReadOnlyDictionary<string, string> NoAttributes = new Dictionary<string, string>();
}

/// <summary>What a parser found in one file.</summary>
public sealed record ParseResult(
    IReadOnlyList<SymbolDefinition> Definitions,
    IReadOnlyList<SymbolReference> References,
    IReadOnlyList<string> Warnings)
{
    public static readonly ParseResult Empty = new([], [], []);
}

/// <summary>Turns one source file into definitions and references. Must be pure: no I/O, no build.</summary>
public interface IDependencyParser
{
    /// <summary>Unique id, for example "cobol".</summary>
    string Id { get; }

    /// <summary>Change this value when the output changes. The parse cache uses it.</summary>
    string Version { get; }

    /// <summary>Decides from the path only, so the crawler does not download files it cannot use.</summary>
    bool CanParse(string path);

    ParseResult Parse(SourceFile file);
}
