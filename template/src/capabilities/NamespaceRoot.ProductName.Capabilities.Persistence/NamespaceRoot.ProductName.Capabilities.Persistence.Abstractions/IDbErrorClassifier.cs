namespace NamespaceRoot.ProductName.Capabilities.Persistence;

/// <summary>
/// Classifies database-provider exceptions without coupling the kernel to a specific driver.
/// </summary>
public interface IDbErrorClassifier
{
    /// <summary>True when a failed save broke a unique index or constraint.</summary>
    bool IsUniqueViolation(Exception exception);
}
