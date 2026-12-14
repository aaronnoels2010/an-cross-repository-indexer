using System.Net;
using System.Text;
using DepIndex.Core.Sources;
using DepIndex.Sources;

namespace DepIndex.Tests.Sources;

public class AzureDevOpsGitSourceTests
{
    private const string Org = "https://dev.azure.com/contoso";

    /// <summary>Answers requests whose URL contains a key. Records every request.</summary>
    private sealed class StubHandler : HttpMessageHandler
    {
        public List<(string Url, HttpResponseMessage Response)> Routes { get; } = [];

        public List<HttpRequestMessage> Requests { get; } = [];

        public Queue<HttpResponseMessage> Throttles { get; } = new();

        public Queue<Exception> Failures { get; } = new();

        public void Json(string urlPart, string json) =>
            Routes.Add((urlPart, new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") }));

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            if (Failures.TryDequeue(out var failure))
            {
                throw failure;
            }

            if (Throttles.TryDequeue(out var throttle))
            {
                return Task.FromResult(throttle);
            }

            var url = request.RequestUri!.AbsoluteUri;
            var match = Routes.FirstOrDefault(r => url.Contains(r.Url, StringComparison.Ordinal));
            return Task.FromResult(match.Response ?? new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private static (AzureDevOpsGitSource Source, StubHandler Stub, List<TimeSpan> Delays) Create(string? project = null)
    {
        var stub = new StubHandler();
        var delays = new List<TimeSpan>();
        var retry = new AdoRetryHandler((delay, _) => { delays.Add(delay); return Task.CompletedTask; }) { InnerHandler = stub };
        var options = new AzureDevOpsOptions { Organization = "contoso", Project = project, Credential = AdoCredential.FromPat("secret-pat") };
        return (new AzureDevOpsGitSource(options, new HttpClient(retry)), stub, delays);
    }

    private const string ReposJson = """
        {"count":3,"value":[
          {"id":"11111111-0000-0000-0000-000000000001","name":"payments-batch","defaultBranch":"refs/heads/main",
           "project":{"id":"p1","name":"Payments"},"webUrl":"https://dev.azure.com/contoso/Payments/_git/payments-batch","isDisabled":false},
          {"id":"11111111-0000-0000-0000-000000000002","name":"old","defaultBranch":"refs/heads/main",
           "project":{"id":"p1","name":"Payments"},"isDisabled":true},
          {"id":"11111111-0000-0000-0000-000000000003","name":"empty","project":{"id":"p1","name":"Payments"},"isDisabled":false}
        ]}
        """;

    [Fact]
    public async Task Lists_enabled_repos_with_project_and_name_as_id()
    {
        var (source, stub, _) = Create();
        stub.Json("/_apis/git/repositories?", ReposJson);

        var repos = await source.ListReposAsync().ToListAsync();

        Assert.Equal(["Payments/payments-batch", "Payments/empty"], repos.Select(r => r.Id));
        Assert.Equal("https://dev.azure.com/contoso/Payments/_git/payments-batch", repos[0].WebUrl);
        Assert.Equal("ado:contoso", source.Name);
        Assert.Equal($"{Org}/_apis/git/repositories?api-version=7.1", stub.Requests[0].RequestUri!.AbsoluteUri);
        Assert.Equal("Basic", stub.Requests[0].Headers.Authorization!.Scheme);
        Assert.Equal(Convert.ToBase64String(Encoding.ASCII.GetBytes(":secret-pat")), stub.Requests[0].Headers.Authorization!.Parameter);
    }

    [Fact]
    public async Task Project_filter_lists_one_project_and_scopes_the_connector_name()
    {
        var (source, stub, _) = Create("Payments");
        stub.Json("/Payments/_apis/git/repositories?", ReposJson);

        await source.ListReposAsync().ToListAsync();

        Assert.Equal("ado:contoso/Payments", source.Name);
        Assert.StartsWith($"{Org}/Payments/_apis/git/repositories?", stub.Requests[0].RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async Task Snapshot_takes_the_default_branch_head_and_its_blobs()
    {
        var (source, stub, _) = Create();
        stub.Json("/_apis/git/repositories?", ReposJson);
        stub.Json("/refs?filter=heads%2Fmain", """
            {"value":[{"name":"refs/heads/main-old","objectId":"0ld"},{"name":"refs/heads/main","objectId":"abc123"}]}
            """);
        stub.Json("/items?", """
            {"value":[
              {"objectId":"t1","gitObjectType":"tree","path":"/","isFolder":true},
              {"objectId":"b1","gitObjectType":"blob","path":"/src/PAYB010.cbl"},
              {"objectId":"b2","gitObjectType":"blob","path":"/copy/CUSTREC.cpy"}
            ]}
            """);
        var repo = (await source.ListReposAsync().ToListAsync())[0];

        var snapshot = await source.GetSnapshotAsync(repo);

        Assert.Equal("abc123", snapshot!.Commit);
        Assert.Equal([new FileEntry("src/PAYB010.cbl", "b1"), new FileEntry("copy/CUSTREC.cpy", "b2")], snapshot.Files);
        var items = stub.Requests.Last().RequestUri!.AbsoluteUri;
        Assert.Contains("recursionLevel=Full", items);
        Assert.Contains("versionDescriptor.version=abc123", items);
        Assert.Contains("versionDescriptor.versionType=commit", items);
    }

    [Fact]
    public async Task Repo_without_default_branch_has_no_snapshot()
    {
        var (source, stub, _) = Create();
        stub.Json("/_apis/git/repositories?", ReposJson);
        var empty = (await source.ListReposAsync().ToListAsync())[1];

        Assert.Null(await source.GetSnapshotAsync(empty));
    }

    [Fact]
    public async Task Reads_a_file_as_raw_bytes_by_blob_id()
    {
        var (source, stub, _) = Create();
        stub.Json("/_apis/git/repositories?", ReposJson);
        stub.Routes.Add(("/blobs/b1?", new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) }));
        var repo = (await source.ListReposAsync().ToListAsync())[0];

        var bytes = await source.ReadFileAsync(repo, new FileEntry("src/PAYB010.cbl", "b1"));

        Assert.Equal([1, 2, 3], bytes);
        Assert.Contains("$format=octetstream", stub.Requests.Last().RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async Task Throttled_requests_wait_for_retry_after_and_try_again()
    {
        var (source, stub, delays) = Create();
        stub.Json("/_apis/git/repositories?", ReposJson);
        var throttled = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        throttled.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(7));
        stub.Throttles.Enqueue(throttled);
        stub.Throttles.Enqueue(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

        var repos = await source.ListReposAsync().ToListAsync();

        Assert.Equal(2, repos.Count);
        Assert.Equal(TimeSpan.FromSeconds(7), delays[0]);
        Assert.Equal(3, stub.Requests.Count);
    }

    [Fact]
    public async Task Gives_up_after_the_retry_limit()
    {
        var (source, stub, _) = Create();
        for (var i = 0; i < 10; i++)
        {
            stub.Throttles.Enqueue(new HttpResponseMessage(HttpStatusCode.TooManyRequests));
        }

        await Assert.ThrowsAsync<HttpRequestException>(async () => await source.ListReposAsync().ToListAsync());
    }

    [Fact]
    public async Task Http_203_sign_in_page_is_an_authentication_failure()
    {
        var (source, stub, _) = Create();
        stub.Routes.Add(("/_apis/git/repositories?", new HttpResponseMessage(HttpStatusCode.NonAuthoritativeInformation)
        {
            Content = new StringContent("<html>Sign in</html>", Encoding.UTF8, "text/html"),
        }));

        var error = await Assert.ThrowsAsync<HttpRequestException>(async () => await source.ListReposAsync().ToListAsync());
        Assert.Contains("sign-in", error.Message);
    }

    [Fact]
    public async Task Server_errors_and_connection_failures_are_tried_again()
    {
        var (source, stub, delays) = Create();
        stub.Json("/_apis/git/repositories?", ReposJson);
        stub.Throttles.Enqueue(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        stub.Failures.Enqueue(new HttpRequestException("connection reset"));

        var repos = await source.ListReposAsync().ToListAsync();

        Assert.Equal(2, repos.Count);
        Assert.Equal(2, delays.Count);
    }
}
