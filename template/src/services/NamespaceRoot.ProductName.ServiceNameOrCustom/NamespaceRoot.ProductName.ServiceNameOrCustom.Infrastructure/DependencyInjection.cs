using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NamespaceRoot.ProductName.Capabilities.Persistence;
using NamespaceRoot.ProductName.Common.Application.Configuration;
using NamespaceRoot.ProductName.Common.Domain.Persistence;
using NamespaceRoot.ProductName.Common.Infrastructure.Configuration;
//#if (MessagingTransport != "none")
using NamespaceRoot.ProductName.Capabilities.Messaging.RabbitMQ;
//#endif
using NamespaceRoot.ProductName.Common.Infrastructure.Persistence.EntityFramework;
//#if (Hangfire)
using NamespaceRoot.ProductName.Capabilities.Background.Hangfire;
//#endif
//#if (AuditEnabled)
using NamespaceRoot.ProductName.Framework.Audit;
//#endif
using NamespaceRoot.ProductName.Framework.DomainEvents;
//#if (Database != "mssql")
using NamespaceRoot.ProductName.Capabilities.Persistence.Postgres;
//#endif
//#if (Database == "mssql")
using NamespaceRoot.ProductName.Capabilities.Persistence.Mssql;
//#endif
//#if (ClickHouse)
using NamespaceRoot.ProductName.Capabilities.Analytics.ClickHouse;
//#endif
//#if (MongoDB)
using NamespaceRoot.ProductName.Capabilities.Persistence.Mongo;
//#endif
//#if (NotifyEmail)
using NamespaceRoot.ProductName.Capabilities.Messaging.Notifications;
//#endif
//#if (Storage)
using NamespaceRoot.ProductName.Capabilities.Persistence.S3;
//#endif
using NamespaceRoot.ProductName.ServiceNameOrCustom.Application;
using NamespaceRoot.ProductName.ServiceNameOrCustom.Infrastructure.EntityFramework;
using NamespaceRoot.ProductName.ServiceNameOrCustom.Infrastructure.EntityFramework.DataSeeding;

namespace NamespaceRoot.ProductName.ServiceNameOrCustom.Infrastructure;

/// <summary>
/// Resolved migration execution settings for startup initialization and <c>--migrate-only</c>.
/// </summary>
public sealed record DatabaseMigrationPlan(
    bool ApplyOnStartup,
    bool VerifyApplied,
    bool SeedOnStartup,
    string ServiceName,
    string? MigrationConnectionString,
    string? HangfireMigrationConnectionString);

/// <summary>
/// Extensions for registering infrastructure services in DI container.
/// </summary>
[SuppressMessage("ReSharper", "UnusedMethodReturnValue.Local")]
public static partial class DependencyInjection
{
    /// <summary>The name of the configured database provider, used by health checks and logs.</summary>
//#if (Database != "mssql")
    public const string DatabaseProviderName = PostgresPersistence.ProviderName;
//#endif
//#if (Database == "mssql")
    public const string DatabaseProviderName = SqlServerPersistence.ProviderName;
//#endif

