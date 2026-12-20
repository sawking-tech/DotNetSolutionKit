using Microsoft.EntityFrameworkCore;

namespace NamespaceRoot.ProductName.Capabilities.Persistence.Mssql;

/// <summary>SQL Server implementation of <see cref="IDbErrorClassifier"/>.</summary>
public sealed class SqlServerErrorClassifier : IDbErrorClassifier
{
    /// <inheritdoc />
    public string ProviderName => SqlServerPersistence.ProviderName;

    /// <inheritdoc />
    public bool IsUniqueViolation(Exception exception) =>
        exception is DbUpdateException dbUpdateException
        && SqlServerErrors.IsUniqueViolation(dbUpdateException);

    /// <inheritdoc />
    public bool IsPoolExhaustedOrTimeout(Exception exception) =>
        SqlServerErrors.IsPoolExhaustedOrTimeout(exception);

    /// <inheritdoc />
    public bool IsConnectionTimeout(Exception exception) =>
        SqlServerErrors.IsConnectionTimeout(exception);
}
