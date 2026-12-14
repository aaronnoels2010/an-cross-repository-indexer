using System.Net.Http.Headers;
using System.Text;

namespace DepIndex.Sources;

/// <summary>
/// How the connector signs in to Azure DevOps. Prefer an Entra ID token of a service principal or managed identity
/// (design section 5); a PAT works for a first test. Never log the value.
/// </summary>
public abstract class AdoCredential
{
    public abstract Task ApplyAsync(HttpRequestMessage request, CancellationToken cancellationToken);

    public static AdoCredential FromPat(string pat) => new Pat(pat);

    /// <summary>An Entra ID access token for resource 499b84ac-1321-427f-aa17-267ca6975798 (Azure DevOps).</summary>
    public static AdoCredential FromBearerToken(string token) => FromTokenProvider(_ => Task.FromResult(token));

    /// <summary>Gets a fresh token for each request, for example from Azure.Identity.</summary>
    public static AdoCredential FromTokenProvider(Func<CancellationToken, Task<string>> provider) => new Bearer(provider);

    private sealed class Pat(string pat) : AdoCredential
    {
        private readonly string _value = Convert.ToBase64String(Encoding.ASCII.GetBytes(":" + pat));

        public override Task ApplyAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", _value);
            return Task.CompletedTask;
        }
    }

    private sealed class Bearer(Func<CancellationToken, Task<string>> provider) : AdoCredential
    {
        public override async Task ApplyAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await provider(cancellationToken));
    }
}
