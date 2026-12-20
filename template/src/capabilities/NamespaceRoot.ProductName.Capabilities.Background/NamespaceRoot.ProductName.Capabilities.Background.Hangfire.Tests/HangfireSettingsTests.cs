using System.ComponentModel.DataAnnotations;
using NamespaceRoot.ProductName.Capabilities.Persistence;

namespace NamespaceRoot.ProductName.Capabilities.Background.Hangfire.Tests;

[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class HangfireSettingsTests
{
    [TestCase(null, DatabaseTopology.Shared, 4)]
    [TestCase(null, DatabaseTopology.Dedicated, 10)]
    [TestCase(2, DatabaseTopology.Shared, 2)]
    [TestCase(16, DatabaseTopology.Dedicated, 16)]
    public void ResolveWorkerCount_uses_topology_default_or_explicit_override(
        int? configured, DatabaseTopology topology, int expected)
    {
        HangfireSettings.ResolveWorkerCount(configured, topology).ShouldBe(expected);
    }

    [Test]
    public void Interface_WorkerCount_defaults_to_shared_topology_bound()
    {
        IHangfireSettings settings = new HangfireSettings();
        settings.WorkerCount.ShouldBe(4);
    }

    [TestCase(20, 4, 6)]
    [TestCase(20, 1, 4)]
    [TestCase(3, 4, 3)]
    [TestCase(100, 10, 12)]
    public void ComputeMaxPoolSize_bounds_hangfire_pool_by_workers_and_main_pool(
        int mainMaxPoolSize, int effectiveWorkers, int expected)
    {
        HangfireSettings.ComputeMaxPoolSize(mainMaxPoolSize, effectiveWorkers).ShouldBe(expected);
    }

    [TestCase(null, true)]
    [TestCase(1, true)]
    [TestCase(100, true)]
    [TestCase(0, false)]
    [TestCase(101, false)]
    public void WorkerCount_range_is_validated(int? workerCount, bool expectedValid)
    {
        var settings = new HangfireSettings
        {
            DashboardUser = "admin",
            DashboardPassword = "valid-password-1234",
            WorkerCount = workerCount,
        };

        var results = new List<ValidationResult>();
        var valid = Validator.TryValidateObject(settings, new ValidationContext(settings), results, validateAllProperties: true);
        valid.ShouldBe(expectedValid);
    }
}
