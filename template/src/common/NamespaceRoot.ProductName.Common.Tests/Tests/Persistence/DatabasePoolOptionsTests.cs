using System.ComponentModel.DataAnnotations;
using NamespaceRoot.ProductName.Capabilities.Persistence;

namespace NamespaceRoot.ProductName.Common.Tests.Tests.Persistence;

[TestFixture]
[Parallelizable(ParallelScope.All)]
internal sealed class DatabasePoolOptionsTests
{
    [Test]
    public void Shared_topology_uses_conservative_defaults()
    {
        var resolved = new DatabasePoolOptions().Resolve();

        resolved.Topology.ShouldBe(DatabaseTopology.Shared);
        resolved.MaxPoolSize.ShouldBe(20);
        resolved.MinPoolSize.ShouldBe(0);
        resolved.ConnectionTimeoutSeconds.ShouldBe(5);
        resolved.CommandTimeoutSeconds.ShouldBe(30);
        resolved.ConnectionIdleLifetimeSeconds.ShouldBe(60);
        resolved.RetryAfterSeconds.ShouldBe(5);
    }

    [Test]
    public void Dedicated_topology_uses_larger_defaults()
    {
        var resolved = new DatabasePoolOptions { Topology = DatabaseTopology.Dedicated }.Resolve();

        resolved.Topology.ShouldBe(DatabaseTopology.Dedicated);
        resolved.MaxPoolSize.ShouldBe(100);
        resolved.MinPoolSize.ShouldBe(5);
        resolved.ConnectionTimeoutSeconds.ShouldBe(15);
        resolved.CommandTimeoutSeconds.ShouldBe(30);
        resolved.ConnectionIdleLifetimeSeconds.ShouldBe(60);
        resolved.RetryAfterSeconds.ShouldBe(5);
    }

    [Test]
    public void Dedicated_with_small_explicit_MaxPoolSize_clamps_default_MinPoolSize()
    {
        var options = new DatabasePoolOptions
        {
            Topology = DatabaseTopology.Dedicated,
            MaxPoolSize = 1,
        };

        var resolved = options.Resolve();

        resolved.MaxPoolSize.ShouldBe(1);
        resolved.MinPoolSize.ShouldBe(1);
        Validate(options).ShouldBeEmpty();
    }

    [TestCase(null, DatabaseTopology.Shared)]
    [TestCase("", DatabaseTopology.Shared)]
    [TestCase("shared", DatabaseTopology.Shared)]
    [TestCase("SHARED", DatabaseTopology.Shared)]
    [TestCase("dedicated", DatabaseTopology.Dedicated)]
    [TestCase("Dedicated", DatabaseTopology.Dedicated)]
    [TestCase("unknown", DatabaseTopology.Shared)]
    public void ParseTopology_handles_case_and_fallback(string? raw, DatabaseTopology expected)
    {
        DatabasePoolOptions.ParseTopology(raw).ShouldBe(expected);
    }

    [TestCase(0, false)]
    [TestCase(1, true)]
    [TestCase(1000, true)]
    [TestCase(1001, false)]
    public void MaxPoolSize_range_is_validated(int value, bool expectedValid)
    {
        var options = new DatabasePoolOptions { MaxPoolSize = value };
        (Validate(options).Count == 0).ShouldBe(expectedValid);
    }

    [TestCase(0, true)]
    [TestCase(20, true)]
    [TestCase(21, false)]
    [TestCase(-1, false)]
    [TestCase(1001, false)]
    public void MinPoolSize_range_and_upper_bound_are_validated(int value, bool expectedValid)
    {
        var options = new DatabasePoolOptions { Topology = DatabaseTopology.Shared, MinPoolSize = value };
        (Validate(options).Count == 0).ShouldBe(expectedValid);
    }

    [TestCase(0, false)]
    [TestCase(1, true)]
    [TestCase(300, true)]
    [TestCase(301, false)]
    public void ConnectionTimeoutSeconds_range_is_validated(int value, bool expectedValid)
    {
        var options = new DatabasePoolOptions { ConnectionTimeoutSeconds = value };
        (Validate(options).Count == 0).ShouldBe(expectedValid);
    }

    [TestCase(0, false)]
    [TestCase(1, true)]
    [TestCase(600, true)]
    [TestCase(601, false)]
    public void CommandTimeoutSeconds_range_is_validated(int value, bool expectedValid)
    {
        var options = new DatabasePoolOptions { CommandTimeoutSeconds = value };
        (Validate(options).Count == 0).ShouldBe(expectedValid);
    }

    [TestCase(-1, false)]
    [TestCase(0, true)]
    [TestCase(3600, true)]
    [TestCase(3601, false)]
    public void ConnectionIdleLifetimeSeconds_range_is_validated(int value, bool expectedValid)
    {
        var options = new DatabasePoolOptions { ConnectionIdleLifetimeSeconds = value };
        (Validate(options).Count == 0).ShouldBe(expectedValid);
    }

    [TestCase(0, false)]
    [TestCase(1, true)]
    [TestCase(300, true)]
    [TestCase(301, false)]
    public void RetryAfterSeconds_range_is_validated(int value, bool expectedValid)
    {
        var options = new DatabasePoolOptions { RetryAfterSeconds = value };
        (Validate(options).Count == 0).ShouldBe(expectedValid);
    }

    [TestCase(DatabaseTopology.Shared, 20, 100, 10, 1, 0)]
    [TestCase(DatabaseTopology.Shared, 20, 100, 10, 4, 0)]
    [TestCase(DatabaseTopology.Shared, 20, 100, 10, 5, 1)]
    [TestCase(DatabaseTopology.Shared, 20, 100, -1, 2, 1)]
    [TestCase(DatabaseTopology.Dedicated, 100, 200, 200, 1, 0)]
    [TestCase(DatabaseTopology.Dedicated, 100, 200, 200, 2, 2)]
    [TestCase(DatabaseTopology.Dedicated, 120, 100, -1, 1, 1)]
    [TestCase(DatabaseTopology.Shared, 20, null, null, null, 0)]
    public void BudgetEvaluator_returns_expected_warning_count(
        DatabaseTopology topology,
        int maxPoolSize,
        int? serverMaxConnections,
        int? roleConnectionLimit,
        int? detectedServices,
        int expectedWarnings)
    {
        var pool = new DatabasePoolOptions { Topology = topology, MaxPoolSize = maxPoolSize }.Resolve();

        var warnings = DatabasePoolBudgetEvaluator.Evaluate(
            pool, serverMaxConnections, roleConnectionLimit, detectedServices);

        warnings.Count.ShouldBe(expectedWarnings);
    }

    [TestCase("Orders", 63, "Orders")]
    [TestCase("0123456789012345678901234567890123456789012345678901234567890123456789", 63,
        "012345678901234567890123456789012345678901234567890123456789012")]
    public void TruncateApplicationName_enforces_limit(string name, int limit, string expected)
    {
        DatabasePoolBudgetEvaluator.TruncateApplicationName(name, limit).ShouldBe(expected);
    }

    private static List<ValidationResult> Validate(DatabasePoolOptions options)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(options, new ValidationContext(options), results, validateAllProperties: true);
        return results;
    }
}
