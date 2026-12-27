using System.Reflection;
using NamespaceRoot.ProductName.Common.Application.Configuration;
using NamespaceRoot.ProductName.Common.Infrastructure.Persistence.EntityFramework;
//#if (MessagingDelivery == "outbox")
using NamespaceRoot.ProductName.Capabilities.Messaging.RabbitMQ;
//#endif
using NamespaceRoot.ProductName.Common.Web.Setup;
//#if (DiffApi)
using NamespaceRoot.ProductName.Framework.OpenApi;
//#endif
//#if (Hangfire)
using NamespaceRoot.ProductName.Capabilities.Background.Hangfire;
//#endif
using NamespaceRoot.ProductName.ServiceNameOrCustom.API.Setup;
using NamespaceRoot.ProductName.ServiceNameOrCustom.Infrastructure;
using NamespaceRoot.ProductName.ServiceNameOrCustom.Infrastructure.EntityFramework;
using NamespaceRoot.ProductName.ServiceNameOrCustom.Infrastructure.EntityFramework.DataSeeding;
using Serilog;

try
{
    //#if (DiffApi)
    var schemaOnly = SchemaOnlyMode.IsEnabled(args);

    //#endif
    var migrateOnly = MigrateOnlyMode.IsEnabled(args);

    // Services and configuration live in SchemaHost, which the schema generator builds without
    // starting: one description of the application, whether it is about to serve traffic or only to
    // say what its API looks like.
    var app = SchemaHost.Build(args);
    //#if (DiffApi)

    // Asked only for the contract: write it and stop, before anything touches the infrastructure.
    if (SchemaDump.TryWrite(app, args))
        return;
    //#endif

    // Each dependency can be switched off in configuration; what is off is not registered, not
    // validated and not checked for readiness, and the log says so once, here.
    var switches = DependencySwitches.Read(app.Configuration);
    if (switches.SwitchedOff.Count > 0)
        app.Logger.LogWarning("Running without: {SwitchedOff}", string.Join(", ", switches.SwitchedOff.Select(key => $"{key}=false")));

    if (migrateOnly && !switches.Database)
        throw new InvalidOperationException(
            $"Cannot run {MigrateOnlyMode.Flag} when {DependencySwitches.DatabaseKey} is false.");

    // --- Database Initialization ---
    if (switches.Database)
    {
        using (var scope = app.Services.CreateScope())
        {
            var services = scope.ServiceProvider;
            var dbContext = services.GetRequiredService<ServiceIdentifierDbContext>();
            var logger = services.GetRequiredService<ILogger<MigrationRunner>>();
            var migrationPlan = services.GetRequiredService<DatabaseMigrationPlan>();

            if (migrateOnly || migrationPlan.ApplyOnStartup)
            {
                // Run Migrations
                MigrationRunner.RunMigrations(
                    dbContext,
                    logger,
                    migrationConnectionString: migrationPlan.MigrationConnectionString);
            }
            else
            {
                logger.LogInformation(
                    "Skipping startup migrations because Database:Migrations:ApplyOnStartup=false.");
                if (migrationPlan.VerifyApplied)
                    MigrationRunner.VerifyNoPendingMigrations(dbContext, logger);
            }

            //#if (Hangfire)
            if (migrateOnly
                && MigrateOnlyMode.ShouldInstallHangfireSchema(app.Configuration)
                && !string.IsNullOrEmpty(migrationPlan.HangfireMigrationConnectionString))
            {
                var hangfireSchema = $"{ServiceIdentifierDbContext.DefaultSchemaName}_hangfire";
                HangfireSchemaInitializer.EnsureSchemaInstalled(
                    migrationPlan.HangfireMigrationConnectionString,
                    migrationPlan.ServiceName,
                    hangfireSchema);
                logger.LogInformation("Hangfire schema '{Schema}' ensured.", hangfireSchema);
            }

            //#endif
            // Data Seeding
            if (migrationPlan.SeedOnStartup)
            {
                try
                {
                    var dataSeeder = services.GetRequiredService<DataSeeder>();
                    await dataSeeder.SeedAsync();
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "An error occurred while seeding the database");
                    throw;
                }
            }
            else
            {
                logger.LogInformation(
                    "Skipping startup seeding because Database:Migrations:SeedOnStartup=false.");
            }
        }

        if (migrateOnly)
        {
            app.Logger.LogInformation("{Flag} completed successfully. Exiting.", MigrateOnlyMode.Flag);
            await app.DisposeAsync();
            return;
        }
    }

    // --- Middleware and endpoints, in the order the platform relies on (Common.Web) ---
    //#if (DiffApi)
    // Nothing to authenticate against on a schema-only run: the schemes were never registered.
    //#if (Hangfire)
    app.UsePlatformPipeline(typeof(Program).Assembly, authenticate: !schemaOnly, beforeEndpoints: pipeline =>
    {
        if (switches.Jobs)
            pipeline.UseAppHangfire();
    });
    //#else
    app.UsePlatformPipeline(typeof(Program).Assembly, authenticate: !schemaOnly);
    //#endif
    //#elif (Hangfire)
    app.UsePlatformPipeline(typeof(Program).Assembly, beforeEndpoints: pipeline =>
    {
        if (switches.Jobs)
            pipeline.UseAppHangfire();
    });
    //#else
    app.UsePlatformPipeline(typeof(Program).Assembly);
    //#endif

    //#if (MessagingDelivery == "outbox")
    // Outside Production: what waits in the outbox and what was sent, at /api/v1/diagnostics/outbox-stats.
    app.MapOutboxDiagnostics<ServiceIdentifierDbContext>();

    //#endif
    // --- Application startup ---
    app.Run();
}
catch (HostAbortedException ex)
{
    Log.Warning(ex, "Host was aborted. This may be expected in some environments.");
}
// Build-time tools such as dotnet-getdocument start this entry point and stop it with an internal
// exception once the host is built. Swallowing it below would make the run look like a clean exit,
// and the tool would report that no host was built.
catch (Exception ex) when (ex.GetType().Name == "StopTheHostException")
{
    throw;
}
catch (Exception ex)
{
    Log.Fatal(ex, "The {EntryAssemblyName} application startup failed", Assembly.GetEntryAssembly()?.GetName().Name);
    // A failure before logging is configured leaves Serilog silent, so the error also goes to stderr.
    // A non-zero exit code tells the orchestrator the service did not start.
    Console.Error.WriteLine(ex);
    Environment.ExitCode = 1;
}
finally
{
    Log.CloseAndFlush();
}
