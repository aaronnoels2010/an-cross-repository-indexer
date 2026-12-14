namespace DepIndex.Cobol.Lexing;

internal readonly record struct SqlTableUse(string Table, bool IsWrite, string Verb);

/// <summary>
/// Finds the tables in one EXEC SQL block without a full SQL grammar:
/// FROM/JOIN lists are reads; INSERT INTO, UPDATE, DELETE FROM and MERGE INTO targets are writes.
/// </summary>
internal static class SqlTables
{
    private static readonly HashSet<string> Keywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "WHERE", "JOIN", "INNER", "LEFT", "RIGHT", "FULL", "OUTER", "CROSS", "ON", "GROUP", "ORDER", "HAVING",
        "UNION", "EXCEPT", "INTERSECT", "FETCH", "FOR", "WITH", "SET", "VALUES", "SELECT", "AS", "LIMIT",
        "OPTIMIZE", "QUERYNO", "SKIP", "USING", "WHEN", "TABLE", "FINAL", "LATERAL", "OF", "READ", "ONLY",
    };

    public static List<SqlTableUse> Find(IReadOnlyList<Token> statement)
    {
        var uses = new List<SqlTableUse>();
        if (statement.Count == 0)
        {
            return uses;
        }

        var verb = statement[0].Text.ToLowerInvariant();
        if (verb == "declare")
        {
            // DECLARE name TABLE (...) is a DCLGEN description, not a usage. DECLARE c CURSOR FOR SELECT is a read.
            if (statement.Count > 2 && statement[2].Is("TABLE"))
            {
                return uses;
            }

            verb = "select";
        }

        for (var i = 0; i < statement.Count - 1; i++)
        {
            var token = statement[i];
            if (token.Is("FROM") && i > 0 && statement[i - 1].Is("DELETE"))
            {
                AddTable(statement, i + 1, isWrite: true, verb, uses);
            }
            else if (token.Is("FROM") || token.Is("JOIN"))
            {
                AddTableList(statement, i + 1, verb, uses);
            }
            else if ((token.Is("UPDATE") && !(i > 0 && statement[i - 1].Is("FOR"))) || (token.Is("INTO") && i > 0 && (statement[i - 1].Is("INSERT") || statement[i - 1].Is("MERGE"))))
            {
                AddTable(statement, i + 1, isWrite: true, verb, uses);
            }
        }

        return uses.Distinct().ToList();
    }

    private static void AddTableList(IReadOnlyList<Token> statement, int at, string verb, List<SqlTableUse> uses)
    {
        while (AddTable(statement, at, isWrite: false, verb, uses))
        {
            // Skip an optional alias ("T", "AS T"), then continue after a comma.
            var next = at + 1;
            if (next < statement.Count && statement[next].Is("AS"))
            {
                next++;
            }

            if (next < statement.Count && statement[next].Type == TokenType.Word && !Keywords.Contains(statement[next].Text))
            {
                next++;
            }

            if (next < statement.Count && statement[next].IsSymbol(','))
            {
                at = next + 1;
                continue;
            }

            return;
        }
    }

    private static bool AddTable(IReadOnlyList<Token> statement, int at, bool isWrite, string verb, List<SqlTableUse> uses)
    {
        if (at >= statement.Count || statement[at].Type != TokenType.Word || Keywords.Contains(statement[at].Text))
        {
            return false;
        }

        uses.Add(new SqlTableUse(statement[at].Text.ToUpperInvariant(), isWrite, verb));
        return true;
    }
}
