using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using DepIndex.Core.Sources;

namespace DepIndex.Sources;

/// <summary>
/// Reads repos from a local folder: each sub folder is one repo. Use it for cloned repos, mainframe exports
/// and tests. The "commit" is a hash of all file ids, so any change to the working tree gives a new scan.
/// </summary>
public sealed class LocalFolderSource(string root, IReadOnlyCollection<string>? excludedFolders = null) : ISourceConnector
{
    private readonly string _root = Path.GetFullPath(root);
    private readonly HashSet<string> _excluded = new(excludedFolders ?? [".git", "bin", "obj", "node_modules", ".vs", ".idea"],
        StringComparer.OrdinalIgnoreCase);

    public string Name => $"local:{_root}";

    public async IAsyncEnumerable<RepoRef> ListReposAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var directory in Directory.EnumerateDirectories(_root).Order(StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = Path.GetFileName(directory);
            if (!name.StartsWith('.') && !_excluded.Contains(name))
            {
                yield return new RepoRef(name, name, directory, null);
            }
        }

        await Task.CompletedTask;
    }

    public async Task<RepoSnapshot?> GetSnapshotAsync(RepoRef repo, CancellationToken cancellationToken = default)
    {
        var files = new List<FileEntry>();
        foreach (var path in EnumerateFiles(repo.Key))
        {
            var bytes = await File.ReadAllBytesAsync(path, cancellationToken);
            files.Add(new FileEntry(Path.GetRelativePath(repo.Key, path).Replace('\\', '/'), GitBlob.Sha1(bytes)));
        }

        if (files.Count == 0)
        {
            return null;
        }

        var tree = string.Join('\n', files.Select(f => $"{f.Path} {f.BlobSha}"));
        return new RepoSnapshot("local-" + Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(tree))), files);
    }

    public Task<byte[]> ReadFileAsync(RepoRef repo, FileEntry file, CancellationToken cancellationToken = default) =>
        File.ReadAllBytesAsync(Path.Combine(repo.Key, file.Path), cancellationToken);

    private IEnumerable<string> EnumerateFiles(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory).Order(StringComparer.Ordinal))
        {
            yield return file;
        }

        foreach (var sub in Directory.EnumerateDirectories(directory).Order(StringComparer.Ordinal))
        {
            if (!_excluded.Contains(Path.GetFileName(sub)) && new DirectoryInfo(sub).LinkTarget is null)
            {
                foreach (var file in EnumerateFiles(sub))
                {
                    yield return file;
                }
            }
        }
    }
}
