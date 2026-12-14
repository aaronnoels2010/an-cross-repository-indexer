using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DepIndex.Core.Sources;

namespace DepIndex.Sources;

public sealed class AzureDevOpsOptions
{
    /// <summary>Organisation name, for example "contoso" in https://dev.azure.com/contoso.</summary>
    public string Organization { get; set; } = string.Empty;

    /// <summary>Optional: scan one project only.</summary>
    public string? Project { get; set; }

    public string BaseUrl { get; set; } = "https://dev.azure.com";

    public string ApiVersion { get; set; } = "7.1";

    public AdoCredential? Credential { get; set; }
}

/// <summary>
/// Reads Git repos through the Azure DevOps REST API without a clone: one call lists the repos, and per repo
/// one call gets the head of the default branch, one call lists all blobs, and one call per changed file reads it.
/// Needs read access to Code. Wrap the HttpClient handler in <see cref="AdoRetryHandler"/>.
/// </summary>
public sealed class AzureDevOpsGitSource(AzureDevOpsOptions options, HttpClient http) : ISourceConnector
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly string _organizationUrl = $"{options.BaseUrl.TrimEnd('/')}/{Uri.EscapeDataString(options.Organization)}";

    public string Name => options.Project is null ? $"ado:{options.Organization}" : $"ado:{options.Organization}/{options.Project}";

    public async IAsyncEnumerable<RepoRef> ListReposAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var scope = options.Project is null ? _organizationUrl : $"{_organizationUrl}/{Uri.EscapeDataString(options.Project)}";
        var list = await GetJsonAsync<ListResponse<RepositoryDto>>($"{scope}/_apis/git/repositories?api-version={options.ApiVersion}", cancellationToken);

        foreach (var repo in list.Value.Where(r => !r.IsDisabled))
        {
            // Key: project, repo GUID and default branch. Project names cannot contain '|'.
            var key = $"{repo.Project.Name}|{repo.Id}|{repo.DefaultBranch}";
            yield return new RepoRef($"{repo.Project.Name}/{repo.Name}", repo.Name, key, repo.WebUrl);
        }
    }

    public async Task<RepoSnapshot?> GetSnapshotAsync(RepoRef repo, CancellationToken cancellationToken = default)
    {
        var (repoUrl, branch) = Parse(repo);
        if (string.IsNullOrEmpty(branch))
        {
            return null;
        }

        var shortName = branch.StartsWith("refs/", StringComparison.Ordinal) ? branch[5..] : branch;
        var refs = await GetJsonAsync<ListResponse<RefDto>>(
            $"{repoUrl}/refs?filter={Uri.EscapeDataString(shortName)}&api-version={options.ApiVersion}", cancellationToken);
        var head = refs.Value.FirstOrDefault(r => r.Name == branch)?.ObjectId;
        if (head is null)
        {
            return null;
        }

        var items = await GetJsonAsync<ListResponse<ItemDto>>(
            $"{repoUrl}/items?recursionLevel=Full&versionDescriptor.version={head}&versionDescriptor.versionType=commit" +
            $"&api-version={options.ApiVersion}", cancellationToken);
        var files = items.Value
            .Where(i => i.GitObjectType == "blob" && !i.IsFolder)
            .Select(i => new FileEntry(i.Path.TrimStart('/'), i.ObjectId))
            .ToList();
        return new RepoSnapshot(head, files);
    }

    public async Task<byte[]> ReadFileAsync(RepoRef repo, FileEntry file, CancellationToken cancellationToken = default)
    {
        var (repoUrl, _) = Parse(repo);
        using var response = await SendAsync($"{repoUrl}/blobs/{file.BlobSha}?$format=octetstream&api-version={options.ApiVersion}",
            cancellationToken);
        return await response.Content.ReadAsByteArrayAsync(cancellationToken);
    }

    private (string RepoUrl, string Branch) Parse(RepoRef repo)
    {
        var parts = repo.Key.Split('|', 3);
        return ($"{_organizationUrl}/{Uri.EscapeDataString(parts[0])}/_apis/git/repositories/{parts[1]}", parts[2]);
    }

    private async Task<T> GetJsonAsync<T>(string url, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(url, cancellationToken);
        if (response.Content.Headers.ContentType?.MediaType is { } mediaType && !mediaType.Contains("json", StringComparison.OrdinalIgnoreCase))
        {
            throw new HttpRequestException($"Azure DevOps returned '{mediaType}', not JSON, for {new Uri(url).AbsolutePath}.");
        }

        return await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken)
            ?? throw new InvalidOperationException($"Empty response from {url}");
    }

    private async Task<HttpResponseMessage> SendAsync(string url, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (options.Credential is not null)
        {
            await options.Credential.ApplyAsync(request, cancellationToken);
        }

        var response = await http.SendAsync(request, cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NonAuthoritativeInformation)
        {
            // Azure DevOps answers a missing, invalid or expired credential with 203 and an HTML sign-in page.
            response.Dispose();
            throw new HttpRequestException("Azure DevOps returned 203 (a sign-in page): the token or PAT is invalid or expired.",
                null, System.Net.HttpStatusCode.Unauthorized);
        }

        if (!response.IsSuccessStatusCode)
        {
            var status = response.StatusCode;
            response.Dispose();
            throw new HttpRequestException($"Azure DevOps returned {(int)status} {status} for {new Uri(url).AbsolutePath}", null, status);
        }

        return response;
    }

    private sealed record ListResponse<T>(List<T> Value);

    private sealed record ProjectDto(string Name);

    private sealed record RepositoryDto(string Id, string Name, ProjectDto Project, string? DefaultBranch, string? WebUrl, bool IsDisabled);

    private sealed record RefDto(string Name, string ObjectId);

    private sealed record ItemDto(string ObjectId, string GitObjectType, string Path, bool IsFolder);
}
