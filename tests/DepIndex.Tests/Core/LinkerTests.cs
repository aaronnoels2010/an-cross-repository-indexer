using DepIndex.Core.Linking;
using DepIndex.Core.Model;
using static DepIndex.Tests.Core.TestGraph;

namespace DepIndex.Tests.Core;

public class LinkerTests
{
    private static readonly LinkOptions Options = new() { SharedRepos = ["shared-copylib"] };

    private static Edge SingleEdge(LinkedGraph graph, string fromId) => Assert.Single(graph.Edges, e => e.FromId == fromId);

    [Fact]
    public void Reference_resolves_to_the_definition_in_the_same_repo_first()
    {
        var pgm = Defines(Program, "PAYB010");
        var graph = Linker.Link(
        [
            File("payments", "src/PAYB010.cbl", pgm, Ref(pgm, Includes, Copybook, "CUSTREC")),
            File("payments", "copy/CUSTREC.cpy", Defines(Copybook, "CUSTREC")),
            File("shared-copylib", "CUSTREC.cpy", Defines(Copybook, "CUSTREC")),
        ], Catalog, Options);

        var edge = SingleEdge(graph, "program:PAYB010@payments");
        Assert.Equal("copybook:CUSTREC@payments", edge.ToId);
        Assert.Equal(Confidence.Exact, edge.Confidence);
        Assert.Equal(new Evidence("payments", "src/PAYB010.cbl", 10, "c0ffee"), edge.Evidence);
    }

    [Fact]
    public void Reference_resolves_to_a_shared_repo_before_other_repos()
    {
        var pgm = Defines(Program, "PAYB010");
        var graph = Linker.Link(
        [
            File("payments", "src/PAYB010.cbl", pgm, Ref(pgm, Includes, Copybook, "CUSTREC")),
            File("customers", "CUSTREC.cpy", Defines(Copybook, "CUSTREC")),
            File("shared-copylib", "CUSTREC.cpy", Defines(Copybook, "CUSTREC")),
        ], Catalog, Options);

        var edge = SingleEdge(graph, "program:PAYB010@payments");
        Assert.Equal("copybook:CUSTREC@shared-copylib", edge.ToId);
        Assert.Equal(Confidence.Exact, edge.Confidence);
    }

    [Fact]
    public void A_unique_definition_in_another_repo_is_inferred_and_several_are_ambiguous()
    {
        var pgm = Defines(Program, "PAYB010");
        var graph = Linker.Link(
        [
            File("payments", "src/PAYB010.cbl", pgm,
                Ref(pgm, Calls, Program, "CUSTLKUP"),
                Ref(pgm, Calls, Program, "DATECONV", Confidence.Dynamic)),
            File("customers", "CUSTLKUP.cbl", Defines(Program, "CUSTLKUP")),
            File("utils-a", "DATECONV.cbl", Defines(Program, "DATECONV")),
            File("utils-b", "DATECONV.cbl", Defines(Program, "DATECONV")),
        ], Catalog, Options);

        var edges = graph.Edges.Where(e => e.FromId == "program:PAYB010@payments").ToDictionary(e => e.ToId);
        Assert.Equal(Confidence.Inferred, edges["program:CUSTLKUP@customers"].Confidence);
        Assert.Equal(Confidence.Ambiguous, edges["program:DATECONV@utils-a"].Confidence);
        Assert.Equal(Confidence.Ambiguous, edges["program:DATECONV@utils-b"].Confidence);
    }

    [Fact]
    public void Unknown_names_and_unresolved_references_get_an_unresolved_node()
    {
        var pgm = Defines(Program, "PAYB010");
        var graph = Linker.Link(
        [
            File("payments", "src/PAYB010.cbl", pgm,
                Ref(pgm, Includes, Copybook, "NOWHERE"),
                Ref(pgm, Calls, Program, "{WS-PGM}", Confidence.Unresolved)),
        ], Catalog, Options);

        var nowhere = Assert.Single(graph.Nodes, n => n.Name == "NOWHERE");
        Assert.False(nowhere.Resolved);
        Assert.Equal("copybook:NOWHERE@?", nowhere.Id);
        Assert.All(graph.Edges, e => Assert.Equal(Confidence.Unresolved, e.Confidence));
    }

    [Fact]
    public void Global_kinds_get_one_node_for_all_repos_and_keep_the_reference_confidence()
    {
        var a = Defines(Program, "PAYB010");
        var b = Defines(Program, "CUSTB010");
        var graph = Linker.Link(
        [
            File("payments", "PAYB010.cbl", a, Ref(a, Reads, Table, "PAY.CUSTOMER")),
            File("customers", "CUSTB010.cbl", b, Ref(b, Reads, Table, "PAY.CUSTOMER")),
        ], Catalog, Options);

        var table = Assert.Single(graph.Nodes, n => n.Kind == Table);
        Assert.Equal("db2_table:PAY.CUSTOMER", table.Id);
        Assert.True(table.Resolved);
        Assert.Equal(2, graph.Edges.Count(e => e.ToId == table.Id && e.Confidence == Confidence.Exact));
    }

    [Fact]
    public void Edges_from_a_stale_file_are_marked_stale()
    {
        var pgm = Defines(Program, "PAYB010");
        var stale = File("payments", "PAYB010.cbl", pgm, Ref(pgm, Reads, Table, "PAY.CUSTOMER")) with { Stale = true };

        var graph = Linker.Link([stale], Catalog, Options);

        Assert.True(Assert.Single(graph.Edges).Stale);
    }
}
