using DepIndex.Cobol;
using DepIndex.Core.Model;
using DepIndex.Core.Parsing;
using static DepIndex.Tests.Cobol.ParserAssert;

namespace DepIndex.Tests.Cobol;

public class CobolParserTests
{
    private static ParseResult Parse(string path, params string[] lines) =>
        new CobolParser().Parse(new SourceFile("repo-a", path, string.Join("\n", lines)));

    [Fact]
    public void Program_that_copies_a_copybook_gives_an_includes_reference()
    {
        var result = Parse("src/PAYB010.cbl",
            "000100 IDENTIFICATION DIVISION.",
            "000200 PROGRAM-ID. PAYB010.",
            "000300 DATA DIVISION.",
            "000400 WORKING-STORAGE SECTION.",
            "000500 COPY CUSTREC.");

        var definition = Assert.Single(result.Definitions);
        Assert.Equal(new SymbolKey(MainframeKinds.Program, "PAYB010"), definition.Key);
        Assert.Equal(2, definition.Line);

        var copy = Single(result, MainframeKinds.Includes, "CUSTREC");
        Assert.Equal(MainframeKinds.Copybook, copy.Target.Kind);
        Assert.Equal(definition.Key, copy.From);
        Assert.Equal(5, copy.Line);
        Assert.Equal(Confidence.Exact, copy.Confidence);
    }

    [Fact]
    public void Copy_statement_over_two_lines_with_library_and_replacing_keeps_the_details()
    {
        var result = Parse("src/PAYB010.cbl",
            "000100 PROGRAM-ID. PAYB010.",
            "000200     COPY",
            "000300         CUSTREC OF CORELIB",
            "000400         REPLACING ==:PFX:== BY ==WS==.");

        var copy = Single(result, MainframeKinds.Includes, "CUSTREC");
        Assert.Equal(2, copy.Line);
        Assert.Equal("CORELIB", copy.Attributes["library"]);
        Assert.Equal("true", copy.Attributes["replacing"]);
        Assert.Equal("copy", copy.Attributes["via"]);
    }

    [Fact]
    public void Comment_lines_and_the_sequence_columns_are_not_code()
    {
        var result = Parse("src/PAYB010.cbl",
            "000100 PROGRAM-ID. PAYB010.",
            "000200*    COPY OLDREC.",
            "000300/    COPY PAGEREC.",
            "000400     COPY CUSTREC.                                               COPY XXX");

        var copy = Assert.Single(result.References);
        Assert.Equal("CUSTREC", copy.Target.Name);
    }

    [Fact]
    public void Copybook_file_is_defined_by_its_file_name_and_can_include_other_copybooks()
    {
        var result = Parse("copylib/custrec.cpy",
            "000100 01  CUSTOMER-RECORD.",
            "000200     COPY ADDRREC.");

        var definition = Assert.Single(result.Definitions);
        Assert.Equal(new SymbolKey(MainframeKinds.Copybook, "CUSTREC"), definition.Key);
        var copy = Single(result, MainframeKinds.Includes, "ADDRREC");
        Assert.Equal(definition.Key, copy.From);
    }

    [Fact]
    public void Free_format_source_and_inline_comments_are_supported()
    {
        var result = Parse("src/FREEPGM.cbl",
            ">>SOURCE FORMAT FREE",
            "IDENTIFICATION DIVISION.",
            "PROGRAM-ID. FREEPGM.",
            "COPY CUSTREC. *> COPY NOTME.",
            "*> COPY ALSONOT.");

        Assert.Equal("FREEPGM", Assert.Single(result.Definitions).Name);
        var copy = Assert.Single(result.References);
        Assert.Equal("CUSTREC", copy.Target.Name);
        Assert.Equal(4, copy.Line);
    }

