using DepIndex.Core.Linking;
using DepIndex.Core.Model;
using DepIndex.Core.Modules;
using DepIndex.Core.Parsing;

namespace DepIndex.Tests.Core;

/// <summary>A small module and helpers to build parse results for Core tests, without a real language.</summary>
internal static class TestGraph
{
    public static readonly NodeKind Program = new("program");
    public static readonly NodeKind Copybook = new("copybook");
    public static readonly NodeKind Table = new("db2_table");
    public static readonly NodeKind Job = new("jcl_job");
    public static readonly EdgeKind Includes = new("includes");
    public static readonly EdgeKind Calls = new("calls");
    public static readonly EdgeKind Reads = new("reads");
    public static readonly EdgeKind Runs = new("runs");

    public static readonly ModuleCatalog Catalog = new([new TestModule()]);

    public static FileParse File(string repo, string path, SymbolDefinition definition, params SymbolReference[] references) =>
        new(repo, path, "c0ffee", Stale: false, new ParseResult([definition], references, []));

    public static SymbolDefinition Defines(NodeKind kind, string name) => new(kind, name, 1);

    public static SymbolReference Ref(SymbolDefinition from, EdgeKind edge, NodeKind kind, string name,
        Confidence confidence = Confidence.Exact, int line = 10) =>
        new(from.Key, edge, new SymbolKey(kind, name), line, confidence, SymbolReference.NoAttributes);

    private sealed class TestModule : IIndexModule
    {
        public string Name => "test";

        public IReadOnlyList<IDependencyParser> Parsers => [];

        public IReadOnlyList<NodeKindInfo> NodeKinds =>
        [
            new(Program, IsGlobal: false, "program"),
            new(Copybook, IsGlobal: false, "copybook"),
            new(Job, IsGlobal: false, "job"),
            new(Table, IsGlobal: true, "table"),
        ];

        public IReadOnlyList<ImpactRule> ImpactRules =>
        [
            new(Copybook, Follow: [Includes], WalkThrough: [Copybook]),
            new(Program, Follow: [Calls, Runs], WalkThrough: []),
            new(Table, Follow: [Reads, Runs], WalkThrough: [Program]),
        ];
    }
}
