using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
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

    /// <summary>
    /// A connection string that names no real server: enough for a design-time context, which adding a
    /// migration builds without connecting.
    /// </summary>
    public const string DesignTimeConnectionString = "Host=localhost;Database=design-time-placeholder";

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
    /// so two services never share one; throws otherwise.
    /// </summary>
    public static void EnsureExclusiveSchema(string connectionString, string schema, string serviceName) =>
        PostgresSchemaGuard.EnsureExclusiveSchema(connectionString, schema, serviceName);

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
}
