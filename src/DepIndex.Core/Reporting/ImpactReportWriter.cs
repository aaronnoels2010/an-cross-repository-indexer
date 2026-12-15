using System.Text;
using System.Text.Json;
using DepIndex.Core.Graph;
using DepIndex.Core.Model;
using DepIndex.Core.Serialization;

namespace DepIndex.Core.Reporting;

/// <summary>One flat row of an impact report.</summary>
public sealed record ImpactRow(
    string Target, int Distance, string Kind, string Name, string Repo, string Relation, string Path, int Line,
    string Commit, string Confidence, bool Stale, string Details, string? Link);

/// <summary>Writes impact reports as Markdown, CSV or JSON.</summary>
/// <param name="webUrls">Repo id → web URL of the repo, to build links to the file and line.</param>
public sealed class ImpactReportWriter(IReadOnlyDictionary<string, string?> webUrls)
{
    public IEnumerable<ImpactRow> Rows(ImpactReport report) =>
        report.Items
            .OrderBy(i => i.Distance).ThenBy(i => i.Node.Kind.Value, StringComparer.Ordinal).ThenBy(i => i.Node.Name, StringComparer.Ordinal)
            .Select(item =>
            {
                var proof = item.Edges[0].Evidence;
                return new ImpactRow(
                    report.Target.Id, item.Distance, item.Node.Kind.Value, item.Node.Name, item.Node.Repo ?? proof.Repo,
                    string.Join('+', item.Edges.Select(e => e.Kind.Value).Distinct()), proof.Path, proof.Line, proof.Commit,
                    item.Confidence.ToLabel(), item.Stale, Details(item.Edges), FileLink(webUrls.GetValueOrDefault(proof.Repo), proof));
            });

    public string Markdown(IReadOnlyList<ImpactReport> reports)
    {
        var text = new StringBuilder();
        foreach (var report in reports)
        {
            var target = report.Target;
            text.AppendLine($"# Impact of {target.Kind} {target.Name}");
            text.AppendLine();
            text.AppendLine($"- Changed node: `{target.Id}`{(target.Path is null ? string.Empty : $" ({target.Repo}/{target.Path})")}");
            text.AppendLine($"- Rule: follow {Describe(report.Rule.Follow.Select(k => k.Value), "all edges")}; " +
                            $"walk through {Describe(report.Rule.WalkThrough.Select(k => k.Value), "nothing")}");
            text.AppendLine($"- Affected: {report.Items.Count} (weak or stale: {report.Items.Count(i => i.Confidence >= Confidence.Ambiguous || i.Stale)})");
            text.AppendLine();
            text.AppendLine("| Distance | Kind | Name | Repo | Relation | File | Line | Confidence | Details |");
            text.AppendLine("| --- | --- | --- | --- | --- | --- | --- | --- | --- |");
            foreach (var row in Rows(report))
            {
                var file = row.Link is null ? row.Path : $"[{row.Path}]({row.Link})";
                var confidence = row.Stale ? $"{row.Confidence}, stale" : row.Confidence;
                text.AppendLine($"| {row.Distance} | {row.Kind} | {row.Name} | {row.Repo} | {row.Relation} | {file} | {row.Line} | {confidence} | {row.Details} |");
            }

            text.AppendLine();
        }

        return text.ToString();
    }

    public string Csv(IReadOnlyList<ImpactReport> reports)
    {
        var text = new StringBuilder("target,distance,kind,name,repo,relation,path,line,confidence,stale,details,commit,link\n");
        foreach (var row in reports.SelectMany(Rows))
        {
            string[] fields =
            [
                row.Target, row.Distance.ToString(System.Globalization.CultureInfo.InvariantCulture), row.Kind, row.Name, row.Repo,
                row.Relation, row.Path, row.Line.ToString(System.Globalization.CultureInfo.InvariantCulture), row.Confidence,
                row.Stale ? "true" : "false", row.Details, row.Commit, row.Link ?? string.Empty,
            ];
            text.AppendLine(string.Join(',', fields.Select(CsvField)));
        }

        return text.ToString();
    }

    public string Json(IReadOnlyList<ImpactReport> reports) =>
        JsonSerializer.Serialize(reports.Select(r => new { target = r.Target, rule = r.Rule, items = Rows(r) }), IndexJson.Indented);

    /// <summary>Azure DevOps link to the file and line at the scanned commit, or null for local sources.</summary>
    public static string? FileLink(string? repoWebUrl, Evidence proof) =>
        repoWebUrl is not null && !proof.Commit.StartsWith("local-", StringComparison.Ordinal)
            ? $"{repoWebUrl}?path=/{Uri.EscapeDataString(proof.Path).Replace("%2F", "/", StringComparison.Ordinal)}" +
              $"&version=GC{proof.Commit}&line={proof.Line}&lineEnd={proof.Line}&lineStartColumn=1&lineEndColumn=1&lineStyle=plain&_a=contents"
            : null;

    private static string Details(IReadOnlyList<Edge> edges) =>
        string.Join("; ", edges.SelectMany(e => e.Attributes).Where(a => a.Value.Length > 0)
            .Select(a => $"{a.Key}={a.Value}").Distinct());

    private static string Describe(IEnumerable<string> values, string empty)
    {
        var list = values.ToList();
        return list.Count == 0 ? empty : string.Join(", ", list);
    }

    private static string CsvField(string value) =>
        value.IndexOfAny([',', '"', '\n']) >= 0 ? $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : value;
}
