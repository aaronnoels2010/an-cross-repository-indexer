using System.Text;
using DepIndex.Core.Sources;
using DepIndex.Sources;

namespace DepIndex.Tests.Sources;

public sealed class LocalFolderSourceTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("depindex-local-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private void Write(string relative, string text)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    [Fact]
    public async Task Each_sub_folder_is_a_repo_with_relative_paths_and_git_blob_ids()
    {
        Write("payments/src/PAYB010.cbl", "hello\n");
        Write("payments/bin/out.cbl", "ignored");
        Write("payments/.git/config", "ignored");
        Write("customers/copy/CUSTREC.cpy", "x");
        var source = new LocalFolderSource(_root);

        var repos = await source.ListReposAsync().ToListAsync();
        Assert.Equal(["customers", "payments"], repos.Select(r => r.Id));

        var snapshot = await source.GetSnapshotAsync(repos[1]);
        var file = Assert.Single(snapshot!.Files);
        Assert.Equal("src/PAYB010.cbl", file.Path);
        Assert.Equal("ce013625030ba8dba906f756967f9e9ca394464a", file.BlobSha); // git hash-object of "hello\n"
        Assert.Equal("hello\n", Encoding.UTF8.GetString(await source.ReadFileAsync(repos[1], file)));
    }

    [Fact]
    public async Task Commit_id_changes_when_a_file_changes()
    {
        Write("payments/src/PAYB010.cbl", "v1");
        var source = new LocalFolderSource(_root);
        var repo = (await source.ListReposAsync().ToListAsync()).Single();
        var first = (await source.GetSnapshotAsync(repo))!.Commit;

        Write("payments/src/PAYB010.cbl", "v2");

        Assert.NotEqual(first, (await source.GetSnapshotAsync(repo))!.Commit);
    }

    [Fact]
    public async Task Symbolic_links_to_folders_are_not_followed()
    {
        Write("payments/src/PAYB010.cbl", "x");
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(_root, "payments", "src", "loop"), Path.Combine(_root, "payments"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return; // the OS does not allow symbolic links here
        }

        var source = new LocalFolderSource(_root);
        var repo = (await source.ListReposAsync().ToListAsync()).Single();

        Assert.Single((await source.GetSnapshotAsync(repo))!.Files);
    }
}
