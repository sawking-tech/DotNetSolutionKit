using System.ComponentModel.DataAnnotations;
using NamespaceRoot.ProductName.Capabilities.Persistence;

namespace NamespaceRoot.ProductName.Capabilities.Background.Hangfire;

/// <summary>
/// Settings interface for Hangfire background jobs and dashboard authorization
/// </summary>
public interface IHangfireSettings
{
    /// <summary>
    /// Username for Dashboard Basic Authentication
    /// </summary>
    string DashboardUser { get; }

    /// <summary>
    /// Password for Dashboard Basic Authentication
    /// </summary>
    string DashboardPassword { get; }

    /// <summary>
    /// Number of parallel workers for job processing
    /// </summary>
    int WorkerCount { get; }
}

/// <summary>
/// Settings implementation for Hangfire background jobs
/// </summary>
public class HangfireSettings : IHangfireSettings
{
    public const string SectionName = "HangfireSettings";

    /// <summary>Default worker count in <see cref="DatabaseTopology.Shared"/> DB topology.</summary>
    public const int SharedWorkerCount = 4;

    /// <summary>Default worker count in <see cref="DatabaseTopology.Dedicated"/> DB topology.</summary>
    public const int DedicatedWorkerCount = 10;

    /// <inheritdoc />
    [Required(ErrorMessage = "Hangfire Dashboard username is required")]
    public string DashboardUser { get; set; } = "admin";

    /// <inheritdoc />
    [Required(ErrorMessage = "Hangfire Dashboard password is required")]
    [MinLength(12, ErrorMessage = "Dashboard password must be at least 12 characters")]
    public string DashboardPassword { get; set; } = string.Empty;

    /// <summary>
    /// Optional explicit parallel worker count. When null, resolved from <c>Database:Pool:Topology</c>
    /// (4 in <c>shared</c>, 10 in <c>dedicated</c>).
    /// </summary>
    [Range(1, 100, ErrorMessage = "Worker count must be between 1 and 100")]
    public int? WorkerCount { get; set; }

    int IHangfireSettings.WorkerCount => ResolveWorkerCount(WorkerCount, DatabaseTopology.Shared);

    /// <summary>Default worker count for the given database topology.</summary>
    public static int DefaultWorkerCount(DatabaseTopology topology) =>
        topology == DatabaseTopology.Dedicated ? DedicatedWorkerCount : SharedWorkerCount;

    /// <summary>Resolves the effective Hangfire worker count from an explicit override or topology.</summary>
    public static int ResolveWorkerCount(int? configured, DatabaseTopology topology) =>
        configured ?? DefaultWorkerCount(topology);

    /// <summary>
    /// Computes a bounded Hangfire pool size derived from the main pool budget and worker count.
    /// </summary>
    public static int ComputeMaxPoolSize(int mainMaxPoolSize, int effectiveWorkerCount) =>
        Math.Min(mainMaxPoolSize, Math.Max(4, effectiveWorkerCount + 2));
}
