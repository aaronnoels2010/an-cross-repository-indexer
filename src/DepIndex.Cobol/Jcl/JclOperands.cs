namespace DepIndex.Cobol.Jcl;

/// <summary>The operands of a statement: positional values and KEY=VALUE pairs.</summary>
internal sealed class JclOperands
{
    private readonly Dictionary<string, string> _keywords = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Positional { get; } = [];

    public IReadOnlyDictionary<string, string> Keywords => _keywords;

    public string? this[string key] => _keywords.TryGetValue(key, out var value) ? value : null;

    public static JclOperands Parse(string operands)
    {
        var result = new JclOperands();
        foreach (var item in SplitTopLevel(operands, ','))
        {
            var equals = TopLevelIndexOf(item, '=');
            if (equals > 0)
            {
                result._keywords[item[..equals].Trim()] = item[(equals + 1)..].Trim();
            }
            else if (item.Length > 0)
            {
                result.Positional.Add(item.Trim());
            }
        }

        return result;
    }

    /// <summary>Splits on a separator that is not inside quotes or parentheses.</summary>
    public static List<string> SplitTopLevel(string text, char separator)
    {
        var parts = new List<string>();
        var inQuote = false;
        var depth = 0;
        var start = 0;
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
            else if (!inQuote && depth == 0 && c == separator)
            {
                parts.Add(text[start..i]);
                start = i + 1;
            }
        }

        parts.Add(text[start..]);
        return parts;
    }

    private static int TopLevelIndexOf(string text, char target)
    {
        var depth = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '(')
            {
                depth++;
            }
            else if (text[i] == ')')
            {
                depth--;
            }
            else if (depth == 0 && text[i] == target)
            {
                return i;
            }
            else if (text[i] == '\'')
            {
                return -1;
            }
        }

        return -1;
    }
}
