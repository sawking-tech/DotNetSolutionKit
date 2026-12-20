using System.Diagnostics.Metrics;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NamespaceRoot.ProductName.Capabilities.Persistence;
using NamespaceRoot.ProductName.Common.Contracts.Responses;
using NamespaceRoot.ProductName.Common.Exceptions;
using NamespaceRoot.ProductName.Common.Web.Errors;

namespace NamespaceRoot.ProductName.Common.Tests.Tests.Errors;

[TestFixture]
internal sealed class GlobalExceptionHandlerTests
{
    [Test]
    public async Task ServiceUnavailableException_writes_503_RetryAfter_header_and_logs_warning()
    {
        var logger = new CapturingLogger<GlobalExceptionHandler>();
        var handler = CreateHandler(logger, []);
        var context = CreateHttpContext();

        var handled = await handler.TryHandleAsync(
            context,
            new ServiceUnavailableException("Pool saturated", ErrorConstants.Codes.ServiceUnavailable, retryAfterSeconds: 7),
            CancellationToken.None);

        handled.ShouldBeTrue();
        context.Response.StatusCode.ShouldBe(StatusCodes.Status503ServiceUnavailable);
        context.Response.Headers.RetryAfter.ToString().ShouldBe("7");
        logger.Levels.ShouldBe([LogLevel.Warning]);

        var body = await ReadBodyAsync(context);
        body.GetProperty("code").GetString().ShouldBe(ErrorConstants.Codes.ServiceUnavailable);
    }

    [Test]
    public async Task ServiceUnavailableException_without_RetryAfter_omits_header()
    {
        var logger = new CapturingLogger<GlobalExceptionHandler>();
        var handler = CreateHandler(logger, []);
        var context = CreateHttpContext();

        await handler.TryHandleAsync(
            context,
            new ServiceUnavailableException("Downstream offline"),
            CancellationToken.None);

        context.Response.StatusCode.ShouldBe(StatusCodes.Status503ServiceUnavailable);
        context.Response.Headers.ContainsKey("Retry-After").ShouldBeFalse();
        logger.Levels.ShouldBe([LogLevel.Warning]);
    }

    [Test]
    public async Task Raw_pool_exhaustion_exception_maps_to_503_RetryAfter_and_increments_metric_once()
    {
        var logger = new CapturingLogger<GlobalExceptionHandler>();
        var classifier = new MatchingPoolClassifier();
        var options = Options.Create(new DatabasePoolOptions { RetryAfterSeconds = 9 });
        var mapping = new DatabaseBackpressureExceptionMapping([classifier], options);
        var handler = CreateHandler(logger, [mapping]);
        var context = CreateHttpContext();

        long exhaustedIncrements = 0;
        string? observedSystem = null;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == DatabasePoolMetrics.MeterName && instrument.Name == "db.pool.exhausted.count")
                meterListener.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((_, value, tags, _) =>
        {
            Interlocked.Add(ref exhaustedIncrements, value);
            foreach (var tag in tags)
            {
                if (tag.Key == "db.system")
                    observedSystem = tag.Value?.ToString();
            }
        });
        listener.Start();

        await handler.TryHandleAsync(context, new InvalidOperationException("raw pool exhaustion"), CancellationToken.None);

        context.Response.StatusCode.ShouldBe(StatusCodes.Status503ServiceUnavailable);
        context.Response.Headers.RetryAfter.ToString().ShouldBe("9");
        logger.Levels.ShouldBe([LogLevel.Warning]);
        exhaustedIncrements.ShouldBe(1);
        observedSystem.ShouldBe("postgres");

