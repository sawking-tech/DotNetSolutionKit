using System.Net;
using DotsKit.Io;

namespace DotsKit.Tests.Infrastructure;

/// <summary>
/// Verifies <see cref="TransientHttpRetryHandler"/> retry rules for transient HTTP status codes, network errors,
/// non-idempotent methods, retry exhaustion, and cancellation.
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class HttpRetryHandlerTests
{
    private sealed class FixedRandom : IRandom
    {
        public int Next(int maxValue) => 0;
    }

    private sealed class SequenceHandler(Func<int, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            return Task.FromResult(responder(Calls));
        }
    }

    [TestCase(HttpStatusCode.ServiceUnavailable, 2, HttpStatusCode.OK)]
    [TestCase(HttpStatusCode.TooManyRequests, 2, HttpStatusCode.OK)]
    [TestCase(HttpStatusCode.RequestTimeout, 2, HttpStatusCode.OK)]
    [TestCase(HttpStatusCode.InternalServerError, 3, HttpStatusCode.OK)]
    [TestCase(HttpStatusCode.NotFound, 1, HttpStatusCode.NotFound)]
    [TestCase(HttpStatusCode.BadRequest, 1, HttpStatusCode.BadRequest)]
    public async Task GetRequest_RetriesOnlyTransientStatusCodes(HttpStatusCode firstStatus, int expectedCalls, HttpStatusCode expectedFinal)
    {
        var inner = new SequenceHandler(call =>
            call < expectedCalls ? new HttpResponseMessage(firstStatus) : new HttpResponseMessage(expectedFinal));
        using var retry = new TransientHttpRetryHandler(new FixedRandom(), maxRetries: 3, baseDelay: TimeSpan.Zero, maxDelay: TimeSpan.Zero)
        {
            InnerHandler = inner,
        };
        using var client = new HttpClient(retry);

        using var response = await client.GetAsync("https://example.test/data");

        response.StatusCode.ShouldBe(expectedFinal);
        inner.Calls.ShouldBe(expectedCalls);
    }

    [Test]
    public async Task GetRequest_RetriesHttpRequestExceptionAndSucceeds()
    {
        var inner = new SequenceHandler(call =>
            call == 1 ? throw new HttpRequestException("connection reset") : new HttpResponseMessage(HttpStatusCode.OK));
        using var retry = new TransientHttpRetryHandler(new FixedRandom(), maxRetries: 2, baseDelay: TimeSpan.Zero, maxDelay: TimeSpan.Zero)
        {
            InnerHandler = inner,
        };
        using var client = new HttpClient(retry);

        using var response = await client.GetAsync("https://example.test/data");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        inner.Calls.ShouldBe(2);
    }

    [Test]
    public async Task GetRequest_StopsAfterMaxRetriesAndReturnsLastResponse()
    {
        var inner = new SequenceHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        using var retry = new TransientHttpRetryHandler(new FixedRandom(), maxRetries: 2, baseDelay: TimeSpan.Zero, maxDelay: TimeSpan.Zero)
        {
            InnerHandler = inner,
        };
        using var client = new HttpClient(retry);

        using var response = await client.GetAsync("https://example.test/data");

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        inner.Calls.ShouldBe(3);
    }

    [Test]
    public async Task NonIdempotentPost_IsNeverRetried()
    {
        var inner = new SequenceHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        using var retry = new TransientHttpRetryHandler(new FixedRandom(), maxRetries: 3, baseDelay: TimeSpan.Zero, maxDelay: TimeSpan.Zero)
        {
            InnerHandler = inner,
        };
        using var client = new HttpClient(retry);

        using var response = await client.PostAsync("https://example.test/submit", new StringContent("{}"));

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        inner.Calls.ShouldBe(1);
    }

    [Test]
    public async Task CancelledToken_DoesNotRetry()
    {
        using var cts = new CancellationTokenSource();
        var inner = new SequenceHandler(_ =>
        {
            cts.Cancel();
            throw new OperationCanceledException(cts.Token);
        });
        using var retry = new TransientHttpRetryHandler(new FixedRandom(), maxRetries: 3, baseDelay: TimeSpan.Zero, maxDelay: TimeSpan.Zero)
        {
            InnerHandler = inner,
        };
        using var client = new HttpClient(retry);

        await Should.ThrowAsync<OperationCanceledException>(() => client.GetAsync("https://example.test/data", cts.Token));
        inner.Calls.ShouldBe(1);
    }
}
