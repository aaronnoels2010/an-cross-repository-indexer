using System.Runtime.CompilerServices;
using DepIndex.Core.Sources;
using DepIndex.Sources;

namespace DepIndex.Tests.Sources;

public sealed class BlobCachingSourceTests : IDisposable
{
    private const string Sha = "0123456789abcdef0123456789abcdef01234567";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "depindex-blobs-" + Guid.NewGuid().ToString("N"));
    private readonly RepoRef _repo = new("P/r", "r", "key", null);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public async Task A_blob_is_read_from_the_inner_source_once_and_then_from_the_cache()
    {
        var inner = new CountingSource([1, 2, 3]);
        var cached = new BlobCachingSource(inner, _folder);
        var entry = new FileEntry("a.cs", Sha);

        var first = await cached.ReadFileAsync(_repo, entry);
        var second = await new BlobCachingSource(inner, _folder).ReadFileAsync(_repo, entry);

        Assert.Equal([1, 2, 3], first);
        Assert.Equal([1, 2, 3], second);
        Assert.Equal(1, inner.Reads);
    }

    [Fact]
    public async Task A_blob_over_the_size_limit_is_not_stored()
    {
        var inner = new CountingSource([1, 2, 3]);
        var cached = new BlobCachingSource(inner, _folder, maxBytes: 2);
        var entry = new FileEntry("a.cs", Sha);

        await cached.ReadFileAsync(_repo, entry);
        await cached.ReadFileAsync(_repo, entry);

        Assert.Equal(2, inner.Reads);
    }

    [Fact]
    public async Task A_blob_id_that_is_not_hexadecimal_never_reaches_the_file_system()
    {
        var inner = new CountingSource([1]);
        var cached = new BlobCachingSource(inner, _folder);
        var entry = new FileEntry("a.cs", "..\\..\\evil");

        await cached.ReadFileAsync(_repo, entry);
        await cached.ReadFileAsync(_repo, entry);

        Assert.Equal(2, inner.Reads);
        Assert.False(Directory.Exists(_folder) && Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories).Any());
    }

    [Fact]
    public async Task The_name_and_the_repo_and_snapshot_calls_come_from_the_inner_source()
    {
        var inner = new CountingSource([1]);
        var cached = new BlobCachingSource(inner, _folder);

        var repos = new List<RepoRef>();
        await foreach (var repo in cached.ListReposAsync())
        {
            repos.Add(repo);
        }

        Assert.Equal(inner.Name, cached.Name);
        Assert.Equal([_repo], repos);
        Assert.Equal("head", (await cached.GetSnapshotAsync(_repo))!.Commit);
    }

    private sealed class CountingSource(byte[] content) : ISourceConnector
    {
        public int Reads { get; private set; }

        public string Name => "fake";

        public async IAsyncEnumerable<RepoRef> ListReposAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return new RepoRef("P/r", "r", "key", null);
            await Task.CompletedTask;
        }

        public Task<RepoSnapshot?> GetSnapshotAsync(RepoRef repo, CancellationToken cancellationToken = default) =>
            Task.FromResult<RepoSnapshot?>(new RepoSnapshot("head", []));

        public Task<byte[]> ReadFileAsync(RepoRef repo, FileEntry file, CancellationToken cancellationToken = default)
        {
            Reads++;
            return Task.FromResult(content);
        }
    }
}
