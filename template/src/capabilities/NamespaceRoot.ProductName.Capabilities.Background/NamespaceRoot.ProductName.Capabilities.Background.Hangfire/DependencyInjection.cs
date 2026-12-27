using Hangfire;
//#if (Database != "mssql")
using Hangfire.PostgreSql;
using NamespaceRoot.ProductName.Capabilities.Persistence.Postgres;
//#endif
//#if (Database == "mssql")
using Hangfire.SqlServer;
using NamespaceRoot.ProductName.Capabilities.Persistence.Mssql;
//#endif
using Microsoft.Extensions.DependencyInjection;

namespace NamespaceRoot.ProductName.Capabilities.Background.Hangfire;

// Hangfire, with its storage and schema guard in the service's own schema of the solution's database.
// Hangfire keeps a storage package per database, so this wiring and each service's Infrastructure
// composition know which database the solution uses.
public static class DependencyInjection
{
    /// <summary>Register Hangfire, its storage in the service's schema, and the job filters.</summary>
    /// <param name="serviceName">The service that owns the schema, named in the guard's message.</param>
    /// <param name="schemaName">The schema of the job storage, the service's own name and a suffix.</param>
    /// <param name="applyMigrationsOnStartup">
    /// When <c>true</c> (default), ensures schema ownership with DDL and installs Hangfire storage objects.
    /// When <c>false</c>, runs a read-only ownership check and disables Hangfire automatic schema preparation.
    /// </param>
    /// <param name="migrationConnectionString">
    /// Optional separate connection string used for schema guard DDL and Hangfire object installation when
    /// <paramref name="applyMigrationsOnStartup"/> is <c>true</c>.
    /// </param>
    public static IServiceCollection AddHangfireJobs(
        this IServiceCollection services,
        string connectionString,
        string serviceName,
        string schemaName,
        bool applyMigrationsOnStartup = true,
        string? migrationConnectionString = null)
    {
        var hasSeparateMigrationConnection = !string.IsNullOrWhiteSpace(migrationConnectionString)
            && !string.Equals(migrationConnectionString, connectionString, StringComparison.Ordinal);
        var schemaConnectionString = applyMigrationsOnStartup && hasSeparateMigrationConnection
            ? migrationConnectionString!
            : connectionString;

        //#if (Database != "mssql")
        var prepareSchemaInStorage = applyMigrationsOnStartup;
        if (applyMigrationsOnStartup && hasSeparateMigrationConnection)
        {
            HangfireSchemaInitializer.EnsureSchemaInstalled(schemaConnectionString, serviceName, schemaName);
            prepareSchemaInStorage = false;
        }
        else
        {
            PostgresPersistence.EnsureExclusiveSchema(
                schemaConnectionString, schemaName, serviceName, allowDdl: applyMigrationsOnStartup);
        }
        //#endif
        //#if (Database == "mssql")
        if (applyMigrationsOnStartup)
        {
            HangfireSchemaInitializer.EnsureSchemaInstalled(schemaConnectionString, serviceName, schemaName);
        }
        else
        {
            SqlServerPersistence.EnsureExclusiveSchema(connectionString, schemaName, serviceName, allowDdl: false);
        }
        //#endif

        services.AddHangfire(config =>
        {
            config
                .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
                .UseSimpleAssemblyNameTypeSerializer()
                .UseRecommendedSerializerSettings();
            //#if (Database != "mssql")
            config.UsePostgreSqlStorage(c =>
                c.UseNpgsqlConnection(connectionString), new PostgreSqlStorageOptions
                {
                    SchemaName = schemaName,
                    PrepareSchemaIfNecessary = prepareSchemaInStorage
                });
            //#endif
            //#if (Database == "mssql")
            config.UseSqlServerStorage(connectionString, new SqlServerStorageOptions
            {
                SchemaName = schemaName,
                // Installed above, under the lock, or ahead of time via --migrate-only.
                PrepareSchemaIfNecessary = false
            });
            //#endif
        });

        services.AddHangfireServer((sp, options) =>
        {
            var settings = sp.GetRequiredService<IHangfireSettings>();
            options.WorkerCount = settings.WorkerCount;
        });

        // Jobs run in a scope the domain event interceptors can see, so events a job raises are not
        // dropped; the filter carries the person who enqueued a job into it, for attribution.
        services.AddSingleton<JobActivator>(sp =>
            new DomainEventJobActivator(sp.GetRequiredService<IServiceScopeFactory>()));
        services.AddSingleton<JobActorPropagationFilter>();
        services.AddHostedService(sp => new HangfireFilterInstaller(sp));

        return services;
    }
}
