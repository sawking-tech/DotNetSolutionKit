using System.Data.Common;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NamespaceRoot.ProductName.Capabilities.Persistence;

namespace NamespaceRoot.ProductName.Common.Infrastructure.Persistence.EntityFramework;

public sealed class MigrationRunner
{
    private MigrationRunner()
    {
    }

    public static void RunMigrations(
        DbContext context,
        ILogger logger,
        Action<DbContext>? preMigrationHook = null,
        string? migrationConnectionString = null)
    {
        var migrationLock = (context as IInfrastructure<IServiceProvider>)?.Instance
            ?.GetService<IDbContextOptions>()
            ?.Extensions.OfType<CoreOptionsExtension>()
            .FirstOrDefault()
            ?.ApplicationServiceProvider
            ?.GetService<IMigrationLock>()
            ?? throw new InvalidOperationException(
                $"No {nameof(IMigrationLock)} is registered in {context.GetType().Name}'s application service provider. " +
                "Call AddPostgresPersistence<TContext>() or AddSqlServerPersistence<TContext>() when registering the service, " +
                "or pass an IMigrationLock explicitly to RunMigrations.");

        RunMigrations(context, logger, migrationLock, preMigrationHook, migrationConnectionString);
    }

    public static void RunMigrations(
        DbContext context,
        ILogger logger,
        IMigrationLock migrationLock,
        Action<DbContext>? preMigrationHook = null,
        string? migrationConnectionString = null)
    {
        ArgumentNullException.ThrowIfNull(migrationLock);

        var lockName = context.Model.GetDefaultSchema() ?? context.GetType().Name;
        var lockKey = MigrationLockKey.Compute(lockName);
        // GetConnectionString() keeps the original configured string including credentials;
        // GetDbConnection().ConnectionString strips the password once the connection has been opened
        // (Persist Security Info=false is the default in Npgsql and Microsoft.Data.SqlClient).
        var originalConnectionString = context.Database.GetConnectionString();
        var hasMigrationOverride = !string.IsNullOrWhiteSpace(migrationConnectionString);
        var effectiveConnectionString = hasMigrationOverride
            ? migrationConnectionString!
            : originalConnectionString ?? context.Database.GetDbConnection().ConnectionString;
        var switchedConnection = hasMigrationOverride
            && !string.Equals(migrationConnectionString, originalConnectionString, StringComparison.Ordinal);

        if (switchedConnection)
        {
            logger.LogInformation(
                "Using separate migration connection target {Target} for {Scope}.",
                DescribeConnectionTarget(effectiveConnectionString), lockName);
        }

        logger.LogInformation(
            "Acquiring the migration lock. Scope={Scope}, Key={Key}",
            lockName, lockKey);

        var sw = Stopwatch.StartNew();

        using var lockConnection = migrationLock.Connect(effectiveConnectionString);
        var lockAcquired = false;
        var didSwitchConnection = false;

        try
        {
            migrationLock.Acquire(lockConnection, lockKey);
            lockAcquired = true;

            if (switchedConnection)
            {
                context.Database.CloseConnection();
                context.Database.SetConnectionString(migrationConnectionString);
                didSwitchConnection = true;
            }

            logger.LogInformation(
                "Migration lock acquired for {Scope} after {ElapsedMs} ms. Checking schema state...",
                lockName, sw.ElapsedMilliseconds);

            preMigrationHook?.Invoke(context);

            // A generated service starts with no migrations, and the start would otherwise look
            // fine: nothing pending, "up to date", and then every query fails on a missing table.
            if (!context.Database.GetMigrations().Any())
            {
                logger.LogCritical(
                    "{Context} has no migrations, so the database has none of its tables. Add the first one: " +
                    "dotnet ef migrations add Initial -p <the Infrastructure project> -s <the Infrastructure project> " +
                    "-o EntityFramework/Migrations",
                    context.GetType().Name);
            }

            var pendingMigrations = context.Database.GetPendingMigrations().ToList();

            if (pendingMigrations.Count > 0)
            {
                logger.LogInformation(
                    "Found {Count} pending migrations: {Migrations}. Applying...",
                    pendingMigrations.Count,
                    string.Join(", ", pendingMigrations));

                context.Database.Migrate();

                logger.LogInformation("Migrations applied successfully.");
            }
            else
            {
                logger.LogInformation("Database is up to date. No migrations to apply.");
            }
        }
        catch (Exception ex)
        {
            logger.LogCritical(ex, "Migration process failed! Root cause: {Message}", ex.Message);
            throw;
        }
        finally
        {
            if (didSwitchConnection && originalConnectionString is not null)
            {
                try
                {
                    context.Database.CloseConnection();
                    context.Database.SetConnectionString(originalConnectionString);
                }
                catch (Exception restoreEx)
                {
                    logger.LogError(
                        restoreEx,
                        "Failed to restore original database connection string on {Context} after migrations.",
                        context.GetType().Name);
                }
            }

            if (lockAcquired)
            {
                try
                {
                    migrationLock.Release(lockConnection, lockKey);
                    logger.LogInformation("Migration lock released for {Scope}.", lockName);
                }
                catch (Exception releaseEx)
                {
                    logger.LogError(
                        releaseEx,
                        "Failed to release the migration lock for {Scope}, key {Key}. " +
                        "Lock will be auto-released when the session ends.",
                        lockName, lockKey);
                }
            }
        }
    }

    /// <summary>
    /// Performs a read-only check for pending EF Core migrations (no DDL and no advisory lock).
    /// Throws <see cref="InvalidOperationException"/> if any migrations have not been applied.
    /// </summary>
    public static void VerifyNoPendingMigrations(DbContext context, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(logger);

        var pendingMigrations = context.Database.GetPendingMigrations().ToList();
        if (pendingMigrations.Count > 0)
        {
            var list = string.Join(", ", pendingMigrations);
            logger.LogCritical(
                "Found {Count} pending migrations while startup migrations are disabled: {Migrations}. " +
                "Run the service with '--migrate-only' before starting it, or set Database:Migrations:ApplyOnStartup=true.",
                pendingMigrations.Count, list);
            throw new InvalidOperationException(
                $"Found {pendingMigrations.Count} pending migration(s): {list}. " +
                "Run the service with '--migrate-only' before starting it, or set Database:Migrations:ApplyOnStartup=true.");
        }

        logger.LogInformation("Database schema verification passed: no pending migrations.");
    }

    public static string DescribeConnectionTarget(string connectionString)
    {
        try
        {
            var builder = new DbConnectionStringBuilder { ConnectionString = connectionString };
            var host = GetFirst(builder, "Host", "Server", "Data Source") ?? "(unknown host)";
            var port = GetFirst(builder, "Port");
            var database = GetFirst(builder, "Database", "Initial Catalog") ?? "(unknown database)";
            var user = GetFirst(builder, "Username", "User ID", "UID") ?? "(default)";
            var endpoint = string.IsNullOrEmpty(port) ? host : $"{host}:{port}";
            return $"{endpoint}/{database} as {user}";
        }
        catch (ArgumentException)
        {
            return "(invalid connection string)";
        }
    }

    private static string? GetFirst(DbConnectionStringBuilder builder, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (builder.TryGetValue(key, out var value) && value is not null)
            {
                var text = value.ToString();
                if (!string.IsNullOrWhiteSpace(text))
                    return text;
            }
        }

        return null;
    }
}
