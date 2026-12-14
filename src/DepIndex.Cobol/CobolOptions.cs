namespace DepIndex.Cobol;

/// <summary>Settings for the COBOL parser. All values can come from the config file.</summary>
public sealed class CobolOptions
{
    public List<string> ProgramExtensions { get; set; } = [".cbl", ".cob", ".cobol"];

    public List<string> CopybookExtensions { get; set; } = [".cpy", ".copy", ".cbk"];

    /// <summary>Folder names for program files without an extension (mainframe exports). Case is ignored.</summary>
    public List<string> ProgramFolders { get; set; } = ["cobol", "cbl", "cobsrc", "srclib"];

    /// <summary>Folder names for copybook files without an extension. Case is ignored.</summary>
    public List<string> CopybookFolders { get; set; } = ["copylib", "copybook", "copybooks", "cpy", "copy"];

    /// <summary>System copybooks and runtime routines. A trailing "*" matches a prefix.</summary>
    public List<string> IgnoredNames { get; set; } =
    [
        "SQLCA", "SQLDA", "DFHAID", "DFHBMSCA", "DFHEIBLK", "DFHCOMMAREA",
        "CEE*", "IGZ*", "ILBO*", "DSNTIAR", "DSNHLI", "CBLTDLI", "AIBTDLI",
    ];

    public bool IsProgram(string path) => PathRules.Matches(path, ProgramExtensions, ProgramFolders);

    public bool IsCopybook(string path) => PathRules.Matches(path, CopybookExtensions, CopybookFolders);

    public bool IsIgnored(string name) => NamePatterns.Matches(IgnoredNames, name);
}

internal static class PathRules
{
    /// <summary>A file with an extension matches on the extension. A file without one matches on any folder name in its path.</summary>
    public static bool Matches(string path, List<string> extensions, List<string> folders)
    {
        var extension = Path.GetExtension(path);
        if (extension.Length > 0)
        {
            return extensions.Contains(extension, StringComparer.OrdinalIgnoreCase);
        }

        var segments = path.Split('/', '\\');
        return segments[..^1].Any(segment => folders.Contains(segment, StringComparer.OrdinalIgnoreCase));
    }
}

internal static class NamePatterns
{
    /// <summary>True when the name equals a pattern, or starts with a pattern that ends in "*".</summary>
    public static bool Matches(IEnumerable<string> patterns, string name) =>
        patterns.Any(p => p.EndsWith('*')
            ? name.StartsWith(p[..^1], StringComparison.OrdinalIgnoreCase)
            : name.Equals(p, StringComparison.OrdinalIgnoreCase));
}
