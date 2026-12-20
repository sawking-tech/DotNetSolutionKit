namespace NamespaceRoot.ProductName.Capabilities.Persistence;

/// <summary>
/// Pure sizing rules for evaluating a service's connection pool against observed server metadata.
/// </summary>
public static class DatabasePoolBudgetEvaluator
{
    /// <summary>Recommended maximum share of server <c>max_connections</c> allocated to application pools.</summary>
    public const double MaxServerBudgetRatio = 0.8;

    /// <summary>
    /// Evaluates pool settings against server limits and detected sibling services, returning
    /// actionable single-line warnings.
    /// </summary>
    public static IReadOnlyList<string> Evaluate(
        ResolvedDatabasePoolOptions pool,
        int? serverMaxConnections,
        int? roleConnectionLimit,
        int? detectedServices)
    {
        var warnings = new List<string>();
        var serviceCount = detectedServices ?? 1;

        if (pool.Topology == DatabaseTopology.Dedicated && serviceCount > 1)
        {
            warnings.Add(
                $"Database:Pool:Topology is 'dedicated' (MaxPoolSize={pool.MaxPoolSize}), " +
                $"but {serviceCount} service schemas were detected on this server. " +
                "Set Database:Pool:Topology=shared or lower Database:Pool:MaxPoolSize.");
        }

        if (serverMaxConnections is > 0)
        {
            var budget = (int)(serverMaxConnections.Value * MaxServerBudgetRatio);
            var estimatedTotal = pool.MaxPoolSize * Math.Max(1, serviceCount);
            if (pool.MaxPoolSize > serverMaxConnections.Value || estimatedTotal > budget)
            {
                warnings.Add(
                    $"Estimated connection pool demand ({estimatedTotal} = {pool.MaxPoolSize} x {Math.Max(1, serviceCount)} services) " +
                    $"exceeds 80% of server max_connections ({budget} of {serverMaxConnections.Value}). " +
                    "Keep sum(replicas * (DbPool + HangfirePool)) < 0.8 * max_connections.");
            }
        }

        if (pool.Topology == DatabaseTopology.Shared && serviceCount > 1 && roleConnectionLimit == -1)
        {
            warnings.Add(
                $"Shared database server has {serviceCount} detected service schemas and the current role has " +
                "no connection limit (rolconnlimit = -1). Consider ALTER ROLE <service_role> CONNECTION LIMIT <N>.");
        }

        return warnings;
    }

    /// <summary>
    /// Truncates an application name cleanly to the provider's identifier length limit.
    /// </summary>
    public static string TruncateApplicationName(string serviceName, int maxLength)
    {
        if (maxLength <= 0)
            return string.Empty;

        return serviceName.Length <= maxLength ? serviceName : serviceName[..maxLength];
    }
}
