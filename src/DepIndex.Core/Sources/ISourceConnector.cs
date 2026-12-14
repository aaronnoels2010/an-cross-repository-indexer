namespace DepIndex.Core.Sources;

/// <summary>A repository that a connector can read.</summary>
/// <param name="Id">Stable, readable id, for example "Payments/payments-batch". Used in node ids.</param>
/// <param name="Key">Connector-specific handle, for example the Azure DevOps repo GUID or a folder path.</param>
/// <param name="WebUrl">Base URL to show files in a browser, or null.</param>
public sealed record RepoRef(string Id, string Name, string Key, string? WebUrl);

/// <summary>A file in a repo snapshot. <see cref="BlobSha"/> is the Git blob SHA-1, so unchanged files are not read again.</summary>
public sealed record FileEntry(string Path, string BlobSha);

/// <summary>The state of the default branch: its head commit and all files.</summary>
public sealed record RepoSnapshot(string Commit, IReadOnlyList<FileEntry> Files);

/// <summary>
/// Reads repos from a source system: Azure DevOps Git, a local folder, and later a mainframe library manager.
/// Paths use "/" and have no leading slash.
/// </summary>
public interface ISourceConnector
{
    /// <summary>Scope of this connector, for example "ado:contoso". Repos of this scope that disappear are deleted from the index.</summary>
    string Name { get; }

    IAsyncEnumerable<RepoRef> ListReposAsync(CancellationToken cancellationToken = default);

    /// <summary>Returns null for an empty repo or a repo without a default branch.</summary>
    Task<RepoSnapshot?> GetSnapshotAsync(RepoRef repo, CancellationToken cancellationToken = default);

    Task<byte[]> ReadFileAsync(RepoRef repo, FileEntry file, CancellationToken cancellationToken = default);
}
