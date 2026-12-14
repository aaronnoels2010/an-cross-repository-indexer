using DepIndex.Core.Modules;
using DepIndex.Core.Parsing;
using static DepIndex.Cobol.MainframeKinds;

namespace DepIndex.Cobol;

/// <summary>COBOL, DB2, CICS and z/OS JCL support: parsers, node kinds and impact rules (design section 7).</summary>
public sealed class CobolModule(CobolOptions? cobol = null, JclOptions? jcl = null) : IIndexModule
{
    public string Name => "cobol";

    public IReadOnlyList<IDependencyParser> Parsers { get; } = [new CobolParser(cobol), new JclParser(jcl)];

    public IReadOnlyList<NodeKindInfo> NodeKinds { get; } =
    [
        new(Program, IsGlobal: false, "Load module: COBOL program, or any program a job step or CALL names"),
        new(Copybook, IsGlobal: false, "COBOL copybook"),
        new(JclJob, IsGlobal: false, "JCL batch job"),
        new(JclProc, IsGlobal: false, "JCL procedure"),
        new(JclInclude, IsGlobal: false, "JCL INCLUDE group"),
        new(Db2Table, IsGlobal: true, "DB2 table or view"),
        new(Dataset, IsGlobal: true, "z/OS dataset"),
        new(Utility, IsGlobal: true, "System utility program"),
    ];

    public IReadOnlyList<ImpactRule> ImpactRules { get; } =
    [
        new(Copybook, Follow: [Includes], WalkThrough: [Copybook]),
        new(Program, Follow: [Calls, Runs, Executes], WalkThrough: [JclProc]),
        new(Utility, Follow: [Calls, Runs, Executes], WalkThrough: [JclProc]),
        new(JclProc, Follow: [Executes], WalkThrough: [JclProc]),
        new(JclInclude, Follow: [Includes], WalkThrough: []),
        new(Db2Table, Follow: [Reads, Writes, Runs, Executes], WalkThrough: [Program, JclProc]),
        new(Dataset, Follow: [Reads, Writes, Executes], WalkThrough: [JclProc]),
    ];
}
