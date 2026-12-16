using System.Net;
using DotsKit.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DotsKit.Io;

/// <summary>
/// <see cref="DelegatingHandler"/> for <c>IHttpClientFactory</c> that retries transient failures on idempotent
/// <c>GET</c>/<c>HEAD</c> requests (<see cref="HttpRequestException"/>, <c>408</c>, <c>429</c>, <c>5xx</c>) with
/// exponential backoff, jitter via <see cref="IRandom"/>, and <c>Retry-After</c> support.
/// </summary>
internal sealed class TransientHttpRetryHandler(
    IRandom random,
    TimeProvider? timeProvider = null,
    ILogger<TransientHttpRetryHandler>? logger = null,
    int maxRetries = 3,
    TimeSpan? baseDelay = null,
    TimeSpan? maxDelay = null) : DelegatingHandler
{
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private readonly ILogger<TransientHttpRetryHandler> log = logger ?? NullLogger<TransientHttpRetryHandler>.Instance;
    private readonly TimeSpan initialDelay = baseDelay ?? TimeSpan.FromMilliseconds(250);
    private readonly TimeSpan delayCap = maxDelay ?? TimeSpan.FromSeconds(5);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Method != HttpMethod.Get && request.Method != HttpMethod.Head)
        {
            return await base.SendAsync(request, cancellationToken);
        }

        for (var attempt = 0; ; attempt++)
        {
            HttpResponseMessage? response = null;
            try
            {
                response = await base.SendAsync(request, cancellationToken);
                if (!IsTransient(response.StatusCode) || attempt >= maxRetries)
                {
                    return response;
                }

                var delay = ComputeDelay(attempt, response.Headers.RetryAfter?.Delta);
                var status = $"{(int)response.StatusCode} {response.StatusCode}";
                response.Dispose();
                log.HttpRetryScheduled(request.Method.Method, request.RequestUri?.ToString() ?? "", status, attempt + 1, (long)delay.TotalMilliseconds);
                await Task.Delay(delay, clock, cancellationToken);
            }
            catch (HttpRequestException ex) when (attempt < maxRetries && !cancellationToken.IsCancellationRequested)
            {
                response?.Dispose();
                var delay = ComputeDelay(attempt, retryAfter: null);
                log.HttpRetryScheduled(request.Method.Method, request.RequestUri?.ToString() ?? "", ex.Message, attempt + 1, (long)delay.TotalMilliseconds);
                await Task.Delay(delay, clock, cancellationToken);
            }
        }
    }

    internal static bool IsTransient(HttpStatusCode code) =>
        code is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests || (int)code >= 500;

    private TimeSpan ComputeDelay(int attempt, TimeSpan? retryAfter)
    {
        if (retryAfter is { } explicitDelay && explicitDelay > TimeSpan.Zero)
        {
            return explicitDelay <= delayCap ? explicitDelay : delayCap;
        }

        var factor = 1 << Math.Min(attempt, 6);
        var baseMs = initialDelay.TotalMilliseconds * factor;
        var jitterMs = baseMs > 0 ? random.Next(Math.Max(1, (int)(baseMs / 4))) : 0;
        var total = TimeSpan.FromMilliseconds(baseMs + jitterMs);
        return total <= delayCap ? total : delayCap;
    }
}
