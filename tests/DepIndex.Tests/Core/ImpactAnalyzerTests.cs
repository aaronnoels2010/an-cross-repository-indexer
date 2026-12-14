using DepIndex.Core.Graph;
using DepIndex.Core.Linking;
using DepIndex.Core.Model;
using static DepIndex.Tests.Core.TestGraph;

namespace DepIndex.Tests.Core;

public class ImpactAnalyzerTests
{
    private static async Task<Dictionary<string, ImpactItem>> Impact(string targetId, params FileParse[] files)
    {
        var graph = new InMemoryGraph(Linker.Link(files, Catalog, new LinkOptions()));
        var report = await ImpactAnalyzer.AnalyzeAsync(graph, Catalog, targetId);
        return report.Items.ToDictionary(i => i.Node.Id);
    }

    [Fact]
    public async Task Copybook_change_reaches_nested_copybooks_and_their_programs_but_not_callers()
    {
        var pgm = Defines(Program, "PGM1");
        var caller = Defines(Program, "PGM0");
        var cust = Defines(Copybook, "CUST");

        var items = await Impact("copybook:ADDR@r",
            File("r", "PGM1.cbl", pgm, Ref(pgm, Includes, Copybook, "CUST")),
            File("r", "PGM0.cbl", caller, Ref(caller, Calls, Program, "PGM1")),
            File("r", "CUST.cpy", cust, Ref(cust, Includes, Copybook, "ADDR")),
            File("r", "ADDR.cpy", Defines(Copybook, "ADDR")));

        Assert.Equal(["copybook:CUST@r", "program:PGM1@r"], items.Keys.Order());
        Assert.Equal(1, items["copybook:CUST@r"].Distance);
        Assert.Equal(2, items["program:PGM1@r"].Distance);
        Assert.Equal(["copybook:ADDR@r", "copybook:CUST@r", "program:PGM1@r"], items["program:PGM1@r"].Path);
    }

    [Fact]
    public async Task Program_change_lists_direct_callers_and_jobs_only()
    {
        var target = Defines(Program, "PGM1");
        var caller = Defines(Program, "PGM0");
        var top = Defines(Program, "TOP");
        var job = Defines(Job, "NIGHT");

        var items = await Impact("program:PGM1@r",
            File("r", "PGM1.cbl", target),
            File("r", "PGM0.cbl", caller, Ref(caller, Calls, Program, "PGM1")),
            File("r", "TOP.cbl", top, Ref(top, Calls, Program, "PGM0")),
            File("r", "NIGHT.jcl", job, Ref(job, Runs, Program, "PGM1")));

        Assert.Equal(["jcl_job:NIGHT@r", "program:PGM0@r"], items.Keys.Order());
    }

    [Fact]
    public async Task Table_change_shows_programs_and_the_jobs_that_run_them_with_all_edge_kinds()
    {
        var pgm = Defines(Program, "PGM1");
        var job = Defines(Job, "NIGHT");

        var items = await Impact("db2_table:PAY.CUSTOMER",
            File("r", "PGM1.cbl", pgm, Ref(pgm, Reads, Table, "PAY.CUSTOMER"), Ref(pgm, Reads, Table, "PAY.CUSTOMER", line: 20)),
            File("r", "NIGHT.jcl", job, Ref(job, Runs, Program, "PGM1")));

        Assert.Equal(2, items["program:PGM1@r"].Edges.Count);
        Assert.Equal(2, items["jcl_job:NIGHT@r"].Distance);
    }

    [Fact]
    public async Task Cycles_stop_and_the_weakest_confidence_and_stale_flag_spread_along_the_path()
    {
        var c1 = Defines(Copybook, "C1");
        var c2 = Defines(Copybook, "C2");
        var pgm = Defines(Program, "PGM1");

        var items = await Impact("copybook:C1@r",
            File("r", "C1.cpy", c1, Ref(c1, Includes, Copybook, "C2")),
            File("other", "C2.cpy", c2, Ref(c2, Includes, Copybook, "C1")) with { Stale = true },
            File("r", "PGM1.cbl", pgm, Ref(pgm, Includes, Copybook, "C2")));

        Assert.Equal(["copybook:C2@other", "program:PGM1@r"], items.Keys.Order());
        var viaStaleCopybook = items["program:PGM1@r"];
        Assert.Equal(2, viaStaleCopybook.Distance);
        Assert.Equal(Confidence.Inferred, viaStaleCopybook.Confidence);
        Assert.True(viaStaleCopybook.Stale);
    }
}
