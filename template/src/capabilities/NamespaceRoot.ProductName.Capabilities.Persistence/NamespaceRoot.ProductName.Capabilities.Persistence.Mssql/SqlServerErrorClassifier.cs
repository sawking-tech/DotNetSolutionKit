using Microsoft.EntityFrameworkCore;

namespace NamespaceRoot.ProductName.Capabilities.Persistence.Mssql;

/// <summary>SQL Server implementation of <see cref="IDbErrorClassifier"/>.</summary>
public sealed class SqlServerErrorClassifier : IDbErrorClassifier
{
    /// <inheritdoc />
    public bool IsUniqueViolation(Exception exception) =>
        exception is DbUpdateException dbUpdateException
        && SqlServerErrors.IsUniqueViolation(dbUpdateException);
}
