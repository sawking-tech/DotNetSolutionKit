using System.Collections.Concurrent;
using System.Diagnostics.Metrics;

namespace NamespaceRoot.ProductName.Capabilities.Persistence;

/// <summary>
/// Zero-dependency OpenTelemetry-compatible metrics for database connection pool sizing
/// and fail-fast backpressure events.
/// </summary>
public static class DatabasePoolMetrics
{
    /// <summary>Meter name exposed to OpenTelemetry / Prometheus collectors.</summary>
    public const string MeterName = "NamespaceRoot.ProductName.Database.Pool";

    private static readonly Meter PoolMeter = new(MeterName);
    private static readonly ConcurrentDictionary<string, (DatabaseTopology Topology, int MaxPoolSize)> ConfiguredPools = new(StringComparer.Ordinal);

    private static readonly Counter<long> PoolExhaustedCounter = PoolMeter.CreateCounter<long>(
        name: "db.pool.exhausted.count",
        unit: "{errors}",
        description: "Number of database operations rejected due to connection pool exhaustion or timeout.");

    // Keep instrument referenced so it remains registered with Meter listeners.
    private static readonly ObservableGauge<int> ConfiguredMaxSizeGauge = PoolMeter.CreateObservableGauge(
        name: "db.pool.configured_max_size",
        observeValues: ObserveConfiguredMaxSizes,
        unit: "{connections}",
        description: "Configured maximum database connection pool size per service.");

    /// <summary>Records the effective max pool size configured for a service.</summary>
    public static void RecordConfiguredMaxPoolSize(string serviceName, DatabaseTopology topology, int maxPoolSize)
    {
        ConfiguredPools[serviceName] = (topology, maxPoolSize);
    }

    /// <summary>Increments the pool exhaustion counter for a provider and optional service name.</summary>
    public static void RecordPoolExhausted(string provider, string? serviceName = null)
    {
        if (string.IsNullOrWhiteSpace(serviceName))
        {
            PoolExhaustedCounter.Add(1, new KeyValuePair<string, object?>("db.system", provider));
            return;
        }

        PoolExhaustedCounter.Add(
            1,
            new KeyValuePair<string, object?>("db.system", provider),
            new KeyValuePair<string, object?>("service.name", serviceName));
    }

    private static IEnumerable<Measurement<int>> ObserveConfiguredMaxSizes()
    {
        foreach (var (serviceName, entry) in ConfiguredPools)
        {
            yield return new Measurement<int>(
                entry.MaxPoolSize,
                new KeyValuePair<string, object?>("service.name", serviceName),
                new KeyValuePair<string, object?>("db.pool.topology", entry.Topology.ToString().ToLowerInvariant()));
        }
    }
}
