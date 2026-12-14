using DepIndex.Cobol;
using DepIndex.Core.Model;
using DepIndex.Core.Parsing;
using static DepIndex.Tests.Cobol.ParserAssert;

namespace DepIndex.Tests.Cobol;

public class JclParserTests
{
    private static ParseResult Parse(string path, params string[] lines) =>
        new JclParser().Parse(new SourceFile("repo-a", path, string.Join("\n", lines)));

    [Fact]
    public void Job_steps_run_programs_and_execute_procs()
    {
        var result = Parse("jcl/PAYNIGHT.jcl",
            "//PAYNIGHT JOB (ACCT),'NIGHTLY PAY',CLASS=A,MSGCLASS=X",
            "//* the first step",
            "//STEP010  EXEC PGM=PAYB010",
            "//STEP020  EXEC PAYPROC,ENV=P",
            "//STEP030  EXEC PROC=CLEANUP");

        var job = Assert.Single(result.Definitions);
        Assert.Equal(new SymbolKey(MainframeKinds.JclJob, "PAYNIGHT"), job.Key);

        var run = Single(result, MainframeKinds.Runs, "PAYB010");
        Assert.Equal(MainframeKinds.Program, run.Target.Kind);
        Assert.Equal(job.Key, run.From);
        Assert.Equal("STEP010", run.Attributes["step"]);
        Assert.Equal(3, run.Line);

        Assert.Equal(MainframeKinds.JclProc, Single(result, MainframeKinds.Executes, "PAYPROC").Target.Kind);
        Assert.Equal("STEP030", Single(result, MainframeKinds.Executes, "CLEANUP").Attributes["step"]);
    }

    [Fact]
    public void Dd_statements_give_dataset_reads_and_writes_from_disp()
    {
        var result = Parse("jcl/PAYNIGHT.jcl",
            "//PAYNIGHT JOB (ACCT),CLASS=A",
            "//STEP010  EXEC PGM=PAYB010",
            "//INFILE   DD DSN=PAY.INPUT.DAILY,DISP=SHR",
            "//         DD DSN=PAY.INPUT.EXTRA,DISP=(SHR,KEEP)",
            "//OUTFILE  DD DSN=PAY.OUTPUT.GDG(+1),                                  00010000",
            "//            DISP=(NEW,CATLG,DELETE),UNIT=SYSDA",
            "//PARMS    DD DSN=PAY.PARMLIB(PAYPARM),DISP=SHR",
            "//LOGFILE  DD DSN=PAY.LOG,DISP=MOD",
            "//NODISP   DD DSN=PAY.NEW.FILE",
            "//TEMP     DD DSN=&&WORK,DISP=(NEW,PASS)",
            "//SYSOUT   DD SYSOUT=*");

        string[] Datasets(EdgeKind edge) => result.References.Where(r => r.Edge == edge).Select(r => r.Target.Name).Order().ToArray();

        Assert.Equal(["PAY.INPUT.DAILY", "PAY.INPUT.EXTRA", "PAY.PARMLIB"], Datasets(MainframeKinds.Reads));
        Assert.Equal(["PAY.LOG", "PAY.NEW.FILE", "PAY.OUTPUT.GDG"], Datasets(MainframeKinds.Writes));

        var extra = Single(result, MainframeKinds.Reads, "PAY.INPUT.EXTRA");
        Assert.Equal(MainframeKinds.Dataset, extra.Target.Kind);
        Assert.Equal("INFILE", extra.Attributes["dd"]);
        Assert.Equal("STEP010", extra.Attributes["step"]);

        var gdg = Single(result, MainframeKinds.Writes, "PAY.OUTPUT.GDG");
        Assert.Equal("+1", gdg.Attributes["generation"]);
        Assert.Equal("NEW", gdg.Attributes["disp"]);
        Assert.Equal("PAYPARM", Single(result, MainframeKinds.Reads, "PAY.PARMLIB").Attributes["member"]);
    }

