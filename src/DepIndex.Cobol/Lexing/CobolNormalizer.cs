namespace DepIndex.Cobol.Lexing;

/// <summary>One line of COBOL code, without sequence area, indicator and comments.</summary>
internal readonly record struct CobolLine(int Number, string Text);

/// <summary>A member include from an old library manager: Panvalet "-INC" or Librarian "++INCLUDE".</summary>
internal readonly record struct MemberInclude(string Name, int Line, string Via);

internal sealed record NormalizedSource(List<CobolLine> Lines, List<MemberInclude> MemberIncludes);

/// <summary>
/// Turns COBOL source into code lines. Fixed format: removes columns 1-6 and 73-80 and comment lines.
/// Free format: keeps the full line. Both: remove "*>" comments and compiler directives.
/// </summary>
internal static class CobolNormalizer
{
    private const int IndicatorColumn = 6; // zero based: column 7
    private const int EndOfAreaB = 72;

    public static NormalizedSource Normalize(string text)
    {
        var lines = new List<CobolLine>();
        var includes = new List<MemberInclude>();
        var free = false;
        var rawLines = text.Split('\n');

        for (var i = 0; i < rawLines.Length; i++)
        {
            var number = i + 1;
            var raw = rawLines[i].TrimEnd('\r');
            var trimmed = raw.TrimStart();

            if (IsDirective(trimmed))
            {
                free = free || IsFreeFormatDirective(trimmed);
                continue;
            }

            if (TryMemberInclude(trimmed, number, out var include))
            {
                includes.Add(include);
                continue;
            }

            var code = free ? raw : FixedFormatCode(raw);
            if (code is null)
            {
                continue;
            }

            if (!free && raw.Length > IndicatorColumn && raw[IndicatorColumn] == '-' && lines.Count > 0)
            {
                lines[^1] = lines[^1] with { Text = JoinContinuation(lines[^1].Text, code) };
                continue;
            }

            code = RemoveInlineComment(code);
            if (code.Trim().Length > 0)
            {
                lines.Add(new CobolLine(number, code));
            }
        }

        return new NormalizedSource(lines, includes);
    }

    private static string? FixedFormatCode(string raw)
    {
        if (raw.Length <= IndicatorColumn)
        {
            return null;
        }

        if (raw[IndicatorColumn] is '*' or '/')
        {
            return null;
        }

        var end = Math.Min(raw.Length, EndOfAreaB);
        return end > IndicatorColumn + 1 ? raw[(IndicatorColumn + 1)..end] : string.Empty;
    }

    private static bool IsDirective(string trimmed) =>
        trimmed.StartsWith(">>", StringComparison.Ordinal) ||
        trimmed.StartsWith("$SET", StringComparison.OrdinalIgnoreCase);

    private static bool IsFreeFormatDirective(string trimmed)
    {
        var upper = trimmed.ToUpperInvariant();
        return (upper.StartsWith(">>SOURCE", StringComparison.Ordinal) && upper.Contains("FREE", StringComparison.Ordinal)) ||
               (upper.Contains("SOURCEFORMAT", StringComparison.Ordinal) && upper.Contains("FREE", StringComparison.Ordinal));
    }

    private static bool TryMemberInclude(string trimmed, int number, out MemberInclude include)
    {
        foreach (var (prefix, via) in new[] { ("-INC ", "panvalet"), ("++INCLUDE ", "librarian") })
        {
            if (trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var name = trimmed[prefix.Length..].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                if (name is not null)
                {
                    include = new MemberInclude(name.TrimEnd('.').ToUpperInvariant(), number, via);
                    return true;
                }
            }
        }

        include = default;
        return false;
    }

    /// <summary>
    /// Joins a continuation line ("-" in column 7) to the line before it. A continued literal starts with a
    /// quote on the new line; the quote is removed. Trailing spaces are not kept, because editors often strip them.
    /// </summary>
    private static string JoinContinuation(string previous, string continuation)
    {
        var rest = continuation.TrimStart();
        if (rest.Length > 0 && rest[0] is '\'' or '"')
        {
            rest = rest[1..];
        }

        return previous.TrimEnd() + rest;
    }

    /// <summary>Cuts the line at "*>" when the marker is not inside a literal.</summary>
    private static string RemoveInlineComment(string code)
    {
        char? quote = null;
        for (var i = 0; i < code.Length; i++)
        {
            var c = code[i];
            if (quote is null && c is '\'' or '"')
            {
                quote = c;
            }
            else if (quote == c)
            {
                quote = null;
            }
            else if (quote is null && c == '*' && i + 1 < code.Length && code[i + 1] == '>')
            {
                return code[..i];
            }
        }

        return code;
    }
}
