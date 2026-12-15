using System.ComponentModel;
using DepIndex.Core.Graph;
using DepIndex.Core.Model;
using DepIndex.Core.Queries;
using DepIndex.Core.Reporting;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace DepIndex.Mcp;

/// <summary>
/// The read-only MCP tools for GitHub Copilot (D5, D13). Every tool calls <see cref="IndexQueries"/> and returns
/// at most <see cref="MaxRows"/> rows as text, with Azure DevOps links to the evidence when the source gives them.
/// </summary>
[McpServerToolType]
public sealed class DepIndexTools(IndexQueries queries)
{
    public const int MaxRows = 50;

    [McpServerTool(Name = "search", ReadOnly = true)]
    [Description("Find dependency nodes whose name contains the text. Optional kind filter, for example program, copybook or package. Returns at most 50 nodes.")]
    public async Task<string> SearchAsync(
        [Description("Text to find in node names.")] string text,
        [Description("Node kind filter, for example program, copybook, jcl_job or package.")] string? kind = null,
        [Description("Maximum rows, 1 to 50.")] int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var nodeKind = kind is null ? (NodeKind?)null : ParseKind(kind);
        var nodes = await queries.SearchAsync(text, nodeKind, Clamp(limit), cancellationToken);
        return nodes.Count == 0
            ? $"No nodes match '{text}'{(nodeKind is { } k ? $" of kind {k}" : string.Empty)}."
            : string.Join(Environment.NewLine, nodes.Select(n => $"{n.Id}{(n.Path is null ? string.Empty : $"  {n.Repo}/{n.Path}")}"));
    }

    [McpServerTool(Name = "usages", ReadOnly = true)]
    [Description("Who uses a node (direct incoming edges). Returns at most 50 edges with file evidence and links.")]
    public Task<string> UsagesAsync(
        [Description("Node kind, for example program, copybook, jcl_job or package.")] string kind,
        [Description("Node name.")] string name,
        [Description("Optional repo id filter.")] string? repo = null,
        [Description("Maximum rows, 1 to 50.")] int limit = 50,
        CancellationToken cancellationToken = default) =>
        EdgesAsync(EdgeDirection.Incoming, "usages", kind, name, repo, limit, cancellationToken);

    [McpServerTool(Name = "deps", ReadOnly = true)]
    [Description("What a node uses (direct outgoing edges). Returns at most 50 edges with file evidence and links.")]
    public Task<string> DepsAsync(
        [Description("Node kind, for example program, copybook, jcl_job or package.")] string kind,
        [Description("Node name.")] string name,
        [Description("Optional repo id filter.")] string? repo = null,
        [Description("Maximum rows, 1 to 50.")] int limit = 50,
        CancellationToken cancellationToken = default) =>
        EdgesAsync(EdgeDirection.Outgoing, "dependencies", kind, name, repo, limit, cancellationToken);

    [McpServerTool(Name = "versions", ReadOnly = true)]
    [Description("Versions in use of a node, newest first (for example a NuGet package), with the files that use each version.")]
    public async Task<string> VersionsAsync(
        [Description("Node kind, for example package.")] string kind,
        [Description("Node name, for example Newtonsoft.Json.")] string name,
        [Description("Optional repo id filter.")] string? repo = null,
        [Description("Maximum rows, 1 to 50.")] int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var nodeKind = ParseKind(kind);
        var rows = new Rows(Clamp(limit));
        await AddVersionRowsAsync(rows, nodeKind, name, repo, cancellationToken);
        return rows.Text($"No versions found for {nodeKind} {name}.");
    }

    [McpServerTool(Name = "impact", ReadOnly = true)]
    [Description("What a change to a node affects (transitive impact walk in Markdown). Returns at most 50 rows plus file links.")]
    public async Task<string> ImpactAsync(
        [Description("Node kind, for example copybook, program, db2_table or package.")] string kind,
        [Description("Node name.")] string name,
        [Description("Optional repo id filter.")] string? repo = null,
        [Description("Maximum walk depth, 1 to 100.")] int maxDepth = 10,
        CancellationToken cancellationToken = default)
    {
        var nodeKind = ParseKind(kind);
        var reports = await queries.ImpactAsync(nodeKind, name, repo, Math.Clamp(maxDepth, 1, 100), cancellationToken);
        if (reports.Count == 0)
        {
            throw new McpException($"No {nodeKind} named {name} in the index.");
        }

        var total = reports.Sum(r => r.Items.Count);
        var shown = new List<ImpactReport>();
        var remaining = MaxRows;
        foreach (var report in reports)
        {
            var items = report.Items.Take(remaining).ToList();
            remaining -= items.Count;
            shown.Add(report with { Items = items });
        }

        var writer = new ImpactReportWriter(await WebUrlsAsync(cancellationToken));
        var text = writer.Markdown(shown).TrimEnd();
        return total > MaxRows
            ? $"{text}{Environment.NewLine}{Environment.NewLine}Showing {MaxRows} of {total} affected items. Use repo or a lower maxDepth to narrow."
            : text;
    }

