using System.Net;

namespace DepIndex.Sources;

/// <summary>
/// Obeys Azure DevOps rate limits: on 429, 500, 502, 503, 504 and on connection failures it waits for "Retry-After" (or an exponential
/// back-off) and tries again, up to <see cref="MaxRetries"/> times. After that the last response goes back to the caller.
/// </summary>
public sealed class AdoRetryHandler(Func<TimeSpan, CancellationToken, Task>? delay = null) : DelegatingHandler
{
    private static readonly HashSet<HttpStatusCode> Transient =
    [
        HttpStatusCode.TooManyRequests, HttpStatusCode.InternalServerError, HttpStatusCode.BadGateway, HttpStatusCode.ServiceUnavailable, HttpStatusCode.GatewayTimeout,
    ];

    private readonly Func<TimeSpan, CancellationToken, Task> _delay = delay ?? Task.Delay;

    public int MaxRetries { get; init; } = 5;

    public TimeSpan MaxBackOff { get; init; } = TimeSpan.FromSeconds(60);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            HttpResponseMessage response;
            try
            {
                response = await base.SendAsync(request, cancellationToken);
            }
            catch (HttpRequestException) when (attempt < MaxRetries && !cancellationToken.IsCancellationRequested)
            {
                await _delay(WaitTime(null, attempt), cancellationToken);
                continue;
            }

            if (!Transient.Contains(response.StatusCode) || attempt >= MaxRetries)
            {
                return response;
            }

            var wait = WaitTime(response, attempt);
            response.Dispose();
            await _delay(wait, cancellationToken);
        }
    }

    private TimeSpan WaitTime(HttpResponseMessage? response, int attempt)
    {
        var retryAfter = response?.Headers.RetryAfter;
        var wait = retryAfter?.Delta
            ?? (retryAfter?.Date is { } date ? date - DateTimeOffset.UtcNow : TimeSpan.FromSeconds(Math.Pow(2, attempt + 1)));
        return wait < TimeSpan.Zero ? TimeSpan.Zero : wait > MaxBackOff ? MaxBackOff : wait;
    }
}