    /// <summary>
    /// Register infrastructure services.
    /// </summary>
    public static IServiceCollection AddInfrastructureServices(this IServiceCollection services,
        IConfiguration configuration)
    {
        // What this run uses: Database, HangfireSettings and RabbitMq each have an Enabled switch.
        var switches = DependencySwitches.Read(configuration);
        var migrateOnly = MigrateOnlyMode.IsActive(configuration);

        services.AddOptions<DatabaseMigrationOptions>()
            .BindConfiguration(DatabaseMigrationOptions.SectionName);
        var migrations = configuration
            .GetSection(DatabaseMigrationOptions.SectionName)
            .Get<DatabaseMigrationOptions>() ?? new DatabaseMigrationOptions();
        var effectiveApplyOnStartup = migrateOnly || migrations.ApplyOnStartup;

        // Database
        string rawConnectionString = string.Empty;
        string connectionString;
        string? migrationConnectionString = null;
        string? hangfireMigrationConnectionString = null;
        string migrationRawConnectionString = string.Empty;
        string serviceName = typeof(DomainMarker).Namespace!;
        ResolvedDatabasePoolOptions? resolvedPool = null;
        if (switches.Database)
        {
            rawConnectionString = configuration.GetConnectionString("DefaultConnection") ?? string.Empty;
            if (string.IsNullOrEmpty(rawConnectionString) && migrateOnly && !string.IsNullOrWhiteSpace(migrations.ConnectionString))
                rawConnectionString = migrations.ConnectionString;
            if (string.IsNullOrEmpty(rawConnectionString))
                throw new InvalidOperationException(
                    "Connection string 'DefaultConnection' not found. Set ConnectionStrings__DefaultConnection, " +
                    $"or run without a database: {DependencySwitches.DatabaseKey}=false.");

            services.AddOptions<DatabasePoolOptions>()
                .BindConfiguration(DatabasePoolOptions.SectionName)
                .ValidateDataAnnotations()
                .ValidateOnStart();
            services.AddSingleton(sp => sp.GetRequiredService<IOptions<DatabasePoolOptions>>().Value.Resolve());

            var poolOptions = configuration
                .GetSection(DatabasePoolOptions.SectionName)
                .Get<DatabasePoolOptions>() ?? new DatabasePoolOptions();
            Validator.ValidateObject(poolOptions, new ValidationContext(poolOptions), validateAllProperties: true);
            resolvedPool = poolOptions.Resolve();

            DatabasePoolMetrics.RecordConfiguredMaxPoolSize(
                serviceName, resolvedPool.Topology, resolvedPool.MaxPoolSize);

            migrationRawConnectionString = migrations.ResolveConnectionString(rawConnectionString);
            // One-shot startup migration connections keep MinPoolSize=0 so a separate ApplicationName
            // pool never pins idle connections for the lifetime of the process.
            var oneShotMigrationPool = resolvedPool with
            {
                MinPoolSize = 0,
                MaxPoolSize = Math.Min(resolvedPool.MaxPoolSize, 4),
            };
//#if (Database != "mssql")
            connectionString = PostgresPersistence.ApplyPoolOptions(rawConnectionString, resolvedPool, serviceName);
            if (effectiveApplyOnStartup)
            {
                migrationConnectionString = PostgresPersistence.ApplyPoolOptions(
                    migrationRawConnectionString, oneShotMigrationPool, $"{serviceName}.migrations");
            }

            // 1. Guard for Main Database Schema
            PostgresPersistence.EnsureExclusiveSchema(
                effectiveApplyOnStartup ? migrationConnectionString! : connectionString,
                ServiceIdentifierDbContext.DefaultSchemaName,
                serviceName,
                resolvedPool,
                allowDdl: effectiveApplyOnStartup);
//#endif
//#if (Database == "mssql")
            connectionString = SqlServerPersistence.ApplyPoolOptions(rawConnectionString, resolvedPool, serviceName);
            if (effectiveApplyOnStartup)
            {
                migrationConnectionString = SqlServerPersistence.ApplyPoolOptions(
                    migrationRawConnectionString, oneShotMigrationPool, $"{serviceName}.migrations");
            }

            // 1. Guard for Main Database Schema
            SqlServerPersistence.EnsureExclusiveSchema(
                effectiveApplyOnStartup ? migrationConnectionString! : connectionString,
                ServiceIdentifierDbContext.DefaultSchemaName,
                serviceName,
                resolvedPool,
                allowDdl: effectiveApplyOnStartup);
//#endif

            services.AddSingleton(sp => new DatabaseBackpressureInterceptor(
                sp.GetServices<IDbErrorClassifier>(),
                DatabaseProviderName,
                serviceName,
                resolvedPool.RetryAfterSeconds));
        }
        else
        {
            // The context stays registered so everything built on it still resolves; opening a
            // connection answers 503 instead.
            connectionString = SwitchedOffDatabase.ConnectionString;
        }

        // Domain events: handlers from the application layer, run in three phases around SaveChanges and
        // the transaction by the interceptors attached to the context below.
        services.AddDomainEvents(typeof(ApplicationMarker).Assembly);

        // AddDbContext, not the pool: interceptors resolved per scope (the domain events', the outbox's)
        // are not re-attached to a context handed back by the pool, and they would quietly do nothing.
        services.AddDbContext<ServiceIdentifierDbContext>((sp, options) =>
        {
//#if (Database != "mssql")
            options.UsePostgresDatabase(connectionString, ServiceIdentifierDbContext.DefaultSchemaName);
//#endif
//#if (Database == "mssql")
            options.UseSqlServerDatabase(connectionString, ServiceIdentifierDbContext.DefaultSchemaName);
//#endif
            if (switches.Database)
                options.AddInterceptors(sp.GetRequiredService<DatabaseBackpressureInterceptor>());
            else
                options.UseSwitchedOffDatabase();
            options.ApplyDomainEventInterceptors(sp);
            //#if (AuditEnabled)
            options.ApplyAuditInterceptor(sp);
            //#endif
        });

        services.AddScoped<IUnitOfWork>(provider => provider.GetRequiredService<ServiceIdentifierDbContext>());

        //#if (MessagingDelivery == "outbox")
        // The bus, with the outbox in this service's schema: a message and the change that caused it
        // commit together. Consumers are found in this assembly.
        services.AddMessaging<ServiceIdentifierDbContext>(
            configuration, "servicenameorcustom", typeof(InfrastructureMarker).Assembly);
        //#if (AuditEnabled)

        // The audit journal: a change to an entity marked [Auditable] publishes AuditRecordedV1 into the
        // outbox in the same save, so a rolled back change leaves no entry. IAuditRecorder and
        // ISetBasedAuditCapture record what bypasses the change tracker; see docs/features/audit.md.
        services.AddAuditPersistence();
        services.AddAuditRecorder<ServiceIdentifierDbContext>("servicenameorcustom");
        //#endif

        //#elif (MessagingDelivery == "direct")
        // The bus without an outbox: a message goes straight to RabbitMQ and is lost if the broker is
        // down. Consumers are found in this assembly.
        services.AddMessaging(configuration, "servicenameorcustom", typeof(InfrastructureMarker).Assembly);

        //#endif
        // Repositories

        // Database provider services: error classification, migration lock, outbox stats dialect,
        // case-insensitive search and short-id sequence generator
//#if (Database != "mssql")
        services.AddPostgresPersistence<ServiceIdentifierDbContext>();
        if (switches.Database)
            services.AddPostgresPoolAdvisor(connectionString);
//#endif
//#if (Database == "mssql")
        services.AddSqlServerPersistence<ServiceIdentifierDbContext>();
        if (switches.Database)
            services.AddSqlServerPoolAdvisor(connectionString);
//#endif
        if (switches.Database)
        {
            services.AddSingleton<IHostedService>(sp => new DatabasePoolStartupCheck(
                sp.GetRequiredService<IDatabasePoolAdvisor>(),
                sp.GetRequiredService<IOptions<DatabasePoolOptions>>(),
                serviceName,
                sp.GetRequiredService<ILogger<DatabasePoolStartupCheck>>()));
        }

        //#if (ClickHouse)
        // ClickHouse, the ClickHouse section: connections, the schema check, readiness
        services.AddClickHouse(configuration);

        //#endif
        //#if (MongoDB)
        // MongoDB, the MongoDB section: the client, the service's database, readiness
        services.AddMongoDB(configuration);

        //#endif
        //#if (NotifyEmail)
        // Email, the Email section: the transport of the provider it names, the sandbox outside Production
        services.AddNotifications(configuration);

        //#endif
        //#if (Storage)
        // Object storage, the S3 section; S3:Enabled=false keeps nothing
        services.AddS3ObjectStorage(configuration);

        //#endif
        // Configurations
        services.AddInfrastructureConfiguration();

        //#if (Hangfire)
        // Background jobs, with their settings validated only when the job server runs. Off together
        // with the database: the database is their storage.
        var installHangfireInMigrateOnly = migrateOnly && MigrateOnlyMode.ShouldInstallHangfireSchema(configuration);
        if (resolvedPool is not null && (switches.Jobs || installHangfireInMigrateOnly))
        {
            var effectiveTopology = resolvedPool.Topology;
            var configuredWorkers = configuration
                .GetSection(HangfireSettings.SectionName)
                .Get<HangfireSettings>()?.WorkerCount;
            var effectiveWorkers = HangfireSettings.ResolveWorkerCount(configuredWorkers, effectiveTopology);
            var hangfireMaxPool = HangfireSettings.ComputeMaxPoolSize(resolvedPool.MaxPoolSize, effectiveWorkers);
            var hangfirePool = resolvedPool with
            {
                MaxPoolSize = hangfireMaxPool,
                MinPoolSize = Math.Min(resolvedPool.MinPoolSize, hangfireMaxPool),
            };

            var hangfireOneShotPool = hangfirePool with
            {
                MinPoolSize = 0,
                MaxPoolSize = Math.Min(hangfirePool.MaxPoolSize, 4),
            };

            if (installHangfireInMigrateOnly)
            {
//#if (Database != "mssql")
                hangfireMigrationConnectionString = PostgresPersistence.ApplyPoolOptions(
                    migrationRawConnectionString, hangfireOneShotPool, $"{serviceName}.hangfire.migrations");
//#endif
//#if (Database == "mssql")
                hangfireMigrationConnectionString = SqlServerPersistence.ApplyPoolOptions(
                    migrationRawConnectionString, hangfireOneShotPool, $"{serviceName}.hangfire.migrations");
//#endif
            }
            else if (switches.Jobs)
            {
                services.AddValidatedOptions<IHangfireSettings, HangfireSettings>(HangfireSettings.SectionName);
                services.PostConfigure<HangfireSettings>(settings =>
                    settings.WorkerCount ??= HangfireSettings.DefaultWorkerCount(effectiveTopology));

//#if (Database != "mssql")
                var hangfireConnectionString = PostgresPersistence.ApplyPoolOptions(
                    rawConnectionString, hangfirePool, $"{serviceName}.hangfire");
                string? hangfireStartupMigrationConn = migrations.ApplyOnStartup
                    && !string.IsNullOrWhiteSpace(migrations.ConnectionString)
                    ? PostgresPersistence.ApplyPoolOptions(
                        migrationRawConnectionString, hangfireOneShotPool, $"{serviceName}.hangfire.migrations")
                    : null;
//#endif
//#if (Database == "mssql")
                var hangfireConnectionString = SqlServerPersistence.ApplyPoolOptions(
                    rawConnectionString, hangfirePool, $"{serviceName}.hangfire");
                string? hangfireStartupMigrationConn = migrations.ApplyOnStartup
                    && !string.IsNullOrWhiteSpace(migrations.ConnectionString)
                    ? SqlServerPersistence.ApplyPoolOptions(
                        migrationRawConnectionString, hangfireOneShotPool, $"{serviceName}.hangfire.migrations")
                    : null;
//#endif

                services.AddHangfireJobs(
                    hangfireConnectionString,
                    serviceName,
                    $"{ServiceIdentifierDbContext.DefaultSchemaName}_hangfire",
                    applyMigrationsOnStartup: migrations.ApplyOnStartup,
                    migrationConnectionString: hangfireStartupMigrationConn);
            }
        }

        //#endif
        services.AddSingleton(new DatabaseMigrationPlan(
            migrations.ApplyOnStartup,
            migrations.VerifyApplied,
            migrations.SeedOnStartup,
            serviceName,
            effectiveApplyOnStartup ? migrationConnectionString : null,
            hangfireMigrationConnectionString));

        // Data Seeding
        services.AddScoped<DataSeeder>();

        return services;
    }

    /// <summary>
    /// Register and validate infrastructure configuration settings.
    /// </summary>
    /// <param name="services">Service collection.</param>
    private static void AddInfrastructureConfiguration(this IServiceCollection services)
    {
        services.AddValidatedOptions<ICorsSettings, CorsSettings>(CorsSettings.SectionName);
    }

    /// <summary>
    /// Helper method to register validated options with interface.
    /// </summary>
    private static IServiceCollection AddValidatedOptions<TInterface, TSettings>(
        this IServiceCollection services,
        string sectionName)
        where TInterface : class
        where TSettings : class, TInterface, new()
    {
        services.AddOptions<TSettings>()
            .BindConfiguration(sectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<TInterface>(sp =>
            sp.GetRequiredService<IOptions<TSettings>>().Value);

        return services;
    }
}
