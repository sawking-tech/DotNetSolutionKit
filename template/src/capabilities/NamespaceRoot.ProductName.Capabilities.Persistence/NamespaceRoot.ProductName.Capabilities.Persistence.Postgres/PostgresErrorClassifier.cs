using Microsoft.EntityFrameworkCore;

namespace NamespaceRoot.ProductName.Capabilities.Persistence.Postgres;

/// <summary>PostgreSQL implementation of <see cref="IDbErrorClassifier"/>.</summary>
public sealed class PostgresErrorClassifier : IDbErrorClassifier
{
    /// <inheritdoc />
    public string ProviderName => PostgresPersistence.ProviderName;

    /// <inheritdoc />
    public bool IsUniqueViolation(Exception exception) =>
        exception is DbUpdateException dbUpdateException
        && PostgresErrors.IsUniqueViolation(dbUpdateException);

    /// <inheritdoc />
    public bool IsPoolExhaustedOrTimeout(Exception exception) =>
        PostgresErrors.IsPoolExhaustedOrTimeout(exception);

    /// <inheritdoc />
    public bool IsConnectionTimeout(Exception exception) =>
        PostgresErrors.IsConnectionTimeout(exception);
}
