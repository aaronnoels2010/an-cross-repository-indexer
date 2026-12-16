namespace DepIndex.Keywords;

/// <summary>One word or phrase to find. The search ignores case and matches any part of the text.</summary>
public sealed class KeywordTerm
{
    /// <summary>The text to find. It is also the name of the keyword node.</summary>
    public string Name { get; set; } = "";

    /// <summary>Other spellings of the same term. They give edges to the same keyword node.</summary>
    public List<string> Aliases { get; set; } = [];

    /// <summary>File extensions where the term counts, for example ".cs". Empty means every extension that is read.</summary>
    public List<string> Extensions { get; set; } = [];

    internal IEnumerable<string> Spellings => new[] { Name }.Concat(Aliases).Where(s => !string.IsNullOrWhiteSpace(s));

    internal bool AppliesTo(string extension) => Extensions.Count == 0 || Extensions.Contains(extension, StringComparer.OrdinalIgnoreCase);
}

/// <summary>Settings of the keyword parser. All values can come from the config file.</summary>
public sealed class KeywordOptions
{
    public List<KeywordTerm> Terms { get; set; } = [];

    /// <summary>The file types that are downloaded and searched. Every file with another extension is skipped unread.</summary>
    public List<string> Extensions { get; set; } =
    [
        ".cs", ".vb", ".fs", ".csproj", ".vbproj", ".fsproj", ".props", ".targets", ".config", ".svc", ".asmx",
        ".json", ".yml", ".yaml", ".xml", ".xsd", ".wsdl", ".csv", ".sql", ".ps1", ".md",
    ];

    /// <summary>Folder names that are never searched: build output and restored packages. Case is ignored.</summary>
    public List<string> IgnoredFolders { get; set; } = ["node_modules", "bin", "obj", "packages", ".git"];
}
