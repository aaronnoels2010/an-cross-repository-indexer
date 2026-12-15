using DepIndex.Cli;
using DepIndex.Core.Linking;
using DepIndex.Core.Model;
using DepIndex.Core.Queries;
using DepIndex.Core.Storage;
using DepIndex.Mcp;
using DepIndex.Storage.Sqlite;
using Microsoft.Data.Sqlite;
using ModelContextProtocol;

namespace DepIndex.Tests.Mcp;

/// <summary>The MCP tools over the scanned samples, the same index the server serves.</summary>
public sealed class McpToolsTests : IAsyncLifetime
{
    private static readonly string RepoRoot = FindRepoRoot();
    private readonly string _db = Path.Combine(Path.GetTempPath(), $"depindex-mcp-{Guid.NewGuid():N}.db");
    private DepIndexTools _tools = null!;

    public async Task InitializeAsync()
    {
        var output = new StringWriter();
        var configPath = Path.Combine(RepoRoot, "samples", "depindex.json");
        var code = await CliApp.RunAsync(
            ["scan", "--local", Path.Combine(RepoRoot, "samples", "repos"), "--config", configPath, "--db", _db], output, output);
        Assert.True(code == 0, output.ToString());

        var store = new SqliteIndexStore(_db);
        await store.InitializeAsync();
        _tools = new DepIndexTools(new IndexQueries(store, AppConfig.Load(configPath).CreateCatalog()));
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        File.Delete(_db);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Search_finds_nodes_by_name_and_kind()
    {
        var all = await _tools.SearchAsync("PAYB0");
        Assert.Contains("program:PAYB010@payments-batch", all);

        var copybooks = await _tools.SearchAsync("CUST", "copybook");
        Assert.Contains("copybook:CUSTREC@customer-core", copybooks);
        Assert.DoesNotContain("program:", copybooks);
    }

    [Fact]
    public async Task Unknown_kind_is_a_tool_error_that_lists_the_known_kinds()
    {
        var error = await Assert.ThrowsAsync<McpException>(() => _tools.UsagesAsync("banana", "X"));
        Assert.Contains("Unknown kind 'banana'", error.Message);
        Assert.Contains("copybook", error.Message);
    }

    [Fact]
    public async Task Usages_and_deps_show_direct_edges_with_evidence()
    {
        var usages = await _tools.UsagesAsync("copybook", "CUSTREC");
        Assert.Contains("program:CUSTLKUP@customer-core includes copybook:CUSTREC@customer-core", usages);
        Assert.Contains("payments-batch/src/PAYB010.cbl", usages);

        var deps = await _tools.DepsAsync("jcl_job", "PAYNIGHT");
        Assert.Contains("runs utility:IKJEFT01", deps);
        Assert.Contains("reads dataset:CUST.MASTER.FILE", deps);
    }

    [Fact]
    public async Task Edge_rows_are_capped_at_the_limit_with_a_truncation_note()
    {
        var text = await _tools.UsagesAsync("copybook", "CUSTREC", limit: 1);
        var lines = text.Split(Environment.NewLine);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("Showing 1 of ", lines[1]);
    }

    [Fact]
    public async Task Versions_are_newest_first_with_the_files_that_use_them()
    {
        var text = await _tools.VersionsAsync("package", "Newtonsoft.Json");
        Assert.Contains("13.0.3", text);
        Assert.Contains("9.0.1", text);
        Assert.True(text.IndexOf("13.0.3", StringComparison.Ordinal) < text.IndexOf("9.0.1", StringComparison.Ordinal));
        Assert.Contains("contoso-common/src/Contoso.Common/Contoso.Common.csproj", text);
        Assert.Contains("legacy-portal/src/Portal/packages.config", text);
    }

    [Fact]
    public async Task Impact_returns_markdown_rows_and_reports_a_missing_node()
    {
        var markdown = await _tools.ImpactAsync("copybook", "ADDRREC");
        Assert.Contains("| 2 | program | BILLON1 | billing-online | includes | src/BILLON1.cbl |", markdown);

        var error = await Assert.ThrowsAsync<McpException>(() => _tools.ImpactAsync("copybook", "NOSUCH"));
        Assert.Equal("No copybook named NOSUCH in the index.", error.Message);
    }

    [Fact]
    public async Task Impact_rows_are_capped_at_fifty_with_a_truncation_note()
    {
        var db = Path.Combine(Path.GetTempPath(), $"depindex-mcp-cap-{Guid.NewGuid():N}.db");
        try
        {
            var store = new SqliteIndexStore(db);
            await store.InitializeAsync();
            var target = new Node("copybook:BIG@repo-a", new NodeKind("copybook"), "BIG", "repo-a", "copybook/BIG.cpy", true);
            var nodes = new List<Node> { target };
            var edges = new List<Edge>();
            for (var i = 0; i < 60; i++)
            {
                var program = new Node($"program:P{i:D3}@repo-a", new NodeKind("program"), $"P{i:D3}", "repo-a", $"src/P{i:D3}.cbl", true);
                nodes.Add(program);
                edges.Add(new Edge(program.Id, target.Id, new EdgeKind("includes"), new Evidence("repo-a", $"src/P{i:D3}.cbl", 1, "local-x"),
                    Confidence.Exact, false, new Dictionary<string, string>()));
            }

            await store.ReplaceGraphAsync(new LinkedGraph(nodes, edges));
            var tools = new DepIndexTools(new IndexQueries(store, AppConfig.Load(Path.Combine(RepoRoot, "samples", "depindex.json")).CreateCatalog()));
            var markdown = await tools.ImpactAsync("copybook", "BIG", maxDepth: 1);

            Assert.Equal(50, markdown.Split(Environment.NewLine).Count(l => l.StartsWith("| 1 |", StringComparison.Ordinal)));
            Assert.Contains("Showing 50 of 60 affected items.", markdown);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(db);
        }
    }

    [Fact]
    public async Task Gaps_list_weak_edges_and_unresolved_calls()
    {
        var text = await _tools.GapsAsync();
        Assert.Contains("{WS-PRICING-PGM}", text);
        Assert.Contains("billing-online/src/BILLON1.cbl:12", text);
    }

    [Fact]
    public async Task Edges_include_the_azure_devops_link_when_the_repo_has_a_web_url_and_commit()
    {
        var db = Path.Combine(Path.GetTempPath(), $"depindex-mcp-link-{Guid.NewGuid():N}.db");
        try
        {
            var store = new SqliteIndexStore(db);
            await store.InitializeAsync();
            await store.SaveRepoAsync(new RepoState("repo-a", "ado", "Repo A", "https://dev.azure.com/org/proj/_git/repo-a",
                "abc123", DateTimeOffset.UtcNow, RepoStatus.Ok, null));
            await store.ReplaceGraphAsync(new LinkedGraph(
                [
                    new Node("copybook:CUSTREC@repo-a", new NodeKind("copybook"), "CUSTREC", "repo-a", "copybook/CUSTREC.cpy", true),
                    new Node("program:PAYB010@repo-a", new NodeKind("program"), "PAYB010", "repo-a", "src/PAYB010.cbl", true),
                ],
                [
                    new Edge("program:PAYB010@repo-a", "copybook:CUSTREC@repo-a", new EdgeKind("includes"),
                        new Evidence("repo-a", "src/PAYB010.cbl", 10, "abc123"), Confidence.Exact, false, new Dictionary<string, string>()),
                ]));
            var tools = new DepIndexTools(new IndexQueries(store, AppConfig.Load(Path.Combine(RepoRoot, "samples", "depindex.json")).CreateCatalog()));

            var text = await tools.UsagesAsync("copybook", "CUSTREC");

            Assert.Contains(
                "https://dev.azure.com/org/proj/_git/repo-a?path=/src/PAYB010.cbl&version=GCabc123&line=10&lineEnd=10&lineStartColumn=1&lineEndColumn=1&lineStyle=plain&_a=contents",
                text);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(db);
        }
    }

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "DepIndex.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("DepIndex.slnx not found");
    }
}
