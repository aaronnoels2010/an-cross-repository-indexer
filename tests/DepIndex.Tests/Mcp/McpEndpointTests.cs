using DepIndex.Cli;
using DepIndex.Mcp;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace DepIndex.Tests.Mcp;

/// <summary>Starts the real server and talks to /mcp with the MCP client, the way GitHub Copilot does.</summary>
public sealed class McpEndpointTests : IAsyncLifetime
{
    private static readonly string RepoRoot = FindRepoRoot();
    private readonly string _db = Path.Combine(Path.GetTempPath(), $"depindex-mcp-e2e-{Guid.NewGuid():N}.db");
    private WebApplication _app = null!;
    private McpClient _client = null!;

    public async Task InitializeAsync()
    {
        var output = new StringWriter();
        var configPath = Path.Combine(RepoRoot, "samples", "depindex.json");
        var code = await CliApp.RunAsync(
            ["scan", "--local", Path.Combine(RepoRoot, "samples", "repos"), "--config", configPath, "--db", _db], output, output);
        Assert.True(code == 0, output.ToString());

        _app = await McpHost.StartAsync(["--db", _db, "--config", configPath, "--urls", "http://127.0.0.1:0"]);
        var endpoint = new Uri($"{_app.Urls.First().TrimEnd('/')}/mcp");
        _client = await McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions { Endpoint = endpoint }));
    }

    public async Task DisposeAsync()
    {
        await _client.DisposeAsync();
        await _app.StopAsync();
        await _app.DisposeAsync();
        SqliteConnection.ClearAllPools();
        File.Delete(_db);
    }

    [Fact]
    public async Task Endpoint_lists_the_six_read_only_tools()
    {
        var tools = await _client.ListToolsAsync();

        Assert.Equal(["deps", "gaps", "impact", "search", "usages", "versions"], tools.Select(t => t.Name).Order());
        Assert.All(tools, tool => Assert.True(tool.ProtocolTool.Annotations?.ReadOnlyHint));
    }

    [Fact]
    public async Task Endpoint_search_tool_returns_index_matches()
    {
        var result = await _client.CallToolAsync("search", new Dictionary<string, object?> { ["text"] = "ADDRREC" });

        Assert.NotEqual(true, result.IsError);
        var text = string.Join("\n", result.Content.OfType<TextContentBlock>().Select(block => block.Text));
        Assert.Contains("copybook:ADDRREC", text);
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
