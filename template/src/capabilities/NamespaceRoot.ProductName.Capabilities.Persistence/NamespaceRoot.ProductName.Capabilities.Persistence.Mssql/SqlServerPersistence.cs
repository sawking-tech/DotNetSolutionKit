using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NamespaceRoot.ProductName.Common.Domain.Specifications;

namespace NamespaceRoot.ProductName.Capabilities.Persistence.Mssql;

/// <summary>
/// Entry point for wiring SQL Server persistence into a service's infrastructure layer without
/// coupling the shared kernel to Microsoft.EntityFrameworkCore.SqlServer.
/// </summary>
public static class SqlServerPersistence
{
    /// <summary>The provider's name, as a health check and a log call it.</summary>
    public const string ProviderName = "sqlserver";

    /// <summary>
    /// A connection string that names no real server: enough for a design-time context, which adding a
    /// migration builds without connecting.
    /// </summary>
    public const string DesignTimeConnectionString = "Server=localhost;Database=design-time-placeholder;TrustServerCertificate=true";

    /// <summary>
    /// Points <paramref name="options"/> at SQL Server. With <paramref name="schema"/>, EF's
    /// migrations history lives in that schema, next to the tables it describes.
    /// </summary>
    public static DbContextOptionsBuilder UseSqlServerDatabase(
        this DbContextOptionsBuilder options, string connectionString, string? schema = null) =>
        options.UseSqlServer(connectionString, x =>
        {
            if (schema is not null)
                x.MigrationsHistoryTable("__EFMigrationsHistory", schema);
        });

    /// <summary>The server, database and user a connection string names, without its credentials.</summary>
    public static string DescribeTarget(string connectionString)
    {
        try
        {
            var target = new SqlConnectionStringBuilder(connectionString);
            return $"{target.DataSource}/{target.InitialCatalog} as {(string.IsNullOrEmpty(target.UserID) ? "(integrated)" : target.UserID)}";
        }
        catch (ArgumentException)
        {
            return "(invalid connection string)";
        }
    }

    /// <summary>
    /// Ensures that <paramref name="schema"/> is either empty or owned by <paramref name="serviceName"/>,
    /// so two services never share one; throws otherwise.
    /// </summary>
    public static void EnsureExclusiveSchema(string connectionString, string schema, string serviceName) =>
        SqlServerSchemaGuard.EnsureExclusiveSchema(connectionString, schema, serviceName);

    /// <summary>
    /// Registers the SQL Server persistence services for <typeparamref name="TContext"/>: error
    /// classification, migration lock, outbox statistics dialect, case-insensitive search and
    /// short-id generator.
    /// </summary>
    public static IServiceCollection AddSqlServerPersistence<TContext>(this IServiceCollection services)
        where TContext : DbContext
    {
        services.TryAddSingleton<IDbErrorClassifier, SqlServerErrorClassifier>();
        services.TryAddSingleton<IMigrationLock, SqlServerMigrationLock>();
        services.TryAddSingleton<IOutboxStatsDialect, SqlServerOutboxStatsDialect>();
        services.AddScoped<ICaseInsensitiveSearch, SqlServerCaseInsensitiveSearch>();
        services.AddScoped<IShortIdGenerator, SqlServerShortIdGenerator<TContext>>();
        return services;
    }
}
