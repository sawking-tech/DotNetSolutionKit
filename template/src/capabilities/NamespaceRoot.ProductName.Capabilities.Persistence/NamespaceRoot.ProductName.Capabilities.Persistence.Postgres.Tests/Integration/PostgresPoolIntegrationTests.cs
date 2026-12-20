using Npgsql;
using PostgresServer = NamespaceRoot.ProductName.Framework.Testing.Integration.Postgres;

namespace NamespaceRoot.ProductName.Capabilities.Persistence.Postgres.Tests.Integration;

/// <summary>
/// Live PostgreSQL checks for pool shaping, <c>application_name</c>, startup metadata advisor,
/// and fail-fast pool exhaustion classification.
/// </summary>
[TestFixture]
[Category(TestCategories.Integration)]
[NonParallelizable]
internal sealed class PostgresPoolIntegrationTests
{
    private readonly List<string> _schemasToDrop = [];

    [TearDown]
    public async Task CleanupSchemas()
    {
        if (_schemasToDrop.Count == 0)
            return;

        NpgsqlConnection.ClearAllPools();
        await using var conn = new NpgsqlConnection(PostgresServer.ConnectionString());
        await conn.OpenAsync();
        foreach (var schema in _schemasToDrop)
        {
            await using var cmd = new NpgsqlCommand($"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE;", conn);
            await cmd.ExecuteNonQueryAsync();
        }
        _schemasToDrop.Clear();
    }

    [Test]
    public async Task ApplicationName_is_visible_in_pg_stat_activity()
    {
        var appName = $"dsk_app_{Guid.NewGuid():N}"[..24];
        var pool = new DatabasePoolOptions { MaxPoolSize = 2, ConnectionTimeoutSeconds = 5 }.Resolve();
        var shaped = PostgresPersistence.ApplyPoolOptions(PostgresServer.ConnectionString(), pool, appName);

        await using var conn = new NpgsqlConnection(shaped);
        await conn.OpenAsync();

        await using var cmd = new NpgsqlCommand(
            "SELECT COUNT(*) FROM pg_stat_activity WHERE datname = current_database() AND application_name = @app;",
            conn);
        cmd.Parameters.AddWithValue("app", appName);
        var count = (long)(await cmd.ExecuteScalarAsync())!;

        count.ShouldBeGreaterThanOrEqualTo(1);
    }

    [Test]
    public async Task PoolAdvisor_detects_server_limits_ignores_hangfire_schema_and_warns_on_sibling_service()
    {
        var suffix = Guid.NewGuid().ToString("N")[..10];
        var serviceA = $"dsk_a_{suffix}";
        var serviceAHangfire = $"{serviceA}_hangfire";
        var serviceB = $"dsk_b_{suffix}";
        _schemasToDrop.AddRange([serviceA, serviceAHangfire, serviceB]);

        var baseConn = PostgresServer.ConnectionString();
        var advisor = new PostgresPoolAdvisor(baseConn);
        // Use MaxPoolSize=20 so the single-service check does not trip the 80% rule on Docker PG (max_connections=100).
        var dedicatedPool = new DatabasePoolOptions { Topology = DatabaseTopology.Dedicated, MaxPoolSize = 20 }.Resolve();
        var sharedPool = new DatabasePoolOptions { Topology = DatabaseTopology.Shared, MaxPoolSize = 20 }.Resolve();

        var baseline = await advisor.AssessAsync(dedicatedPool, "ServiceA");
        var baselineServices = baseline.DetectedServices ?? 0;

        PostgresPersistence.EnsureExclusiveSchema(baseConn, serviceA, "ServiceA", dedicatedPool);
        PostgresPersistence.EnsureExclusiveSchema(baseConn, serviceAHangfire, "ServiceA", dedicatedPool);

        await using (var verifyConn = new NpgsqlConnection(baseConn))
        {
            await verifyConn.OpenAsync();
            await using var metaCmd = new NpgsqlCommand(
                $"SELECT value FROM \"{serviceA}\".\"_service_metadata\" WHERE key = 'pool_topology';",
                verifyConn);
            (await metaCmd.ExecuteScalarAsync()).ShouldBe("dedicated");
        }

        // Single service + its _hangfire schema must count as exactly 1 service (no false positive).
        var singleAssessment = await advisor.AssessAsync(dedicatedPool, "ServiceA");
        singleAssessment.DetectedServices.ShouldBe(baselineServices + 1);
        if (baselineServices == 0)
            singleAssessment.Warnings.ShouldBeEmpty();

        // Now add a second real service schema so advisor sees > 1 service schemas.
        PostgresPersistence.EnsureExclusiveSchema(baseConn, serviceB, "ServiceB", sharedPool);

        var assessment = await advisor.AssessAsync(dedicatedPool, "ServiceA");

        assessment.ServerMaxConnections.ShouldNotBeNull();
        assessment.ServerMaxConnections!.Value.ShouldBeGreaterThan(0);
        assessment.DetectedServices.ShouldBe(baselineServices + 2);
        assessment.Warnings.ShouldNotBeEmpty();
        assessment.Warnings.ShouldContain(w => w.Contains("dedicated", StringComparison.OrdinalIgnoreCase));
    }

    [Test]
    public async Task Exhausted_pool_throws_exception_classified_by_PostgresErrorClassifier()
    {
        var pool = new DatabasePoolOptions
        {
            Topology = DatabaseTopology.Shared,
            MaxPoolSize = 1,
            MinPoolSize = 0,
            ConnectionTimeoutSeconds = 1,
        }.Resolve();
        var shaped = PostgresPersistence.ApplyPoolOptions(
            PostgresServer.ConnectionString(),
            pool,
            $"dsk_exh_{Guid.NewGuid():N}"[..24]);

        await using var holder = new NpgsqlConnection(shaped);
        await holder.OpenAsync();

        await using var waiter = new NpgsqlConnection(shaped);
        var ex = await Should.ThrowAsync<Exception>(() => waiter.OpenAsync());

        TestContext.Out.WriteLine($"PG pool exhaustion exception: {ex.GetType().FullName}: {ex.Message}");
        new PostgresErrorClassifier().IsPoolExhaustedOrTimeout(ex).ShouldBeTrue();
    }
}