    [Fact]
    public void Panvalet_and_librarian_includes_are_copybook_references()
    {
        var result = Parse("src/OLDPGM.cbl",
            "-INC OLDREC",
            "++INCLUDE LIBREC",
            "000100 PROGRAM-ID. OLDPGM.");

        Assert.Equal("panvalet", Single(result, MainframeKinds.Includes, "OLDREC").Attributes["via"]);
        Assert.Equal("librarian", Single(result, MainframeKinds.Includes, "LIBREC").Attributes["via"]);
    }

    [Fact]
    public void Call_with_a_literal_is_a_static_call()
    {
        var result = Parse("src/PAYB010.cbl",
            "000100 PROGRAM-ID. PAYB010.",
            "000200 PROCEDURE DIVISION.",
            "000300     CALL 'CUSTLKUP' USING WS-CUST.");

        var call = Single(result, MainframeKinds.Calls, "CUSTLKUP");
        Assert.Equal(MainframeKinds.Program, call.Target.Kind);
        Assert.Equal(Confidence.Exact, call.Confidence);
        Assert.Equal("call", call.Attributes["via"]);
    }

    [Fact]
    public void Call_with_a_variable_is_resolved_through_value_move_and_condition_names()
    {
        var result = Parse("src/PAYB010.cbl",
            "000100 PROGRAM-ID. PAYB010.",
            "000200 WORKING-STORAGE SECTION.",
            "000300 01  WS-PGM            PIC X(8) VALUE 'PGMA'.",
            "000400     88  USE-PGMC      VALUE 'PGMC'.",
            "000500 PROCEDURE DIVISION.",
            "000600     MOVE 'PGMB' TO WS-PGM",
            "000700     CALL WS-PGM USING WS-AREA.");

        var calls = result.References.Where(r => r.Edge == MainframeKinds.Calls).ToList();
        Assert.Equal(["PGMA", "PGMB", "PGMC"], calls.Select(c => c.Target.Name).Order());
        Assert.All(calls, c =>
        {
            Assert.Equal(Confidence.Dynamic, c.Confidence);
            Assert.Equal("WS-PGM", c.Attributes["variable"]);
            Assert.Equal(7, c.Line);
        });
    }

    [Fact]
    public void Call_with_a_variable_without_known_values_is_unresolved()
    {
        var result = Parse("src/PAYB010.cbl",
            "000100 PROGRAM-ID. PAYB010.",
            "000200     CALL WS-PGM USING WS-AREA.");

        var call = Assert.Single(result.References);
        Assert.Equal(Confidence.Unresolved, call.Confidence);
        Assert.Equal("{WS-PGM}", call.Target.Name);
    }

    [Fact]
    public void Cics_link_and_xctl_are_calls()
    {
        var result = Parse("src/ONLINE1.cbl",
            "000100 PROGRAM-ID. ONLINE1.",
            "000200     EXEC CICS LINK PROGRAM('CUSTLKUP')",
            "000300          COMMAREA(WS-COMM) END-EXEC.",
            "000400     EXEC CICS XCTL",
            "000500          PROGRAM(\"MENU01\") END-EXEC.");

        Assert.Equal("cics-link", Single(result, MainframeKinds.Calls, "CUSTLKUP").Attributes["via"]);
        Assert.Equal(4, Single(result, MainframeKinds.Calls, "MENU01").Line);
    }

    [Fact]
    public void System_names_from_the_ignore_list_give_no_reference()
    {
        var result = Parse("src/PAYB010.cbl",
            "000100 PROGRAM-ID. PAYB010.",
            "000200     CALL 'CEE3ABD' USING WS-ABEND",
            "000300     COPY DFHAID.");

        Assert.Empty(result.References);
    }

