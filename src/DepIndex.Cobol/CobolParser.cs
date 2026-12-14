using DepIndex.Cobol.Lexing;
using DepIndex.Core.Model;
using DepIndex.Core.Parsing;

namespace DepIndex.Cobol;

/// <summary>Finds definitions and dependencies in COBOL programs and copybooks.</summary>
public sealed class CobolParser(CobolOptions? options = null) : IDependencyParser
{
    private readonly CobolOptions _options = options ?? new CobolOptions();

    public string Id => "cobol";

    public string Version { get; } = $"2.{OptionsFingerprint.Of(options ?? new CobolOptions())}";

    public bool CanParse(string path) => _options.IsProgram(path) || _options.IsCopybook(path);

    public ParseResult Parse(SourceFile file)
    {
        var source = CobolNormalizer.Normalize(file.Text);
        var tokens = Tokenizer.Tokenize(source.Lines);
        var owner = FindOwner(file, tokens);
        var context = new Context(owner.Key, tokens, VariableValues.Collect(tokens), _options);

        foreach (var include in source.MemberIncludes)
        {
            context.Add(MainframeKinds.Includes, MainframeKinds.Copybook, include.Name, include.Line, Confidence.Exact,
                new() { ["via"] = include.Via });
        }

        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token.Is("COPY"))
            {
                AddCopy(context, i);
            }
            else if (token.Is("CALL"))
            {
                AddProgramTarget(context, i + 1, token.Line, "call");
            }
            else if (token.Is("EXEC") && i + 1 < tokens.Count && tokens[i + 1].Is("CICS"))
            {
                AddCics(context, i + 2);
                i = EndOfExec(tokens, i);
            }
            else if (token.Is("EXEC") && i + 1 < tokens.Count && tokens[i + 1].Is("SQL"))
            {
                AddSql(context, i + 2, token.Line);
                i = EndOfExec(tokens, i);
            }
        }

        return new ParseResult([owner], context.References, []);
    }

    private SymbolDefinition FindOwner(SourceFile file, List<Token> tokens)
    {
        var fileName = Path.GetFileNameWithoutExtension(file.Path).ToUpperInvariant();
        if (_options.IsCopybook(file.Path))
        {
            return new SymbolDefinition(MainframeKinds.Copybook, fileName, 1);
        }

        for (var i = 0; i + 2 < tokens.Count; i++)
        {
            if (tokens[i].Is("PROGRAM-ID") && tokens[i + 1].Type == TokenType.Period)
            {
                return new SymbolDefinition(MainframeKinds.Program, tokens[i + 2].Text.ToUpperInvariant(), tokens[i].Line);
            }
        }

        return new SymbolDefinition(MainframeKinds.Program, fileName, 1);
    }

    /// <summary>COPY name [OF|IN library] [REPLACING ...] .</summary>
    private static void AddCopy(Context context, int at)
    {
        var tokens = context.Tokens;
        if (at + 1 >= tokens.Count || tokens[at + 1].Type is not (TokenType.Word or TokenType.Literal))
        {
            return;
        }

        var attributes = new Dictionary<string, string> { ["via"] = "copy" };
        var next = at + 2;
        if (next + 1 < tokens.Count && (tokens[next].Is("OF") || tokens[next].Is("IN")))
        {
            attributes["library"] = tokens[next + 1].Text.ToUpperInvariant();
            next += 2;
        }

        for (var j = next; j < tokens.Count && tokens[j].Type != TokenType.Period; j++)
        {
            if (tokens[j].Is("REPLACING"))
            {
                attributes["replacing"] = "true";
                break;
            }
        }

        context.Add(MainframeKinds.Includes, MainframeKinds.Copybook, tokens[at + 1].Text, tokens[at].Line, Confidence.Exact, attributes);
    }

    /// <summary>EXEC SQL ... END-EXEC: INCLUDE gives a copybook, other statements give table reads and writes.</summary>
    private static void AddSql(Context context, int from, int line)
    {
        var statement = WithoutSqlComments(context.Tokens.Skip(from).TakeWhile(t => !t.Is("END-EXEC")));
        if (statement.Count >= 2 && statement[0].Is("INCLUDE"))
        {
            context.Add(MainframeKinds.Includes, MainframeKinds.Copybook, statement[1].Text, line, Confidence.Exact,
                new() { ["via"] = "sql-include" });
            return;
        }

        foreach (var use in SqlTables.Find(statement))
        {
            context.Add(use.IsWrite ? MainframeKinds.Writes : MainframeKinds.Reads, MainframeKinds.Db2Table, use.Table, line,
                Confidence.Exact, new() { ["verb"] = use.Verb });
        }
    }

    /// <summary>The index of END-EXEC, so the main loop does not read SQL or CICS text as COBOL (for example SQL CALL).</summary>
    private static int EndOfExec(List<Token> tokens, int from)
    {
        var end = tokens.FindIndex(from, t => t.Is("END-EXEC"));
        return end < 0 ? tokens.Count : end;
    }

    /// <summary>Removes "--" SQL comments: the marker and the rest of its line.</summary>
    private static List<Token> WithoutSqlComments(IEnumerable<Token> tokens)
    {
        var result = new List<Token>();
        var commentLine = -1;
        foreach (var token in tokens)
        {
            if (token.Type == TokenType.Word && token.Text.StartsWith("--", StringComparison.Ordinal))
            {
                commentLine = token.Line;
            }

            if (token.Line != commentLine)
            {
                result.Add(token);
            }
        }

        return result;
    }

    /// <summary>EXEC CICS LINK|XCTL ... PROGRAM(name) ... END-EXEC.</summary>
    private static void AddCics(Context context, int from)
    {
        var tokens = context.Tokens;
        string? command = null;
        for (var j = from; j < tokens.Count && !tokens[j].Is("END-EXEC"); j++)
        {
            if (command is null && (tokens[j].Is("LINK") || tokens[j].Is("XCTL")))
            {
                command = tokens[j].Text.ToLowerInvariant();
            }
            else if (command is not null && tokens[j].Is("PROGRAM") && j + 2 < tokens.Count && tokens[j + 1].IsSymbol('('))
            {
                AddProgramTarget(context, j + 2, tokens[from - 2].Line, "cics-" + command);
                return;
            }
        }
    }

    /// <summary>A literal is a static target. A data item is resolved through its known values.</summary>
    private static void AddProgramTarget(Context context, int at, int line, string via)
    {
        if (at >= context.Tokens.Count)
        {
            return;
        }

        var target = context.Tokens[at];
        if (target.Type == TokenType.Literal)
        {
            context.Add(MainframeKinds.Calls, MainframeKinds.Program, target.Text, line, Confidence.Exact, new() { ["via"] = via });
            return;
        }

        if (target.Type != TokenType.Word)
        {
            return;
        }

        var values = context.Values.For(target.Text);
        if (values.Count == 0)
        {
            context.Add(MainframeKinds.Calls, MainframeKinds.Program, $"{{{target.Text}}}", line, Confidence.Unresolved,
                new() { ["via"] = via, ["variable"] = target.Text.ToUpperInvariant() });
            return;
        }

        foreach (var value in values)
        {
            context.Add(MainframeKinds.Calls, MainframeKinds.Program, value, line, Confidence.Dynamic,
                new() { ["via"] = via, ["variable"] = target.Text.ToUpperInvariant() });
        }
    }

    private sealed record Context(SymbolKey Owner, List<Token> Tokens, VariableValues Values, CobolOptions Options)
    {
        public List<SymbolReference> References { get; } = [];

        public void Add(EdgeKind edge, NodeKind targetKind, string targetName, int line, Confidence confidence,
            Dictionary<string, string> attributes)
        {
            var name = targetName.Trim().ToUpperInvariant();
            if (name.Length == 0 || Options.IsIgnored(name))
            {
                return;
            }

            References.Add(new SymbolReference(Owner, edge, new SymbolKey(targetKind, name), line, confidence, attributes));
        }
    }
}
