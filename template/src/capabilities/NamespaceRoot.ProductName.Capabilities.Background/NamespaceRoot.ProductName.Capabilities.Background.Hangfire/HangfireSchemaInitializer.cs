// Part of DotNetSolutionKit (https://dotskit.sawking.tech/). MIT License, Copyright (c) 2025 Vladimir Savkin.

//#if (Database != "mssql")
using Hangfire.PostgreSql;
using NamespaceRoot.ProductName.Capabilities.Persistence;
using NamespaceRoot.ProductName.Capabilities.Persistence.Postgres;
using Npgsql;
//#endif
//#if (Database == "mssql")
using Hangfire.SqlServer;
using NamespaceRoot.ProductName.Capabilities.Persistence.Mssql;
//#endif

namespace NamespaceRoot.ProductName.Capabilities.Background.Hangfire;

/// <summary>
/// Installs Hangfire's schema guard metadata and storage objects without starting a background job server.
/// </summary>
public static class HangfireSchemaInitializer
{
    //#if (Database == "mssql")
    // "Hangfire" in ASCII: one key for every service of the database.
    private const long HangfireInstallLockKey = 0x48616E6766697265;

    //#endif
    /// <summary>
    /// Ensures the Hangfire schema is owned by <paramref name="serviceName"/> and installs Hangfire's
    /// tables and objects into <paramref name="schemaName"/> under a database lock.
    /// </summary>
    public static void EnsureSchemaInstalled(string connectionString, string serviceName, string schemaName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);
        ArgumentException.ThrowIfNullOrWhiteSpace(schemaName);

//#if (Database != "mssql")
        PostgresPersistence.EnsureExclusiveSchema(connectionString, schemaName, serviceName, allowDdl: true);

        var installLock = new PostgresMigrationLock();
        var lockKey = MigrationLockKey.Compute($"hangfire-install:{schemaName}");
        using (var connection = installLock.Connect(connectionString))
        {
            var lockAcquired = false;
            try
            {
                installLock.Acquire(connection, lockKey);
                lockAcquired = true;
                PostgreSqlObjectsInstaller.Install((NpgsqlConnection)connection, schemaName);
            }
            finally
            {
                if (lockAcquired)
                {
                    try
                    {
                        installLock.Release(connection, lockKey);
                    }
                    catch
                    {
                        // Connection may already be broken; session close releases the advisory lock
                        // without masking the root installation failure.
                    }
                }
            }
        }
//#endif
//#if (Database == "mssql")
        SqlServerPersistence.EnsureExclusiveSchema(connectionString, schemaName, serviceName, allowDdl: true);

        // Hangfire.SqlServer installs its tables in a transaction that deadlocks with another service
        // installing into the same database at the same moment, and gives up after three attempts, leaving
        // the service without a job server. The installs take turns under one lock for the whole database.
        var installLock = new SqlServerMigrationLock();
        using (var connection = installLock.Connect(connectionString))
        {
            var lockAcquired = false;
            try
            {
                installLock.Acquire(connection, HangfireInstallLockKey);
                lockAcquired = true;
                SqlServerObjectsInstaller.Install(connection, schemaName);
            }
            finally
            {
                if (lockAcquired)
                {
                    try
                    {
                        installLock.Release(connection, HangfireInstallLockKey);
                    }
                    catch
                    {
                        // Connection may already be broken; session close releases the application lock
                        // without masking the root installation failure.
                    }
                }
            }
        }
//#endif
    }
}