    [Fact]
    public void Exec_sql_gives_table_reads_and_writes()
    {
        var result = Parse("src/PAYB010.cbl",
            "000100 PROGRAM-ID. PAYB010.",
            "000200     EXEC SQL",
            "000300         SELECT C.NAME, A.CITY INTO :WS-NAME, :WS-CITY",
            "000400         FROM PAY.CUSTOMER C",
            "000500         JOIN PAY.ADDRESS A ON A.ID = C.ID",
            "000600         WHERE C.ID IN (SELECT ID FROM PAY.ACTIVE)",
            "000700     END-EXEC.",
            "000800     EXEC SQL INSERT INTO PAY.AUDIT (ID) VALUES (:WS-ID) END-EXEC.",
            "000900     EXEC SQL UPDATE PAY.CUSTOMER SET NAME = :WS-NAME END-EXEC.",
            "001000     EXEC SQL DELETE FROM PAY.TEMP WHERE 1 = 1 END-EXEC.",
            "001100     EXEC SQL DECLARE C1 CURSOR FOR",
            "001200         SELECT * FROM PAY.ORDERS O, PAY.LINES L END-EXEC.");

        string[] Tables(EdgeKind edge) => result.References.Where(r => r.Edge == edge)
            .Select(r => r.Target.Name).Distinct().Order().ToArray();

        Assert.Equal(["PAY.ACTIVE", "PAY.ADDRESS", "PAY.CUSTOMER", "PAY.LINES", "PAY.ORDERS"], Tables(MainframeKinds.Reads));
        Assert.Equal(["PAY.AUDIT", "PAY.CUSTOMER", "PAY.TEMP"], Tables(MainframeKinds.Writes));
        Assert.All(result.References, r => Assert.Equal(MainframeKinds.Db2Table, r.Target.Kind));
        Assert.Equal("update", Single(result, MainframeKinds.Writes, "PAY.CUSTOMER").Attributes["verb"]);
        Assert.Equal(2, Single(result, MainframeKinds.Reads, "PAY.CUSTOMER").Line);
    }

    [Fact]
    public void Exec_sql_include_is_a_copybook_and_dclgen_declare_table_is_not_a_usage()
    {
        var result = Parse("src/PAYB010.cbl",
            "000100 PROGRAM-ID. PAYB010.",
            "000200     EXEC SQL INCLUDE SQLCA END-EXEC.",
            "000300     EXEC SQL INCLUDE DCLCUST END-EXEC.",
            "000400     EXEC SQL DECLARE PAY.CUSTOMER TABLE (ID INTEGER) END-EXEC.");

        var include = Assert.Single(result.References);
        Assert.Equal("DCLCUST", include.Target.Name);
        Assert.Equal(MainframeKinds.Copybook, include.Target.Kind);
        Assert.Equal("sql-include", include.Attributes["via"]);
    }

    [Fact]
    public void Continued_literal_over_two_lines_is_joined()
    {
        var result = Parse("src/PAYB010.cbl",
            "000100 PROGRAM-ID. PAYB010.",
            "000200     CALL 'CUST",
            "000300-         'LKUP' USING WS-AREA.");

        Assert.Equal("CUSTLKUP", Assert.Single(result.References).Target.Name);
    }

    [Fact]
    public void Cursor_for_update_of_is_not_a_table_write()
    {
        var result = Parse("src/PAYB010.cbl",
            "000100 PROGRAM-ID. PAYB010.",
            "000200     EXEC SQL DECLARE C1 CURSOR FOR",
            "000300         SELECT AMOUNT FROM PAY.PAYMENT",
            "000400         FOR UPDATE OF AMOUNT END-EXEC.");

        var read = Assert.Single(result.References);
        Assert.Equal(MainframeKinds.Reads, read.Edge);
        Assert.Equal("PAY.PAYMENT", read.Target.Name);
    }

    [Fact]
    public void Sql_call_and_sql_comments_inside_exec_sql_are_not_cobol_calls_or_tables()
    {
        var result = Parse("src/PAYB010.cbl",
            "000100 PROGRAM-ID. PAYB010.",
            "000200     EXEC SQL CALL PAY.SP_ARCHIVE(:WS-ID) END-EXEC.",
            "000300     EXEC SQL",
            "000400         SELECT ID -- FROM OLD.TABLE",
            "000500         INTO :WS-ID FROM PAY.CURRENT",
            "000600     END-EXEC.");

        var read = Assert.Single(result.References);
        Assert.Equal("PAY.CURRENT", read.Target.Name);
    }
}
