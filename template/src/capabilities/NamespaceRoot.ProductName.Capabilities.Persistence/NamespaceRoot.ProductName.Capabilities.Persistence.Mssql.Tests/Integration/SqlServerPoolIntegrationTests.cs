using Microsoft.Data.SqlClient;
using NamespaceRoot.ProductName.Framework.Testing.Integration;

namespace NamespaceRoot.ProductName.Capabilities.Persistence.Mssql.Tests.Integration;

/// <summary>
/// Live SQL Server checks for pool shaping, <c>Application Name</c>, startup metadata advisor,
/// and fail-fast pool exhaustion classification.
/// </summary>
[TestFixture]
[Category(TestCategories.Integration)]
[NonParallelizable]
internal sealed class SqlServerPoolIntegrationTests
{
    private string _database = null!;
    private string _connectionString = null!;

    [OneTimeSetUp]
    public async Task CreateDatabase()
    {
        var server = SqlServer.ConnectionString();
        _database = $"pool_tests_{Guid.NewGuid():N}";
        await using var master = new SqlConnection(server);
        await master.OpenAsync();
        await new SqlCommand($"CREATE DATABASE [{_database}]", master).ExecuteNonQueryAsync();
        _connectionString = new SqlConnectionStringBuilder(server) { InitialCatalog = _database }.ConnectionString;
    }

    [OneTimeTearDown]
    public async Task DropDatabase()
    {
        if (_database is null)
            return;

        SqlConnection.ClearAllPools();
        await using var master = new SqlConnection(SqlServer.ConnectionString());
        await master.OpenAsync();
        await new SqlCommand(
            $"ALTER DATABASE [{_database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_database}]",
            master).ExecuteNonQueryAsync();
    }

    [Test]
    public async Task ApplicationName_is_visible_in_sys_dm_exec_sessions()
    {
        var appName = $"dsk_app_{Guid.NewGuid():N}"[..24];
        var pool = new DatabasePoolOptions { MaxPoolSize = 2, ConnectionTimeoutSeconds = 5 }.Resolve();
        var shaped = SqlServerPersistence.ApplyPoolOptions(_connectionString, pool, appName);

        await using var conn = new SqlConnection(shaped);
        await conn.OpenAsync();

        await using var cmd = new SqlCommand(
            "SELECT COUNT(*) FROM sys.dm_exec_sessions WHERE is_user_process = 1 AND program_name = @app;",
            conn);
        cmd.Parameters.Add(new SqlParameter("@app", appName));
        var count = (int)(await cmd.ExecuteScalarAsync())!;

        count.ShouldBeGreaterThanOrEqualTo(1);
    }

    [Test]
    public async Task PoolAdvisor_detects_server_limits_ignores_hangfire_schema_and_warns_on_sibling_service()
    {
        var suffix = Guid.NewGuid().ToString("N")[..10];
        var serviceA = $"dsk_a_{suffix}";
        var serviceAHangfire = $"{serviceA}_hangfire";
        var serviceB = $"dsk_b_{suffix}";

        var dedicatedPool = new DatabasePoolOptions { Topology = DatabaseTopology.Dedicated, MaxPoolSize = 100 }.Resolve();
        var sharedPool = new DatabasePoolOptions { Topology = DatabaseTopology.Shared, MaxPoolSize = 20 }.Resolve();

        SqlServerPersistence.EnsureExclusiveSchema(_connectionString, serviceA, "ServiceA", dedicatedPool);
        SqlServerPersistence.EnsureExclusiveSchema(_connectionString, serviceAHangfire, "ServiceA", dedicatedPool);

        await using (var verifyConn = new SqlConnection(_connectionString))
        {
            await verifyConn.OpenAsync();
            await using var metaCmd = new SqlCommand(
                $"SELECT [value] FROM [{serviceA}].[_service_metadata] WHERE [key] = 'pool_topology';",
                verifyConn);
            (await metaCmd.ExecuteScalarAsync()).ShouldBe("dedicated");
        }

        // Single service + its hangfire schema must count as 1 service (no false positive).
        var advisor = new SqlServerPoolAdvisor(_connectionString);
        var singleAssessment = await advisor.AssessAsync(dedicatedPool, "ServiceA");
        singleAssessment.DetectedServices.ShouldBe(1);
        singleAssessment.Warnings.ShouldBeEmpty();

        // Adding a second real service schema triggers the dedicated warning.
        SqlServerPersistence.EnsureExclusiveSchema(_connectionString, serviceB, "ServiceB", sharedPool);
        var multiAssessment = await advisor.AssessAsync(dedicatedPool, "ServiceA");

        multiAssessment.ServerMaxConnections.ShouldNotBeNull();
        multiAssessment.ServerMaxConnections!.Value.ShouldBeGreaterThan(0);
        multiAssessment.DetectedServices.ShouldBe(2);
        multiAssessment.Warnings.ShouldContain(w => w.Contains("dedicated", StringComparison.OrdinalIgnoreCase));
    }

    [Test]
    public async Task Exhausted_pool_throws_exception_classified_by_SqlServerErrorClassifier()
    {
        var pool = new DatabasePoolOptions
        {
            Topology = DatabaseTopology.Shared,
            MaxPoolSize = 1,
            MinPoolSize = 0,
            ConnectionTimeoutSeconds = 1,
        }.Resolve();
        var shaped = SqlServerPersistence.ApplyPoolOptions(
            _connectionString,
            pool,
            $"dsk_exh_{Guid.NewGuid():N}"[..24]);

        await using var holder = new SqlConnection(shaped);
        await holder.OpenAsync();

        await using var waiter = new SqlConnection(shaped);
        var ex = await Should.ThrowAsync<Exception>(() => waiter.OpenAsync());

        TestContext.Out.WriteLine($"MSSQL pool exhaustion exception: {ex.GetType().FullName}: {ex.Message}");
        new SqlServerErrorClassifier().IsPoolExhaustedOrTimeout(ex).ShouldBeTrue();
    }
}
