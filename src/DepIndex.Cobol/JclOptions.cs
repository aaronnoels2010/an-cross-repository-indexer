namespace DepIndex.Cobol;

/// <summary>Settings for the JCL parser. All values can come from the config file.</summary>
public sealed class JclOptions
{
    public List<string> JobExtensions { get; set; } = [".jcl", ".jcls", ".job"];

    public List<string> ProcExtensions { get; set; } = [".proc", ".prc"];

    public List<string> IncludeExtensions { get; set; } = [".jclinc"];

    /// <summary>Folder names for files without an extension (mainframe exports). Case is ignored.</summary>
    public List<string> JobFolders { get; set; } = ["jcl", "jcllib", "joblib", "cntl"];

    public List<string> ProcFolders { get; set; } = ["proclib", "procs", "proc"];

    public List<string> IncludeFolders { get; set; } = ["inclib"];

    /// <summary>System utilities. A step that runs one gives a "utility" node, not a program. A trailing "*" matches a prefix.</summary>
    public List<string> UtilityPrograms { get; set; } =
    [
        "IEFBR14", "IEBGENER", "IEBCOPY", "IEBUPDTE", "IEBCOMPR", "IEHLIST", "IEHMOVE", "IDCAMS", "ADRDSSU",
        "SORT", "ICEMAN", "ICETOOL", "SYNCSORT", "DFSORT", "IKJEFT*", "IRXJCL", "BPXBATCH", "DSNUTILB",
        "DFSRRC00", "FTP", "IEWL", "HEWL", "IGYCRCTL", "ASMA90", "DSNHPC",
    ];

    /// <summary>DD names whose in-stream data has TSO commands, for example "RUN PROGRAM(X)" for DB2 batch.</summary>
    public List<string> TsoCommandDdNames { get; set; } = ["SYSTSIN"];

    public bool IsUtility(string program) => NamePatterns.Matches(UtilityPrograms, program);

    public bool IsJcl(string path) => IsJob(path) || IsProc(path) || IsInclude(path);

    public bool IsJob(string path) => PathRules.Matches(path, JobExtensions, JobFolders);

    public bool IsProc(string path) => PathRules.Matches(path, ProcExtensions, ProcFolders);

    public bool IsInclude(string path) => PathRules.Matches(path, IncludeExtensions, IncludeFolders);
}
