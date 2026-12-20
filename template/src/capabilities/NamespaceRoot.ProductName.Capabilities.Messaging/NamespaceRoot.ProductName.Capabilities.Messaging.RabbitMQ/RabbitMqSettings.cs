using System.ComponentModel.DataAnnotations;
using NamespaceRoot.ProductName.Capabilities.Persistence;

namespace NamespaceRoot.ProductName.Capabilities.Messaging.RabbitMQ;

/// <summary>
/// Settings interface for RabbitMQ transport configuration.
/// </summary>
public interface IRabbitMqSettings
{
    /// <summary>
    /// RabbitMQ server hostname or IP address.
    /// </summary>
    string Host { get; }

    /// <summary>
    /// RabbitMQ server AMQP port.
    /// </summary>
    ushort Port { get; }

    /// <summary>
    /// RabbitMQ virtual host.
    /// </summary>
    string VirtualHost { get; }

    /// <summary>
    /// Username for RabbitMQ authentication.
    /// </summary>
    string UserName { get; }

    /// <summary>
    /// Password for RabbitMQ authentication.
    /// </summary>
    string Password { get; }

    /// <summary>
    /// When true, all queues are purged on application startup.
    /// Useful for development; must be false in production.
    /// </summary>
    bool PurgeOnStartup { get; }

    /// <summary>
    /// Maximum number of retry attempts before a message is moved to the error queue.
    /// </summary>
    int RetryLimit { get; }

    /// <summary>
    /// Delay in seconds before the first retry attempt.
    /// </summary>
    int RetryInitialIntervalSeconds { get; }

    /// <summary>
    /// Additional delay in seconds added to each subsequent retry attempt.
    /// </summary>
    int RetryIntervalIncrementSeconds { get; }

    /// <summary>
    /// Maximum number of messages processed concurrently per receive endpoint (MassTransit
    /// bus-level <c>UseConcurrencyLimit</c>, not a process-wide sum across all endpoints).
    /// When null, resolved from <c>Database:Pool:Topology</c> (8 shared, 32 dedicated).
    /// </summary>
    int? ConcurrentMessageLimit { get; }

    /// <summary>
    /// Optional RabbitMQ prefetch count applied to receive endpoints.
    /// When null, MassTransit uses its default prefetch count.
    /// </summary>
    int? PrefetchCount { get; }
}

/// <summary>
/// Settings implementation for RabbitMQ transport.
/// </summary>
public class RabbitMqSettings : IRabbitMqSettings
{
    public const string SectionName = "RabbitMq";

    /// <summary>Default concurrent message limit in <see cref="DatabaseTopology.Shared"/> DB topology.</summary>
    public const int SharedConcurrentMessageLimit = 8;

    /// <summary>Default concurrent message limit in <see cref="DatabaseTopology.Dedicated"/> DB topology.</summary>
    public const int DedicatedConcurrentMessageLimit = 32;

    public bool Enabled { get; set; }

    [Required]
    public string Host { get; set; } = "localhost";

    [Range(1, 65535)]
    public ushort Port { get; set; } = 5672;

    [Required]
    public string VirtualHost { get; set; } = "/";

    [Required]
    public string UserName { get; set; } = "guest";

    [Required]
    public string Password { get; set; } = "guest";

    public bool PurgeOnStartup { get; set; }

    [Range(1, 10)]
    public int RetryLimit { get; set; } = 3;

    [Range(1, 60)]
    public int RetryInitialIntervalSeconds { get; set; } = 1;

    [Range(1, 60)]
    public int RetryIntervalIncrementSeconds { get; set; } = 2;

    /// <inheritdoc />
    [Range(1, 256)]
    public int? ConcurrentMessageLimit { get; set; }

    /// <inheritdoc />
    [Range(1, 1000)]
    public int? PrefetchCount { get; set; }

    /// <summary>
    /// Resolves effective concurrent message limit from an explicit override or database topology.
    /// </summary>
    public static int ResolveConcurrentMessageLimit(int? configured, DatabaseTopology topology) =>
        configured ?? (topology == DatabaseTopology.Dedicated
            ? DedicatedConcurrentMessageLimit
            : SharedConcurrentMessageLimit);
}
