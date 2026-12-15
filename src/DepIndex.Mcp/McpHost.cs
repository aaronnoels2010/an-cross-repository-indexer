using DepIndex.Cli;
using DepIndex.Core.Queries;
using DepIndex.Core.Storage;
using DepIndex.Storage.Sqlite;
using ModelContextProtocol.AspNetCore;

namespace DepIndex.Mcp;

/// <summary>Builds the web host with the read-only MCP endpoint at <c>/mcp</c> (D7, D33).</summary>
public static class McpHost
{
    public const string DefaultUrl = "http://localhost:5080";

    /// <summary>Starts the server on the index database from <c>--db</c> or the config.</summary>
    public static async Task<WebApplication> StartAsync(string[] args, CancellationToken cancellationToken = default)
    {
        var app = Build(args);
        await app.Services.GetRequiredService<SqliteIndexStore>().InitializeAsync(cancellationToken);
        await app.StartAsync(cancellationToken);
        return app;
    }

    public static WebApplication Build(string[] args)
    {
        var cli = CliArgs.Parse(args);
        var config = AppConfig.Load(cli["config"]);
        var builder = WebApplication.CreateBuilder(args);
        if (cli["urls"] is null && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")))
        {
            builder.WebHost.UseUrls(DefaultUrl);
        }

        var store = new SqliteIndexStore(cli["db"] ?? config.Database);
        builder.Services.AddSingleton(store);
        builder.Services.AddSingleton<IIndexStore>(store);
        builder.Services.AddSingleton(config.CreateCatalog());
        builder.Services.AddSingleton<IndexQueries>();
        builder.Services.AddMcpServer().WithHttpTransport().WithTools<DepIndexTools>();

        var app = builder.Build();
        app.MapMcp("/mcp");
        return app;
    }
}
