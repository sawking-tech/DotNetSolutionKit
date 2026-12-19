using Microsoft.EntityFrameworkCore;

namespace NamespaceRoot.ProductName.Capabilities.Persistence.Postgres;

/// <summary>PostgreSQL implementation of <see cref="IDbErrorClassifier"/>.</summary>
public sealed class PostgresErrorClassifier : IDbErrorClassifier
{
    /// <inheritdoc />
    public bool IsUniqueViolation(Exception exception) =>
        exception is DbUpdateException dbUpdateException
        && PostgresErrors.IsUniqueViolation(dbUpdateException);
}