        var body = await ReadBodyAsync(context);
        body.GetProperty("code").GetString().ShouldBe(ErrorConstants.Codes.ServiceUnavailable);
    }

    [Test]
    public void Backpressure_mapping_skips_already_wrapped_ServiceUnavailableException()
    {
        var mapping = new DatabaseBackpressureExceptionMapping(
            [new MatchingPoolClassifier()],
            Options.Create(new DatabasePoolOptions { RetryAfterSeconds = 9 }));

        var wrapped = new ServiceUnavailableException("already wrapped", retryAfterSeconds: 3);

        mapping.TryMap(wrapped).ShouldBeNull();
        mapping.GetRetryAfterSeconds(wrapped).ShouldBeNull();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Backpressure_mapping_skips_ServiceUnavailableException_nested_in_wrapper_without_double_counting(bool aggregate)
    {
        var logger = new CapturingLogger<GlobalExceptionHandler>();
        var mapping = new DatabaseBackpressureExceptionMapping(
            [new MatchingPoolClassifier()],
            Options.Create(new DatabasePoolOptions { RetryAfterSeconds = 9 }));
        var handler = CreateHandler(logger, [mapping]);
        var context = CreateHttpContext();

        var inner = new ServiceUnavailableException("already counted", new InvalidOperationException("raw pool"), retryAfterSeconds: 4);
        Exception outer = aggregate
            ? new AggregateException("wrapped", inner)
            : new InvalidOperationException("outer wrapper", inner);

        long exhaustedIncrements = 0;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == DatabasePoolMetrics.MeterName && instrument.Name == "db.pool.exhausted.count")
                meterListener.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((_, value, _, _) => Interlocked.Add(ref exhaustedIncrements, value));
        listener.Start();

        await handler.TryHandleAsync(context, outer, CancellationToken.None);

        mapping.TryMap(outer).ShouldBeNull();
        mapping.GetRetryAfterSeconds(outer).ShouldBeNull();
        exhaustedIncrements.ShouldBe(0);
        context.Response.StatusCode.ShouldBe(StatusCodes.Status500InternalServerError);
        logger.Levels.ShouldBe([LogLevel.Error]);
    }

    [Test]
    public async Task Non_pool_command_timeout_stays_500_and_logs_error()
    {
        var logger = new CapturingLogger<GlobalExceptionHandler>();
        var mapping = new DatabaseBackpressureExceptionMapping(
            [new CommandTimeoutOnlyClassifier()],
            Options.Create(new DatabasePoolOptions { RetryAfterSeconds = 9 }));
        var handler = CreateHandler(logger, [mapping]);
        var context = CreateHttpContext();

        await handler.TryHandleAsync(
            context,
            new TimeoutException("Timeout during reading attempt"),
            CancellationToken.None);

        context.Response.StatusCode.ShouldBe(StatusCodes.Status500InternalServerError);
        context.Response.Headers.ContainsKey("Retry-After").ShouldBeFalse();
        logger.Levels.ShouldBe([LogLevel.Error]);
    }

    private static GlobalExceptionHandler CreateHandler(
        ILogger<GlobalExceptionHandler> logger,
        IEnumerable<IExceptionMapping> mappings)
    {
        var services = new ServiceCollection();
        services.AddOptions();
        services.AddProblemDetails();
        using var provider = services.BuildServiceProvider();
        var problemDetails = provider.GetRequiredService<IProblemDetailsService>();
        return new GlobalExceptionHandler(
            new PlatformExceptionMapper(mappings, revealTechnicalDetail: false),
            problemDetails,
            logger);
    }

    private static DefaultHttpContext CreateHttpContext()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers.Accept = "application/json";
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static async Task<JsonElement> ReadBodyAsync(HttpContext context)
    {
        context.Response.Body.Position = 0;
        using var document = await JsonDocument.ParseAsync(context.Response.Body);
        return document.RootElement.Clone();
    }

    private sealed class MatchingPoolClassifier : IDbErrorClassifier
    {
        public string ProviderName => "postgres";
        public bool IsUniqueViolation(Exception exception) => false;
        public bool IsPoolExhaustedOrTimeout(Exception exception) => true;
    }

    private sealed class CommandTimeoutOnlyClassifier : IDbErrorClassifier
    {
        public bool IsUniqueViolation(Exception exception) => false;
        public bool IsPoolExhaustedOrTimeout(Exception exception) => false;
        public bool IsConnectionTimeout(Exception exception) => true;
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<LogLevel> Levels { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) => Levels.Add(logLevel);
    }
}
