namespace DepIndex.Cobol.Lexing;

internal enum TokenType
{
    Word,
    Literal,
    Period,
    Symbol,
}

internal readonly record struct Token(TokenType Type, string Text, int Line)
{
    public bool Is(string word) => Type == TokenType.Word && Text.Equals(word, StringComparison.OrdinalIgnoreCase);

    public bool IsSymbol(char symbol) => Type == TokenType.Symbol && Text.Length == 1 && Text[0] == symbol;
}

/// <summary>Splits normalized code into words, literals, periods and symbols.</summary>
internal static class Tokenizer
{
    public static List<Token> Tokenize(IEnumerable<CobolLine> lines)
    {
        var tokens = new List<Token>();
        foreach (var line in lines)
        {
            Tokenize(line.Text, line.Number, tokens);
        }

        return tokens;
    }

    public static void Tokenize(string text, int lineNumber, List<Token> tokens)
    {
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
            }
            else if (c is '\'' or '"')
            {
                var end = i + 1;
                var value = new System.Text.StringBuilder();
                while (end < text.Length)
                {
                    if (text[end] == c)
                    {
                        if (end + 1 < text.Length && text[end + 1] == c)
                        {
                            value.Append(c);
                            end += 2;
                            continue;
                        }

                        break;
                    }

                    value.Append(text[end]);
                    end++;
                }

                tokens.Add(new Token(TokenType.Literal, value.ToString(), lineNumber));
                i = end + 1;
            }
            else if (c == '.' && (i + 1 >= text.Length || char.IsWhiteSpace(text[i + 1])))
            {
                tokens.Add(new Token(TokenType.Period, ".", lineNumber));
                i++;
            }
            else if (IsWordChar(c))
            {
                var start = i;
                while (i < text.Length && (IsWordChar(text[i]) || (text[i] == '.' && i + 1 < text.Length && IsWordChar(text[i + 1]))))
                {
                    i++;
                }

                tokens.Add(new Token(TokenType.Word, text[start..i], lineNumber));
            }
            else
            {
                tokens.Add(new Token(TokenType.Symbol, c.ToString(), lineNumber));
                i++;
            }
        }
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c is '-' or '_' or '#' or '@' or '$';
}
