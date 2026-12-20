namespace NamespaceRoot.ProductName.Capabilities.Persistence;

/// <summary>
/// Classifies database-provider exceptions without coupling the kernel to a specific driver.
/// </summary>
public interface IDbErrorClassifier
{
    /// <summary>Database system identifier used for metrics tags (for example, <c>postgres</c> or <c>sqlserver</c>).</summary>
    string ProviderName => "database";

    /// <summary>True when a failed save broke a unique index or constraint.</summary>
    bool IsUniqueViolation(Exception exception);

    /// <summary>
    /// True when an exception (or any inner exception) indicates database connection pool
    /// exhaustion or server connection-limit rejection. Must NOT match command/query timeouts.
    /// </summary>
    bool IsPoolExhaustedOrTimeout(Exception exception) => false;

    /// <summary>
    /// True when a connection-open failure represents a connection timeout (as opposed to a
    /// command/query timeout). Only called from connection-open interception paths.
    /// </summary>
    bool IsConnectionTimeout(Exception exception) => false;
}
