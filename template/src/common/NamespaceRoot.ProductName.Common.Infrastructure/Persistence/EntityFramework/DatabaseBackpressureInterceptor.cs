using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NamespaceRoot.ProductName.Capabilities.Persistence;
using NamespaceRoot.ProductName.Common.Contracts.Responses;
using NamespaceRoot.ProductName.Common.Exceptions;

namespace NamespaceRoot.ProductName.Common.Infrastructure.Persistence.EntityFramework;

/// <summary>
/// Converts database connection-pool exhaustion and connection-timeout failures into
/// <see cref="ServiceUnavailableException"/> carrying a <c>Retry-After</c> hint, while
/// recording <see cref="DatabasePoolMetrics"/>.
/// </summary>
public sealed class DatabaseBackpressureInterceptor(
    IEnumerable<IDbErrorClassifier> classifiers,
    string providerName,
    string serviceName,
    int retryAfterSeconds) : DbConnectionInterceptor
{
    /// <summary>Standard message returned when the database connection pool is saturated.</summary>
    public const string PoolSaturatedMessage =
        "The database connection pool is temporarily saturated. Retry shortly.";

    private readonly IReadOnlyList<IDbErrorClassifier> _classifiers = classifiers.ToList();

    /// <inheritdoc />
    public override void ConnectionFailed(DbConnection connection, ConnectionErrorEventData eventData)
    {
        ThrowIfPoolExhausted(eventData.Exception);
        base.ConnectionFailed(connection, eventData);
    }

    /// <inheritdoc />
    public override Task ConnectionFailedAsync(
        DbConnection connection,
        ConnectionErrorEventData eventData,
        CancellationToken cancellationToken = default)
    {
        ThrowIfPoolExhausted(eventData.Exception);
        return base.ConnectionFailedAsync(connection, eventData, cancellationToken);
    }

    private void ThrowIfPoolExhausted(Exception exception)
    {
        if (!_classifiers.Any(c => c.IsPoolExhaustedOrTimeout(exception) || c.IsConnectionTimeout(exception)))
            return;

        DatabasePoolMetrics.RecordPoolExhausted(providerName, serviceName);
        throw new ServiceUnavailableException(
            PoolSaturatedMessage,
            exception,
            ErrorConstants.Codes.ServiceUnavailable,
            retryAfterSeconds);
    }
}
