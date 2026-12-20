using System.ComponentModel.DataAnnotations;

namespace NamespaceRoot.ProductName.Capabilities.Persistence;

/// <summary>
/// Effective connection-pool and timeout settings after applying topology defaults.
/// </summary>
public sealed record ResolvedDatabasePoolOptions(
    DatabaseTopology Topology,
    int MaxPoolSize,
    int MinPoolSize,
    int ConnectionTimeoutSeconds,
    int CommandTimeoutSeconds,
    int ConnectionIdleLifetimeSeconds,
    int RetryAfterSeconds);

/// <summary>
/// Configuration for per-service database connection pooling and fail-fast backpressure.
/// Bound from <c>Database:Pool</c>.
/// </summary>
public sealed class DatabasePoolOptions : IValidatableObject
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "Database:Pool";

    /// <summary>Configuration key for the database topology setting.</summary>
    public const string TopologyKey = "Database:Pool:Topology";

    /// <summary>Default max pool size in <see cref="DatabaseTopology.Shared"/> topology.</summary>
    public const int SharedMaxPoolSize = 20;

    /// <summary>Default min pool size in <see cref="DatabaseTopology.Shared"/> topology.</summary>
    public const int SharedMinPoolSize = 0;

    /// <summary>Default connection timeout (seconds) in <see cref="DatabaseTopology.Shared"/> topology.</summary>
    public const int SharedConnectionTimeoutSeconds = 5;

    /// <summary>Default max pool size in <see cref="DatabaseTopology.Dedicated"/> topology.</summary>
    public const int DedicatedMaxPoolSize = 100;

    /// <summary>Default min pool size in <see cref="DatabaseTopology.Dedicated"/> topology.</summary>
    public const int DedicatedMinPoolSize = 5;

    /// <summary>Default connection timeout (seconds) in <see cref="DatabaseTopology.Dedicated"/> topology.</summary>
    public const int DedicatedConnectionTimeoutSeconds = 15;

    /// <summary>Default SQL command timeout (seconds).</summary>
    public const int DefaultCommandTimeoutSeconds = 30;

    /// <summary>Default idle connection lifetime (seconds).</summary>
    public const int DefaultConnectionIdleLifetimeSeconds = 60;

    /// <summary>Default <c>Retry-After</c> header delay (seconds) on pool exhaustion (503).</summary>
    public const int DefaultRetryAfterSeconds = 5;

    /// <summary>
    /// Whether this service shares its database server with other services (<see cref="DatabaseTopology.Shared"/>)
    /// or runs on a dedicated instance (<see cref="DatabaseTopology.Dedicated"/>).
    /// </summary>
    public DatabaseTopology Topology { get; set; } = DatabaseTopology.Shared;

    /// <summary>Maximum number of pooled connections opened by this service process.</summary>
    [Range(1, 1000, ErrorMessage = "Database:Pool:MaxPoolSize must be between 1 and 1000.")]
    public int? MaxPoolSize { get; set; }

    /// <summary>Minimum number of warm connections kept in the pool.</summary>
    [Range(0, 1000, ErrorMessage = "Database:Pool:MinPoolSize must be between 0 and 1000.")]
    public int? MinPoolSize { get; set; }

    /// <summary>Seconds to wait for a connection from the pool or server before failing fast.</summary>
    [Range(1, 300, ErrorMessage = "Database:Pool:ConnectionTimeoutSeconds must be between 1 and 300.")]
    public int? ConnectionTimeoutSeconds { get; set; }

    /// <summary>Seconds to wait for a command to complete before cancelling it.</summary>
    [Range(1, 600, ErrorMessage = "Database:Pool:CommandTimeoutSeconds must be between 1 and 600.")]
    public int? CommandTimeoutSeconds { get; set; }

    /// <summary>Seconds an idle pooled connection may remain open (PostgreSQL).</summary>
    [Range(0, 3600, ErrorMessage = "Database:Pool:ConnectionIdleLifetimeSeconds must be between 0 and 3600.")]
    public int? ConnectionIdleLifetimeSeconds { get; set; }

    /// <summary>Value for the HTTP <c>Retry-After</c> header (seconds) returned with 503 on pool exhaustion.</summary>
    [Range(1, 300, ErrorMessage = "Database:Pool:RetryAfterSeconds must be between 1 and 300.")]
    public int? RetryAfterSeconds { get; set; }

    /// <summary>
    /// Parses a topology configuration value case-insensitively, falling back to
    /// <see cref="DatabaseTopology.Shared"/> when missing or unrecognized.
    /// </summary>
    public static DatabaseTopology ParseTopology(string? value) =>
        Enum.TryParse<DatabaseTopology>(value, ignoreCase: true, out var parsed)
        && Enum.IsDefined(parsed)
            ? parsed
            : DatabaseTopology.Shared;

    /// <summary>
    /// Resolves effective pool options by filling unset properties from <see cref="Topology"/> defaults.
    /// When <see cref="MinPoolSize"/> is unset, its default is clamped to <see cref="MaxPoolSize"/>.
    /// </summary>
    public ResolvedDatabasePoolOptions Resolve()
    {
        var isDedicated = Topology == DatabaseTopology.Dedicated;
        var maxPoolSize = MaxPoolSize ?? (isDedicated ? DedicatedMaxPoolSize : SharedMaxPoolSize);
        var defaultMin = isDedicated ? DedicatedMinPoolSize : SharedMinPoolSize;
        var minPoolSize = MinPoolSize ?? Math.Min(defaultMin, maxPoolSize);
        var connectionTimeout = ConnectionTimeoutSeconds ??
            (isDedicated ? DedicatedConnectionTimeoutSeconds : SharedConnectionTimeoutSeconds);

        return new ResolvedDatabasePoolOptions(
            Topology: Topology,
            MaxPoolSize: maxPoolSize,
            MinPoolSize: minPoolSize,
            ConnectionTimeoutSeconds: connectionTimeout,
            CommandTimeoutSeconds: CommandTimeoutSeconds ?? DefaultCommandTimeoutSeconds,
            ConnectionIdleLifetimeSeconds: ConnectionIdleLifetimeSeconds ?? DefaultConnectionIdleLifetimeSeconds,
            RetryAfterSeconds: RetryAfterSeconds ?? DefaultRetryAfterSeconds);
    }

    /// <inheritdoc />
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var resolved = Resolve();
        if (resolved.MinPoolSize > resolved.MaxPoolSize)
        {
            yield return new ValidationResult(
                $"Database:Pool:MinPoolSize ({resolved.MinPoolSize}) cannot exceed Database:Pool:MaxPoolSize ({resolved.MaxPoolSize}).",
                [nameof(MinPoolSize), nameof(MaxPoolSize)]);
        }
    }
}
