using System.Collections.Concurrent;
using DepIndex.Core.Linking;
using DepIndex.Core.Modules;
using DepIndex.Core.Parsing;
using DepIndex.Core.Sources;
using DepIndex.Core.Storage;
using DepIndex.Core.Text;

namespace DepIndex.Core;

public sealed class IndexerOptions
{
    /// <summary>Repos scanned at the same time. Keep it low enough for the Azure DevOps rate limits.</summary>
    public int MaxParallelRepos { get; set; } = 8;

    /// <summary>Files read and parsed at the same time inside one repo. Requests in flight = repos × files.</summary>
    public int MaxParallelFilesPerRepo { get; set; } = 4;

    public long MaxFileBytes { get; set; } = 5 * 1024 * 1024;

    /// <summary>Scan repos even when their head commit did not change.</summary>
    public bool Force { get; set; }

    public Action<string>? Log { get; set; }
}

/// <summary>Counters of one scan. Thread safe.</summary>
public sealed class ScanSummary
{
    private int _reposSeen, _reposScanned, _reposUnchanged, _reposFailed, _reposDeleted;
    private int _filesParsed, _filesReused, _filesFailed, _filesSkipped, _filesDeleted;

    public int ReposSeen => _reposSeen;
    public int ReposScanned => _reposScanned;
    public int ReposUnchanged => _reposUnchanged;
    public int ReposFailed => _reposFailed;
    public int ReposDeleted => _reposDeleted;
    public int FilesParsed => _filesParsed;
    public int FilesReused => _filesReused;
    public int FilesFailed => _filesFailed;
    public int FilesSkipped => _filesSkipped;
    public int FilesDeleted => _filesDeleted;
    public int Nodes { get; internal set; }
    public int Edges { get; internal set; }

    /// <summary>False when no repo changed, so the graph was kept as it was.</summary>
    public bool GraphRebuilt { get; internal set; }

    internal bool AnyChange => _reposScanned + _reposDeleted + _filesDeleted > 0;

    internal void RepoSeen(int count) => _reposSeen = count;
    internal void RepoScanned() => Interlocked.Increment(ref _reposScanned);
    internal void RepoUnchanged() => Interlocked.Increment(ref _reposUnchanged);
    internal void RepoFailed() => Interlocked.Increment(ref _reposFailed);
    internal void RepoDeleted() => Interlocked.Increment(ref _reposDeleted);
    internal void FileParsed() => Interlocked.Increment(ref _filesParsed);
    internal void FileReused() => Interlocked.Increment(ref _filesReused);
    internal void FileFailed() => Interlocked.Increment(ref _filesFailed);
    internal void FileSkipped() => Interlocked.Increment(ref _filesSkipped);
    internal void FilesDeletedAdd(int count) => Interlocked.Add(ref _filesDeleted, count);

    public override string ToString() =>
        $"repos: {ReposSeen} seen, {ReposScanned} scanned, {ReposUnchanged} unchanged, {ReposFailed} failed, {ReposDeleted} deleted; " +
        $"files: {FilesParsed} parsed, {FilesReused} reused, {FilesFailed} failed, {FilesSkipped} skipped, {FilesDeleted} deleted; " +
        (GraphRebuilt ? $"graph: {Nodes} nodes, {Edges} edges" : "graph: unchanged");
}

/// <summary>
/// Runs the scan phase (incremental, per repo, by blob SHA) and then the link phase (decision D16).
/// One failed repo or file never stops the scan.
/// </summary>
public sealed class Indexer(ISourceConnector source, IIndexStore store, ModuleCatalog catalog, LinkOptions linkOptions, IndexerOptions options)
{
    private sealed record FileJob(FileEntry File, IDependencyParser Parser, string ParseKey, FileRecord? Old);

