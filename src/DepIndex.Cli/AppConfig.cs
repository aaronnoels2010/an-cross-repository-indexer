using System.Text.Json;
using DepIndex.Cobol;
using DepIndex.Core.Modules;
using DepIndex.DotNet;
using DepIndex.Keywords;

namespace DepIndex.Cli;

/// <summary>Settings from depindex.json. Every value has a default, so the file is optional.</summary>
public sealed class AppConfig
{
    public string Database { get; set; } = "depindex.db";

    /// <summary>Repos that hold shared copybooks and programs, in order of preference (decision D19).</summary>
    public List<string> SharedRepos { get; set; } = [];

    public int MaxParallelRepos { get; set; } = 8;

    public int MaxParallelFilesPerRepo { get; set; } = 4;

    public long MaxFileBytes { get; set; } = 5 * 1024 * 1024;

    /// <summary>Folder that keeps the content of Azure DevOps blobs (decision D36). Default: the database path plus ".blobs".</summary>
    public string? BlobCache { get; set; }

    public AzureDevOpsSection AzureDevOps { get; set; } = new();

    public CobolOptions Cobol { get; set; } = new();

    public JclOptions Jcl { get; set; } = new();

    /// <summary>Words to find in the files of all repos (decision D35). Without terms, the keyword module reads no file.</summary>
    public KeywordOptions Keywords { get; set; } = new();
    public sealed class AzureDevOpsSection
    {
        public string? Organization { get; set; }

        public string? Project { get; set; }

        public string BaseUrl { get; set; } = "https://dev.azure.com";
    }

    public static AppConfig Load(string? path)
    {
        path ??= File.Exists("depindex.json") ? "depindex.json" : null;
        if (path is null)
        {
            return new AppConfig();
        }

        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
        return JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(path), options) ?? new AppConfig();
    }

    /// <summary>The one place that decides which language modules are active. Add new modules here.</summary>
    public ModuleCatalog CreateCatalog() => new([new CobolModule(Cobol, Jcl), new DotNetModule(), new KeywordsModule(Keywords)]);
}
