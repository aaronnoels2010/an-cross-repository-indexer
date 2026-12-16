using System.Buffers;
using System.Text.Json;
using DepIndex.Core.Model;
using DepIndex.Core.Parsing;
using DepIndex.Core.Text;

namespace DepIndex.Keywords;

/// <summary>
/// Finds configured terms in the text and in the path of a file (D35). It is a supplementary parser: it reads files that
/// another parser reads too, for example a .csproj. A match is a text match, so its confidence is inferred.
/// </summary>
public sealed class KeywordParser(KeywordOptions? options = null) : IDependencyParser
{
    private readonly KeywordOptions _options = options ?? new KeywordOptions();
    private readonly TermIndex _index = new((options ?? new KeywordOptions()).Terms);

    public string Id => "keywords";

    public string Version { get; } = $"1.{Fingerprint(options ?? new KeywordOptions())}";

    public bool CanParse(string path)
    {
        if (_options.Terms.Count == 0 || !_options.Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        var folders = path.Split('/', '\\')[..^1];
        return !folders.Any(folder => _options.IgnoredFolders.Contains(folder, StringComparer.OrdinalIgnoreCase));
    }

    public ParseResult Parse(SourceFile file)
    {
        var path = file.Path.Replace('\\', '/');
        var owner = new SymbolKey(KeywordKinds.SourceFile, path);
        var extension = Path.GetExtension(path);
        var applies = _options.Terms.Select(t => t.AppliesTo(extension)).ToArray();
        var inText = _index.FindAll(file.Text, applies);
        Hit?[]? inPath = null;
        var references = new List<SymbolReference>();

        for (var t = 0; t < _options.Terms.Count; t++)
        {
            if (!applies[t])
            {
                continue;
            }

            var hit = inText[t] ?? ((inPath ??= _index.FindAll(path, applies))[t] is { } byPath ? byPath with { Place = KeywordKinds.Attributes.InPath } : null);
            if (hit is not { } found)
            {
                continue;
            }

            references.Add(new SymbolReference(owner, KeywordKinds.Mentions, new SymbolKey(KeywordKinds.Keyword, _options.Terms[t].Name), found.Line, Confidence.Inferred,
                new Dictionary<string, string>
                {
                    [KeywordKinds.Attributes.Match] = found.Match,
                    [KeywordKinds.Attributes.Occurrences] = found.Count.ToString(),
                    [KeywordKinds.Attributes.In] = found.Place,
                }));
        }

        return references.Count == 0
            ? ParseResult.Empty
            : new ParseResult([new SymbolDefinition(KeywordKinds.SourceFile, path, 1)], references, []);
    }

    private readonly record struct Hit(int Line, string Match, int Count, string Place = KeywordKinds.Attributes.InText);

    /// <summary>
    /// One search for all spellings of all terms (D37): the cost of a file does not grow with the number of terms, and a
    /// file without any term is passed once. Per term the result is the first place of any spelling and the number of
    /// places of all spellings; the places of one spelling do not overlap.
    /// </summary>
    private sealed class TermIndex
    {
        private readonly int _termCount;
        private readonly (int Term, string Text)[] _spellings;
        private readonly SearchValues<string>? _search;
        private readonly Dictionary<char, int[]> _byFirstChar;

        public TermIndex(IReadOnlyList<KeywordTerm> terms)
        {
            _termCount = terms.Count;
            _spellings = terms.SelectMany((term, t) => term.Spellings.Select(s => (t, s))).ToArray();
            _search = _spellings.Length == 0
                ? null
                : SearchValues.Create(_spellings.Select(s => s.Text).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), StringComparison.OrdinalIgnoreCase);
            _byFirstChar = Enumerable.Range(0, _spellings.Length)
                .GroupBy(i => char.ToUpperInvariant(_spellings[i].Text[0]))
                .ToDictionary(g => g.Key, g => g.ToArray());
        }

        public Hit?[] FindAll(string text, bool[] applies)
        {
            var hits = new Hit?[_termCount];
            if (_search is null)
            {
                return hits;
            }

            var first = new int[_termCount];
            var length = new int[_termCount];
            var count = new int[_termCount];
            var nextFree = new int[_spellings.Length];
            Array.Fill(first, -1);

            var span = text.AsSpan();
            for (var offset = 0; offset < span.Length;)
            {
                var found = span[offset..].IndexOfAny(_search);
                if (found < 0)
                {
                    break;
                }

                var at = offset + found;
                if (_byFirstChar.TryGetValue(char.ToUpperInvariant(span[at]), out var candidates))
                {
                    foreach (var i in candidates)
                    {
                        var (t, spelling) = _spellings[i];
                        if (!applies[t] || at < nextFree[i] || !span[at..].StartsWith(spelling, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        count[t]++;
                        nextFree[i] = at + spelling.Length;
                        if (first[t] < 0)
                        {
                            (first[t], length[t]) = (at, spelling.Length);
                        }
                    }
                }

                offset = at + 1;
            }

            for (var t = 0; t < _termCount; t++)
            {
                if (first[t] >= 0)
                {
                    hits[t] = new Hit(span[..first[t]].Count('\n') + 1, text.Substring(first[t], length[t]), count[t]);
                }
            }

            return hits;
        }
    }

    private static string Fingerprint(KeywordOptions options) =>
        Hashing.Sha256Hex(JsonSerializer.Serialize(options))[..12];
}
