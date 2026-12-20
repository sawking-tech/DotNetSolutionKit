using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NamespaceRoot.ProductName.Common.Tests;
using NamespaceRoot.ProductName.Framework.Testing.Integration;

namespace NamespaceRoot.ProductName.Capabilities.Messaging.RabbitMQ.Tests.Integration;

[TestFixture]
[Category(TestCategories.Integration)]
public sealed class SqlServerOutboxLiveDeliveryTests : OutboxLiveDeliveryTests
{
    protected override async Task<string> CreateDatabaseAsync(string name)
    {
        var admin = SqlServer.ConnectionString();
        await using (var connection = new SqlConnection(admin))
        {
            await connection.OpenAsync();
            await new SqlCommand($"CREATE DATABASE [{name}]", connection).ExecuteNonQueryAsync();
        }

        return new SqlConnectionStringBuilder(admin) { InitialCatalog = name }.ConnectionString;
    }

    protected override async Task DropDatabaseAsync(string name)
    {
        var admin = SqlServer.ConnectionString();
        using (var pooled = new SqlConnection(new SqlConnectionStringBuilder(admin) { InitialCatalog = name }.ConnectionString))
            SqlConnection.ClearPool(pooled);

        await using var connection = new SqlConnection(admin);
        await connection.OpenAsync();
        await new SqlCommand(
            $"IF DB_ID(N'{name}') IS NOT NULL BEGIN ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}]; END",
            connection).ExecuteNonQueryAsync();
    }

    protected override void ConfigureDatabase(DbContextOptionsBuilder options, string connection) =>
        options.UseSqlServer(connection);
}
