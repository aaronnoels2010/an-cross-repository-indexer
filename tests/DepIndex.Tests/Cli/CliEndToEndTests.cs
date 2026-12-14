using System.Text.Json;
using DepIndex.Cli;

namespace DepIndex.Tests.Cli;

/// <summary>Runs the CLI on samples/repos, the same way a user does.</summary>
public sealed class CliEndToEndTests : IAsyncLifetime
{
    private static readonly string RepoRoot = FindRepoRoot();
    private readonly string _db = Path.Combine(Path.GetTempPath(), $"depindex-e2e-{Guid.NewGuid():N}.db");
    private string _scanOutput = string.Empty;

    public async Task InitializeAsync()
    {
        var (code, output) = await Run("scan", "--local", Path.Combine(RepoRoot, "samples", "repos"),
            "--config", Path.Combine(RepoRoot, "samples", "depindex.json"));
        Assert.True(code == 0, output);
        _scanOutput = output;
    }

    public Task DisposeAsync()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(_db);
        return Task.CompletedTask;
    }

    private async Task<(int Code, string Output)> Run(params string[] args)
    {
        var output = new StringWriter();
        var code = await CliApp.RunAsync([.. args, "--db", _db], output, output);
        return (code, output.ToString());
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

    private static List<string[]> CsvRows(string csv) =>
        csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(l => l.TrimEnd('\r').Split(',')).ToList();

    [Fact]
    public void Scan_parses_all_sample_files()
    {
        Assert.Contains("6 scanned", _scanOutput);
        Assert.Contains("17 parsed", _scanOutput);
    }

    [Fact]
    public async Task Copybook_impact_reaches_the_including_copybook_and_all_programs_across_repos()
    {
        var (code, csv) = await Run("impact", "copybook", "ADDRREC", "--format", "csv");

        Assert.Equal(0, code);
        var rows = CsvRows(csv);
        Assert.Equal(["BILLON1", "CUSTLKUP", "CUSTREC", "PAYB010"], rows.Select(r => r[3]).Order());
        var billing = rows.Single(r => r[3] == "BILLON1");
        Assert.Equal(["2", "program", "BILLON1", "billing-online", "includes", "src/BILLON1.cbl", "6"], billing[1..8]);
        Assert.Equal("exact", billing[8]); // CUSTREC resolves through the shared repo
    }

    [Fact]
    public async Task Table_impact_shows_programs_and_the_batch_jobs_that_run_them()
    {
        var (_, csv) = await Run("impact", "db2_table", "CUST.CUSTOMER", "--format", "csv");

        var rows = CsvRows(csv).ToDictionary(r => r[3]);
        Assert.Equal(["CUSTLKUP", "PAYB010", "PAYNIGHT"], rows.Keys.Order());
        Assert.Equal("2", rows["PAYNIGHT"][1]);
        Assert.Equal("runs", rows["PAYNIGHT"][5]);
    }

    [Fact]
    public async Task Program_impact_shows_procs_jobs_through_procs_and_dynamic_callers()
    {
        var (_, csv) = await Run("impact", "program", "PAYB020", "--format", "csv");

        var rows = CsvRows(csv).ToDictionary(r => r[3]);
        Assert.Equal(["PAYB010", "PAYNIGHT", "PAYPROC"], rows.Keys.Order());
        Assert.Equal("dynamic", rows["PAYB010"][8]);
        Assert.Equal("executes", rows["PAYNIGHT"][5]);
    }

    [Fact]
    public async Task Dataset_impact_links_the_batch_that_writes_it_to_the_batch_that_reads_it()
    {
        var (_, markdown) = await Run("impact", "dataset", "PAY.PAYMENT.REPORT");

        Assert.Contains("| 1 | jcl_proc | PAYPROC | payments-batch | writes |", markdown);
        Assert.Contains("| 1 | jcl_job | BILLRPT | billing-online | reads |", markdown);
        Assert.Contains("| 2 | jcl_job | PAYNIGHT | payments-batch | executes |", markdown);
    }

    [Fact]
    public async Task Usages_and_dependencies_show_direct_edges()
    {
        var (_, usages) = await Run("usages", "copybook", "CUSTREC");
        Assert.Contains("program:CUSTLKUP@customer-core", usages);
        Assert.Contains("program:PAYB010@payments-batch", usages);
        Assert.Contains("program:BILLON1@billing-online", usages);

        var (_, deps) = await Run("deps", "jcl_job", "PAYNIGHT");
        Assert.Contains("runs utility:IKJEFT01", deps);
        Assert.Contains("runs program:PAYB030@payments-batch", deps);
        Assert.Contains("reads dataset:CUST.MASTER.FILE", deps);
    }

    [Fact]
    public async Task Gaps_list_unresolved_dynamic_calls()
    {
        var (code, output) = await Run("gaps");

        Assert.Equal(0, code);
        Assert.Contains("{WS-PRICING-PGM}", output);
        Assert.Contains("billing-online/src/BILLON1.cbl:12", output);
    }

    [Fact]
    public async Task Search_and_json_output_work()
    {
        var (_, search) = await Run("search", "PAYB0", "--kind", "program");
        Assert.Contains("program:PAYB010@payments-batch", search);
        Assert.DoesNotContain("jcl_job", search);

        var (_, json) = await Run("impact", "program", "CUSTLKUP", "--format", "json");
        using var document = JsonDocument.Parse(json);
        Assert.Equal("program", document.RootElement[0].GetProperty("target").GetProperty("kind").GetString());
    }

    [Fact]
    public async Task Unknown_names_and_kinds_fail_with_a_clear_message()
    {
        var (code, output) = await Run("impact", "copybook", "NOPE");
        Assert.Equal(1, code);
        Assert.Contains("No copybook named NOPE", output);

        (code, output) = await Run("impact", "banana", "X");
        Assert.Equal(2, code);
        Assert.Contains("Unknown kind 'banana'", output);
    }

    [Fact]
    public async Task Package_impact_reaches_direct_transitive_and_legacy_users_and_consumers_of_the_internal_package()
    {
        var (code, csv) = await Run("impact", "package", "Newtonsoft.Json", "--format", "csv");

        Assert.Equal(0, code);
        var rows = CsvRows(csv).ToDictionary(r => r[3]);
        Assert.Equal(["Directory.Packages.props", "contoso.common", "src/Contoso.Common", "src/Orders.Api", "src/Orders.Host", "src/Portal"],
            rows.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["1", "dotnet_project", "src/Portal", "legacy-portal", "references", "src/Portal/packages.config", "3"], rows["src/Portal"][1..8]);
        Assert.Equal("orders-service", rows["Directory.Packages.props"][4]);
        Assert.Equal("published_by", rows["contoso.common"][5]);
    }

    [Fact]
    public async Task Versions_show_each_version_in_use_with_its_users_newest_first()
    {
        var (code, output) = await Run("versions", "package", "newtonsoft.json");

        Assert.Equal(0, code);
        Assert.Contains("13.0.3", output);
        Assert.Contains("contoso-common/src/Contoso.Common/Contoso.Common.csproj", output);
        Assert.Contains("orders-service/src/Orders.Api/packages.lock.json", output);
        Assert.Contains("transitive", output);
        Assert.True(output.IndexOf("13.0.3", StringComparison.Ordinal) < output.IndexOf("9.0.1", StringComparison.Ordinal), output);
        Assert.Contains("legacy-portal/src/Portal/packages.config", output);
    }
}
