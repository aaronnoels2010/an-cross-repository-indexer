using System.Text;
using System.Text.Json;
using DepIndex.Core.Model;
using DepIndex.Core.Parsing;
using static DepIndex.DotNet.DotNetKinds;

namespace DepIndex.DotNet;

/// <summary>
/// Reads packages.lock.json: the versions NuGet resolved, also the transitive ones (risk R2, open question Q2).
/// The project file of the same folder defines the project, so this file only adds references to it (D24).
/// </summary>
public sealed class LockFileParser : IDependencyParser
{
    public string Id => "nuget-lock";

    public string Version => "1";

    public bool CanParse(string path) => Path.GetFileName(path).Equals("packages.lock.json", StringComparison.OrdinalIgnoreCase);

    public ParseResult Parse(SourceFile file)
    {
        var project = ProjectKey(file.Path);
        var references = ReadEntries(Encoding.UTF8.GetBytes(file.Text))
            .Where(e => !e.Type.Equals("Project", StringComparison.OrdinalIgnoreCase))
            .GroupBy(e => (Package: e.Package.ToLowerInvariant(), e.Resolved, Transitive: !e.Type.Equals("Direct", StringComparison.OrdinalIgnoreCase)))
            .Select(g => new SymbolReference(project, References, PackageKey(g.Key.Package), g.First().Line,
                Confidence.Exact, Attributes(g.Key.Resolved, g.Key.Transitive, g.First().Requested, g.Select(e => e.Framework))))
            .ToList();
        return new ParseResult([], references, []);
    }

    private static Dictionary<string, string> Attributes(string resolved, bool transitive, string? requested, IEnumerable<string> frameworks)
    {
        var attributes = new Dictionary<string, string>
        {
            [DotNetKinds.Attributes.Resolved] = resolved,
            [DotNetKinds.Attributes.Framework] = string.Join(',', frameworks.Distinct()),
        };
        if (requested is not null)
        {
            attributes[DotNetKinds.Attributes.Requested] = requested;
        }

        if (transitive)
        {
            attributes[DotNetKinds.Attributes.Transitive] = "true";
        }

        return attributes;
    }

    private sealed record Entry(string Framework, string Package, int Line)
    {
        public string Type { get; set; } = string.Empty;
        public string Resolved { get; set; } = string.Empty;
        public string? Requested { get; set; }
    }

    /// <summary>
    /// One pass with a token reader, because only the reader knows where a property starts: the line of a package must
    /// be the line of its own entry, not of a package that lists it as a dependency.
    /// Layout: root → "dependencies" (depth 1) → framework (2) → package (3) → fields (4).
    /// </summary>
    private static List<Entry> ReadEntries(byte[] json)
    {
        var entries = new List<Entry>();
        var reader = new Utf8JsonReader(json, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        string? section = null, framework = null;
        Entry? entry = null;
        var lines = new LineCounter(json);
        while (reader.Read())
        {
            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                continue;
            }

            var name = reader.GetString()!;
            switch (reader.CurrentDepth)
            {
                case 1:
                    section = name;
                    break;
                case 2 when section == "dependencies":
                    framework = name;
                    break;
                case 3 when section == "dependencies":
                    entry = new Entry(framework!, name, lines.LineAt(reader.TokenStartIndex));
                    entries.Add(entry);
                    break;
                case 4 when section == "dependencies" && entry is not null && reader.Read() && reader.TokenType == JsonTokenType.String:
                    var value = reader.GetString()!;
                    switch (name)
                    {
                        case "type": entry.Type = value; break;
                        case "resolved": entry.Resolved = value; break;
                        case "requested": entry.Requested = value; break;
                    }

                    break;
            }
        }

        return entries;
    }

    /// <summary>Line numbers for increasing byte offsets, without scanning the file again for each one.</summary>
    private sealed class LineCounter(byte[] text)
    {
        private long _offset;
        private int _line = 1;

        public int LineAt(long offset)
        {
            _line += text.AsSpan((int)_offset, (int)(offset - _offset)).Count((byte)'\n');
            _offset = offset;
            return _line;
        }
    }
}
