// Part of DotNetSolutionKit (https://dotskit.sawking.tech/). MIT License, Copyright (c) 2025 Vladimir Savkin.

using Npgsql;
using PostgresServer = NamespaceRoot.ProductName.Framework.Testing.Integration.Postgres;

namespace NamespaceRoot.ProductName.Capabilities.Persistence.Postgres.Tests.Integration;

/// <summary>
/// Live PostgreSQL checks for read-only <see cref="PostgresSchemaGuard.EnsureExclusiveSchema"/>
/// behavior (<c>allowDdl: false</c>), including least-privilege DML-only role verification.
/// </summary>
[TestFixture]
[Category(TestCategories.Integration)]
[NonParallelizable]
internal sealed class PostgresReadOnlySchemaGuardTests
{
    private readonly List<string> _schemasToDrop = [];
    private readonly List<string> _rolesToDrop = [];

    [TearDown]
    public async Task Cleanup()
    {
        NpgsqlConnection.ClearAllPools();
        await using var conn = new NpgsqlConnection(PostgresServer.ConnectionString());
        await conn.OpenAsync();
        foreach (var schema in _schemasToDrop)
        {
            await using var cmd = new NpgsqlCommand($"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE;", conn);
            await cmd.ExecuteNonQueryAsync();
        }
        _schemasToDrop.Clear();

        foreach (var role in _rolesToDrop)
        {
            await using var cmd = new NpgsqlCommand($"DROP ROLE IF EXISTS \"{role}\";", conn);
            await cmd.ExecuteNonQueryAsync();
        }
        _rolesToDrop.Clear();
    }

    [Test]
    public void ReadOnly_check_throws_actionable_error_when_schema_does_not_exist()
    {
        var schema = $"ro_missing_{Guid.NewGuid():N}"[..24];
        var ex = Should.Throw<InvalidOperationException>(() =>
            PostgresSchemaGuard.EnsureExclusiveSchema(PostgresServer.ConnectionString(), schema, "Orders", allowDdl: false));

        ex.Message.ShouldContain("--migrate-only");
        ex.Message.ShouldContain("Database:Migrations:ApplyOnStartup=true");
    }

    [Test]
    public async Task ReadOnly_check_throws_actionable_error_when_owner_row_is_missing()
    {
        var schema = $"ro_empty_{Guid.NewGuid():N}"[..24];
        _schemasToDrop.Add(schema);

        var connStr = PostgresServer.ConnectionString();
        PostgresPersistence.EnsureExclusiveSchema(connStr, schema, "Orders", allowDdl: true);
        await using (var conn = new NpgsqlConnection(connStr))
        {
            await conn.OpenAsync();
            await using var cmd = new NpgsqlCommand(
                $"DELETE FROM \"{schema}\".\"_service_metadata\" WHERE key = 'owner';", conn);
            await cmd.ExecuteNonQueryAsync();
        }

        var ex = Should.Throw<InvalidOperationException>(() =>
            PostgresPersistence.EnsureExclusiveSchema(connStr, schema, "Orders", allowDdl: false));

        ex.Message.ShouldContain("--migrate-only");
    }

    [Test]
    public void ReadOnly_check_throws_critical_error_when_schema_is_owned_by_another_service()
    {
        var schema = $"ro_foreign_{Guid.NewGuid():N}"[..24];
        _schemasToDrop.Add(schema);

        var connStr = PostgresServer.ConnectionString();
        PostgresPersistence.EnsureExclusiveSchema(connStr, schema, "Orders", allowDdl: true);

        var ex = Should.Throw<InvalidOperationException>(() =>
            PostgresPersistence.EnsureExclusiveSchema(connStr, schema, "Billing", allowDdl: false));

        ex.Message.ShouldContain("CRITICAL");
        ex.Message.ShouldContain("already owned by 'Orders'");
    }

    [Test]
    public async Task ReadOnly_check_succeeds_under_dml_only_role_without_mutating_metadata()
    {
        var suffix = Guid.NewGuid().ToString("N")[..10];
        var schema = $"ro_dml_{suffix}";
        var role = $"ro_user_{suffix}";
        var password = $"pw_{suffix}_safe";
        _schemasToDrop.Add(schema);
        _rolesToDrop.Add(role);

        var adminConnStr = PostgresServer.ConnectionString();
        var pool = new DatabasePoolOptions { Topology = DatabaseTopology.Shared, MaxPoolSize = 10 }.Resolve();
        PostgresPersistence.EnsureExclusiveSchema(adminConnStr, schema, "Orders", pool, allowDdl: true);

        string beforeTimestamp;
        await using (var adminConn = new NpgsqlConnection(adminConnStr))
        {
            await adminConn.OpenAsync();
            await using (var readCmd = new NpgsqlCommand(
                $"SELECT value FROM \"{schema}\".\"_service_metadata\" WHERE key = 'last_started_utc';", adminConn))
            {
                beforeTimestamp = (string)(await readCmd.ExecuteScalarAsync())!;
            }

            await using var setupCmd = new NpgsqlCommand(
                $@"CREATE ROLE ""{role}"" LOGIN PASSWORD '{password}';
                   REVOKE CREATE ON SCHEMA public FROM ""{role}"";
                   GRANT USAGE ON SCHEMA ""{schema}"" TO ""{role}"";
                   GRANT SELECT ON TABLE ""{schema}"".""_service_metadata"" TO ""{role}"";",
                adminConn);
            await setupCmd.ExecuteNonQueryAsync();
        }

        var dmlConnStr = new NpgsqlConnectionStringBuilder(adminConnStr)
        {
            Username = role,
            Password = password,
        }.ConnectionString;

        var updatedPool = pool with { MaxPoolSize = 55 };
        Should.NotThrow(() =>
            PostgresPersistence.EnsureExclusiveSchema(dmlConnStr, schema, "Orders", updatedPool, allowDdl: false));

        await using (var verifyConn = new NpgsqlConnection(adminConnStr))
        {
            await verifyConn.OpenAsync();
            await using var readCmd = new NpgsqlCommand(
                $"SELECT value FROM \"{schema}\".\"_service_metadata\" WHERE key = 'last_started_utc';", verifyConn);
            (await readCmd.ExecuteScalarAsync()).ShouldBe(beforeTimestamp);

            await using var maxCmd = new NpgsqlCommand(
                $"SELECT value FROM \"{schema}\".\"_service_metadata\" WHERE key = 'pool_max_size';", verifyConn);
            (await maxCmd.ExecuteScalarAsync()).ShouldBe("10");
        }
    }
}
