using DepIndex.Core.Graph;
using DepIndex.Core.Linking;
using DepIndex.Core.Parsing;

namespace DepIndex.Core.Storage;

public enum FileStatus
{
    /// <summary>The file parsed. Its result is current.</summary>
    Parsed,

    /// <summary>The latest version did not parse. The result is from an older version (decision D14).</summary>
    Stale,

    /// <summary>The file was not parsed, for example because it is too large.</summary>
    Skipped,

    /// <summary>The file did not parse and no older result exists.</summary>
    Failed,
}

public enum RepoStatus
{
    Ok,

    /// <summary>No default branch or no files.</summary>
    Empty,

    /// <summary>The last scan failed. The next scan tries again.</summary>
    Failed,
}

public sealed record RepoState(
    string Id,
    string Source,
    string Name,
    string? WebUrl,
    string? LastScannedCommit,
    DateTimeOffset? LastScanAt,
    RepoStatus Status,
    string? Error);

public sealed record FileRecord(
    string Repo,
    string Path,
    string BlobSha,
    string Commit,
    string ParseKey,
    FileStatus Status,
    string? Message,
    string? Encoding,
    ParseResult? Result);

/// <summary>
/// Persistence for the scan phase (repos, files, parse results) and the link phase (graph).
/// SQLite in version 0; PostgreSQL is the planned production adapter (decision D15).
/// </summary>
public interface IIndexStore : IGraphReader
{
    Task InitializeAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RepoState>> GetReposAsync(string? source = null, CancellationToken cancellationToken = default);

    Task<RepoState?> GetRepoAsync(string id, CancellationToken cancellationToken = default);

    Task SaveRepoAsync(RepoState state, CancellationToken cancellationToken = default);

    /// <summary>Deletes the repo and its files. The next link removes its nodes and edges.</summary>
    Task DeleteRepoAsync(string id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<FileRecord>> GetFilesAsync(string repo, CancellationToken cancellationToken = default);

    /// <summary>Files with a status other than <see cref="FileStatus.Parsed"/>, without their parse result. For the gaps report.</summary>
    Task<IReadOnlyList<FileRecord>> GetUnparsedFilesAsync(string? repo = null, CancellationToken cancellationToken = default);

    /// <summary>A parse result for the same parse key (parser, version, blob, file name) in any repo.</summary>
    Task<ParseResult?> FindCachedParseAsync(string parseKey, CancellationToken cancellationToken = default);

    /// <summary>Writes new and changed files and deletes removed files in one transaction.</summary>
    Task ApplyFileChangesAsync(string repo, IReadOnlyList<FileRecord> upserts, IReadOnlyList<string> deletedPaths,
        CancellationToken cancellationToken = default);

    /// <summary>All parsed and stale files, for the link phase.</summary>
    Task<IReadOnlyList<FileParse>> GetAllParsesAsync(CancellationToken cancellationToken = default);

    /// <summary>Replaces all nodes and edges in one transaction.</summary>
    Task ReplaceGraphAsync(LinkedGraph graph, CancellationToken cancellationToken = default);
}
