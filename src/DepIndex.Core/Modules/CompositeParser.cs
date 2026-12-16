using DepIndex.Core.Parsing;

namespace DepIndex.Core.Modules;

/// <summary>
/// Runs several parsers on one file and joins their results. The id and the version contain those of every part, so
/// a change in one part gives a new parse key (D35).
/// </summary>
internal sealed class CompositeParser(IReadOnlyList<IDependencyParser> parts) : IDependencyParser
{
    public string Id { get; } = string.Join('+', parts.Select(p => p.Id));

    public string Version { get; } = string.Join('+', parts.Select(p => p.Version));

    public bool CanParse(string path) => parts.Any(p => p.CanParse(path));

    public ParseResult Parse(SourceFile file)
    {
        var results = parts.Select(p => p.Parse(file)).ToList();
        return new ParseResult(
            results.SelectMany(r => r.Definitions).ToList(),
            results.SelectMany(r => r.References).ToList(),
            results.SelectMany(r => r.Warnings).ToList());
    }
}
