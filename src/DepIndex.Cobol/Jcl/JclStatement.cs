namespace DepIndex.Cobol.Jcl;

/// <summary>One logical JCL statement (continuation lines joined) and its in-stream data lines.</summary>
internal sealed class JclStatement(string? name, string operation, string operands, int line)
{
    public string? Name { get; } = name;

    public string Operation { get; } = operation;

    public string Operands { get; set; } = operands;

    public int Line { get; } = line;

    public List<(int Line, string Text)> InStreamData { get; } = [];

    public bool Is(string operation) => Operation.Equals(operation, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Reads JCL text into logical statements.</summary>
internal static class JclStatementReader
{
    private const int EndOfStatementArea = 72;

    public static List<JclStatement> Read(string text)
    {
        var statements = new List<JclStatement>();
        JclStatement? continued = null;
        var rawLines = text.Split('\n');

        for (var i = 0; i < rawLines.Length; i++)
        {
            var line = rawLines[i].TrimEnd('\r');
            if (line.Length > EndOfStatementArea)
            {
                line = line[..EndOfStatementArea];
            }

            if (line.StartsWith("//*", StringComparison.Ordinal))
            {
                continue;
            }

            if (!line.StartsWith("//", StringComparison.Ordinal))
            {
                // "/*" ends in-stream data; other lines are in-stream data of the last statement.
                if (!line.StartsWith("/*", StringComparison.Ordinal) && statements.Count > 0)
                {
                    statements[^1].InStreamData.Add((i + 1, line));
                }

                continued = null;
                continue;
            }

            var fields = line[2..];
            if (continued is not null && fields.Length > 0 && fields[0] == ' ')
            {
                continued.Operands += ReadOperandField(fields.TrimStart());
                continued = continued.Operands.EndsWith(',') ? continued : null;
                continue;
            }

            var statement = ParseFields(fields, i + 1);
            if (statement is null)
            {
                continue;
            }

            statements.Add(statement);
            continued = statement.Operands.EndsWith(',') ? statement : null;
        }

        return statements;
    }

    private static JclStatement? ParseFields(string fields, int lineNumber)
    {
        var position = 0;
        string? name = null;
        if (fields.Length > 0 && fields[0] != ' ')
        {
            name = ReadWord(fields, ref position);
        }

        SkipSpaces(fields, ref position);
        var operation = ReadWord(fields, ref position);
        if (operation.Length == 0)
        {
            return null; // the null statement "//"
        }

        SkipSpaces(fields, ref position);
        var operands = ReadOperandField(fields[position..]);
        return new JclStatement(name?.ToUpperInvariant(), operation.ToUpperInvariant(), operands, lineNumber);
    }

    /// <summary>The operand field ends at the first space outside quotes and parentheses. The rest is a comment.</summary>
    private static string ReadOperandField(string text)
    {
        var inQuote = false;
        var depth = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\'')
            {
                inQuote = !inQuote;
            }
            else if (!inQuote && c == '(')
            {
                depth++;
            }
            else if (!inQuote && c == ')')
            {
                depth--;
            }
            else if (!inQuote && depth <= 0 && c == ' ')
            {
                return text[..i];
            }
        }

        return text;
    }

    private static string ReadWord(string text, ref int position)
    {
        var start = position;
        while (position < text.Length && text[position] != ' ')
        {
            position++;
        }

        return text[start..position];
    }

    private static void SkipSpaces(string text, ref int position)
    {
        while (position < text.Length && text[position] == ' ')
        {
            position++;
        }
    }
}