    [McpServerTool(Name = "gaps", ReadOnly = true)]
    [Description("What the index cannot see: weak or stale edges, and repos or files that are not indexed.")]
    public async Task<string> GapsAsync(
        [Description("Optional repo id filter.")] string? repo = null,
        CancellationToken cancellationToken = default)
    {
        var gaps = await queries.GapsAsync(repo, MaxRows, cancellationToken);
        var webUrls = await WebUrlsAsync(cancellationToken);
        var rows = new Rows(MaxRows);
        foreach (var edge in gaps.WeakEdges)
        {
            rows.Add(DescribeEdge(edge, webUrls));
        }

        foreach (var gap in gaps.ScanGaps)
        {
            rows.Add($"{gap.Repo}{(gap.Path is null ? string.Empty : "/" + gap.Path)}  {gap.Status}  {gap.Message}");
        }

        return rows.Text(repo is null ? "No gaps: the index sees all edges and files." : $"No gaps for repo {repo}.");
    }

    private async Task<string> EdgesAsync(EdgeDirection direction, string noun, string kind, string name, string? repo,
        int limit, CancellationToken cancellationToken)
    {
        var nodeKind = ParseKind(kind);
        var edges = await queries.EdgesAsync(nodeKind, name, direction, repo, cancellationToken);
        var webUrls = await WebUrlsAsync(cancellationToken);
        var rows = new Rows(Clamp(limit));
        foreach (var edge in edges)
        {
            rows.Add(DescribeEdge(edge, webUrls));
        }

        return rows.Text($"No {noun} found for {nodeKind} {name}{(repo is null ? string.Empty : $" in repo {repo}")}.");
    }

    private async Task AddVersionRowsAsync(Rows rows, NodeKind kind, string name, string? repo, CancellationToken cancellationToken)
    {
        var groups = await queries.VersionsAsync(kind, name, repo, cancellationToken);
        var webUrls = await WebUrlsAsync(cancellationToken);
        foreach (var group in groups)
        {
            rows.Add($"{group.Version}  ({group.Users.Count} {(group.Users.Count == 1 ? "user" : "users")})");
            foreach (var edge in group.Users)
            {
                var details = string.Join(", ", edge.Attributes
                    .Where(a => a.Key is not (EdgeAttributes.Version or EdgeAttributes.Resolved))
                    .Select(a => $"{a.Key}={a.Value}"));
                var row = $"  {edge.FromId}  {Location(edge.Evidence)}  {details}".TrimEnd();
                rows.Add(row + LinkSuffix(edge.Evidence, webUrls));
            }
        }
    }

    private NodeKind ParseKind(string kind)
    {
        var nodeKind = new NodeKind(kind.ToLowerInvariant());
        if (!queries.IsKnownKind(nodeKind))
        {
            var known = string.Join(", ", queries.Catalog.NodeKinds.Select(k => k.Kind.Value).Order(StringComparer.Ordinal));
            throw new McpException($"Unknown kind '{kind}'. Known kinds: {known}.");
        }

        return nodeKind;
    }

    private async Task<IReadOnlyDictionary<string, string?>> WebUrlsAsync(CancellationToken cancellationToken) =>
        (await queries.ReposAsync(cancellationToken)).ToDictionary(r => r.Id, r => r.WebUrl);

    private static int Clamp(int limit) => Math.Clamp(limit, 1, MaxRows);

    private static string DescribeEdge(Edge edge, IReadOnlyDictionary<string, string?> webUrls) =>
        $"{edge.FromId} {edge.Kind} {edge.ToId}  {Location(edge.Evidence)}" +
        $"  [{edge.Confidence.ToLabel()}{(edge.Stale ? ", stale" : string.Empty)}]{LinkSuffix(edge.Evidence, webUrls)}";

    private static string Location(Evidence evidence) => $"{evidence.Repo}/{evidence.Path}:{evidence.Line}";

    private static string LinkSuffix(Evidence evidence, IReadOnlyDictionary<string, string?> webUrls) =>
        ImpactReportWriter.FileLink(webUrls.GetValueOrDefault(evidence.Repo), evidence) is { } link ? $"  {link}" : string.Empty;

    /// <summary>Collects output rows and stops at the limit, but counts all rows to report truncation.</summary>
    private sealed class Rows(int limit)
    {
        private readonly List<string> _lines = [];
        private int _total;

        public void Add(string line)
        {
            _total++;
            if (_lines.Count < limit)
            {
                _lines.Add(line);
            }
        }

        public string Text(string empty) =>
            _total == 0
                ? empty
                : _total > _lines.Count
                    ? $"{string.Join(Environment.NewLine, _lines)}{Environment.NewLine}" +
                      $"Showing {_lines.Count} of {_total} rows. Use a lower limit or filter by repo to narrow."
                    : string.Join(Environment.NewLine, _lines);
    }
}