    [Fact]
    public void Symbolic_parameters_from_set_and_proc_defaults_are_substituted()
    {
        var result = Parse("proclib/PAYPROC.proc",
            "//PAYPROC  PROC HLQ=PAY,ENV=P",
            "//         SET PGMNAME=PAYB020",
            "//STEP010  EXEC PGM=&PGMNAME",
            "//IN       DD DSN=&HLQ..&ENV..INPUT,DISP=SHR",
            "//STEP020  EXEC PGM=&UNKNOWN");

        var proc = Assert.Single(result.Definitions);
        Assert.Equal(new SymbolKey(MainframeKinds.JclProc, "PAYPROC"), proc.Key);
        Assert.Equal(proc.Key, Single(result, MainframeKinds.Runs, "PAYB020").From);
        Assert.Equal(MainframeKinds.Dataset, Single(result, MainframeKinds.Reads, "PAY.P.INPUT").Target.Kind);

        var unknown = Single(result, MainframeKinds.Runs, "&UNKNOWN");
        Assert.Equal(Confidence.Unresolved, unknown.Confidence);
    }

    [Fact]
    public void Utility_programs_are_utilities_and_ikjeft01_systsin_runs_db2_programs()
    {
        var result = Parse("jcl/DB2JOB.jcl",
            "//DB2JOB   JOB (ACCT)",
            "//COPY     EXEC PGM=IEBGENER",
            "//RUNDB2   EXEC PGM=IKJEFT01",
            "//SYSTSIN  DD *",
            "  DSN SYSTEM(DB2P)",
            "  RUN PROGRAM(PAYB030) PLAN(PAYPLAN) -",
            "      LIB('PAY.LOADLIB')",
            "  END",
            "/*");

        Assert.Equal(MainframeKinds.Utility, Single(result, MainframeKinds.Runs, "IEBGENER").Target.Kind);
        Assert.Equal(MainframeKinds.Utility, Single(result, MainframeKinds.Runs, "IKJEFT01").Target.Kind);

        var db2 = Single(result, MainframeKinds.Runs, "PAYB030");
        Assert.Equal(MainframeKinds.Program, db2.Target.Kind);
        Assert.Equal("ikjeft01", db2.Attributes["via"]);
        Assert.Equal("RUNDB2", db2.Attributes["step"]);
        Assert.Equal(6, db2.Line);
    }

    [Fact]
    public void In_stream_proc_is_defined_inside_the_job_until_pend()
    {
        var result = Parse("jcl/PAYJOB.jcl",
            "//PAYJOB   JOB (ACCT)",
            "//LOCAL    PROC",
            "//S1       EXEC PGM=PAYB040",
            "//         PEND",
            "//STEP010  EXEC LOCAL",
            "//STEP020  EXEC PGM=PAYB050");

        var job = new SymbolKey(MainframeKinds.JclJob, "PAYJOB");
        var local = new SymbolKey(MainframeKinds.JclProc, "LOCAL");
        Assert.Equal([job, local], result.Definitions.Select(d => d.Key));
        Assert.Equal(local, Single(result, MainframeKinds.Runs, "PAYB040").From);
        Assert.Equal(job, Single(result, MainframeKinds.Executes, "LOCAL").From);
        Assert.Equal(job, Single(result, MainframeKinds.Runs, "PAYB050").From);
    }

    [Fact]
    public void Include_member_is_a_jcl_include_reference()
    {
        var result = Parse("jcl/PAYJOB.jcl",
            "//PAYJOB   JOB (ACCT)",
            "//         INCLUDE MEMBER=STDLIBS",
            "//STEP010  EXEC PGM=PAYB010");

        var include = Single(result, MainframeKinds.Includes, "STDLIBS");
        Assert.Equal(MainframeKinds.JclInclude, include.Target.Kind);
    }

    [Fact]
    public void Proc_default_values_can_be_overridden_by_the_caller_so_they_are_inferred()
    {
        var result = Parse("proclib/PAYPROC.proc",
            "//PAYPROC  PROC HLQ=PAY",
            "//         SET ENV=P",
            "//STEP010  EXEC PGM=PAYB020",
            "//IN       DD DSN=&HLQ..INPUT,DISP=SHR",
            "//OUT      DD DSN=FIX.&ENV..OUTPUT,DISP=(NEW,CATLG)");

        Assert.Equal(Confidence.Inferred, Single(result, MainframeKinds.Reads, "PAY.INPUT").Confidence);
        Assert.Equal(Confidence.Exact, Single(result, MainframeKinds.Writes, "FIX.P.OUTPUT").Confidence);
    }
}
