namespace NamespaceRoot.ProductName.Capabilities.Persistence;

/// <summary>
/// Snapshot of a database server's connection budget and sibling services observed at startup.
/// </summary>
public sealed record DatabasePoolAssessment(
    DatabaseTopology Topology,
    int EffectiveMaxPoolSize,
    int? ServerMaxConnections,
    int? RoleConnectionLimit,
    int? DetectedServices,
    int? ActiveApplicationNames,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Queries database server metadata at startup (fail-open) to detect connection-pool
/// misconfigurations without coupling services to each other.
/// </summary>
public interface IDatabasePoolAdvisor
{
    /// <summary>
    /// Inspects server connection limits and sibling schemas/sessions and returns any sizing warnings.
    /// Must never throw on permission or transient database errors.
    /// </summary>
    Task<DatabasePoolAssessment> AssessAsync(
        ResolvedDatabasePoolOptions pool,
        string serviceName,
        CancellationToken cancellationToken = default);
}
