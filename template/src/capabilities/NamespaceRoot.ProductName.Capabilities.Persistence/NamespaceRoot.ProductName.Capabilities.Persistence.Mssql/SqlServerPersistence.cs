using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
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

    /// <summary>SQL Server <c>program_name</c> / <c>Application Name</c> limit (sysname).</summary>
    public const int MaxApplicationNameLength = 128;

    /// <summary>
    /// A connection string that names no real server: enough for a design-time context, which adding a
    /// migration builds without connecting.
    /// </summary>
    public const string DesignTimeConnectionString = "Server=localhost;Database=design-time-placeholder;TrustServerCertificate=true";

    /// <summary>
    /// Applies resolved pool and timeout defaults to <paramref name="connectionString"/> without
    /// overwriting any option that was explicitly specified in the raw connection string.
    /// </summary>
    public static string ApplyPoolOptions(
        string connectionString,
        ResolvedDatabasePoolOptions pool,
        string serviceName)
    {
        var builder = new SqlConnectionStringBuilder(connectionString);

        if (!builder.ShouldSerialize("Max Pool Size"))
            builder.MaxPoolSize = pool.MaxPoolSize;

        if (!builder.ShouldSerialize("Min Pool Size"))
            builder.MinPoolSize = pool.MinPoolSize;

        if (!builder.ShouldSerialize("Connect Timeout"))
            builder.ConnectTimeout = pool.ConnectionTimeoutSeconds;

        if (!builder.ShouldSerialize("Command Timeout"))
            builder.CommandTimeout = pool.CommandTimeoutSeconds;

        if (!builder.ShouldSerialize("Application Name"))
            builder.ApplicationName = DatabasePoolBudgetEvaluator.TruncateApplicationName(serviceName, MaxApplicationNameLength);

        return builder.ConnectionString;
    }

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

    /// <summary>
    /// Points <paramref name="options"/> at SQL Server after shaping <paramref name="connectionString"/>
    /// with <paramref name="pool"/> defaults and <paramref name="serviceName"/> as <c>Application Name</c>.
    /// </summary>
    public static DbContextOptionsBuilder UseSqlServerDatabase(
        this DbContextOptionsBuilder options,
        string connectionString,
        ResolvedDatabasePoolOptions pool,
        string serviceName,
        string? schema = null) =>
        options.UseSqlServerDatabase(ApplyPoolOptions(connectionString, pool, serviceName), schema);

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
    /// so two services never share one; throws otherwise. When <paramref name="allowDdl"/> is <c>false</c>,
    /// performs a read-only ownership check with no database creation, DDL, or application lock.
    /// </summary>
    public static void EnsureExclusiveSchema(
        string connectionString,
        string schema,
        string serviceName,
        bool allowDdl = true) =>
        SqlServerSchemaGuard.EnsureExclusiveSchema(connectionString, schema, serviceName, allowDdl);

    /// <summary>
    /// Ensures exclusive schema ownership and, when <paramref name="allowDdl"/> is <c>true</c>, records
    /// this service's pool metadata in <c>_service_metadata</c> for zero-coupling startup pool checks.
    /// </summary>
    public static void EnsureExclusiveSchema(
        string connectionString,
        string schema,
        string serviceName,
        ResolvedDatabasePoolOptions pool,
        bool allowDdl = true) =>
        SqlServerSchemaGuard.EnsureExclusiveSchema(connectionString, schema, serviceName, pool, allowDdl);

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

    /// <summary>
    /// Registers the fail-open <see cref="IDatabasePoolAdvisor"/> for startup pool budget diagnostics.
    /// </summary>
    public static IServiceCollection AddSqlServerPoolAdvisor(
        this IServiceCollection services,
        string connectionString)
    {
        services.TryAddSingleton<IDatabasePoolAdvisor>(sp =>
            new SqlServerPoolAdvisor(connectionString, sp.GetService<ILogger<SqlServerPoolAdvisor>>()));
        return services;
    }
}
