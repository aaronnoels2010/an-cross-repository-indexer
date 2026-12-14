using DepIndex.Cobol;
using DepIndex.Core;
using DepIndex.Core.Linking;
using DepIndex.Core.Modules;
using DepIndex.Core.Parsing;
using DepIndex.Core.Storage;
using DepIndex.Storage.Sqlite;

namespace DepIndex.Tests.Core;

public sealed class IndexerTests : IAsyncLifetime
{
    private const string Program = "000100 PROGRAM-ID. PAYB010.\n000200     COPY CUSTREC.";
    private const string Copybook = "000100 01  CUSTOMER-RECORD.";

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"depindex-{Guid.NewGuid():N}.db");
    private readonly FakeSource _source = new();
    private SqliteIndexStore _store = null!;

    public async Task InitializeAsync()
    {
        _store = new SqliteIndexStore(_dbPath);
        await _store.InitializeAsync();
    }

    public Task DisposeAsync()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(_dbPath);
        return Task.CompletedTask;
    }

    private Indexer CreateIndexer(IndexerOptions? options = null, params IIndexModule[] extra) =>
        new(_source, _store, new ModuleCatalog([new CobolModule(), .. extra]), new LinkOptions(), options ?? new IndexerOptions());

    [Fact]
    public async Task First_scan_parses_relevant_files_and_links_the_graph()
    {
        _source.Put("payments", "c1", ("src/PAYB010.cbl", Program), ("copy/CUSTREC.cpy", Copybook), ("README.md", "# docs"));

        var summary = await CreateIndexer().ScanAsync();

        Assert.Equal(2, summary.FilesParsed);
        Assert.DoesNotContain("payments/README.md", _source.Reads);
        var edge = Assert.Single(await _store.GetIncomingEdgesAsync("copybook:CUSTREC@payments"));
        Assert.Equal("program:PAYB010@payments", edge.FromId);
        Assert.Equal("c1", edge.Evidence.Commit);
        Assert.Equal("c1", (await _store.GetRepoAsync("payments"))!.LastScannedCommit);
    }

    [Fact]
    public async Task Unchanged_head_commit_reads_no_files_and_changed_files_are_read_alone()
    {
        _source.Put("payments", "c1", ("src/PAYB010.cbl", Program), ("copy/CUSTREC.cpy", Copybook));
        await CreateIndexer().ScanAsync();
        _source.Reads.Clear();

        var unchanged = await CreateIndexer().ScanAsync();
        Assert.Equal(1, unchanged.ReposUnchanged);
        Assert.Empty(_source.Reads);
        Assert.False(unchanged.GraphRebuilt);

        _source.Put("payments", "c2", ("src/PAYB010.cbl", Program.Replace("CUSTREC", "ADDRREC")), ("copy/CUSTREC.cpy", Copybook));
        await CreateIndexer().ScanAsync();

        Assert.Equal(["payments/src/PAYB010.cbl"], _source.Reads);
        Assert.Empty(await _store.GetIncomingEdgesAsync("copybook:CUSTREC@payments"));
        Assert.Single(await _store.GetIncomingEdgesAsync("copybook:ADDRREC@?"));
    }

    [Fact]
    public async Task Deleted_files_and_deleted_repos_leave_the_index()
    {
        _source.Put("payments", "c1", ("src/PAYB010.cbl", Program), ("copy/CUSTREC.cpy", Copybook));
        _source.Put("old-repo", "c1", ("src/OLD.cbl", "000100 PROGRAM-ID. OLD."));
        await CreateIndexer().ScanAsync();

        _source.Put("payments", "c2", ("copy/CUSTREC.cpy", Copybook));
        _source.Repos.Remove("old-repo");
        var summary = await CreateIndexer().ScanAsync();

        Assert.Equal(1, summary.FilesDeleted);
        Assert.Equal(1, summary.ReposDeleted);
        Assert.Null(await _store.GetNodeAsync("program:PAYB010@payments"));
        Assert.Null(await _store.GetRepoAsync("old-repo"));
    }

    [Fact]
    public async Task Same_file_content_in_another_repo_is_taken_from_the_parse_cache()
    {
        _source.Put("payments", "c1", ("copy/CUSTREC.cpy", Copybook));
        _source.Put("billing", "c1", ("copy/CUSTREC.cpy", Copybook));

        var summary = await CreateIndexer(new IndexerOptions { MaxParallelRepos = 1 }).ScanAsync();

        Assert.Single(_source.Reads);
        Assert.Equal(1, summary.FilesReused);
        Assert.NotNull(await _store.GetNodeAsync("copybook:CUSTREC@billing"));
    }

    [Fact]
    public async Task A_file_that_stops_parsing_keeps_its_old_edges_as_stale()
    {
        var module = new FailingModule();
        _source.Put("payments", "c1", ("x/PAYB010.boom", "ok"));
        await CreateIndexer(null, module).ScanAsync();

        _source.Put("payments", "c2", ("x/PAYB010.boom", "FAIL"));
        var summary = await CreateIndexer(null, module).ScanAsync();

        Assert.Equal(1, summary.FilesFailed);
        var edge = Assert.Single(await _store.GetIncomingEdgesAsync("copybook:CUSTREC@?"));
        Assert.True(edge.Stale);
        var file = Assert.Single(await _store.GetFilesAsync("payments"));
        Assert.Equal(FileStatus.Stale, file.Status);
        Assert.Contains("parser broke", file.Message);
    }

    [Fact]
    public async Task A_failing_repo_is_recorded_and_does_not_stop_the_scan()
    {
        _source.Put("payments", "c1", ("src/PAYB010.cbl", Program));
        _source.Put("broken", "c1", ("src/X.cbl", Program));
        _source.FailingRepos.Add("broken");

        var summary = await CreateIndexer().ScanAsync();

        Assert.Equal(1, summary.ReposFailed);
        Assert.Equal(1, summary.ReposScanned);
        var broken = (await _store.GetRepoAsync("broken"))!;
        Assert.Equal(RepoStatus.Failed, broken.Status);
        Assert.Null(broken.LastScannedCommit);
        Assert.Contains("503", broken.Error);
    }

    [Fact]
    public async Task Files_above_the_size_limit_are_skipped()
    {
        _source.Put("payments", "c1", ("src/PAYB010.cbl", Program));

        await CreateIndexer(new IndexerOptions { MaxFileBytes = 10 }).ScanAsync();

        var file = Assert.Single(await _store.GetFilesAsync("payments"));
        Assert.Equal(FileStatus.Skipped, file.Status);
    }

    /// <summary>A module whose parser throws when the file contains "FAIL".</summary>
    private sealed class FailingModule : IIndexModule, IDependencyParser
    {
        public string Name => "failing";

        public IReadOnlyList<IDependencyParser> Parsers => [this];

        public IReadOnlyList<NodeKindInfo> NodeKinds => [];

        public IReadOnlyList<ImpactRule> ImpactRules => [];

        public string Id => "boom";

        public string Version => "1";

        public bool CanParse(string path) => path.EndsWith(".boom", StringComparison.Ordinal);

        public ParseResult Parse(SourceFile file)
        {
            if (file.Text.Contains("FAIL", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("parser broke");
            }

            var owner = new SymbolDefinition(MainframeKinds.Program, "PAYB010", 1);
            return new ParseResult([owner],
                [new SymbolReference(owner.Key, MainframeKinds.Includes, new SymbolKey(MainframeKinds.Copybook, "CUSTREC"), 1,
                    DepIndex.Core.Model.Confidence.Exact, SymbolReference.NoAttributes)], []);
        }
    }

    [Fact]
    public async Task A_repo_that_becomes_empty_leaves_the_graph()
    {
        _source.Put("payments", "c1", ("src/PAYB010.cbl", Program));
        await CreateIndexer().ScanAsync();

        _source.Put("payments", "c2");
        await CreateIndexer().ScanAsync();

        Assert.Empty(await _store.GetFilesAsync("payments"));
        Assert.Null(await _store.GetNodeAsync("program:PAYB010@payments"));
        Assert.Equal(RepoStatus.Empty, (await _store.GetRepoAsync("payments"))!.Status);
    }

    [Fact]
    public async Task A_timeout_in_one_repo_marks_it_failed_and_the_scan_continues()
    {
        _source.Put("payments", "c1", ("src/PAYB010.cbl", Program));
        _source.Put("slow", "c1", ("src/X.cbl", Program));
        _source.FailingRepos.Add("slow");
        _source.Failure = new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout");

        var summary = await CreateIndexer().ScanAsync();

        Assert.Equal(1, summary.ReposFailed);
        Assert.Equal(1, summary.ReposScanned);
    }

    [Fact]
    public async Task Force_after_a_parser_settings_change_parses_unchanged_files_again()
    {
        _source.Put("payments", "c1", ("src/PAYB010.cbl", Program), ("copy/CUSTREC.cpy", Copybook));
        await CreateIndexer().ScanAsync();

        var ignoring = new CobolModule(new CobolOptions { IgnoredNames = ["CUSTREC"] });
        await new Indexer(_source, _store, new ModuleCatalog([ignoring]), new LinkOptions(), new IndexerOptions { Force = true }).ScanAsync();

        Assert.Empty(await _store.GetIncomingEdgesAsync("copybook:CUSTREC@payments"));
    }

    [Fact]
    public async Task Same_blob_in_folders_with_a_different_meaning_is_parsed_for_each_meaning()
    {
        _source.Put("payments", "c1", ("copylib/PAYREC", "000100 01  PAY-RECORD."));
        _source.Put("billing", "c1", ("cobol/PAYREC", "000100 01  PAY-RECORD."));

        await CreateIndexer(new IndexerOptions { MaxParallelRepos = 1 }).ScanAsync();

        Assert.NotNull(await _store.GetNodeAsync("copybook:PAYREC@payments"));
        Assert.NotNull(await _store.GetNodeAsync("program:PAYREC@billing"));
    }
}
