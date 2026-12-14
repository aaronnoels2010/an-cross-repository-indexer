namespace DepIndex.Cobol.Lexing;

/// <summary>
/// The literal values a data item can hold, from "VALUE" clauses, "88" condition names and
/// "MOVE literal TO item". Used to resolve dynamic CALL and CICS PROGRAM targets.
/// </summary>
internal sealed class VariableValues
{
    private readonly Dictionary<string, SortedSet<string>> _values = new(StringComparer.OrdinalIgnoreCase);

    public static VariableValues Collect(List<Token> tokens)
    {
        var values = new VariableValues();
        string? lastDataItem = null;

        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (IsLevelNumber(token, out var level) && i + 1 < tokens.Count && tokens[i + 1].Type == TokenType.Word && StartsEntry(tokens, i))
            {
                var name = tokens[i + 1].Text;
                var owner = level == 88 ? lastDataItem : name;
                if (level != 88)
                {
                    lastDataItem = name;
                }

                var literal = ValueClauseLiteral(tokens, i + 2);
                if (owner is not null && literal is not null)
                {
                    values.Add(owner, literal);
                }
            }
            else if (token.Is("MOVE") && i + 3 < tokens.Count && tokens[i + 1].Type == TokenType.Literal && tokens[i + 2].Is("TO"))
            {
                for (var j = i + 3; j < tokens.Count && tokens[j].Type == TokenType.Word && !IsVerb(tokens[j]); j++)
                {
                    values.Add(tokens[j].Text, tokens[i + 1].Text);
                }
            }
        }

        return values;
    }

    public IReadOnlyCollection<string> For(string variable) =>
        _values.TryGetValue(variable, out var set) ? set : [];

    private void Add(string variable, string value)
    {
        value = value.Trim();
        if (value.Length == 0)
        {
            return;
        }

        if (!_values.TryGetValue(variable, out var set))
        {
            _values[variable] = set = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        set.Add(value.ToUpperInvariant());
    }

    private static bool IsLevelNumber(Token token, out int level) =>
        int.TryParse(token.Text, out level) && token.Type == TokenType.Word && level is (>= 1 and <= 49) or 66 or 77 or 88;

    /// <summary>A level number starts a data entry only at the start of a sentence.</summary>
    private static bool StartsEntry(List<Token> tokens, int at) =>
        at == 0 || tokens[at - 1].Type == TokenType.Period || tokens[at - 1].Is("SECTION");

    private static string? ValueClauseLiteral(List<Token> tokens, int from)
    {
        for (var j = from; j < tokens.Count && tokens[j].Type != TokenType.Period; j++)
        {
            if (tokens[j].Is("VALUE") || tokens[j].Is("VALUES"))
            {
                var k = j + 1;
                if (k < tokens.Count && (tokens[k].Is("IS") || tokens[k].Is("ARE")))
                {
                    k++;
                }

                return k < tokens.Count && tokens[k].Type == TokenType.Literal ? tokens[k].Text : null;
            }
        }

        return null;
    }

    private static readonly HashSet<string> Verbs = new(StringComparer.OrdinalIgnoreCase)
    {
        "CALL", "MOVE", "PERFORM", "IF", "ELSE", "END-IF", "EXEC", "DISPLAY", "COMPUTE", "ADD", "SET",
        "GO", "GOBACK", "STOP", "EVALUATE", "WHEN", "READ", "WRITE", "OPEN", "CLOSE", "INITIALIZE", "STRING",
    };

    private static bool IsVerb(Token token) => Verbs.Contains(token.Text);
}
