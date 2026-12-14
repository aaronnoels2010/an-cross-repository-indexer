using DepIndex.Core.Model;

namespace DepIndex.Cobol;

/// <summary>Node and edge kinds for COBOL, DB2, CICS and JCL.</summary>
public static class MainframeKinds
{
    public static readonly NodeKind Program = new("program");
    public static readonly NodeKind Copybook = new("copybook");
    public static readonly NodeKind JclJob = new("jcl_job");
    public static readonly NodeKind JclProc = new("jcl_proc");
    public static readonly NodeKind JclInclude = new("jcl_include");
    public static readonly NodeKind Db2Table = new("db2_table");
    public static readonly NodeKind Dataset = new("dataset");
    public static readonly NodeKind Utility = new("utility");

    public static readonly EdgeKind Includes = new("includes");
    public static readonly EdgeKind Calls = new("calls");
    public static readonly EdgeKind Reads = new("reads");
    public static readonly EdgeKind Writes = new("writes");
    public static readonly EdgeKind Runs = new("runs");
    public static readonly EdgeKind Executes = new("executes");
}
