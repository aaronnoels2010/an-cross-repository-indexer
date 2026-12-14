using System.Runtime.CompilerServices;
using System.Text;
using DepIndex.Core.Sources;

namespace DepIndex.Tests.Core;

/// <summary>An in-memory source system. Counts file reads, so tests can prove incremental behaviour.</summary>
internal sealed class FakeSource(string name = "fake") : ISourceConnector
{
    public Dictionary<string, (string Commit, Dictionary<string, string> Files)> Repos { get; } = [];

    public HashSet<string> FailingRepos { get; } = [];

    public List<string> Reads { get; } = [];

    public Exception Failure { get; set; } = new HttpRequestException("503 Service Unavailable");

    public string Name => name;

    public void Put(string repo, string commit, params (string Path, string Text)[] files) =>
        Repos[repo] = (commit, files.ToDictionary(f => f.Path, f => f.Text));

    public async IAsyncEnumerable<RepoRef> ListReposAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var id in Repos.Keys.Order())
        {
            await Task.Yield();
            yield return new RepoRef(id, id, id, null);
        }
    }

    public Task<RepoSnapshot?> GetSnapshotAsync(RepoRef repo, CancellationToken cancellationToken = default)
    {
        if (FailingRepos.Contains(repo.Id))
        {
            throw Failure;
        }

        var (commit, files) = Repos[repo.Id];
        if (files.Count == 0)
        {
            return Task.FromResult<RepoSnapshot?>(null);
        }

        return Task.FromResult<RepoSnapshot?>(new RepoSnapshot(commit,
            files.Select(f => new FileEntry(f.Key, GitBlob.Sha1(Encoding.UTF8.GetBytes(f.Value)))).ToList()));
    }

    public Task<byte[]> ReadFileAsync(RepoRef repo, FileEntry file, CancellationToken cancellationToken = default)
    {
        Reads.Add($"{repo.Id}/{file.Path}");
        return Task.FromResult(Encoding.UTF8.GetBytes(Repos[repo.Id].Files[file.Path]));
    }
}
