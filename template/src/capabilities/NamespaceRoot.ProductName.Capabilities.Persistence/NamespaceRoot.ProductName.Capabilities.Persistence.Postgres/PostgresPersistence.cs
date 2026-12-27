using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using NamespaceRoot.ProductName.Common.Domain.Specifications;
using Npgsql;

namespace NamespaceRoot.ProductName.Capabilities.Persistence.Postgres;

/// <summary>
/// Entry point for wiring PostgreSQL persistence into a service's infrastructure layer without
/// coupling the shared kernel to Npgsql.
/// </summary>
public static class PostgresPersistence
{
    /// <summary>The provider's name, as a health check and a log call it.</summary>
    public const string ProviderName = "postgres";

    /// <summary>PostgreSQL <c>application_name</c> identifier length limit (NAMEDATALEN - 1).</summary>
    public const int MaxApplicationNameLength = 63;

    /// <summary>
    /// A connection string that names no real server: enough for a design-time context, which adding a
    /// migration builds without connecting.
    /// </summary>
    public const string DesignTimeConnectionString = "Host=localhost;Database=design-time-placeholder";

    /// <summary>
    /// Applies resolved pool and timeout defaults to <paramref name="connectionString"/> without
    /// overwriting any option that was explicitly specified in the raw connection string.
    /// </summary>
    public static string ApplyPoolOptions(
        string connectionString,
        ResolvedDatabasePoolOptions pool,
        string serviceName)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);

        if (!builder.ShouldSerialize("Maximum Pool Size"))
            builder.MaxPoolSize = pool.MaxPoolSize;

        if (!builder.ShouldSerialize("Minimum Pool Size"))
            builder.MinPoolSize = pool.MinPoolSize;

        if (!builder.ShouldSerialize("Timeout"))
            builder.Timeout = pool.ConnectionTimeoutSeconds;

        if (!builder.ShouldSerialize("Command Timeout"))
            builder.CommandTimeout = pool.CommandTimeoutSeconds;

        if (!builder.ShouldSerialize("Connection Idle Lifetime"))
            builder.ConnectionIdleLifetime = pool.ConnectionIdleLifetimeSeconds;

        if (!builder.ShouldSerialize("Application Name"))
            builder.ApplicationName = DatabasePoolBudgetEvaluator.TruncateApplicationName(serviceName, MaxApplicationNameLength);

        return builder.ConnectionString;
    }

    /// <summary>
    /// Points <paramref name="options"/> at PostgreSQL. With <paramref name="schema"/>, EF's
    /// migrations history lives in that schema, next to the tables it describes.
    /// </summary>
    public static DbContextOptionsBuilder UsePostgresDatabase(
        this DbContextOptionsBuilder options, string connectionString, string? schema = null) =>
        options.UseNpgsql(connectionString, x =>
        {
            if (schema is not null)
                x.MigrationsHistoryTable("__EFMigrationsHistory", schema);
        });

    /// <summary>
    /// Points <paramref name="options"/> at PostgreSQL after shaping <paramref name="connectionString"/>
    /// with <paramref name="pool"/> defaults and <paramref name="serviceName"/> as <c>Application Name</c>.
    /// </summary>
    public static DbContextOptionsBuilder UsePostgresDatabase(
        this DbContextOptionsBuilder options,
        string connectionString,
        ResolvedDatabasePoolOptions pool,
        string serviceName,
        string? schema = null) =>
        options.UsePostgresDatabase(ApplyPoolOptions(connectionString, pool, serviceName), schema);

    /// <summary>The server, database and user a connection string names, without its credentials.</summary>
    public static string DescribeTarget(string connectionString)
    {
        try
        {
            var target = new NpgsqlConnectionStringBuilder(connectionString);
            return $"{target.Host}:{target.Port}/{target.Database} as {(string.IsNullOrEmpty(target.Username) ? "(no user)" : target.Username)}";
        }
        catch (ArgumentException)
        {
            return "(invalid connection string)";
        }
    }

    /// <summary>
    /// Ensures that <paramref name="schema"/> is either empty or owned by <paramref name="serviceName"/>,
    /// so two services never share one; throws otherwise. When <paramref name="allowDdl"/> is <c>false</c>,
    /// performs a read-only ownership check with no DDL or advisory lock.
    /// </summary>
    public static void EnsureExclusiveSchema(
        string connectionString,
        string schema,
        string serviceName,
        bool allowDdl = true) =>
        PostgresSchemaGuard.EnsureExclusiveSchema(connectionString, schema, serviceName, allowDdl);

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
        PostgresSchemaGuard.EnsureExclusiveSchema(connectionString, schema, serviceName, pool, allowDdl);

    /// <summary>
    /// Registers the PostgreSQL persistence services for <typeparamref name="TContext"/>: error
    /// classification, migration lock, outbox statistics dialect, case-insensitive search and
    /// short-id generator.
    /// </summary>
    public static IServiceCollection AddPostgresPersistence<TContext>(this IServiceCollection services)
        where TContext : DbContext
    {
        services.TryAddSingleton<IDbErrorClassifier, PostgresErrorClassifier>();
        services.TryAddSingleton<IMigrationLock, PostgresMigrationLock>();
        services.TryAddSingleton<IOutboxStatsDialect, PostgresOutboxStatsDialect>();
        services.AddScoped<ICaseInsensitiveSearch, PostgresCaseInsensitiveSearch>();
        services.AddScoped<IShortIdGenerator, PostgresShortIdGenerator<TContext>>();
        return services;
    }

    /// <summary>
    /// Registers the fail-open <see cref="IDatabasePoolAdvisor"/> for startup pool budget diagnostics.
    /// </summary>
    public static IServiceCollection AddPostgresPoolAdvisor(
        this IServiceCollection services,
        string connectionString)
    {
        services.TryAddSingleton<IDatabasePoolAdvisor>(sp =>
            new PostgresPoolAdvisor(connectionString, sp.GetService<ILogger<PostgresPoolAdvisor>>()));
        return services;
    }
}
