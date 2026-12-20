using Microsoft.EntityFrameworkCore;
using Npgsql;
using NamespaceRoot.ProductName.Common.Tests;
using NamespaceRoot.ProductName.Framework.Testing.Integration;

namespace NamespaceRoot.ProductName.Capabilities.Messaging.RabbitMQ.Tests.Integration;

[TestFixture]
[Category(TestCategories.Integration)]
internal sealed class PostgresOutboxDiagnosticsTests : OutboxDiagnosticsTests
{
    protected override async Task<string> CreateDatabaseAsync(string name)
    {
        var admin = Postgres.ConnectionString();
        await using (var connection = new NpgsqlConnection(admin))
        {
            await connection.OpenAsync();
            await new NpgsqlCommand($"CREATE DATABASE \"{name}\"", connection).ExecuteNonQueryAsync();
        }

        return new NpgsqlConnectionStringBuilder(admin) { Database = name }.ToString();
    }

    protected override async Task DropDatabaseAsync(string name)
    {
        var admin = Postgres.ConnectionString();
        using (var pooled = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(admin) { Database = name }.ToString()))
            NpgsqlConnection.ClearPool(pooled);

        await using var connection = new NpgsqlConnection(admin);
        await connection.OpenAsync();
        await new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)", connection).ExecuteNonQueryAsync();
    }

    protected override void ConfigureDatabase(DbContextOptionsBuilder options, string connection) =>
        options.UseNpgsql(connection);
}
