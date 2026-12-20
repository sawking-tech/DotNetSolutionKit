namespace NamespaceRoot.ProductName.Capabilities.Persistence;

/// <summary>
/// Describes whether this service shares its database server with other services
/// or runs against a dedicated database instance.
/// </summary>
public enum DatabaseTopology
{
    /// <summary>
    /// Multiple services share one database server (default). Applies conservative
    /// pool sizes and background concurrency limits so replicas do not exhaust
    /// server connection slots.
    /// </summary>
    Shared = 0,

    /// <summary>
    /// This service owns a dedicated database server. Allows larger connection
    /// pools and higher background concurrency.
    /// </summary>
    Dedicated = 1
}
