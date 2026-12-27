// Part of DotNetSolutionKit (https://dotskit.sawking.tech/). MIT License, Copyright (c) 2025 Vladimir Savkin.

using System.Globalization;
using System.Net.Sockets;
using NamespaceRoot.ProductName.Capabilities.Persistence;
using Npgsql;

namespace NamespaceRoot.ProductName.Capabilities.Persistence.Postgres;

/// <summary>
/// Provides PostgreSQL-specific safety checks for database schema isolation across microservices.
/// </summary>
public static class PostgresSchemaGuard
{
    private const string PostgresStartingUpSqlState = "57P03";
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);
    private const int MaxRetries = 15;

    /// <summary>
    /// Ensures that the specified PostgreSQL schema is either empty or owned by the current service.
    /// This prevents accidental schema sharing between different microservices.
    /// Retries up to <see cref="MaxRetries"/> times while the database is still starting up: SQLSTATE 57P03, or the
    /// port refusing connections.
    /// </summary>
    /// <param name="connectionString">PostgreSQL database connection string.</param>
    /// <param name="schemaName">The schema name to validate (e.g., 'auth' or 'auth_hangfire').</param>
    /// <param name="serviceName">Unique identity of the current service (e.g., assembly name).</param>
    /// <exception cref="InvalidOperationException">Thrown when the schema is already occupied by another service.</exception>
    public static void EnsureExclusiveSchema(
        string connectionString,
        string schemaName,
        string serviceName,
        bool allowDdl = true) =>
        EnsureExclusiveSchema(connectionString, schemaName, serviceName, pool: null, allowDdl);

    /// <summary>
    /// Ensures exclusive schema ownership and, when <paramref name="pool"/> is provided and
    /// <paramref name="allowDdl"/> is <c>true</c>, upserts this service's connection pool metadata
    /// into <c>_service_metadata</c>. When <paramref name="allowDdl"/> is <c>false</c>, executes a
    /// read-only ownership check with no DDL or advisory lock.
    /// </summary>
    public static void EnsureExclusiveSchema(
        string connectionString,
        string schemaName,
        string serviceName,
        ResolvedDatabasePoolOptions? pool,
        bool allowDdl = true)
    {
        using var conn = OpenWithRetry(connectionString);

        if (!allowDdl)
        {
            VerifyExistingOwnerReadOnly(conn, schemaName, serviceName);
            return;
        }

        using var transaction = conn.BeginTransaction();
        try
        {
            // Replicas of one service start together, and CREATE SCHEMA IF NOT EXISTS is not safe under
            // concurrency: two sessions both see no schema, both create it, and the second fails on the
            // catalogue's unique index (23505). One lock per schema, released with the transaction, makes
            // the second replica wait and then find everything in place.
            using (var cmd = new NpgsqlCommand("SELECT pg_advisory_xact_lock(@key)", conn, transaction))
            {
                cmd.Parameters.AddWithValue("key", MigrationLockKey.Compute($"schema-guard:{schemaName}"));
                cmd.ExecuteNonQuery();
            }

            // 1. Ensure the target schema exists
            using (var cmd = new NpgsqlCommand($"CREATE SCHEMA IF NOT EXISTS \"{schemaName}\";", conn, transaction))
            {
                cmd.ExecuteNonQuery();
            }

            // 2. Create a metadata table to persist schema ownership if it doesn't exist
            var createTableSql = $@"
                CREATE TABLE IF NOT EXISTS ""{schemaName}"".""_service_metadata"" (
                    key TEXT PRIMARY KEY,
                    value TEXT
                );";
            using (var cmd = new NpgsqlCommand(createTableSql, conn, transaction))
            {
                cmd.ExecuteNonQuery();
            }

            // 3. Verify ownership identity with a row-level lock (FOR UPDATE)
            string? currentOwner;
            using (var cmd = new NpgsqlCommand(
                       $@"SELECT value FROM ""{schemaName}"".""_service_metadata"" WHERE key = 'owner' FOR UPDATE",
                       conn, transaction))
            {
                currentOwner = cmd.ExecuteScalar() as string;
            }

            if (currentOwner == null)
            {
                // Schema is unowned - claim it for this service
                using var insertCmd = new NpgsqlCommand(
                    $@"INSERT INTO ""{schemaName}"".""_service_metadata"" (key, value) VALUES ('owner', @name)",
                    conn, transaction);
                insertCmd.Parameters.AddWithValue("name", serviceName);
                insertCmd.ExecuteNonQuery();
            }
            else if (!string.Equals(currentOwner, serviceName, StringComparison.OrdinalIgnoreCase))
            {
                // Conflict detected - another service is already using this schema
                throw new InvalidOperationException(
                    $"CRITICAL: PostgreSQL schema '{schemaName}' is already owned by '{currentOwner}'. " +
                    $"Service '{serviceName}' is not allowed to use it to avoid data contamination.");
            }

            if (pool is not null)
            {
                UpsertMetadata(conn, transaction, schemaName, "pool_topology", pool.Topology.ToString().ToLowerInvariant());
                UpsertMetadata(conn, transaction, schemaName, "pool_max_size", pool.MaxPoolSize.ToString(CultureInfo.InvariantCulture));
                UpsertMetadata(conn, transaction, schemaName, "last_started_utc", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            }

            transaction.Commit();
        }
        catch
        {
            transaction.Rollback();
            throw;
        }
    }

    private static void VerifyExistingOwnerReadOnly(NpgsqlConnection conn, string schemaName, string serviceName)
    {
        string? currentOwner;
        try
        {
            using var cmd = new NpgsqlCommand(
                $@"SELECT value FROM ""{schemaName}"".""_service_metadata"" WHERE key = 'owner'",
                conn);
            currentOwner = cmd.ExecuteScalar() as string;
        }
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.InvalidSchemaName)
        {
            throw new InvalidOperationException(
                $"CRITICAL: PostgreSQL schema '{schemaName}' or its '_service_metadata' table does not exist, " +
                $"and startup DDL is disabled. Run the service with '--migrate-only' before starting it, " +
                $"or set Database:Migrations:ApplyOnStartup=true.",
                ex);
        }

        if (currentOwner is null)
        {
            throw new InvalidOperationException(
                $"CRITICAL: PostgreSQL schema '{schemaName}' has no recorded owner in '_service_metadata', " +
                $"and startup DDL is disabled. Run the service with '--migrate-only' before starting it, " +
                $"or set Database:Migrations:ApplyOnStartup=true.");
        }

        if (!string.Equals(currentOwner, serviceName, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"CRITICAL: PostgreSQL schema '{schemaName}' is already owned by '{currentOwner}'. " +
                $"Service '{serviceName}' is not allowed to use it to avoid data contamination.");
        }
    }

    private static void UpsertMetadata(
        NpgsqlConnection conn,
        NpgsqlTransaction transaction,
        string schemaName,
        string key,
        string value)
    {
        using var cmd = new NpgsqlCommand(
            $@"INSERT INTO ""{schemaName}"".""_service_metadata"" (key, value)
               VALUES (@key, @value)
               ON CONFLICT (key) DO UPDATE SET value = EXCLUDED.value",
            conn, transaction);
        cmd.Parameters.AddWithValue("key", key);
        cmd.Parameters.AddWithValue("value", value);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// A database still coming up: either the server answers 57P03, or its port is not open yet, as when
    /// the service and the database are started together.
    /// </summary>
    private static bool IsStartingUp(NpgsqlException exception) =>
        exception is PostgresException { SqlState: PostgresStartingUpSqlState }
        || exception.InnerException is SocketException { SocketErrorCode: SocketError.ConnectionRefused };

    private static NpgsqlConnection OpenWithRetry(string connectionString)
    {
        for (var attempt = 0; attempt < MaxRetries; attempt++)
        {
            var conn = new NpgsqlConnection(connectionString);
            try
            {
                conn.Open();
                return conn;
            }
            catch (NpgsqlException ex) when (IsStartingUp(ex))
            {
                conn.Dispose();
                if (attempt == MaxRetries - 1)
                    throw;

                Console.Error.WriteLine(
                    $"[PostgresSchemaGuard] Database is not accepting connections yet ({ex.Message}), retrying in " +
                    $"{RetryDelay.TotalSeconds}s (attempt {attempt + 1}/{MaxRetries})...");
                Thread.Sleep(RetryDelay);
            }
            catch
            {
                conn.Dispose();
                throw;
            }
        }

        // unreachable
        throw new InvalidOperationException("Unexpected retry loop exit.");
    }
}
