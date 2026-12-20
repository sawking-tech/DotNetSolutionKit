using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using NamespaceRoot.ProductName.Capabilities.Persistence;
using NamespaceRoot.ProductName.Common.Contracts.Responses;
using NamespaceRoot.ProductName.Common.Exceptions;
using NamespaceRoot.ProductName.Common.Infrastructure.Persistence.EntityFramework;

namespace NamespaceRoot.ProductName.Common.Web.Errors;

/// <summary>
/// Maps raw non-EF database pool exhaustion and connection-timeout exceptions to
/// HTTP <c>503 Service Unavailable</c> with a <c>Retry-After</c> header.
/// Already-wrapped <see cref="ServiceUnavailableException"/> instances are skipped
/// so exhaustion metrics are never double-counted.
/// </summary>
public sealed class DatabaseBackpressureExceptionMapping(
    IEnumerable<IDbErrorClassifier> classifiers,
    IOptions<DatabasePoolOptions> poolOptions) : IRetryAfterExceptionMapping
{
    private readonly IReadOnlyList<IDbErrorClassifier> _classifiers = classifiers.ToList();

    /// <inheritdoc />
    public ProblemDetails? TryMap(Exception exception)
    {
        if (ContainsServiceUnavailable(exception))
            return null;

        var classifier = FindMatchingClassifier(exception);
        if (classifier is null)
            return null;

        DatabasePoolMetrics.RecordPoolExhausted(classifier.ProviderName);
        return PlatformExceptionMapper.Problem(
            StatusCodes.Status503ServiceUnavailable,
            DatabaseBackpressureInterceptor.PoolSaturatedMessage,
            ErrorConstants.Codes.ServiceUnavailable);
    }

    /// <inheritdoc />
    public int? GetRetryAfterSeconds(Exception exception)
    {
        if (ContainsServiceUnavailable(exception))
            return null;

        return FindMatchingClassifier(exception) is not null
            ? poolOptions.Value.Resolve().RetryAfterSeconds
            : null;
    }

    private IDbErrorClassifier? FindMatchingClassifier(Exception exception) =>
        _classifiers.FirstOrDefault(c => c.IsPoolExhaustedOrTimeout(exception));

    private static bool ContainsServiceUnavailable(Exception exception)
    {
        if (exception is ServiceUnavailableException)
            return true;

        if (exception is AggregateException aggregate)
        {
            foreach (var inner in aggregate.InnerExceptions)
            {
                if (ContainsServiceUnavailable(inner))
                    return true;
            }
        }

        return exception.InnerException is not null && ContainsServiceUnavailable(exception.InnerException);
    }
}
