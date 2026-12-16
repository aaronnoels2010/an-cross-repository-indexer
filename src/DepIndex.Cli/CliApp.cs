using DepIndex.Core;
using DepIndex.Core.Linking;
using DepIndex.Core.Model;
using DepIndex.Core.Queries;
using DepIndex.Core.Reporting;
using DepIndex.Core.Sources;
using DepIndex.Core.Storage;
using DepIndex.Sources;
using DepIndex.Storage.Sqlite;

namespace DepIndex.Cli;

/// <summary>The command line. Exit codes: 0 = done, 1 = nothing found or the scan failed, 2 = usage error.</summary>
public static class CliApp
{
    private const string Usage = """
        depindex - dependency index for COBOL, JCL and .NET/NuGet in Azure DevOps

        Scan:
          depindex scan --local <folder>                 each sub folder is one repo
          depindex scan --ado <organization> [--project <name>]
                                                         needs ADO_PAT or ADO_TOKEN in the environment
               [--force] [--parallel <n>] [--verbose] [--no-blob-cache]
          depindex link                                  rebuild the graph (after a config change)

        Query:
          depindex search <text> [--kind <kind>] [--limit <n>]
          depindex usages <kind> <name> [--repo <repo>]  who uses it (direct)
          depindex deps <kind> <name> [--repo <repo>]    what it uses (direct)
          depindex versions <kind> <name> [--repo <repo>] versions in use, newest first (NuGet packages)
          depindex impact <kind> <name> [--repo <repo>] [--depth <n>] [--format md|csv|json] [--out <file>]
          depindex gaps [--repo <repo>]                  what the index cannot see
          depindex repos                                 scan state per repo
          depindex kinds                                 node kinds and impact rules

        Common options:
          --db <file>       index database (default: depindex.db or "database" in the config)
          --config <file>   settings (default: ./depindex.json if present)
        """;

    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error, CancellationToken cancellationToken = default)
    {
        var cli = CliArgs.Parse(args);
        if (cli.Positional.Count == 0 || cli.Has("help"))
        {
            await output.WriteLineAsync(Usage);
            return cli.Positional.Count == 0 && !cli.Has("help") ? 2 : 0;
        }

        AppConfig config;
        try
        {
            config = AppConfig.Load(cli["config"]);
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException)
        {
            await error.WriteLineAsync($"Cannot read the config file: {ex.Message}");
            return 2;
        }

        var store = new SqliteIndexStore(cli["db"] ?? config.Database);
        await store.InitializeAsync(cancellationToken);
        var catalog = config.CreateCatalog();
        var queries = new IndexQueries(store, catalog);
        var context = new Context(cli, config, store, queries, output, error, cancellationToken);

        return cli.Positional[0].ToLowerInvariant() switch
        {
            "scan" => await ScanAsync(context),
            "link" => await LinkAsync(context),
            "search" => await SearchAsync(context),
            "usages" => await EdgesAsync(context, EdgeDirection.Incoming),
            "deps" => await EdgesAsync(context, EdgeDirection.Outgoing),
            "versions" => await VersionsAsync(context),
            "impact" => await ImpactAsync(context),
            "gaps" => await GapsAsync(context),
            "repos" => await ReposAsync(context),
            "kinds" => await KindsAsync(context),
            _ => await UsageErrorAsync(context, $"Unknown command '{cli.Positional[0]}'."),
        };
    }

    private sealed record Context(CliArgs Args, AppConfig Config, SqliteIndexStore Store, IndexQueries Queries,
        TextWriter Output, TextWriter Error, CancellationToken CancellationToken);

    private static async Task<int> ScanAsync(Context c)
    {
        var (source, problem) = CreateSource(c);
        if (source is null)
        {
            return await UsageErrorAsync(c, problem!);
        }

        var log = TextWriter.Synchronized(c.Output);
        var indexer = new Indexer(source, c.Store, c.Queries.Catalog, LinkOptions(c), new IndexerOptions
        {
            MaxParallelRepos = c.Args.Int("parallel", c.Config.MaxParallelRepos),
            MaxParallelFilesPerRepo = c.Config.MaxParallelFilesPerRepo,
            MaxFileBytes = c.Config.MaxFileBytes,
            Force = c.Args.Has("force"),
            Log = c.Args.Has("verbose") ? log.WriteLine : null,
        });

        var summary = await indexer.ScanAsync(c.CancellationToken);
        await c.Output.WriteLineAsync($"Scan of {source.Name} done. {summary}");
        return summary.ReposFailed > 0 ? 1 : 0;
    }

    private static (ISourceConnector? Source, string? Problem) CreateSource(Context c)
    {
        if (c.Args["local"] is { } folder)
        {
            return Directory.Exists(folder) ? (new LocalFolderSource(folder), null) : (null, $"Folder '{folder}' does not exist.");
        }

        if ((c.Args["ado"] ?? c.Config.AzureDevOps.Organization) is not { } organization)
        {
            return (null, "scan needs --local <folder> or --ado <organization>.");
        }

        if (ResolveCredential() is not { } credential)
        {
            return (null, "Set ADO_TOKEN (Entra ID token) or ADO_PAT (read-only PAT) in the environment.");
        }

        var http = new HttpClient(new AdoRetryHandler { InnerHandler = new SocketsHttpHandler() }) { Timeout = TimeSpan.FromMinutes(5) };
        ISourceConnector ado = new AzureDevOpsGitSource(new AzureDevOpsOptions
        {
            Organization = organization,
            Project = c.Args["project"] ?? c.Config.AzureDevOps.Project,
            BaseUrl = c.Config.AzureDevOps.BaseUrl,
            Credential = credential,
        }, http);
        if (c.Args.Has("no-blob-cache"))
        {
            return (ado, null);
        }

        var cacheFolder = c.Config.BlobCache ?? $"{c.Args["db"] ?? c.Config.Database}.blobs";
        return (new BlobCachingSource(ado, cacheFolder, c.Config.MaxFileBytes), null);
    }

    private static AdoCredential? ResolveCredential()
    {
        if (Environment.GetEnvironmentVariable("ADO_TOKEN") is { Length: > 0 } token)
        {
            return AdoCredential.FromBearerToken(token);
        }

        if (Environment.GetEnvironmentVariable("ADO_PAT") is { Length: > 0 } pat)
        {
            return AdoCredential.FromPat(pat);
        }

        return null;
    }

    private static async Task<int> LinkAsync(Context c)
    {
        var graph = await Linker.RebuildAsync(c.Store, c.Queries.Catalog, LinkOptions(c), c.CancellationToken);
        await c.Output.WriteLineAsync($"Graph rebuilt: {graph.Nodes.Count} nodes, {graph.Edges.Count} edges.");
        return 0;
    }

    private static async Task<int> SearchAsync(Context c)
    {
        if (c.Args.Positional.Count < 2)
        {
            return await UsageErrorAsync(c, "search needs a text.");
        }

        NodeKind? kind = c.Args["kind"] is { } k ? new NodeKind(k) : null;
        if (kind is { } known && !c.Queries.IsKnownKind(known))
        {
            return await UnknownKindAsync(c, known);
        }

        var nodes = await c.Queries.SearchAsync(c.Args.Positional[1], kind, c.Args.Int("limit", 50), c.CancellationToken);
        foreach (var node in nodes)
        {
            await c.Output.WriteLineAsync($"{node.Id}{(node.Path is null ? string.Empty : $"  {node.Repo}/{node.Path}")}");
        }

        return nodes.Count == 0 ? 1 : 0;
    }

    private static async Task<int> EdgesAsync(Context c, EdgeDirection direction)
    {
        if (await ReadTargetAsync(c) is not { } target)
        {
            return 2;
        }

        var incoming = direction == EdgeDirection.Incoming;
        var edges = await c.Queries.EdgesAsync(target.Kind, target.Name, direction, c.Args["repo"], c.CancellationToken);
        foreach (var edge in edges)
        {
            await c.Output.WriteLineAsync(Describe(edge));
        }

        if (edges.Count == 0)
        {
            await c.Error.WriteLineAsync($"No {(incoming ? "usages" : "dependencies")} found for {target.Kind} {target.Name}.");
        }

        return edges.Count == 0 ? 1 : 0;
    }

    private static async Task<int> VersionsAsync(Context c)
    {
        if (await ReadTargetAsync(c) is not { } target)
        {
            return 2;
        }

        var groups = await c.Queries.VersionsAsync(target.Kind, target.Name, c.Args["repo"], c.CancellationToken);
        foreach (var group in groups)
        {
            await c.Output.WriteLineAsync($"{group.Version}  ({group.Users.Count} {(group.Users.Count == 1 ? "user" : "users")})");
            foreach (var edge in group.Users)
            {
                var details = string.Join(", ", edge.Attributes
                    .Where(a => a.Key is not (EdgeAttributes.Version or EdgeAttributes.Resolved))
                    .Select(a => $"{a.Key}={a.Value}"));
                await c.Output.WriteLineAsync($"  {edge.FromId}  {Location(edge.Evidence)}  {details}".TrimEnd());
            }
        }

        if (groups.Count == 0)
        {
            await c.Error.WriteLineAsync($"No users found for {target.Kind} {target.Name}.");
        }

        return groups.Count == 0 ? 1 : 0;
    }

    private static async Task<int> ImpactAsync(Context c)
    {
        if (await ReadTargetAsync(c) is not { } target)
        {
            return 2;
        }

        var reports = await c.Queries.ImpactAsync(target.Kind, target.Name, c.Args["repo"], c.Args.Int("depth", 10), c.CancellationToken);
        if (reports.Count == 0)
        {
            await c.Error.WriteLineAsync($"No {target.Kind} named {target.Name} in the index.");
            return 1;
        }

        var webUrls = (await c.Queries.ReposAsync(c.CancellationToken)).ToDictionary(r => r.Id, r => r.WebUrl);
        var writer = new ImpactReportWriter(webUrls);
        var text = (c.Args["format"] ?? "md").ToLowerInvariant() switch
        {
            "csv" => writer.Csv(reports),
            "json" => writer.Json(reports),
            _ => writer.Markdown(reports),
        };

        if (c.Args["out"] is { } file)
        {
            await File.WriteAllTextAsync(file, text, c.CancellationToken);
            await c.Output.WriteLineAsync($"Report written to {file} ({reports.Sum(r => r.Items.Count)} affected items).");
        }
        else
        {
            await c.Output.WriteAsync(text);
        }

        return 0;
    }

    private static async Task<int> GapsAsync(Context c)
    {
        var gaps = await c.Queries.GapsAsync(c.Args["repo"], cancellationToken: c.CancellationToken);
        await c.Output.WriteLineAsync($"Weak or stale edges ({gaps.WeakEdges.Count}):");
        foreach (var edge in gaps.WeakEdges)
        {
            await c.Output.WriteLineAsync("  " + Describe(edge));
        }

        await c.Output.WriteLineAsync($"Repos and files not indexed ({gaps.ScanGaps.Count}):");
        foreach (var gap in gaps.ScanGaps)
        {
            await c.Output.WriteLineAsync($"  {gap.Repo}{(gap.Path is null ? string.Empty : "/" + gap.Path)}  {gap.Status}  {gap.Message}");
        }

        return 0;
    }

    private static async Task<int> ReposAsync(Context c)
    {
        foreach (var repo in await c.Queries.ReposAsync(c.CancellationToken))
        {
            await c.Output.WriteLineAsync($"{repo.Id}  {repo.Status.ToLabel()}  {repo.LastScannedCommit}  {repo.LastScanAt:u}  {repo.Error}");
        }

        return 0;
    }

    private static async Task<int> KindsAsync(Context c)
    {
        foreach (var info in c.Queries.Catalog.NodeKinds.OrderBy(k => k.Kind.Value, StringComparer.Ordinal))
        {
            var rule = c.Queries.Catalog.RuleFor(info.Kind);
            await c.Output.WriteLineAsync($"{info.Kind,-12} {(info.IsGlobal ? "global" : "repo"),-7} {info.Description}");
            await c.Output.WriteLineAsync($"{string.Empty,-21}impact: follow {string.Join(", ", rule.Follow)}; walk through {string.Join(", ", rule.WalkThrough)}");
        }

        return 0;
    }

    private static async Task<(NodeKind Kind, string Name)?> ReadTargetAsync(Context c)
    {
        if (c.Args.Positional.Count < 3)
        {
            await UsageErrorAsync(c, $"{c.Args.Positional[0]} needs <kind> <name>.");
            return null;
        }

        var kind = new NodeKind(c.Args.Positional[1].ToLowerInvariant());
        if (!c.Queries.IsKnownKind(kind))
        {
            await UnknownKindAsync(c, kind);
            return null;
        }

        return (kind, c.Args.Positional[2]); // the store ignores case: PAYB010, payb010 and Newtonsoft.Json all match
    }

    private static LinkOptions LinkOptions(Context c) => new() { SharedRepos = c.Config.SharedRepos };

    private static string Describe(Edge edge) =>
        $"{edge.FromId} {edge.Kind} {edge.ToId}  {Location(edge.Evidence)}" +
        $"  [{edge.Confidence.ToLabel()}{(edge.Stale ? ", stale" : string.Empty)}]";

    private static string Location(Evidence evidence) => $"{evidence.Repo}/{evidence.Path}:{evidence.Line}";

    private static async Task<int> UnknownKindAsync(Context c, NodeKind kind)
    {
        var known = string.Join(", ", c.Queries.Catalog.NodeKinds.Select(k => k.Kind.Value).Order(StringComparer.Ordinal));
        return await UsageErrorAsync(c, $"Unknown kind '{kind}'. Known kinds: {known}.");
    }

    private static async Task<int> UsageErrorAsync(Context c, string message)
    {
        await c.Error.WriteLineAsync(message);
        await c.Error.WriteLineAsync("Run 'depindex --help' for the commands.");
        return 2;
    }
}