    public async Task<ScanSummary> ScanAsync(CancellationToken cancellationToken = default)
    {
        await store.InitializeAsync(cancellationToken);
        var summary = new ScanSummary();

        var repos = new List<RepoRef>();
        await foreach (var repo in source.ListReposAsync(cancellationToken))
        {
            repos.Add(repo);
        }

        summary.RepoSeen(repos.Count);
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, options.MaxParallelRepos), CancellationToken = cancellationToken };
        await Parallel.ForEachAsync(repos, parallel, async (repo, token) => await ScanRepoAsync(repo, summary, token));

        var listed = repos.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var gone in (await store.GetReposAsync(source.Name, cancellationToken)).Where(r => !listed.Contains(r.Id)))
        {
            options.Log?.Invoke($"repo {gone.Id}: deleted from the source");
            await store.DeleteRepoAsync(gone.Id, cancellationToken);
            summary.RepoDeleted();
        }

        if (summary.AnyChange)
        {
            var graph = await Linker.RebuildAsync(store, catalog, linkOptions, cancellationToken);
            summary.Nodes = graph.Nodes.Count;
            summary.Edges = graph.Edges.Count;
            summary.GraphRebuilt = true;
        }

        return summary;
    }

    private async Task ScanRepoAsync(RepoRef repo, ScanSummary summary, CancellationToken cancellationToken)
    {
        var previous = await store.GetRepoAsync(repo.Id, cancellationToken);
        try
        {
            var snapshot = await source.GetSnapshotAsync(repo, cancellationToken);
            if (snapshot is null)
            {
                var gone = (await store.GetFilesAsync(repo.Id, cancellationToken)).Select(f => f.Path).ToList();
                summary.FilesDeletedAdd(gone.Count);
                await store.ApplyFileChangesAsync(repo.Id, [], gone, cancellationToken);
                await store.SaveRepoAsync(State(repo, null, RepoStatus.Empty, null), cancellationToken);
                return;
            }

            if (!options.Force && previous is { Status: RepoStatus.Ok } && previous.LastScannedCommit == snapshot.Commit)
            {
                summary.RepoUnchanged();
                return;
            }

            await ScanFilesAsync(repo, snapshot, summary, cancellationToken);
            await store.SaveRepoAsync(State(repo, snapshot.Commit, RepoStatus.Ok, null), cancellationToken);
            summary.RepoScanned();
            options.Log?.Invoke($"repo {repo.Id}: scanned at {snapshot.Commit}");
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested) // an HttpClient timeout is not a user cancel
        {
            summary.RepoFailed();
            options.Log?.Invoke($"repo {repo.Id}: failed: {ex.Message}");
            await store.SaveRepoAsync(State(repo, previous?.LastScannedCommit, RepoStatus.Failed, ex.Message), cancellationToken);
        }
    }

    private async Task ScanFilesAsync(RepoRef repo, RepoSnapshot snapshot, ScanSummary summary, CancellationToken cancellationToken)
    {
        var existing = (await store.GetFilesAsync(repo.Id, cancellationToken)).ToDictionary(f => f.Path, StringComparer.Ordinal);
        var relevant = new HashSet<string>(StringComparer.Ordinal);
        var jobs = new List<FileJob>();

        foreach (var file in snapshot.Files)
        {
            if (catalog.ParserFor(file.Path) is not { } parser)
            {
                continue;
            }

            relevant.Add(file.Path);
            var parseKey = ParseKey(parser, file);
            var old = existing.GetValueOrDefault(file.Path);
            if (old is not { Status: FileStatus.Parsed } || old.ParseKey != parseKey)
            {
                jobs.Add(new FileJob(file, parser, parseKey, old));
            }
        }

        var upserts = new ConcurrentBag<FileRecord>();
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, options.MaxParallelFilesPerRepo), CancellationToken = cancellationToken };
        await Parallel.ForEachAsync(jobs, parallel, async (job, token) =>
            upserts.Add(await ParseFileAsync(repo, snapshot.Commit, job, summary, token)));

        var deleted = existing.Keys.Where(p => !relevant.Contains(p)).ToList();
        summary.FilesDeletedAdd(deleted.Count);
        await store.ApplyFileChangesAsync(repo.Id, upserts.ToList(), deleted, cancellationToken);
    }

    private async Task<FileRecord> ParseFileAsync(RepoRef repo, string commit, FileJob job, ScanSummary summary, CancellationToken cancellationToken)
    {
        FileRecord Record(FileStatus status, ParseResult? result, string? message = null, string? encoding = null) =>
            new(repo.Id, job.File.Path, job.File.BlobSha, commit, job.ParseKey, status, message, encoding, result);

        if (await store.FindCachedParseAsync(job.ParseKey, cancellationToken) is { } cached)
        {
            summary.FileReused();
            return Record(FileStatus.Parsed, cached);
        }

        var bytes = await source.ReadFileAsync(repo, job.File, cancellationToken);
        if (bytes.Length > options.MaxFileBytes)
        {
            summary.FileSkipped();
            return Record(FileStatus.Skipped, null, $"file is {bytes.Length} bytes; the limit is {options.MaxFileBytes}");
        }

        var decoded = TextDecoder.Decode(bytes);
        try
        {
            var result = job.Parser.Parse(new SourceFile(repo.Id, job.File.Path, decoded.Text));
            summary.FileParsed();
            return Record(FileStatus.Parsed, result, null, decoded.Encoding);
        }
        catch (Exception ex)
        {
            summary.FileFailed();
            options.Log?.Invoke($"repo {repo.Id}: {job.File.Path}: parse failed: {ex.Message}");
            return job.Old?.Result is { } previous
                ? Record(FileStatus.Stale, previous, ex.Message, decoded.Encoding) with { Commit = job.Old.Commit }
                : Record(FileStatus.Failed, null, ex.Message, decoded.Encoding);
        }
    }

    private RepoState State(RepoRef repo, string? commit, RepoStatus status, string? error) =>
        new(repo.Id, source.Name, repo.Name, repo.WebUrl, commit, DateTimeOffset.UtcNow, status, error);

    /// <summary>
    /// Parser id and version (which includes its settings), blob and path. The path matters: a copybook takes its name
    /// from the file name, and a file without an extension takes its kind from its folders.
    /// </summary>
    private static string ParseKey(IDependencyParser parser, FileEntry file) =>
        Hashing.Sha256Hex($"{parser.Id}|{parser.Version}|{file.BlobSha}|{file.Path}");
}
